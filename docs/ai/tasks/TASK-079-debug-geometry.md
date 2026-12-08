# TASK-079: Debug geometry overlay (bones and bounds)

Status: Implemented on 2026-12-02. The product owner chose this item on 2026-12-02.

## Objective

The preview can draw each visible layer's bones and skeleton bounds over the
viewport, like the Spine Editor and Skeleton Viewer debug views, on every
supported Runtime line. Debug geometry is preview-only.

## Context

- Round 1 roadmap "later" item: debug geometry, bounds and bones first
  (`17-external-feature-reference.md`).
- Every adapter builds preview scenes through the shared
  `runtimes/SpineRuntime.V41/CpuRenderer.cs` (`BuildPreviewScene`), linked into
  all 16 Runtime projects; `PreviewSceneFrame` already carries skeleton bounds.
- Bone world transforms: 2.1.x `WorldX/WorldY/M00/M10`; 3.1 through 4.2
  `WorldX/WorldY/A/C`; 4.3 the same on `Bone.AppliedPose`. Bones have
  `Active` from 3.8 onward. Bone tip = world position + length * (a, c).
- Viewport guides (TASK-071) are a WPF overlay in scene space and never reach
  Screenshot or export; debug geometry follows the same rule.
- The GPU preview republishes scenes every frame; the CPU fallback publishes a
  scene only once for slot metadata.

## Allowed Paths

- `src/SpineViewerWPF.Core/Contracts.cs` (additive scene field)
- `runtimes/SpineRuntime.V41/CpuRenderer.cs` (`BuildPreviewScene` only; pixel
  rasterization unchanged)
- `src/SpineViewerWPF.Wpf/**`, `tests/SpineViewerWPF.Application.Smoke/**`
- `docs/ai/00-context-index.md`, `docs/ai/16-ui-state-and-interaction-contracts.md`,
  `docs/ai/17-external-feature-reference.md`, this task

## Forbidden Paths

- official Runtime sources (`runtimes/*/src/**`), adapter files
- rasterized output: Render, RenderFrame, Screenshot, and every export
- sidecar project schema (debug views are user preferences, not project state)
- new packages

## Required Behavior

- `PreviewSceneFrame.Bones` (optional, additive): one `PreviewBone(Name, X, Y,
  TipX, TipY)` per active bone in skeleton order, in skeleton space (y up),
  the same space as draw-command vertices. Inactive bones (3.8+) are omitted.
- View menu: Show Bones and Show Bounds, both off by default and remembered in
  user settings.
- With either on, the viewport draws, for each visible layer through the
  layer's position, scale, flips, and rotation (`SceneCamera`), its bones as a
  line from joint to tip with a joint marker (zero-length bones as a marker
  only) and its skeleton bounds as the transformed rectangle. The overlay
  follows playback, pan, zoom, and layer edits on both GPU and CPU previews.
- Nothing in Screenshot, Copy Screenshot, PNG/sequence, or encoded export
  output changes.

## Validation

```powershell
dotnet build SpineViewerWPF.sln -c Release --no-restore -m:1 -p:UseSharedCompilation=false
$env:SPINEVIEWER_SKIP_WINDOW_SMOKE = '1'
dotnet run --project tests/SpineViewerWPF.Application.Smoke/SpineViewerWPF.Application.Smoke.csproj -c Release --no-build
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-v3.ps1
git diff --check
```

Smoke: on all 16 lines, a fixture with a rotated bone of known length reports
the bone joint and tip at the animated position, and render hashes stay
unchanged (existing hash checks). Settings round-trip Show Bones/Show Bounds.
Desktop check: toggle both on a real asset in GPU and CPU previews, play, pan,
zoom, flip, and rotate a layer, and confirm screenshots exclude the overlay.

## Completion Report

- Core: `PreviewBone(Name, X, Y, TipX, TipY)` and optional
  `PreviewSceneFrame.Bones`; existing callers are unchanged.
- `CpuRenderer.BuildPreviewScene` adds active bones (version-specific world
  transform reads behind the existing conditional symbols); rasterization and
  adapter files are untouched.
- WPF: `ViewportDebugGeometry` overlay (bounds as the transformed dashed
  rectangle, bones as lines with joint markers), View menu toggles, English and
  Traditional Chinese strings, user settings `ShowBones`/`ShowBounds`. The CPU
  fallback republishes scenes per frame while a view is on.
- Smoke: `DebugGeometrySmoke` checks bone order, the zero-length root, the
  rotated sprite bone's joint and tip, and that the joint is the attachment
  center (same space as draw commands) on all 16 lines; `ViewportCameraSmoke`
  checks defaults, CPU scene publishing with bones, an unchanged CPU frame and
  Screenshot, persistence, and a clean project.

Validation (2026-12-02): Release build passed with 0 warnings; Application
smoke passed; `scripts/test-v3.ps1` passed with the unchanged render hash
`7178BBFA...301E`; `git diff --check` passed. Desktop check: the official 4.1
spineboy in the GPU preview shows bones and bounds aligned with the drawn
skeleton.

Desktop check on 2026-12-08: with the layer rotated 30 degrees and flipped
horizontally, the overlay stays aligned in both the GPU and the CPU preview.

Not checked on the desktop: playback smoothness with many layers. Multi-track animation, skin combinations,
and other debug views (meshes, clipping, paths) remain separate items.
