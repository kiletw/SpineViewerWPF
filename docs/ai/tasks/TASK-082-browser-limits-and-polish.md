# TASK-082: Browser time limit and review leftovers

Status: Implemented on 2026-12-08. The product owner asked for continued
feature work on 2026-12-08.

## Objective

Close the TASK-068 time-limit TBD, the remaining findings of the
kiletw/SpineViewerWPF#61 review, and a stale renderer label.

## Allowed Paths

- `src/SpineViewerWPF.Application/AssetBrowser.cs`, `src/SpineViewerWPF.Wpf/**`,
  `tests/SpineViewerWPF.Application.Smoke/**`
- `docs/ai/00-context-index.md`, `docs/ai/12-application-use-cases.md`,
  `docs/ai/16-ui-state-and-interaction-contracts.md`, TASK-068, TASK-079, this task

## Forbidden Paths

- `runtimes/**`, Core, sidecar schema, user settings, new packages

## Required Behavior

- A browser file that is not read within 10 s is marked as a problem and the
  next row continues. Runtime parsers cannot be interrupted, so its thread runs
  on; with two such threads, details wait 10 s more for one to return, then stop
  with a status message until the next scan.
- Rows requested while a previous scan's file is still being read are loaded.
- A scan cut at the limit always keeps the same files: folders by name, files
  before subfolders. Any scan error ends in the status line.
- Adding files reports each one that failed or exceeded the eight-layer limit in
  Diagnostics and counts them in the status; an add refused because another
  layer operation is running says so.
- The renderer label follows the RGBA/RGB/Alpha choice.
- Elements use the UI language, so Traditional Chinese gets its own glyph forms.
  The viewport's accessible name is localized. Copied About text is all English.

## Validation

```powershell
dotnet build SpineViewerWPF.sln -c Release --no-restore -m:1 -p:UseSharedCompilation=false
$env:SPINEVIEWER_SKIP_WINDOW_SMOKE = '1'
dotnet run --project tests/SpineViewerWPF.Application.Smoke/SpineViewerWPF.Application.Smoke.csproj -c Release --no-build
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-v3.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-ui-shell.ps1
git diff --check
```

## Completion Report

- Implemented as specified. Also fixed: adding one browser file to an empty
  workspace opened it but reported "Layer add failed"; the `Settled()` test
  helper now fails when the preview never settles.
- Validation (2026-12-08): build with 0 warnings, smoke, both scripts, and
  `git diff --check` passed. Desktop (zh-TW): browsing `artifacts` with
  subfolders listed 225 skeletons with details, and choosing RGB changed both
  renderer labels from GPU to the CPU text.
- Not checked on the desktop: a file that really stalls a parser (the smoke test
  uses a blocking reader), and the copied About text in Traditional Chinese.
