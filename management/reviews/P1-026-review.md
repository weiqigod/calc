# Code Review: P1-026

**Task:** REPL :load/:reload/:watch/:unwatch/:reset for .calc scripts
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-026-repl-load-watch
**Iteration:** 2 (post-improve)

## Verdict: PASS

## Findings

No findings.

## Iteration-1 Issue Verification

Both High-severity issues flagged in iteration 1 are confirmed resolved:

**Finding #1 — IDisposable resource leak:**
- `ScriptCommands` now implements `IDisposable` (line 212: `public void Dispose() => _watcher.Dispose()`).
- `ReplEngine.Run()` wraps the instance with `using var scripts = new ScriptCommands()` (line 47).
- `FileSystemWatcherAdapter.Stop()` disposes both `_watcher` and `_debounce` under `_lock` (lines 48–61).
- Confirmed: no leak path remains.

**Finding #2 — Thread-safety race on Session:**
- `_sessionLock` (private object, line 25) is declared in `ScriptCommands`.
- `ReloadForWatch` (the background-timer callback) acquires `lock (_sessionLock)` before `session.Clear()` and `_loader.Load(…, session)` (lines 237–251).
- `ReplEngine.Run()` wraps both command dispatch (line 76–79) and user evaluation (line 89–92) in `scripts.RunWithLock(...)`, which acquires the same lock.
- `_lastLoadedPath` reads in `ReloadForWatch` and writes in `Load()`/`Watch()` are also serialized by the same lock (because `Load()`/`Watch()` are called from `Dispatch()` which is called inside `RunWithLock()`).
- All three paths (user commands, user eval, watch callback) serialize on `_sessionLock`. Confirmed: race eliminated.

All other iteration-1 findings are also confirmed resolved:
- **#3** (`:watch` aborting on partial-load): `Watch()` now only aborts on thrown `CalcError`; partial loads show inline, watcher still starts. Test `Watch_PartialLoadError_StartsWatcherAndShowsErrorInline` added.
- **#4** (`SourceSpan(0,0,0)` invalid): `SourceSpan.None` sentinel added; `ErrorFormatter.Format` omits location when `Line == 0`. All three error paths in `ScriptLoader` use `SourceSpan.None`.
- **#5** (watch announcement wording): `"press :unwatch to stop"` (spec §1037). Confirmed.
- **#6** (unused `path` parameter): `FormatLoadResult` takes only `LoadResult result`. Confirmed.
- **#7** (TestHelpers duplicated): `Calc.Repl.Tests/TestHelpers.cs` synced with canonical IO.Tests copies including XML docs and `IEnumerable` constructor.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` raised with correct `ErrorKind` and `SourceSpan.None` for file-level errors (file-not-found, unsupported-format, circular-load). Script errors returned in `LoadResult.Error` (not thrown), enabling inline partial-load display. No swallowed exceptions. |
| Input Validation | PASS | Empty path → `Error[runtime]`. Missing file → `file-not-found`. Non-.calc extension → `unsupported-format`. Empty/comment-only file → `loaded 0 bindings`. Partial-load (mid-file error) → error shown inline, REPL continues. |
| Naming | PASS | `PascalCase` types/members, `_camelCase` private fields throughout. XML doc comments on all public types and members. `IFileSystem`, `IFileWatcher` interfaces properly prefixed `I`. No stuttering or redundant qualifiers. |
| Code Organization | PASS | `Calc.Core` has zero I/O (Session.LoadSource uses in-memory lexer/parser only). One-way dependency flow `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core` maintained. `IDisposable` properly implemented on `ScriptCommands`, `using` applied in `ReplEngine`. No unused fields or members. |
| Correctness | PASS | Thread safety: all session mutations (user eval, command dispatch, watch callback) serialized under `_sessionLock`. `:watch` starts even on partial-load script errors (spec §1049). `SourceSpan.None` used for file-level errors. Watch announcement matches spec §1037 exactly. Both task observables verified live against the running binary. |
| Test Quality | PASS | All 7 task YAML behaviors covered. Error paths (file-not-found, unsupported-format, circular-load, partial parse, partial runtime) tested. Integration tests launch real binary for `:load`, `:reload`, `:reset`, file-not-found, and help text. Watch logic tested with `FakeFileWatcher` (synchronous, deterministic). `FixturePath` resolves absolute path from repo root (no cwd flakiness). |

## Test Coverage

- Coverage: 94.5% (above the 80% minimum)
- All 7 behaviors from the task YAML have at least one test.
- Integration tests cover the two task observables end-to-end.

## Summary

All 7 findings from iteration 1 are confirmed resolved. The implementation is architecturally clean: `Calc.Core` has no I/O, `Calc.IO` owns file reads, `Calc.Repl` owns REPL formatting and watch orchestration. Thread safety is correctly achieved via `_sessionLock` shared between the REPL main thread and the `FileSystemWatcher` debounce timer callback. The `IDisposable` chain is correctly wired (`FileSystemWatcherAdapter → ScriptCommands → ReplEngine using`). Both task observables produce the specified output. No new findings.
