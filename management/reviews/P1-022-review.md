# Code Review: P1-022

**Task:** Interactive REPL loop: prompt, evaluate, history, --repl flag
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-022-interactive-repl-loop
**Iteration:** 2

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Code Organization | `src/Calc.Repl/HistoryFile.cs` | 21 | `public string Path => _path;` remains public with no production use. The prior review (finding #1) recommended "remove it or make it `internal`." The improve step added a test that accesses the property — this addresses coverage but not the standard violation. The property is used only in tests; per CLAUDE.md "Public surface is minimal — `internal` unless other projects need it." No other project in the solution (Calc.Cli, Calc.IO, Calc.Core, or the test projects via direct reference) needs this to be `public`. | Change `public string Path => _path;` to `internal string Path => _path;` and add `[assembly: InternalsVisibleTo("Calc.Repl.Tests")]` to `HistoryFile.cs` (or the project's `.csproj`), or simply remove the property entirely (the test can be rewritten to verify persistence via `File.Exists`/`File.ReadAllLines` on a known path). |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `Session.Evaluate` catches `CalcError` and returns it in `SessionResult.Error`; environment committed only on success. `HistoryFile.Append` intentionally swallows `IOException` and `UnauthorizedAccessException` (documented, appropriate). |
| Input Validation | PASS | `Session.Evaluate` guards blank/whitespace with `IsNullOrWhiteSpace`. `ReplEngine.Run` handles null from `ReadLine()` (EOF) and skips blank lines for history. All constructors receive non-nullable typed parameters. |
| Naming | PASS | `PascalCase`/`_camelCase` conventions followed. `IHistorySink` correctly I-prefixed. No stuttering. XML doc comments on all public types and members. |
| Code Organization | PASS | `Calc.Core` boundary clean: `Session` is string-in/value-out with zero I/O. All console/filesystem access in `Calc.Repl`. Dependency flow `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core` preserved. |
| Correctness | PASS | `EvaluateProgram(program, env)` overload threads environment correctly. One-arg overload delegates and discards. Prompt matches spec §9. EOF path writes trailing newline and returns 0. Multi-statement lines work correctly. |
| Test Quality | PASS | All four prior findings addressed: XDG fallback branch tested, `UnauthorizedAccessException` block tested (`Append_OnReadOnlyDirectory_DoesNotThrow` with platform guard), default constructor tested. All 12 `Calc.Repl.Tests` pass, all 7 `SessionTests` pass, all 4 new integration REPL tests pass. All task behaviors have corresponding test coverage. |

## Test Coverage

- Overall CI gate coverage: **95.9%** (above 80% minimum).
- `Calc.Repl` package (unit tests): **100%** line-rate, **100%** branch-rate (up from 87.7%/91.7%).
- `Calc.Core.Evaluation.Session` and `Evaluator` changes: fully covered.
- All task behaviors covered by tests:
  - B1 (TTY opens REPL): covered by `--repl` integration tests + observable output.
  - B2 (`2+3` / `ans*10`): `Run_EvaluatesAndKeepsAnsAcrossLines`, `Cli_Repl_PipedSession_EvaluatesAndKeepsAns_Exit0`.
  - B3 (`let x=5` / `x^2`): `Run_LetBindingIsSilentThenResolves`, `Cli_Repl_PipedSession_LetBindingPersists_Exit0`.
  - B4 (bare `let` silent): `Evaluate_BindingOnlyLine_ProducesNoOutput`.
  - B5 (error continues): `Run_ErrorIsPrintedAndLoopContinues`, `Cli_Repl_ErrorContinuesSession_Exit0`.
  - B6 (history file persisted): `Append_CreatesDirsAndPersistsLines`, `Run_NonBlankInputsAppendedToHistory_BlanksSkipped`.
  - B7 (EOF exits 0): `Run_EofExitsZero`, `Cli_Repl_EofExitsZero`.

## Summary

The implementation is correct, well-structured, and the three test-coverage gaps from the first review have been genuinely resolved (XDG fallback, `UnauthorizedAccessException`, default constructor). Three of the four original findings are fully addressed. Finding #1 remains open: the improve step added a test that _exercises_ `HistoryFile.Path` but did not reduce its visibility to `internal`, leaving a public property with no production use — a violation of the "public surface is minimal" standard stated in CLAUDE.md. This is a one-line fix.
