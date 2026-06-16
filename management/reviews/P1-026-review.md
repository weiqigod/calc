# Code Review: P1-026

**Task:** REPL :load/:reload/:watch/:unwatch/:reset for .calc scripts
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-026-repl-load-watch

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Code Organization | `src/Calc.Repl/ScriptCommands.cs` | 15 | `ScriptCommands` owns an `IFileWatcher` (which is `IDisposable`) but does not implement `IDisposable` itself. `FileSystemWatcherAdapter` holds a `FileSystemWatcher` and a `Timer` that are never disposed when the REPL exits. `ReplEngine.Run()` creates `new ScriptCommands()` and lets it go out of scope without disposal. | Implement `IDisposable` on `ScriptCommands` (delegating to `_watcher.Dispose()`) and wrap the local in `ReplEngine.Run()` in a `using` block. |
| 2 | High | Correctness | `src/Calc.Repl/ScriptCommands.cs` | 188–201 | `ReloadForWatch` is invoked on a background thread (the `FileSystemWatcherAdapter` debounce timer fires off-thread) and directly mutates `session` via `session.Clear()` and `_loader.Load(…, session)`. `Session` is not thread-safe. A concurrent REPL user evaluation and a file-change event can corrupt session state (race on `_environment`, `_undo`). | Guard `ReloadForWatch` with a lock or post the reload onto the REPL thread (e.g., a `Channel<Action>` consumed in the REPL loop). At minimum, document the limitation and add a note that watch re-runs are not safe while the user types. |
| 3 | Medium | Correctness | `src/Calc.Repl/ScriptCommands.cs` | 108–112 | `Watch` calls `Load`, then checks `if (loadOutcome.Error.Length > 0)` to decide whether to set up the watcher. This bails out if the file has a _script_ error (partial load), meaning `:watch` will not begin watching a file that has a syntax error mid-way. The spec (§1049) says "Script errors during `:watch` are displayed inline but don't crash the REPL" — the intent is that the watcher still starts so the user can fix the file and have the watcher pick up the change. | Split the check: only bail out on `CalcError` thrown for file-not-found / unsupported-format. If `Load` returns an outcome with an error string (partial load), display it but still call `_watcher.Watch(path, …)`. |
| 4 | Medium | Correctness | `src/Calc.IO/ScriptLoader.cs` | 57–78 | All three error paths (`CircularLoad`, `UnsupportedFormat`, `FileNotFound`) use `new Calc.Core.Ast.SourceSpan(0, 0, 0)`. `SourceSpan` is documented as 1-based; `Line == 0` is invalid. `ErrorFormatter.Format` renders this as `"at line 0, col 0"` — an incorrect, user-visible location. | Use `new SourceSpan(1, 1, 0)` as the "no specific location" convention (or add a `SourceSpan.None` sentinel and update `ErrorFormatter` to omit location when `Line == 0`). |
| 5 | Medium | Spec Compliance | `src/Calc.Repl/ScriptCommands.cs` | 120 | Watch announcement reads `"watching {path} (type :unwatch to stop)"` but the spec (calc-unified-spec.md §1037) gives the exact phrasing as `"watching physics.calc (press :unwatch to stop)"`. "type" vs "press" is a spec divergence. | Change the string to `"watching {path} (press :unwatch to stop)"` to match the spec. |
| 6 | Low | Code Organization | `src/Calc.Repl/ScriptCommands.cs` | 205 | `FormatLoadResult(LoadResult result, string path)` accepts a `path` parameter that is never read inside the method body. It is dead parameter noise. | Remove the unused `path` parameter and update all call sites (`Load`, `Reset`, `ReloadCore`, `ReloadForWatch`). |
| 7 | Low | Code Organization | `tests/Calc.Repl.Tests/TestHelpers.cs` | 6–32 | `InMemoryFiles` and `FakeFileWatcher` are duplicated between `Calc.Repl.Tests/TestHelpers.cs` and `Calc.IO.Tests/InMemoryFiles.cs` + `Calc.IO.Tests/FakeFileWatcher.cs`. The `Repl.Tests` copies are stripped-down versions that lack the `IEnumerable<KeyValuePair<string,string>>` constructor of the canonical copies. This creates a drift risk between the two sets. | Move the canonical `InMemoryFiles` and `FakeFileWatcher` to a shared `Calc.Test.Helpers` project (or expose them via `InternalsVisibleTo`) so both test projects use the same implementation. As a lighter alternative, make `Calc.Repl.Tests` reference `Calc.IO.Tests` helpers directly. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` raised with correct `ErrorKind` for file-not-found, unsupported-format, circular-load. Script errors are returned (not thrown) via `LoadResult`. Errors are never swallowed. Minor issue: `SourceSpan(0, 0, 0)` produces invalid location strings (finding #4). |
| Input Validation | PASS | Null/empty path for `:load` and `:watch` returns a `runtime` error without crashing. Missing files produce `file-not-found`. Unsupported extensions produce `unsupported-format`. Empty `.calc` file returns zero bindings cleanly. |
| Naming | PASS | All types/members follow `PascalCase`/`camelCase`/`_camelCase` conventions. XML doc comments present on all public types and members. `IFileSystem`, `IFileWatcher` interfaces prefixed `I`. |
| Code Organization | FAIL | `Calc.Core` boundary is respected (no I/O in `Session.LoadSource`). `Calc.IO` does the file reads. One-way flow `Calc.Repl → Calc.IO → Calc.Core` is maintained. However, `ScriptCommands` does not implement `IDisposable` for the `IFileWatcher` it owns (finding #1), and test helpers are duplicated across test projects (finding #7). |
| Correctness | FAIL | Background-thread session mutation race (finding #2); `:watch` incorrectly stops setup on partial-load script errors (finding #3); `SourceSpan(0,0,0)` invalid 1-based coordinates (finding #4); watch message wording diverges from spec (finding #5). |
| Test Quality | PASS | Error paths covered for all 7 behaviors from task YAML. `[Theory]` used where appropriate. Integration tests launch the real binary for `:load`, `:reload`, `:reset`, and file-not-found. Watch logic tested at unit level with `FakeFileWatcher` (synchronous, deterministic). Spec examples for `:load` flow have corresponding tests. |

## Test Coverage

- Coverage: 94.5% (above the 80% minimum)
- Missing coverage: The background-thread path in `ReloadForWatch` is exercised via `FakeFileWatcher.FireChange()` (synchronous), which means the race condition in finding #2 is not tested. The `FileSystemWatcherAdapter` real-timing path is not tested in CI (acceptable per plan).

## Summary

The implementation is architecturally sound: `Calc.Core` has zero I/O, `Calc.IO` owns the file reads, `Calc.Repl` owns REPL formatting — boundaries are clean. All 7 task behaviors have tests and pass. However, there are two High-severity issues that must be fixed before marking the task done: `ScriptCommands` leaks the `IFileWatcher` (no `IDisposable` implementation), and `ReloadForWatch` mutates a non-thread-safe `Session` from the debounce background thread. Three Medium issues also require attention: `:watch` incorrectly prevents watcher setup on partial-load errors, `SourceSpan(0,0,0)` produces invalid "at line 0, col 0" error messages, and the watch announcement text diverges from the spec's exact wording.
