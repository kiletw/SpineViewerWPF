# Application Use Cases

## Design Rules

- Requests and results use project-owned DTOs.
- No WPF, Runtime-specific, renderer-specific, CLI, or MCP types.
- All long operations accept cancellation and report structured diagnostics.

## Initial Use Cases

### `ListSupportedRuntimes`

Returns registered Runtime descriptors and verified capability flags.

### `DetectSpineVersion`

Input: skeleton path or readable content. Output: detected version string, confidence, parsing method, diagnostics.

### `InspectSpineAsset`

Input: skeleton, optional atlas, optional Runtime override. Output: identity, selected Runtime, textures, animations, skins, duration metadata, diagnostics.

Without an override, TASK-078 first reads the export version cheaply (the JSON
`"spine"` value in the first 4 KB, or the binary header: hash and version
strings for 2.x/3.x, an 8-byte hash and version string for 4.x) and tries only
the adapters with that major.minor line, in registration order. When no
version is readable or no adapter has that line, every adapter is tried as
before. Adapters still verify the parsed version themselves.

### `ValidateSpineAsset`

Checks files, version support, atlas/textures, parse result, and blocking/non-blocking diagnostics without opening UI.

### `OpenRenderSession`

Creates a disposable, serialized session owning the selected Runtime document, atlas, and decoded textures through Application abstractions. WPF keeps one session per scene layer; sequence export opens one session for the complete frame loop.

### `SelectAnimation`, `SelectSkins`, `ControlPlayback`, `SeekPlayback`

Modify a session through stable state transitions. Interactive preview cadence
is a WPF session preference bounded from 1 through 240 FPS, defaults to 30, and
remains independent from deterministic export FPS and Viewer project state.

### `RenderFrame`

Renders a deterministic frame from explicit dimensions, time, Track 0 Alpha, and PMA settings. `RenderScene` applies the same contract to a bounded list of independent scene layers, each with its own animation, skins, Track 0 Alpha, and PMA selection. Several skins are merged in order, the last one winning where two fill the same slot placeholder (TASK-083). Up to seven extra tracks (`AnimationTrackDocument`: animation, strength 0 through 1) play over the main animation in order; all start at time 0, the timeline is the longest track (`InspectResult.DurationOf`), and shorter ones loop. Without extra tracks an animation holds its end pose as before (TASK-084).

### `ComposeSceneFrame`

Composes already rendered Runtime-neutral BGRA layer frames into one transparent output frame. Visible layers use stable ascending Z order and straight-alpha source-over; layer translation, scale, rotation, flips, and opacity are applied around the canvas center. Translation values are 96-DPI output pixels. Runtime PMA, slot, attachment, and blend work is resolved before this presentation compositor and is not applied a second time.

### `RenderInteractiveFrame`

Returns a Runtime-neutral bounded BGRA frame from a reusable render session. The CPU fallback may use bilinear texture sampling and bounds-aware viewport framing; it does not encode or write a PNG. WPF owns presentation-only RGBA/RGB/Alpha inspection.

### `RenderInteractiveScene`

Returns Runtime-neutral bounds, decoded RGBA textures, clipped vertices, UVs, triangle indices, tint, blend mode, and PMA intent from a reusable render session. WPF owns GPU resources and presentation transforms; Runtime-specific and OpenGL types do not cross this boundary.

### `ExportAnimation`

Produces a deterministic PNG sequence at an explicit bounded FPS with progress, cancellation, overwrite policy, Track 0 Alpha, PMA, slot visibility/opacity/attachment selection, and diagnostics. A multi-layer request reuses one loaded render session per visible layer and writes one composed transparent frame per timeline sample. The default single visible identity layer retains the existing Runtime PNG path and byte baselines. An optional `ExportFraming` (TASK-063) switches to auto-fit: a bounds pass unions each visible layer's pose bounds over every exported frame time, then every frame renders with one fixed `RenderCamera` per layer on a canvas sized to that union at `Scale` pixels per skeleton unit plus `Margin` pixels per side (bounded to 4096 pixels per side and the composite buffer budget, reducing scale when needed); the result reports the chosen width and height. PSD output remains deferred.

### `ScanAssetFolder`

TASK-068: `AssetBrowser.Scan` lists Spine skeleton files in a folder (optionally recursive) for the WPF browser: `.skel` files and `.json` files whose first 4 KB contain `"skeleton"` or `"bones"`, excluding Viewer project sidecars, hidden, system, and inaccessible entries. Results are sorted, limited to 5000 with a truncation flag (folders by name, files before subfolders, so the kept files are stable), and cancellable. Per-file details reuse `Inspect`.

### `ExportEncodedAnimation`

TASK-066 / ADR-010: `AssetService.ExportEncoded` renders the same frame request into a private temporary PNG sequence, encodes it with a user-installed FFmpeg into GIF (generated palette, transparency, infinite loop), animated WebP (`libwebp_anim`, alpha), APNG, or MP4 (`libx264`, `yuv420p`, composited over a `#RRGGBB` background and padded to even dimensions), and moves the result to the requested file. An existing output fails before rendering unless overwrite is explicit. Progress reports render plus encode frames; cancellation stops rendering or terminates the FFmpeg process tree. Temporary frames and partial outputs are always removed. `FfmpegLocator` resolves a remembered path when that file exists, otherwise `PATH`.

### `ExportSpriteSheet`

TASK-081: `AssetService.ExportSpriteSheet` renders the same frames as `ExportAnimation` into one PNG grid of equal cells (at most 16,777,216 pixels and 16384 per side; frames that do not fit fail) and writes `<name>.sheet.json` beside it in the "JSON hash" atlas layout with per-frame durations. Either existing file fails before rendering unless overwrite is explicit, and nothing is written until every frame has rendered. `AnimationBatchExportRequest.SpriteSheet` writes one sheet per animation.

### `LoadViewerProject`, `SaveViewerProject`

Loads and saves project-owned viewer settings through a versioned `*.spineviewer.json` sidecar. Schema version 1 stores source references, selected animation and skin, model transform, playback settings, background mode (Checkerboard, Dark, Light, or Custom with a required `#RRGGBB` background color, TASK-075), optional per-layer Track 0 Alpha/PMA fields, optional per-layer `extraSkins` merged over the selected skin (TASK-083), optional per-layer `extraTracks` (TASK-084), and slot visibility/opacity plus optional named attachment settings. Missing per-layer Alpha falls back to the prior top-level primary-layer value; a missing attachment setting retains animation/setup behavior. It never writes Spine JSON, binary, atlas, or texture sources.

## Error Model

Use structured error codes and diagnostics. Exceptions are internal failure signals, not the public adapter contract.
