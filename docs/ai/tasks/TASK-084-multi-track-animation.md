# TASK-084: Multi-track animation

Status: Implemented on 2026-12-09. The product owner chose multi-track animation
as the next feature on 2026-12-09.

## Objective

Play several animations on one layer at once, for example aiming while walking,
in the preview and in every output.

## Context

- Round 1 roadmap "later" item in `17-external-feature-reference.md`.
- Adapters pose statelessly per request, so tracks are part of the request and
  every track's time follows from the request time.

## Allowed Paths

- `runtimes/SpineRuntime.{Legacy,V40,V41,V42,V43}/Adapter.cs`
- `src/SpineViewerWPF.Core/Contracts.cs`, `src/SpineViewerWPF.Application/**`,
  `src/SpineViewerWPF.Cli/**`, `src/SpineViewerWPF.Wpf/**`
- `tests/SpineViewerWPF.Application.Smoke/**`, `scripts/test-v3.ps1`
- `README.md`, `README_zhTW.md`, `docs/ai/00-context-index.md`, `10-cli-contract.md`,
  `12-application-use-cases.md`, `14-ui-product-design.md`,
  `15-ui-information-architecture.md`, `16-ui-state-and-interaction-contracts.md`,
  `17-external-feature-reference.md`, this task

## Forbidden Paths

- Vendored Runtime sources (`runtimes/*/src/**`), Spine source files, new packages
- Runtime types in Core or Application

## Required Behavior

- The layer's animation is track 0. Up to seven extra tracks, each an animation
  and a strength from 0 through 1, play over it in order through the Runtime's own
  `AnimationState`; a later track wins where two key the same property.
- All tracks start at time 0. The timeline is the longest track, and shorter ones
  loop. Without extra tracks, output is unchanged.
- Physics lines replay and warm up all tracks together; a mix on track 0 leaves
  the extra tracks at the request time.
- WPF: an Extra tracks list under the animation list. Each change is one Undo step.
- Preview, Screenshot, all exports, Copy appearance, and the per-asset selection
  memory use the tracks. A batch export varies track 0 and keeps the extra tracks.
- Timeline event markers cover every track and repeat with a looping one.
- The sidecar stays at schema version 1 with an optional `extraTracks` per layer.
  Older projects open without tracks; tracks with a missing animation are dropped.
- CLI `render` accepts `--track <animation>` more than once, at full strength.

## Out of Scope

- Additive blending, per-track speed, start offset, or loop choice

## Validation

```powershell
dotnet build SpineViewerWPF.sln -c Release --no-restore -m:1 -p:UseSharedCompilation=false
$env:SPINEVIEWER_SKIP_WINDOW_SMOKE = '1'
dotnet run --project tests/SpineViewerWPF.Application.Smoke/SpineViewerWPF.Application.Smoke.csproj -c Release --no-build
./scripts/test-v3.ps1
./scripts/test-ui-shell.ps1
./scripts/test-v42.ps1 -Offline
./scripts/test-v43.ps1 -Offline
git diff --check
```

## Completion Report

- Implemented as specified; `MultiTrackSmoke` covers posing on all 16 lines and the
  Shell behavior above, and `test-v3.ps1` covers the repeated CLI options.
- Test reliability: on a fully loaded machine the smoke failed at random because
  checks guessed when the preview was done. `SetupPoseSmoke` and
  `ViewportCameraSmoke` now wait for `ShellViewModel.IsPreviewIdle`, and one
  Screenshot wait went from 2 s to 20 s. That last failure was seen once (1 of 4
  runs) and its cause was not proven; its message now includes the status text.
- Validation (2026-12-09): build with 0 warnings, smoke (6 consecutive runs after
  the last change), `test-v3.ps1`, `test-ui-shell.ps1`, `test-v42.ps1 -Offline`,
  `test-v43.ps1 -Offline`, and `git diff --check` passed. Official spineboy `walk`
  with `aim` and `shoot` rendered as expected in the CLI (3.8, 4.1, 4.3) and on the
  desktop (4.1, zh-TW, GPU preview).
- Not checked on the desktop: exporting with tracks (covered by smoke) and playback
  smoothness with many tracks.
- Known limit: the timeline restarts every track when the longest one ends, so a
  shorter track whose length does not divide it jumps at that point.
