# Code Review: P1-022

**Task:** Interactive REPL loop: prompt, evaluate, history, --repl flag
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-022-interactive-repl-loop

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Code Organization | `src/Calc.Repl/HistoryFile.cs` | 21 | `public string Path => _path;` is a dead public API — it is not accessed anywhere in production code or tests. Exposing unnecessary public surface violates the "public surface is minimal" standard. | Remove the `Path` property, or if it is kept for future use, make it `internal`. |
| 2 | Medium | Test Quality | `tests/Calc.Repl.Tests/HistoryFileTests.cs` | — | `HistoryFile.ResolvePath()` is only tested when `XDG_STATE_HOME` is set. The fallback branch (lines 30-33 of `HistoryFile.cs`, when `XDG_STATE_HOME` is unset or empty) is entirely untested. Coverage shows 50% branch-rate on the `IsNullOrEmpty(stateHome)` condition. | Add `ResolvePath_FallsBackToHomeLocalState_WhenXdgNotSet` that temporarily unsets `XDG_STATE_HOME` and asserts the path equals `Path.Combine(home, ".local", "state", "calc", "history")`. |
| 3 | Low | Test Quality | `tests/Calc.Repl.Tests/HistoryFileTests.cs` | — | The `UnauthorizedAccessException` catch block (line 52 of `HistoryFile.cs`) has 0 hits — it is never exercised. The existing `Append_OnUnwritablePath_DoesNotThrow` test triggers `IOException` (a file used as a directory segment on macOS), not `UnauthorizedAccessException`. | Add a test that exercises the `UnauthorizedAccessException` path (e.g., on a platform that supports permission removal, or mock-based). Alternatively, document the coverage gap explicitly if platform-specific. |
| 4 | Low | Test Quality | `tests/Calc.Repl.Tests/HistoryFileTests.cs` | — | The zero-argument `HistoryFile()` constructor (line 15) is untested by unit tests. It is called in production by `RunRepl()` in `Program.cs`, but no unit test exercises it. | Add `HistoryFile_DefaultCtor_UsesResolvedPath` asserting `new HistoryFile().Path == HistoryFile.ResolvePath()`. This also exercises line 15 and the `Path` getter (finding #1), which can be addressed together. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `Session.Evaluate` correctly catches `CalcError` (extends `Exception`) and returns it in `SessionResult.Error` without re-throwing. Environment is only committed on success, satisfying the error-does-not-corrupt-ans invariant. `HistoryFile.Append` intentionally swallows `IOException` and `UnauthorizedAccessException` — this is documented and appropriate (history is best-effort). |
| Input Validation | PASS | `Session.Evaluate` guards blank/whitespace input with `IsNullOrWhiteSpace`. `ReplEngine.Run` handles null (EOF) from `ReadLine()` and skips history for blank lines. All public constructors receive valid non-nullable parameters or non-nullable types. |
| Naming | PASS | All types, members, private fields follow conventions (`PascalCase`/`_camelCase`). `IHistorySink` is correctly `I`-prefixed. No stuttering. XML doc comments on all public types and members (including `/// <inheritdoc/>` on `Append`). |
| Code Organization | PASS | `Calc.Core` boundary is clean: `Session` is string-in / value-out with zero I/O. All console/filesystem access lives in `Calc.Repl`. Dependency flow `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core` is preserved. `IHistorySink` is in its own file. |
| Correctness | PASS | `EvaluateProgram(program, env)` overload correctly threads the environment; the original zero-env overload delegates to it. Multi-statement lines work correctly (verified manually). The prompt constant matches the spec. EOF handling writes a trailing newline before returning 0. |
| Test Quality | FAIL | Missing test for the XDG fallback branch (Medium), untested `UnauthorizedAccessException` catch (Low), and untested default constructor (Low). See findings #2-4. |

## Test Coverage

- Overall CI gate coverage: **95.9%** (above 80% minimum) — gate passes.
- `Calc.Repl` package (unit tests only): **87.7%** line-rate, **91.7%** branch-rate.
- `Calc.Repl.HistoryFile` class: **70.8%** line-rate, **75%** branch-rate — below 80% for this file.
- Uncovered lines in `HistoryFile.cs`: 15 (default ctor), 21 (Path property), 30-33 (XDG fallback), 52 (UnauthorizedAccessException body).
- `Calc.Repl.ReplEngine`: **100%** line and branch coverage.
- `Calc.Core.Evaluation.Session` and `Evaluator` changes: fully covered by `SessionTests` and existing `EvaluatorTests`.

## Summary

The implementation is architecturally correct and well-structured: `Session` maintains the zero-I/O `Calc.Core` boundary, `ReplEngine` is cleanly injectable (reader/writer injection enables deterministic unit tests), and TDD discipline is visible in the commit history. All task behaviors are covered by some combination of unit, REPL engine, and integration tests, and the CI gate passes at 95.9% coverage. The FAIL verdict stems from four findings in `HistoryFile`'s test coverage: a dead public property (`Path`), a missing test for the XDG fallback branch (leaving lines 30-33 uncovered and a 50% branch miss on the core resolution path), an untested `UnauthorizedAccessException` catch block, and an untested default constructor. These are straightforward to fix.
