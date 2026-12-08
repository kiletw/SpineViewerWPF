# TASK-080: A-B playback range

Status: Implemented on 2026-12-08. The product owner asked for continued
feature work from the roadmap on 2026-12-08.

## Objective

Loop part of an animation in the preview, and export exactly that part.

## Context

- Round 2 roadmap "later" item: A-B loop range.
- TASK-072 already exports a typed custom range; the playback range reuses that
  export path.

## Allowed Paths

- `src/SpineViewerWPF.Wpf/**`, `tests/SpineViewerWPF.Application.Smoke/**`
- `docs/ai/00-context-index.md`, `docs/ai/16-ui-state-and-interaction-contracts.md`,
  `docs/ai/17-external-feature-reference.md`, this task

## Forbidden Paths

- `runtimes/**`, Core, Application, sidecar schema, user settings, new packages

## Required Behavior

- A (key `I`) and B (key `O`) take the current time; buttons, Playback menu
  items, and Clear do the same. Keys do not fire while typing. One point alone
  ranges to the animation's own start or end.
- A point that would leave no range (under 0.01 s) against the animation's end
  is refused with a status message; against the other point it drops that point.
- With Loop, playback wraps from B to A; without it, playback stops at B.
  Playback started after B runs to the animation's end first. Restart and Stop
  go to A. Wrapping reports only events inside the range.
- The range is session state: no dirty flag, undo, or sidecar. It is cleared when
  the selected layer's animation changes or another asset opens, and ignored
  while it does not fit the selected layer's duration.
- Export Range gains "A-B range"; without a range it exports everything.

## Validation

```powershell
dotnet build SpineViewerWPF.sln -c Release --no-restore -m:1 -p:UseSharedCompilation=false
$env:SPINEVIEWER_SKIP_WINDOW_SMOKE = '1'
dotnet run --project tests/SpineViewerWPF.Application.Smoke/SpineViewerWPF.Application.Smoke.csproj -c Release --no-build
git diff --check
```

## Completion Report

- Implemented as specified; `LoopRangeSmoke` covers the behavior above and that
  an A-B export is byte-identical to the equal custom range.
- Also fixed: `CanPlay` was never announced, so after opening an asset whose
  first animation has no length (official spineboy `aim`), choosing another
  animation left the timeline and Loop disabled.
- Validation (2026-12-08): build with 0 warnings, smoke, and `git diff --check`
  passed. Desktop: spineboy `idle` with A 0.30 s and B 0.70 s stayed between
  0.312 and 0.693 s over 40 samples.
- Not checked on the desktop: the `I`/`O` keys themselves (they run the same
  commands as the buttons).
