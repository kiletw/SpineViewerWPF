# TASK-081: Sprite sheet export

Status: Implemented on 2026-12-08. The product owner asked for continued
feature work from the roadmap on 2026-12-08.

## Objective

Export an animation as one PNG grid plus a JSON file with the frame positions,
without FFmpeg.

## Context

- Round 2 roadmap "later" item: sprite-sheet export.
- TASK-063/066/072 already define frame selection, framing, batch, and encoded
  output. The sheet must hold exactly the frames of the PNG sequence.

## Allowed Paths

- `src/SpineViewerWPF.Core/Contracts.cs`, `src/SpineViewerWPF.Application/**`,
  `src/SpineViewerWPF.Wpf/**`, `tests/SpineViewerWPF.Application.Smoke/**`
- `docs/ai/00-context-index.md`, `docs/ai/12-application-use-cases.md`,
  `docs/ai/16-ui-state-and-interaction-contracts.md`,
  `docs/ai/17-external-feature-reference.md`, this task

## Forbidden Paths

- `runtimes/**`, CLI, sidecar schema, user settings, new packages

## Required Behavior

- `AssetService.ExportSpriteSheet` renders the request's frames into equal cells
  in reading order. The grid has the shortest longest side that fits 16,777,216
  pixels and 16384 per side; frames that do not fit fail with the reason after
  the first frame, without changing the requested scale.
- The image is the chosen PNG. The JSON is `<name>.sheet.json`, so a sheet saved
  beside a Spine JSON of the same name never replaces that source. It uses the
  common "JSON hash" atlas layout: `frames` (with `duration` in milliseconds),
  `animations` (frame order), and `meta`.
- Either existing file refuses the export unless overwrite is explicit. Files
  appear only after every frame has rendered; failure and cancel leave none.
- `AnimationBatchExportRequest.SpriteSheet` writes one sheet per animation under
  the TASK-072 naming, existing-file, and cleanup rules.
- WPF Export Format gains "Sprite sheet", a session preference that works with
  range, size, layers, Physics warm-up, All animations, progress, and Cancel.

## Validation

```powershell
dotnet build SpineViewerWPF.sln -c Release --no-restore -m:1 -p:UseSharedCompilation=false
$env:SPINEVIEWER_SKIP_WINDOW_SMOKE = '1'
dotnet run --project tests/SpineViewerWPF.Application.Smoke/SpineViewerWPF.Application.Smoke.csproj -c Release --no-build
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-v3.ps1
git diff --check
```

## Completion Report

- Implemented as specified. `Export` and the sheet share one frame renderer;
  `SpriteSheetSmoke` compares every cell with the PNG sequence for fixed size,
  auto fit, and a transformed scene layer.
- Validation (2026-12-08): build with 0 warnings, smoke, `scripts/test-v3.ps1`,
  and `git diff --check` passed. Desktop (zh-TW): spineboy `idle` at 12 FPS and
  0.5x through the save dialog wrote 21 frames of 268 x 365 in 6 x 4 cells.
- Limits: no trimming, packing, or multiple pages. As in the PNG sequence, the
  last frame is the end time, which repeats the first frame of a looping
  animation.
- TBD: the JSON was not loaded in a game engine.
