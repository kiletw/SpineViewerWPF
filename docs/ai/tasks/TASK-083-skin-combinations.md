# TASK-083: Skin combinations

Status: Implemented on 2026-12-08. The product owner chose skin combinations as
the next feature on 2026-12-08.

## Objective

Show and export one layer with several skins at once, as mix-and-match assets
need (body, hair, clothes, and accessories as separate skins).

## Context

- Round 1 roadmap "later" item in `17-external-feature-reference.md`.
- Render contracts already take a skin list, but every adapter refused more than
  one skin.

## Allowed Paths

- `runtimes/*/Adapter.cs`, `runtimes/*/*.csproj`, and the new project-owned
  `runtimes/SpineRuntime.V41/SkinCombiner.cs` linked into every Runtime project
- `src/SpineViewerWPF.Core/Contracts.cs`, `src/SpineViewerWPF.Application/**`,
  `src/SpineViewerWPF.Cli/**`, `src/SpineViewerWPF.Wpf/**`
- `tests/SpineViewerWPF.Application.Smoke/**`
- `README.md`, `README_zhTW.md`, `docs/ai/00-context-index.md`, `10-cli-contract.md`,
  `12-application-use-cases.md`, `16-ui-state-and-interaction-contracts.md`,
  `17-external-feature-reference.md`, this task

## Forbidden Paths

- Vendored Runtime sources (`runtimes/*/src/**`), Spine source files, new packages
- Runtime types in Core or Application

## Required Behavior

- A layer has one selected skin plus any number of extra skins, merged over it in
  order. Where two skins fill the same slot placeholder, the last one wins. Skin
  bones and constraints are included on the lines that have them (3.8+).
- One skin renders exactly as before. An unknown skin is an error, not ignored.
- WPF: a button beside the Skin list opens a searchable check list, with the
  applied order and Clear. Each change is one Undo step.
- Preview, Screenshot, all exports, Copy appearance, and the per-asset selection
  memory use the combination.
- The sidecar stays at schema version 1 with an optional `extraSkins` per layer.
  Older projects open with one skin; missing extra skins are dropped.
- CLI `render` accepts `--skin` more than once.

## Validation

```powershell
dotnet build SpineViewerWPF.sln -c Release --no-restore -m:1 -p:UseSharedCompilation=false
$env:SPINEVIEWER_SKIP_WINDOW_SMOKE = '1'
dotnet run --project tests/SpineViewerWPF.Application.Smoke/SpineViewerWPF.Application.Smoke.csproj -c Release --no-build
./scripts/test-v3.ps1
./scripts/test-ui-shell.ps1
git diff --check
```

## Completion Report

- Implemented as specified; `SkinCombinationSmoke` covers merging on all 16 lines
  and the Shell behavior above.
- Also fixed:
  - Undo and Redo did nothing for a layer's skin or animation change.
  - The automatic Fit ran on an empty view when the default skin draws nothing
    (official mix-and-match); it now waits until something is drawn.
  - `ViewportCameraSmoke` failed at random (3 of 5 runs on the base commit): it
    compared Screenshot with the preview during playback, and read a rewritten
    PNG through WPF's URI image cache. Both were test faults.
- Validation (2026-12-08): build with 0 warnings, smoke (7 consecutive runs),
  `test-v3.ps1`, `test-ui-shell.ps1`, and `git diff --check` passed. Official 4.1
  mix-and-match with nine skins rendered as expected in the CLI and on the desktop
  (GPU preview, check list inside the window).
- Not checked: official multi-skin assets on lines other than 4.1; those lines use
  the generated smoke fixtures.
