# Code Review: P4-001

**Task:** CSV import via `load`: extension dispatch + named column vectors
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-001-csv-import-load

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness | `src/Calc.Core/Evaluation/Evaluator.cs` | 295–303 | **Behavior 7 violated via session.Evaluate path**: `EvaluateLoad` calls `_mergeAction` (which updates `_environment` and removes old bindings via `Unbind`) and then also updates the evaluator's local `env` reference via a `foreach` loop. `Session.Evaluate` then commits `_environment = next` where `next` starts from `before` (snapshot taken before `_mergeAction` fired). On a second `load` of the same file via `session.Evaluate`, the Unbind calls from `MergeImport` are overwritten: old column bindings survive. Example: two calls to `session.Evaluate("load \"a.csv\"")` where the resolver returns different columns — after the second call, the first load's columns are still accessible. The `MergeImport_SameFileTwice_ClearsPriorFileBindings` test calls `MergeImport` directly and does not exercise this code path. | Fix `EvaluateLoad` to start the local `env` from the post-merge `_environment` (after `_mergeAction` fires) rather than from `before`. Alternatively, extend `ImportResult` to carry prior-names-to-unbind and let the evaluator Unbind them from the local `env`. Add a test `EvaluateLoad_SameFileTwice_ClearsPriorBindings` that calls `session.Evaluate("load \"a.csv\"")` twice with a fake resolver returning different columns and asserts the first columns are gone. |
| 2 | High | Test Quality | `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | — | **Missing IO-layer wiring test for in-script `load` (behavior 6)**: There is no `ScriptLoaderTests` test that loads a `.calc` file containing an embedded `load "data.csv"` statement. `Session_SetImportResolver_EnablesLoadStatement` tests this via `Session.Evaluate` directly (bypassing `ScriptLoader`), which does not exercise the `ScriptLoader.Execute → session.SetImportResolver → LoadSource → EvaluateLoad` chain. If the resolver closure in `ScriptLoader.Execute` is broken (e.g., wrong path, wrong files reference), no test catches it. | Add a test `Load_CalcFileWithEmbeddedCsvLoad_BindsColumns` that creates an `InMemoryFiles` with both a `.calc` file (content: `load "sensor.csv"`) and a `sensor.csv` file, then calls `loader.Load("script.calc", session)` and asserts that `temp_celsius` is bound in the session. |
| 3 | High | Spec Compliance | `src/Calc.IO/ScriptLoader.cs` | 98 | **Path resolution violates spec §11**: Spec §11 (line 1205) states "Path resolution: relative to the script's directory (for scripts)". The resolver closure in `ScriptLoader.Execute` uses `_files.GetFullPath(resolvedPath)` which calls `Path.GetFullPath(resolvedPath)` — resolving relative to the current working directory, not the `.calc` script's directory. A script at `/data/scripts/analysis.calc` containing `load "sensor.csv"` will look for `sensor.csv` in CWD instead of `/data/scripts/`. All existing tests use absolute paths so this bug goes undetected. | In the resolver closure, resolve `resolvedPath` relative to the parent script's directory: `Path.Combine(Path.GetDirectoryName(path)!, resolvedPath)`. Add a test with a `.calc` file and `sensor.csv` in a non-CWD directory (use in-memory paths with a common prefix) to verify relative resolution. |
| 4 | Low | Documentation | `src/Calc.Repl/ScriptCommands.cs` | 73 | **Stale XML doc comment on `ScriptCommands.Load`**: The `<summary>` reads "loads the `.calc` file at `path`" but the method now dispatches to `ScriptLoader` which handles CSV/TSV data files as well. | Update the doc comment to mention CSV/TSV: "loads the `.calc` script or data file (CSV/TSV) at `path`". |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures are `CalcError` with `ErrorKind`. No swallowed exceptions. `EvaluateLoad` no-resolver path correctly uses `ErrorKind.UnsupportedFormat`. `DataImporter.ProcessData` programmer-bug guard uses `InvalidOperationException`. |
| Input Validation | PASS | `CsvPipeline.Process` handles null/empty text, header-only CSV, trailing newlines, CRLF, whitespace cells. `ScriptCommands.Load` guards empty path. `Session.Evaluate` guards whitespace-only input. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields throughout. No stuttering. No interface-naming issues. |
| Code Organization | PASS | `Calc.Core` has zero I/O dependency — import resolver is injected via delegate. `CsvPipeline` is a pure function with no filesystem access. Module dependency flow is one-way. |
| Correctness | FAIL | Finding #1: `EvaluateLoad` + `Session.Evaluate` interaction allows stale bindings on re-load via the in-script/REPL direct `load` path (behavior 7 violated). Finding #3: in-script path resolution uses CWD, not script directory (spec §11). |
| Test Quality | FAIL | Finding #2: No ScriptLoaderTests test for a `.calc` file with embedded `load "data.csv"` (behavior 6 IO wiring untested). Finding #1 also entails a missing test. |

## Test Coverage
- Coverage: 94.9% overall (min 80% — passes gate)
- Missing coverage: The re-load correctness path (`session.Evaluate("load")` twice for the same file with changing columns); the IO-layer `.calc`-with-embedded-`load` scenario; relative path resolution.

## Summary

The overall architecture is well-designed — the resolver-delegate pattern correctly keeps `Calc.Core` I/O-free, the per-file provenance tracking in `_fileBindings` is sound in concept, and the six happy-path behaviors (parsing, typing, NaN, column summary, mean computation, vector format) are correctly implemented and tested. However, a state-management bug in `EvaluateLoad` means that a second `load` of the same file via `session.Evaluate` fails to clear the first load's bindings (the evaluator's local env starts from `before`, overwriting `MergeImport`'s `Unbind` calls). Additionally, in-script path resolution uses the current working directory instead of the script's directory (a spec §11 violation), and there is no integration test exercising the `ScriptLoader.Execute` → resolver wiring through a real `.calc` file with an embedded `load` statement.
