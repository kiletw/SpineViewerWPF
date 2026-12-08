using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Spine = Spine4_0_64;
using SpineViewerWPF.Application;
using SpineViewerWPF.Core;

namespace SpineRuntime.V40;

public sealed class SpineV40Adapter : IRuntimeAdapter
{
    public string RuntimeLine => "4.0";

    public InspectResult Inspect(string skeletonPath, string atlasPath, bool overridden, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var textureLoader = new MetadataTextureLoader();
        using var asset = LoadedAsset.Open(skeletonPath, atlasPath, textureLoader, textureLoader.Paths);
        return new InspectResult(
            true,
            new AssetDescriptor(skeletonPath, atlasPath, asset.TexturePaths),
            new RuntimeDescriptor(asset.Data.Version, RuntimeLine, "4.0.64@01524d4", overridden),
            asset.Data.Animations.Select(item => new AnimationDescriptor(item.Name, item.Duration, Events(item))).ToArray(),
            asset.Data.Skins.Select(item => item.Name).ToArray(),
            Array.Empty<Diagnostic>(),
            BuildSlots(asset.Data));
    }

    private static IReadOnlyList<SlotDescriptor> BuildSlots(Spine.SkeletonData data) =>
        data.Slots.Select((slot, slotIndex) =>
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var skin in data.Skins)
            foreach (var entry in skin.Attachments)
                if (entry.SlotIndex == slotIndex) names.Add(entry.Name);
            if (!string.IsNullOrWhiteSpace(slot.AttachmentName)) names.Add(slot.AttachmentName);
            return new SlotDescriptor(slot.Name, slot.AttachmentName, names.OrderBy(x => x, StringComparer.Ordinal).ToArray());
        }).ToArray();

    // TASK-074: Spine event keys of an animation, in time order.
    private static IReadOnlyList<AnimationEventKey> Events(Spine.Animation animation)
    {
        var keys = new List<AnimationEventKey>();
        foreach (var timeline in animation.Timelines)
        {
            if (timeline is not Spine.EventTimeline events) continue;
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
        private LoadedAsset asset;
        private readonly Spine.Skeleton skeleton;
        private readonly Spine.AnimationStateData stateData;
        private readonly SkinCombiner skins = new SkinCombiner();

        public RenderSession(LoadedAsset asset)
        {
            this.asset = asset;
            skeleton = new Spine.Skeleton(asset.Data);
            stateData = new Spine.AnimationStateData(asset.Data);
        }

        public void Render(RenderRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var skeleton = Pose(new FrameRenderRequest(
                request.Animation,
                request.TimeSeconds,
                request.Width,
                request.Height,
                request.Pma,
                request.Skins,
                request.TrackAlpha,
                false,
                request.Slots,
                ExtraTracks: request.ExtraTracks));
            CpuRenderer.Render(skeleton, request.Width, request.Height, request.OutputPath, request.Pma, request.Overwrite);
        }

        public RenderedFrame RenderFrame(FrameRenderRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var skeleton = Pose(request);
            return CpuRenderer.RenderFrame(skeleton, request.Width, request.Height, request.Pma, request.LinearFiltering, request.Camera);
        }

        public PreviewSceneFrame RenderScene(PreviewSceneRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var skeleton = Pose(new FrameRenderRequest(
                request.Animation, request.TimeSeconds, 1, 1, request.Pma, request.Skins, request.TrackAlpha, false, request.Slots,
                Mix: request.Mix, ExtraTracks: request.ExtraTracks));
            return CpuRenderer.BuildPreviewScene(skeleton, request.Pma);
        }

        private Spine.Skeleton Pose(FrameRenderRequest request)
        {
            var loaded = asset ?? throw new ObjectDisposedException(nameof(RenderSession));
            var animation = request.Animation == "" ? null
                : loaded.Data.FindAnimation(request.Animation)
                    ?? throw new InvalidDataException($"Animation not found: {request.Animation}");

            skeleton.Skin = null;
            skeleton.SetToSetupPose();
            if (request.Skins.Count > 0)
            {
                skins.Apply(skeleton, request.Skins);
                skeleton.SetSlotsToSetupPose();
            }

            if (animation is not null)
            {
                var state = new Spine.AnimationState(stateData);
                // TASK-074: pose the previous animation, then mix into this one.
                if (MixSource(loaded, request.Mix) is { } from)
                {
                    state.SetAnimation(0, from, true).Alpha = request.TrackAlpha;
                    SetExtraTracks(state, loaded, request);
                    state.Update(request.Mix.FromTimeSeconds);
                    state.Apply(skeleton);
                    skeleton.SetToSetupPose();
                    MixInto(state, animation, request);
                    state.Update(request.Mix.ElapsedSeconds);
                }
                else
                {
                    state.SetAnimation(0, animation, Loops(animation, request)).Alpha = request.TrackAlpha;
                    SetExtraTracks(state, loaded, request);
                    state.Update(request.TimeSeconds);
                }
                state.Apply(skeleton);
            }
            ApplySlotDisplaySettings(skeleton, request.Slots);
            skeleton.UpdateWorldTransform();
            return skeleton;
        }

        // TASK-084: without extra tracks the animation holds its end pose. With them,
        // one shorter than the request time loops under or over the longer ones.
        private static bool Loops(Spine.Animation animation, FrameRenderRequest request) =>
            request.ExtraTracks is { Count: > 0 }
            && (animation.Duration == 0 || request.Mix is not null || request.TimeSeconds > animation.Duration);

        private static void SetExtraTracks(Spine.AnimationState state, LoadedAsset loaded, FrameRenderRequest request)
        {
            for (var index = 0; index < (request.ExtraTracks?.Count ?? 0); index++)
            {
                var track = request.ExtraTracks[index];
                var animation = loaded.Data.FindAnimation(track.Animation)
                    ?? throw new InvalidDataException($"Animation not found: {track.Animation}");
                state.SetAnimation(index + 1, animation, Loops(animation, request)).Alpha = (float)track.Alpha;
            }
        }

        // Moves the extra tracks to a time, for a mix that starts there.
        private static void SeekExtraTracks(Spine.AnimationState state, FrameRenderRequest request, float time)
        {
            for (var index = 0; index < (request.ExtraTracks?.Count ?? 0); index++)
                state.GetCurrent(index + 1).TrackTime = time;
        }

        // TASK-074: the animation to mix from, or null when there is no usable mix.
        private static Spine.Animation MixSource(LoadedAsset loaded, AnimationMix mix) =>
            mix is null || string.IsNullOrEmpty(mix.FromAnimation) || !(mix.DurationSeconds > 0) ? null : loaded.Data.FindAnimation(mix.FromAnimation);

        // Starts the requested animation so it mixes in from the current entry.
        private void MixInto(Spine.AnimationState state, Spine.Animation animation, FrameRenderRequest request)
        {
            stateData.DefaultMix = request.Mix.DurationSeconds;
            var entry = state.SetAnimation(0, animation, Loops(animation, request));
            stateData.DefaultMix = 0;
            entry.Alpha = request.TrackAlpha;
            entry.TrackTime = Math.Max(0, request.TimeSeconds - request.Mix.ElapsedSeconds);
            SeekExtraTracks(state, request, entry.TrackTime);
        }

        private static void ApplySlotDisplaySettings(Spine.Skeleton skeleton, IReadOnlyList<SlotDisplayDocument> settings)
        {
            if (settings is null || settings.Count == 0) return;
            var byName = settings.ToDictionary(item => item.Name, StringComparer.Ordinal);
            for (var index = 0; index < skeleton.Slots.Count; index++)
            {
                var slot = skeleton.Slots.Items[index];
                if (!byName.TryGetValue(slot.Data.Name, out var setting)) continue;
                if (!setting.IsVisible)
                {
                    slot.Attachment = null;
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(setting.AttachmentName))
                {
                    var attachment = skeleton.GetAttachment(index, setting.AttachmentName);
                    if (attachment is not null) slot.Attachment = attachment;
                }
                slot.A *= Math.Clamp((float)setting.Opacity, 0, 1);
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
        private LoadedAsset(Spine.Atlas atlas, Spine.SkeletonData data, IReadOnlyList<string> texturePaths)
        {
            Atlas = atlas;
            Data = data;
            TexturePaths = texturePaths;
        }

        public Spine.Atlas Atlas { get; }
        public Spine.SkeletonData Data { get; }
        public IReadOnlyList<string> TexturePaths { get; }

        public static LoadedAsset Open(string skeletonPath, string atlasPath, Spine.TextureLoader textureLoader, IReadOnlyList<string> texturePaths)
        {
            Spine.Atlas atlas = null;
            try
            {
                atlas = new Spine.Atlas(atlasPath, textureLoader);
                var attachments = new Spine.AtlasAttachmentLoader(atlas);
                Spine.SkeletonData data = string.Equals(Path.GetExtension(skeletonPath), ".skel", StringComparison.OrdinalIgnoreCase)
                    ? new Spine.SkeletonBinary(attachments).ReadSkeletonData(skeletonPath)
                    : new Spine.SkeletonJson(attachments).ReadSkeletonData(skeletonPath);
                if (data.Version is null || !data.Version.StartsWith("4.0.64", StringComparison.Ordinal))
                    throw new NotSupportedException($"Expected a 4.0.64 export, found '{data.Version ?? "unknown"}'.");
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

internal sealed class MetadataTextureLoader : Spine.TextureLoader
{
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private readonly List<string> paths = new();
    public IReadOnlyList<string> Paths => paths;

    public void Load(Spine.AtlasPage page, string path)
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
        if (width < 1 || height < 1) throw new InvalidDataException($"Invalid PNG texture dimensions: {path}");
        return (width, height);
    }

    private static (int Width, int Height) ReadPpmSize(string path)
    {
        var texture = TextureData.LoadP3(path);
        return (texture.Width, texture.Height);
    }
}

internal sealed class RenderTextureLoader : Spine.TextureLoader
{
    private readonly List<string> paths = new();
    public IReadOnlyList<string> Paths => paths;

    public void Load(Spine.AtlasPage page, string path)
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
