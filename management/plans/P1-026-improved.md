# Improvement Report: P1-026

**Task:** REPL :load/:reload/:watch/:unwatch/:reset for .calc scripts
**Date:** 2026-06-16
**Review:** management/reviews/P1-026-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 4 | Medium | `SourceSpan(0,0,0)` produced invalid `"at line 0, col 0"` for file-level errors | Added `SourceSpan.None` sentinel (Line==0) to `SourceSpan.cs`; updated `ErrorFormatter.Format` to omit location clause when `Line == 0`, yielding `"Error[file-not-found]: ..."`. Updated `ScriptLoader` to use `SourceSpan.None`. Added `Format_NoLocation_OmitsLocationClause` test. | ✓ tests pass |
| 5 | Medium | Watch announcement said `"type :unwatch to stop"` instead of spec's `"press :unwatch to stop"` | Changed the string in `ScriptCommands.Watch` to `"press :unwatch to stop"` per spec §1037. Added assertion to `Watch_AnnouncesAndLoadsFile` test. | ✓ tests pass |
| 6 | Low | `path` parameter in `FormatLoadResult(LoadResult result, string path)` was unused | Removed the `path` parameter and updated all four call sites. | ✓ tests pass |
| 3 | Medium | `:watch` bailed out on partial-load (script) errors, preventing watcher from starting | Restructured `Watch()` to call `_loader.Load` directly; only a thrown `CalcError` (file-not-found / unsupported-format / circular-load) aborts watch setup. Partial-load errors (script errors mid-file) are displayed inline but the watcher still starts per spec §1049. Added `Watch_PartialLoadError_StartsWatcherAndShowsErrorInline` and `Watch_FileNotFound_DoesNotStartWatcher` tests. | ✓ tests pass |
| 1 | High | `ScriptCommands` owned `IFileWatcher` (IDisposable) but did not implement `IDisposable`; `FileSystemWatcher` and debounce timer leaked on REPL exit | `ScriptCommands` now implements `IDisposable` (delegating to `_watcher.Dispose()`). `ReplEngine.Run()` wraps the instance in `using`. | ✓ tests pass |
| 2 | High | `ReloadForWatch` mutated `Session` on the debounce timer background thread, racing with user evaluation (Session is not thread-safe) | Added `_sessionLock` (object) to `ScriptCommands`. `ReloadForWatch` now acquires it before any session mutation. Added `RunWithLock(Action)` public method; `ReplEngine.Run()` uses it for all command dispatch and user evaluation, serializing all session access on the same lock. Documented in XML comments. | ✓ tests pass |
| 7 | Low | `InMemoryFiles` and `FakeFileWatcher` duplicated between `Calc.Repl.Tests/TestHelpers.cs` and `Calc.IO.Tests`; Repl.Tests copies lacked the `IEnumerable` constructor and XML docs | Synced `TestHelpers.cs` to match the canonical `Calc.IO.Tests` versions, adding the missing constructor, full XML doc comments, and cross-reference sync notes. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All 7 findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (977 total: 113 Golden + 614 Core + 9 IO + 59 Repl + 182 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (`Calc.Repl`) | 100% line-rate, 100% branch-rate |
| Coverage (`Calc.IO`) | 100% line-rate (via Repl.Tests), 100% branch-rate |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `1d6614b` | fix(core): add SourceSpan.None sentinel; omit location for file-level errors | #4 |
| `f85c316` | fix(repl): fix watch announcement wording to match spec §1037 | #5 |
| `58f4ac4` | fix(repl): remove unused path param from FormatLoadResult | #6 |
| `42a1db8` | fix(repl): :watch starts even when initial load has a script error | #3 |
| `97d7259` | fix(repl): ScriptCommands implements IDisposable; ReplEngine disposes on exit | #1 |
| `d7c0af1` | fix(repl): serialize session access to prevent watch-reload thread race | #2 |
| `2c27580` | fix(test): sync TestHelpers with canonical IO.Tests helpers | #7 |

## Summary

7/7 findings resolved. 0 deferred.

Key design decisions:
- **Thread-safety (finding #2):** Used a shared `_sessionLock` object in `ScriptCommands` with `RunWithLock()` exposing it to `ReplEngine`. This is simpler than a `Channel<Action>` approach and eliminates the race with no architectural churn.
- **SourceSpan.None (finding #4):** Added a proper sentinel to `SourceSpan` with documentation, and updated `ErrorFormatter` to omit the location clause entirely for `Line == 0`. This is more explicit and user-friendly than `"at line 0, col 0"`.
- **Watch partial-load (finding #3):** Refactored `Watch()` to call `_loader.Load` directly (bypassing the `Load()` method which bundles error formatting) so CalcError throws (file-level errors) can be distinguished from `LoadResult.Error` (script errors that don't abort the watcher).
