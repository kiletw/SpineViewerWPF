namespace SpineViewerWPF.Core;

public sealed record Diagnostic(string Severity, string Code, string Message, string? Path = null);

// TASK-074: Events lists the animation's Spine event keys in time order; null
// means the adapter did not report events.
public sealed record AnimationDescriptor(string Name, float DurationSeconds, IReadOnlyList<AnimationEventKey>? Events = null);

public sealed record AnimationEventKey(float TimeSeconds, string Name, int Int, float Float, string? String);

// TASK-074: crossfade into the requested animation from FromAnimation, which was
// at FromTimeSeconds when the switch happened ElapsedSeconds ago. The requested
// animation stays at the request time and mixes in over DurationSeconds while the
// source keeps playing; a mix that has finished, or names an unknown or empty
// FromAnimation, is ignored.
public sealed record AnimationMix(string FromAnimation, float FromTimeSeconds, float DurationSeconds, float ElapsedSeconds);

// TASK-084: an animation played over the layer's main animation (track 0) with a
// weight from 0 through 1. Extra tracks apply in list order, so a later track wins
// where two key the same property. All tracks start together at time 0; with extra
// tracks, an animation shorter than the request time loops. They are ignored for
// setup pose (an empty main animation).
public sealed record AnimationTrackDocument(string Animation, double Alpha = 1);

public sealed record SlotDescriptor(
    string Name,
    string? SetupAttachment,
    IReadOnlyList<string> Attachments);

public sealed record AssetDescriptor(string SkeletonPath, string AtlasPath, IReadOnlyList<string> Textures);

public sealed record RuntimeDescriptor(
    string? DetectedExportVersion,
    string SelectedLine,
    string RuntimeVersion,
    bool Overridden);

public sealed record InspectResult(
    bool Success,
    AssetDescriptor Asset,
    RuntimeDescriptor Runtime,
    IReadOnlyList<AnimationDescriptor> Animations,
    IReadOnlyList<string> Skins,
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<SlotDescriptor>? Slots = null)
{
    // TASK-084: the length of a layer's timeline, which is its longest track.
    public float DurationOf(string animation, IReadOnlyList<AnimationTrackDocument>? extraTracks = null)
    {
        if (string.IsNullOrEmpty(animation)) return 0;
        var names = (extraTracks ?? []).Select(track => track.Animation).Append(animation).ToHashSet(StringComparer.Ordinal);
        return Animations.Where(item => names.Contains(item.Name)).Select(item => item.DurationSeconds).DefaultIfEmpty(0).Max();
    }
}

// Render and scene-layer Animation values use an empty string for setup pose.
// Named animations must exist; null is reserved for the Shell/project selection.
public sealed record RenderRequest(
    string SkeletonPath,
    string AtlasPath,
    string Animation,
    float TimeSeconds,
    int Width,
    int Height,
    string OutputPath,
    bool Overwrite,
    bool Pma,
    IReadOnlyList<string> Skins,
    float TrackAlpha = 1,
    IReadOnlyList<SlotDisplayDocument>? Slots = null,
    int PhysicsWarmupLoops = 0,
    IReadOnlyList<AnimationTrackDocument>? ExtraTracks = null);

// Fixed framing for one rendered frame: the skeleton-space point drawn at the
// frame center and the output pixels per skeleton unit. Null keeps the renderer's
// automatic bounds fit.
public sealed record RenderCamera(float CenterX, float CenterY, float Scale);

// PhysicsWarmupLoops (TASK-072): Runtimes with Physics first play the animation
// looped this many times so physics settles, then pose TimeSeconds from a restart
// with that physics state; Runtimes without Physics ignore it.
public sealed record FrameRenderRequest(
    string Animation,
    float TimeSeconds,
    int Width,
    int Height,
    bool Pma,
    IReadOnlyList<string> Skins,
    float TrackAlpha = 1,
    bool LinearFiltering = true,
    IReadOnlyList<SlotDisplayDocument>? Slots = null,
    RenderCamera? Camera = null,
    int PhysicsWarmupLoops = 0,
    AnimationMix? Mix = null,
    IReadOnlyList<AnimationTrackDocument>? ExtraTracks = null);

public sealed record RenderedFrame(int Width, int Height, byte[] Bgra32);

public enum PreviewBlendMode
{
    Normal,
    Additive,
    Multiply,
    Screen
}

public readonly record struct PreviewVertex(float X, float Y, float U, float V);

public sealed record PreviewTexture(string Key, int Width, int Height, byte[] Rgba32);

public sealed record PreviewDrawCommand(
    PreviewTexture Texture,
    PreviewVertex[] Vertices,
    int[] Indices,
    float Red,
    float Green,
    float Blue,
    float Alpha,
    PreviewBlendMode BlendMode,
    bool Pma,
    string SlotName = "");

// TASK-079: a bone's joint and tip in skeleton space (y up), for preview-only
// debug geometry. Zero-length bones have the tip at the joint.
public sealed record PreviewBone(string Name, float X, float Y, float TipX, float TipY);

public sealed record PreviewSceneFrame(
    float BoundsX,
    float BoundsY,
    float BoundsWidth,
    float BoundsHeight,
    IReadOnlyList<PreviewDrawCommand> DrawCommands,
    IReadOnlyList<PreviewBone>? Bones = null);

public sealed record PreviewSceneRequest(
    string Animation,
    float TimeSeconds,
    bool Pma,
    IReadOnlyList<string> Skins,
    float TrackAlpha = 1,
    IReadOnlyList<SlotDisplayDocument>? Slots = null,
    int PhysicsWarmupLoops = 0,
    AnimationMix? Mix = null,
    IReadOnlyList<AnimationTrackDocument>? ExtraTracks = null);

public sealed record SceneLayerRenderRequest(
    string SkeletonPath,
    string? AtlasPath,
    string? RuntimeOverride,
    string Animation,
    float TimeSeconds,
    string OutputPath,
    bool Overwrite,
    bool Pma,
    IReadOnlyList<string> Skins,
    float TrackAlpha = 1,
    IReadOnlyList<SlotDisplayDocument>? Slots = null,
    IReadOnlyList<AnimationTrackDocument>? ExtraTracks = null);

public sealed record SceneLayerOpenResult(
    InspectResult Inspection,
    string Animation,
    string SelectedSkin,
    string PreviewPath);

public sealed record SlotDisplayDocument(
    string Name,
    bool IsVisible,
    double Opacity,
    string? AttachmentName = null);

public sealed record SceneLayerDocument(
    string SkeletonPath,
    string? AtlasPath,
    string? RuntimeOverride,
    string Animation,
    string SelectedSkin,
    double ModelX,
    double ModelY,
    double ModelScale,
    double ModelRotation,
    bool FlipX,
    bool FlipY,
    bool IsVisible,
    double Opacity,
    int ZIndex,
    double? TrackAlpha = null,
    bool? Pma = null,
    IReadOnlyList<SlotDisplayDocument>? Slots = null,
    // TASK-083: skins merged over SelectedSkin in order; a later skin wins.
    IReadOnlyList<string>? ExtraSkins = null,
    IReadOnlyList<AnimationTrackDocument>? ExtraTracks = null)
{
    // Every skin of the layer in merge order, without blanks and repeats.
    public IReadOnlyList<string> AllSkins() =>
        new[] { SelectedSkin }.Concat(ExtraSkins ?? [])
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
}

public sealed record AnimationExportRequest(
    string SkeletonPath,
    string? AtlasPath,
    string? RuntimeOverride,
    string Animation,
    float DurationSeconds,
    float FramesPerSecond,
    int Width,
    int Height,
    string OutputDirectory,
    string FilePrefix,
    bool Overwrite,
    bool Pma,
    IReadOnlyList<string> Skins,
    float TrackAlpha = 1,
    IReadOnlyList<SlotDisplayDocument>? Slots = null,
    IReadOnlyList<SceneLayerDocument>? SceneLayers = null,
    ExportFraming? Framing = null,
    float StartSeconds = 0,
    int PhysicsWarmupLoops = 0,
    IReadOnlyList<AnimationTrackDocument>? ExtraTracks = null);

// TASK-072: one export per animation. The animation varies on the single-layer
// request, or on SceneLayers[SceneLayerIndex] when the template is a scene; each
// item exports that animation's full duration.
public sealed record AnimationBatchExportRequest(
    AnimationExportRequest Template,
    IReadOnlyList<string> Animations,
    int? SceneLayerIndex = null,
    bool SpriteSheet = false);

public sealed record AnimationBatchItemResult(
    string Animation,
    IReadOnlyList<string> OutputPaths,
    int FrameCount,
    int Width,
    int Height);

// Auto-fit export framing: the output size follows the union of the visible
// content bounds across every exported frame, rendered at Scale output pixels per
// skeleton unit, plus Margin transparent pixels on each side.
public sealed record ExportFraming(float Scale = 1, int Margin = 0);

// TASK-066: encoded single-file formats produced by an external FFmpeg from the
// deterministic PNG frames (ADR-010).
public enum AnimationEncodeFormat
{
    Gif,
    WebP,
    Apng,
    Mp4
}

// VideoBackground is a #RRGGBB color used only by formats without alpha (MP4).
public sealed record AnimationEncodeOptions(
    AnimationEncodeFormat Format,
    string FfmpegPath,
    string VideoBackground = "#000000");

public sealed record EncodedAnimationResult(
    string OutputPath,
    int FrameCount,
    float DurationSeconds,
    int Width,
    int Height);

// TASK-081: one image holding every frame in a grid, plus its JSON description.
public sealed record SpriteSheetResult(
    string ImagePath,
    string DataPath,
    int FrameCount,
    int FrameWidth,
    int FrameHeight,
    int Columns,
    int Rows,
    int Width,
    int Height);

public sealed record AnimationExportResult(
    IReadOnlyList<string> OutputPaths,
    int FrameCount,
    float DurationSeconds,
    int Width = 0,
    int Height = 0);

public readonly record struct AnimationExportProgress(int CompletedFrames, int TotalFrames);

public sealed record ViewerProjectDocument(
    int SchemaVersion,
    string SkeletonPath,
    string? AtlasPath,
    string? SelectedAnimation,
    string SelectedSkin,
    double ModelX,
    double ModelY,
    double ModelScale,
    double ModelRotation,
    bool FlipX,
    bool FlipY,
    bool Loop,
    double PlaybackSpeed,
    double TrackAlpha,
    string BackgroundMode,
    IReadOnlyList<SceneLayerDocument>? SceneLayers = null,
    // TASK-075: #RRGGBB, required when BackgroundMode is "Custom".
    string? BackgroundColor = null);
