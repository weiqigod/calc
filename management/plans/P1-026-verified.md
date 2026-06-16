# Verification Report: P1-026

**Task:** REPL :load/:reload/:watch/:unwatch/:reset for .calc scripts
**Verified by:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-026-repl-load-watch
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 977 tests, 0 fail (59 Repl.Tests, 9 IO.Tests, 113 Golden.Tests, 614 Core.Tests, 182 Integration.Tests) |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean, including `:load testdata/physics.calc` smoke test |
| Coverage | 94.5% | Meets >= 80% threshold |
| Build | PASS | 0 warnings, 0 errors |

## Observable Output

Observable 1 — load physics.calc, call h 2:
```
calc(rad, p=12)> loaded 2 bindings: g, h
calc(rad, p=12)> 19.6133
calc(rad, p=12)>
```
Expected: "loaded N bindings" line then `19.6133`
Result: MATCH

Observable 2 — load physics.calc, :reset, check g:
```
calc(rad, p=12)> loaded 2 bindings: g, h
calc(rad, p=12)> reset
loaded 2 bindings: g, h
calc(rad, p=12)> 9.80665
calc(rad, p=12)>
```
Expected: loads, resets (re-runs file), g returns 9.80665
Result: MATCH

## Behaviors Verified

| # | Behavior | Test(s) | Status |
|---|----------|---------|--------|
| 1 | `:load` merges bindings and prints "loaded N bindings: ..." | `Load_ReportsLoadedNamesAndMergesIntoSession`, `Cli_Repl_LoadCalcScript_BindingsCallable_Exit0` | PASS |
| 2 | `:reload` clears previous load's bindings, re-executes file | `Reload_ClearsPreviousLoadThenReExecutes`, `Cli_Repl_LoadThenReload_Exit0` | PASS |
| 3 | `:load` with syntax error shows inline error with "K of N bindings" message, REPL continues | `Load_SyntaxErrorMidFile_PrintsPartialCountAndDoesNotCrash`, `Load_SyntaxErrorMidFile_ReturnsPartialResult` | PASS |
| 4 | `:load nonexistent.calc` prints "Error[file-not-found]", REPL continues | `Load_MissingFile_PrintsFileNotFoundAndContinues`, `Cli_Repl_LoadMissingFile_PrintsErrorAndContinues_Exit0` | PASS |
| 5 | `:watch` prints "watching ...", re-runs on file change; `:unwatch` prints "stopped watching ..." | `Watch_AnnouncesAndLoadsFile`, `Watch_ThenFireChange_ReRunsFile`, `Unwatch_StopsWatchingAndAnnounces` | PASS |
| 6 | `:reset` clears user bindings and re-runs the loaded/watched file | `Reset_ClearsUserBindingsThenReRunsLoadedFile`, `Cli_Repl_LoadThenReset_ReRunsFile_Exit0` | PASS |
| 7 | Circular load raises circular-load error | `Load_CircularLoad_ThrowsCircularLoad` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 977 tests, 0 fail | PASS |
| 2 | Observable output works as specified | Both observables produce matching output | PASS |
| 3 | Test coverage >= 80% | 94.5% | PASS |
| 4 | No build warnings or analyzer errors | `Build succeeded. 0 Warning(s) 0 Error(s)` | PASS |
| 5 | REPL :help text lists :load/:reload/:watch/:unwatch/:reset | `Cli_Help_DocumentsLoadAndWatch` integration test | PASS |
| 6 | Integration test exercises real binary with testdata/*.calc fixture | `Cli_Repl_LoadCalcScript_BindingsCallable_Exit0`, `Cli_Repl_LoadThenReset_ReRunsFile_Exit0` | PASS |

## Code Review

| Check | Status | Notes |
|-------|--------|-------|
| Error handling | PASS | `CalcError` with `FileNotFound`, `UnsupportedFormat`, `CircularLoad` error kinds; `SourceSpan.None` for file-level errors |
| IDisposable / resource management | PASS | `ScriptCommands` implements `IDisposable`; `ReplEngine` wraps with `using` |
| Thread safety | PASS | `_sessionLock` serializes user eval, command dispatch, and watch callback |
| Naming conventions | PASS | PascalCase types, `_camelCase` private fields, XML docs on all public symbols |
| Code organization | PASS | `Calc.Core` has zero I/O; one-way dependency flow maintained |
| Test quality | PASS | All 7 behaviors covered; integration tests use real binary; `FakeFileWatcher` for deterministic watch tests |

Branch A: Review PASS trusted (iteration 2, post-improve), spot-check clean.

## Commits

| Hash | Message |
|------|---------|
| 3679d5b | docs(review): add passing review for P1-026 |
| 40c7db1 | docs(review): add improvement report for P1-026 |
| 2c27580 | fix(test): sync TestHelpers with canonical IO.Tests helpers |
| d7c0af1 | fix(repl): serialize session access to prevent watch-reload thread race |
| 97d7259 | fix(repl): ScriptCommands implements IDisposable; ReplEngine disposes on exit |
| 42a1db8 | fix(repl): :watch starts even when initial load has a script error |
| 58f4ac4 | fix(repl): remove unused path param from FormatLoadResult |
| f85c316 | fix(repl): fix watch announcement wording to match spec §1037 |
| 1d6614b | fix(core): add SourceSpan.None sentinel; omit location for file-level errors |
| d7904a9 | docs(review): add review with findings for P1-026 |
| 8b58666 | chore(task): mark P1-026 as review |
| 68dcffe | feat(cli): update --help with :load/:watch/:reset; add testdata/physics.calc and integration tests |
| 00a88f5 | feat(repl): wire :load/:reload/:watch/:unwatch/:reset into REPL |
| b031dbd | test(repl): add failing tests for ScriptCommands and :help extension |
| 72b39da | feat(io): add IFileWatcher seam with FileSystemWatcherAdapter and FakeFileWatcher |
| 20b063b | feat(io): add ScriptLoader, LoadResult, IFileSystem and Calc.IO.Tests project |
| 1fb139c | feat(eval): add Session.BindingNames and LoadSource for statement-level script loading |
| 5cb3de7 | test(eval): add failing tests for Session.LoadSource and BindingNames |
| d7939da | feat(errors): add FileNotFound, UnsupportedFormat, CircularLoad to ErrorKind |
| abc7778 | test(errors): add failing tests for FileNotFound/UnsupportedFormat/CircularLoad kinds |

TDD pattern confirmed: `test(...)` commits precede `feat(...)` commits throughout.

## Files Changed (key)

| File | Action |
|------|--------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modified — added FileNotFound, UnsupportedFormat, CircularLoad |
| `src/Calc.Core/Errors/SourceSpan.cs` | modified — added SourceSpan.None sentinel |
| `src/Calc.Core/Evaluation/Session.cs` | modified — added BindingNames, LoadSource |
| `src/Calc.IO/ScriptLoader.cs` | added |
| `src/Calc.IO/IFileSystem.cs` | added |
| `src/Calc.IO/IFileWatcher.cs` | added |
| `src/Calc.IO/FileSystemWatcherAdapter.cs` | added |
| `src/Calc.IO/FakeFileWatcher.cs` | added |
| `src/Calc.Repl/ScriptCommands.cs` | added |
| `src/Calc.Repl/ReplEngine.cs` | modified — wired ScriptCommands |
| `src/Calc.Cli/HelpText.cs` | modified — added :load/:reload/:watch/:unwatch/:reset |
| `testdata/physics.calc` | added |
| `tests/Calc.IO.Tests/` | added |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` | added |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — added load/reset/reload integration tests |

## Issues Found

None.

## Recommendation

PASS — ready for PR and merge.
