# Code Review: P1-022

**Task:** Interactive REPL loop: prompt, evaluate, history, --repl flag
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-022-interactive-repl-loop
**Iteration:** 3

## Verdict: PASS

## Findings

_No findings._

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `Session.Evaluate` catches `CalcError` (a class, not struct — `!.Kind` usage in tests is correct) and returns it in `SessionResult.Error`; environment committed only on success (`_environment = next` inside the success branch). `HistoryFile.Append` intentionally swallows `IOException` and `UnauthorizedAccessException` (documented, appropriate — history is best-effort). No bare exceptions for expected user failures anywhere. |
| Input Validation | PASS | `Session.Evaluate` guards blank/whitespace with `IsNullOrWhiteSpace` and comment-only lines flow through the Lexer (which strips `#` lines and returns an empty token stream → empty program → empty output). `ReplEngine.Run` handles null from `ReadLine()` (EOF path) and skips blank/whitespace lines for history. Constructor parameters are non-nullable typed. `ResolvePath` handles missing `XDG_STATE_HOME` via the XDG fallback. |
| Naming | PASS | `PascalCase`/`_camelCase` conventions correct throughout. `IHistorySink` correctly I-prefixed. No stuttering. XML doc comments on all public types, members, and properties. `SessionResult` positional parameters documented. |
| Code Organization | PASS | `Calc.Core` boundary clean: `Session` is string-in/value-out with no I/O, console, or filesystem access. `Environment` in `Session.cs` resolves correctly to `Calc.Core.Evaluation.Environment` (no clash — that type is in the same namespace). All console/filesystem access confined to `Calc.Repl`. Dependency flow `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core` preserved. `HistoryFile.Path` is correctly `internal` (with `InternalsVisibleTo("Calc.Repl.Tests")` in the csproj), fixing the only open finding from iteration 2. `IHistorySink` must be `public` (the test project implements it; `internal` would require additional `InternalsVisibleTo` plumbing). No unused usings. |
| Correctness | PASS | `EvaluateProgram(program, env)` overload threads environment correctly; the one-arg overload delegates and discards the env. Prompt string matches spec §9 (`calc(rad, p=12)> `). EOF path writes a trailing newline and returns 0. Comment-only lines (`# just a comment`) produce no output and no error. `ans` is not corrupted by a failed evaluation (env advances only on success). Multi-statement lines inside a REPL session work because `Session` calls `EvaluateProgram` which processes all statements in sequence. |
| Test Quality | PASS | All task behaviors covered. Session unit tests cover: `ans` persistence, `let` binding persistence, binding-only silence, blank/whitespace/comment-only no-op, division-by-zero resilience, error-does-not-corrupt-`ans`, fresh-session `ans` undefined. `ReplEngineTests` cover: `ans` across lines, silent `let` binding, prompt emission, error-continues loop, EOF exits 0, blank-line history filtering. `HistoryFileTests` cover: XDG path, XDG fallback, default constructor, dir creation + persistence, IOException swallow, UnauthorizedAccessException swallow (Unix only with platform guard). Integration tests cover all four observable REPL behaviors via piped `--repl` sessions. Smoke test covers two piped REPL scenarios. All assertions are specific (exact `ErrorKind`, exact output values, exact exit codes). |

## Test Coverage

- Overall coverage (CI gate): **95.9%** (above 80% minimum).
- `Calc.Repl` package: **100%** line-rate, **100%** branch-rate.
- `Calc.Core.Evaluation.Session` and `Evaluator` changes: fully covered.
- All 390 tests pass (260 core, 50 golden, 12 repl-unit, 68 integration).

All behaviors from the task YAML covered:
- B1 (TTY opens REPL): covered by integration observable + `--repl` tests.
- B2 (`2+3` / `ans*10`): `Run_EvaluatesAndKeepsAnsAcrossLines`, `Cli_Repl_PipedSession_EvaluatesAndKeepsAns_Exit0`.
- B3 (`let x=5` / `x^2`): `Run_LetBindingIsSilentThenResolves`, `Cli_Repl_PipedSession_LetBindingPersists_Exit0`.
- B4 (bare `let` silent): `Evaluate_BindingOnlyLine_ProducesNoOutput`, `Run_LetBindingIsSilentThenResolves`.
- B5 (error continues): `Run_ErrorIsPrintedAndLoopContinues`, `Cli_Repl_ErrorContinuesSession_Exit0`.
- B6 (history persisted): `Append_CreatesDirsAndPersistsLines`, `Run_NonBlankInputsAppendedToHistory_BlanksSkipped`.
- B7 (EOF exits 0): `Run_EofExitsZero`, `Cli_Repl_EofExitsZero`.

## Summary

The implementation is correct, complete, and clean. The one open finding from iteration 2 (`HistoryFile.Path` being `public` when only used in tests) has been correctly resolved: the property is now `internal` with the test project gaining access via `InternalsVisibleTo` declared in `Calc.Repl.csproj`. All four findings from iterations 1–2 are resolved. No new issues found in this iteration.
