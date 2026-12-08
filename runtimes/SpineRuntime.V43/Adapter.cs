using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Spine;
using SpineViewerWPF.Application;
using SpineViewerWPF.Core;

namespace SpineRuntime.V43;

public sealed class Adapter : IRuntimeAdapter
{
    public string RuntimeLine => "4.3";

    public InspectResult Inspect(
        string skeletonPath,
        string atlasPath,
        bool overridden,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var textureLoader = new MetadataTextureLoader();
        using var asset = LoadedAsset.Open(skeletonPath, atlasPath, textureLoader, textureLoader.Paths);
        return new InspectResult(
            true,
            new AssetDescriptor(skeletonPath, atlasPath, asset.TexturePaths),
            new RuntimeDescriptor(asset.Data.Version, RuntimeLine, "4.3@de141164", overridden),
            asset.Data.Animations.Select(x => new AnimationDescriptor(x.Name, x.Duration, Events(x))).ToArray(),
            asset.Data.Skins.Select(x => x.Name).ToArray(),
            Array.Empty<Diagnostic>(),
            BuildSlots(asset.Data));
    }

    private static IReadOnlyList<SlotDescriptor> BuildSlots(SkeletonData data) =>
        data.Slots.Select((slot, slotIndex) =>
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var skin in data.Skins)
            foreach (var entry in skin.Attachments)
                if (entry.SlotIndex == slotIndex) names.Add(entry.Placeholder);
            if (!string.IsNullOrWhiteSpace(slot.AttachmentName)) names.Add(slot.AttachmentName);
            return new SlotDescriptor(slot.Name, slot.AttachmentName, names.OrderBy(x => x, StringComparer.Ordinal).ToArray());
        }).ToArray();

    // TASK-074: Spine event keys of an animation, in time order.
    private static IReadOnlyList<AnimationEventKey> Events(Animation animation)
    {
        var keys = new List<AnimationEventKey>();
        foreach (var timeline in animation.Timelines)
        {
            if (timeline is not EventTimeline events) continue;
            for (var index = 0; index < events.Events.Length; index++)
            {
                var key = events.Events[index];
                keys.Add(new AnimationEventKey(events.Frames[index], key.Data.Name, key.Int, key.Float, key.String));
            }
        }
        return keys.OrderBy(key => key.TimeSeconds).ToArray();
    }

    public IRuntimeRenderSession OpenSession(string skeletonPath, string atlasPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var textureLoader = new RenderTextureLoader();
        return new RenderSession(LoadedAsset.Open(skeletonPath, atlasPath, textureLoader, textureLoader.Paths));
    }

    private sealed class RenderSession : IRuntimeRenderSession
    {
        private const float PhysicsStepSeconds = 1f / 60;
        private const int MaxPhysicsSteps = 600;
        private LoadedAsset asset;
        private readonly Skeleton skeleton;
        private readonly AnimationStateData stateData;
        private readonly SkinCombiner skins = new SkinCombiner();

        public RenderSession(LoadedAsset asset)
        {
            this.asset = asset;
            skeleton = new Skeleton(asset.Data);
            stateData = new AnimationStateData(asset.Data);
        }

        public void Render(RenderRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var posed = Pose(new FrameRenderRequest(
                request.Animation,
                request.TimeSeconds,
                request.Width,
                request.Height,
                request.Pma,
                request.Skins,
                request.TrackAlpha,
                false,
                request.Slots,
                PhysicsWarmupLoops: request.PhysicsWarmupLoops,
                ExtraTracks: request.ExtraTracks), cancellationToken);
            CpuRenderer.Render(posed, request.Width, request.Height, request.OutputPath, request.Pma, request.Overwrite);
        }

        public RenderedFrame RenderFrame(FrameRenderRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var posed = Pose(request, cancellationToken);
            return CpuRenderer.RenderFrame(posed, request.Width, request.Height, request.Pma, request.LinearFiltering, request.Camera);
        }

        public PreviewSceneFrame RenderScene(PreviewSceneRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var posed = Pose(new FrameRenderRequest(
                request.Animation, request.TimeSeconds, 1, 1, request.Pma, request.Skins, request.TrackAlpha, false, request.Slots,
                PhysicsWarmupLoops: request.PhysicsWarmupLoops, Mix: request.Mix, ExtraTracks: request.ExtraTracks), cancellationToken);
            return CpuRenderer.BuildPreviewScene(posed, request.Pma);
        }

        private Skeleton Pose(FrameRenderRequest request, CancellationToken cancellationToken)
        {
            var loaded = asset ?? throw new ObjectDisposedException(nameof(RenderSession));
            var animation = request.Animation == "" ? null
                : loaded.Data.FindAnimation(request.Animation)
                    ?? throw new InvalidDataException($"Animation not found: {request.Animation}");

            skeleton.Skin = null;
            skeleton.SetupPose();
            if (request.Skins.Count > 0)
            {
                skins.Apply(skeleton, request.Skins);
                skeleton.SetupPoseSlots();
            }

            if (animation is null)
            {
                skeleton.Time = 0;
                skeleton.UpdateWorldTransform(Physics.Reset);
                ApplySlotDisplaySettings(skeleton, request.Slots);
                return skeleton;
            }

            var state = new AnimationState(stateData);
            // TASK-074: an optional mix source plays first; the requested
            // animation then mixes in from it over the mix duration.
            var mixFrom = MixSource(loaded, request.Mix);
            var first = mixFrom ?? animation;
            var firstLoops = mixFrom is not null || Loops(first, request);
            state.SetAnimation(0, first, firstLoops).Alpha = request.TrackAlpha;
            SetExtraTracks(state, loaded, request);
            if (skeleton.PhysicsConstraints.Count == 0)
            {
                if (mixFrom is not null)
                {
                    state.Update(request.Mix.FromTimeSeconds);
                    state.Apply(skeleton);
                    skeleton.SetupPose();
                    MixInto(state, animation, request);
                    state.Update(request.Mix.ElapsedSeconds);
                }
                else
                    state.Update(request.TimeSeconds);
                state.Apply(skeleton);
                skeleton.Time = request.TimeSeconds;
                skeleton.UpdateWorldTransform(Physics.None);
            }
            else
            {
                skeleton.Time = 0;
                state.Apply(skeleton);
                skeleton.UpdateWorldTransform(Physics.Reset);

                // TASK-072: warm-up plays whole loops of the longest track so physics
                // settles, then restarts every track at time 0 with the physics state kept.
                var length = first.Duration;
                foreach (var track in request.ExtraTracks ?? [])
                    length = Math.Max(length, loaded.Data.FindAnimation(track.Animation).Duration);
                var warmup = request.PhysicsWarmupLoops > 0 ? request.PhysicsWarmupLoops * length : 0;
                if (warmup > 0)
                {
                    state.SetAnimation(0, first, true).Alpha = request.TrackAlpha;
                    SetExtraTracks(state, loaded, request, warmup: true);
                    Replay(state, warmup, cancellationToken);
                    state.SetAnimation(0, first, firstLoops).Alpha = request.TrackAlpha;
                    SetExtraTracks(state, loaded, request);
                    state.Apply(skeleton);
                    skeleton.UpdateWorldTransform(Physics.Pose);
                }
                if (mixFrom is not null)
                {
                    Replay(state, request.Mix.FromTimeSeconds, cancellationToken);
                    MixInto(state, animation, request);
                    Replay(state, request.Mix.ElapsedSeconds, cancellationToken);
                }
                else
                    Replay(state, request.TimeSeconds, cancellationToken);
            }
            ApplySlotDisplaySettings(skeleton, request.Slots);
            return skeleton;
        }

        // TASK-084: without extra tracks the animation holds its end pose. With them,
        // one shorter than the request time loops under or over the longer ones.
        private static bool Loops(Animation animation, FrameRenderRequest request) =>
            request.ExtraTracks is { Count: > 0 }
            && (animation.Duration == 0 || request.Mix is not null || request.TimeSeconds > animation.Duration);

        private static void SetExtraTracks(AnimationState state, LoadedAsset loaded, FrameRenderRequest request, bool warmup = false)
        {
            for (var index = 0; index < (request.ExtraTracks?.Count ?? 0); index++)
            {
                var track = request.ExtraTracks[index];
                var animation = loaded.Data.FindAnimation(track.Animation)
                    ?? throw new InvalidDataException($"Animation not found: {track.Animation}");
                state.SetAnimation(index + 1, animation, warmup || Loops(animation, request)).Alpha = (float)track.Alpha;
            }
        }

        // Moves the extra tracks to a time, for a mix that starts there.
        private static void SeekExtraTracks(AnimationState state, FrameRenderRequest request, float time)
        {
            for (var index = 0; index < (request.ExtraTracks?.Count ?? 0); index++)
                state.GetTrack(index + 1).TrackTime = time;
        }

        // Steps animation and physics together at about 60 Hz.
        // ponytail: cap replay at 600 steps; add cached checkpoints if long physics timelines need exact 60 Hz history.
        private void Replay(AnimationState state, float seconds, CancellationToken cancellationToken)
        {
            if (!(seconds > 0)) return;
            var stepCount = seconds <= PhysicsStepSeconds * MaxPhysicsSteps
                ? Math.Max(1, (int)MathF.Ceiling(seconds / PhysicsStepSeconds))
                : MaxPhysicsSteps;
            var delta = seconds / stepCount;
            for (var step = 0; step < stepCount; step++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                state.Update(delta);
                skeleton.Update(delta);
                state.Apply(skeleton);
                skeleton.UpdateWorldTransform(Physics.Update);
            }
        }

        // TASK-074: the animation to mix from, or null when there is no usable mix.
        private static Animation MixSource(LoadedAsset loaded, AnimationMix mix) =>
            mix is null || string.IsNullOrEmpty(mix.FromAnimation) || !(mix.DurationSeconds > 0) ? null : loaded.Data.FindAnimation(mix.FromAnimation);

        // Starts the requested animation so it mixes in from the current entry.
        private void MixInto(AnimationState state, Animation animation, FrameRenderRequest request)
        {
            stateData.DefaultMix = request.Mix.DurationSeconds;
            var entry = state.SetAnimation(0, animation, Loops(animation, request));
            stateData.DefaultMix = 0;
            entry.Alpha = request.TrackAlpha;
            entry.TrackTime = Math.Max(0, request.TimeSeconds - request.Mix.ElapsedSeconds);
            SeekExtraTracks(state, request, entry.TrackTime);
        }

        private static void ApplySlotDisplaySettings(Skeleton skeleton, IReadOnlyList<SlotDisplayDocument> settings)
        {
            if (settings is null || settings.Count == 0) return;
            var byName = settings.ToDictionary(item => item.Name, StringComparer.Ordinal);
            for (var index = 0; index < skeleton.Slots.Count; index++)
            {
                var slot = skeleton.Slots.Items[index];
                if (!byName.TryGetValue(slot.Data.Name, out var setting)) continue;
                var pose = slot.AppliedPose;
                if (!setting.IsVisible)
                {
                    pose.Attachment = null;
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(setting.AttachmentName))
                {
                    var attachment = skeleton.GetAttachment(index, setting.AttachmentName);
                    if (attachment is not null) pose.Attachment = attachment;
                }
                var color = pose.GetColor();
                color.a *= Math.Clamp((float)setting.Opacity, 0, 1);
                pose.SetColor(color);
            }
        }

        public void Dispose()
        {
            asset?.Dispose();
            asset = null;
        }
    }

    private sealed class LoadedAsset : IDisposable
    {
        private LoadedAsset(Atlas atlas, SkeletonData data, IReadOnlyList<string> texturePaths)
        {
            Atlas = atlas;
            Data = data;
            TexturePaths = texturePaths;
        }

        public Atlas Atlas { get; }
        public SkeletonData Data { get; }
        public IReadOnlyList<string> TexturePaths { get; }

        public static LoadedAsset Open(
            string skeletonPath,
            string atlasPath,
            TextureLoader textureLoader,
            IReadOnlyList<string> texturePaths)
        {
            Atlas atlas = null;
            try
            {
                atlas = new Atlas(atlasPath, textureLoader);
                var attachments = new AtlasAttachmentLoader(atlas);
                SkeletonData data = string.Equals(Path.GetExtension(skeletonPath), ".skel", StringComparison.OrdinalIgnoreCase)
                    ? new SkeletonBinary(attachments).ReadSkeletonData(skeletonPath)
                    : new SkeletonJson(attachments).ReadSkeletonData(skeletonPath);
                if (data.Version is null || !data.Version.StartsWith("4.3", StringComparison.Ordinal))
                    throw new NotSupportedException($"Expected a 4.3 export, found '{data.Version ?? "unknown"}'.");
                return new LoadedAsset(atlas, data, texturePaths);
            }
            catch
            {
                atlas?.Dispose();
                throw;
            }
        }

        public void Dispose() => Atlas.Dispose();
    }
}

internal sealed class MetadataTextureLoader : TextureLoader
{
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private readonly List<string> paths = new();
    public IReadOnlyList<string> Paths => paths;

    public void Load(AtlasPage page, string path)
    {
        var fullPath = Path.GetFullPath(path);
        var size = Path.GetExtension(fullPath).ToLowerInvariant() switch
        {
            ".png" => ReadPngSize(fullPath),
            ".ppm" => ReadPpmSize(fullPath),
            _ => throw new NotSupportedException($"Texture metadata format is not supported: {fullPath}")
        };
        page.rendererObject = fullPath;
        if (page.width <= 0 || page.height <= 0)
        {
            page.width = size.Width;
            page.height = size.Height;
        }
        paths.Add(fullPath);
    }

    public void Unload(object texture)
    {
    }

    private static (int Width, int Height) ReadPngSize(string path)
    {
        Span<byte> header = stackalloc byte[24];
        try
        {
            using var stream = File.OpenRead(path);
            stream.ReadExactly(header);
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException($"Truncated PNG texture: {path}", exception);
        }

        if (!header[..8].SequenceEqual(PngSignature)
            || BinaryPrimitives.ReadInt32BigEndian(header[8..12]) != 13
            || !header[12..16].SequenceEqual("IHDR"u8))
            throw new InvalidDataException($"Invalid PNG texture header: {path}");

        var width = BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
        var height = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
        if (width < 1 || height < 1)
            throw new InvalidDataException($"Invalid PNG texture dimensions: {path}");
        return (width, height);
    }

    private static (int Width, int Height) ReadPpmSize(string path)
    {
        var texture = TextureData.LoadP3(path);
        return (texture.Width, texture.Height);
    }
}

internal sealed class RenderTextureLoader : TextureLoader
{
    private readonly List<string> paths = new();
    public IReadOnlyList<string> Paths => paths;

    public void Load(AtlasPage page, string path)
    {
        var fullPath = Path.GetFullPath(path);
        page.rendererObject = Path.GetExtension(fullPath).ToLowerInvariant() switch
        {
            ".png" => TextureData.LoadPng(fullPath),
            ".ppm" => TextureData.LoadP3(fullPath),
            _ => throw new NotSupportedException($"Render texture format is not supported: {fullPath}")
        };
        if (page.width <= 0 || page.height <= 0)
        {
            page.width = ((TextureData)page.rendererObject).Width;
            page.height = ((TextureData)page.rendererObject).Height;
        }
        paths.Add(fullPath);
    }

    public void Unload(object texture)
    {
    }
}
