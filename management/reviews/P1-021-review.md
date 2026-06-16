# Code Review: P1-021

**Task:** Reserved-word enforcement for identifiers and bindings
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-021-reserved-word-enforcement
**Iteration:** 2 (post-improve)

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness | `src/Calc.Core/Parsing/Parser.cs` | 95–104 | `let f let = body` produces `Error[parse]` (exit 2) instead of `Error[reserved-word]` (exit 3). The `/improve` pass fixed `let let = 5` (binding-name position) by adding an explicit `TokenKind.Let` check before the parameter loop, but the parameter loop itself still does not handle `TokenKind.Let`. When the parser reaches the parameter loop with `let` as the next token, `IsReservedKeywordToken(TokenKind.Let)` returns `false` so the loop exits, and `Expect(TokenKind.Equals, …)` then fails with a parse error. The task behavior spec states "Given a reserved word used as a function parameter name… Error[reserved-word] is raised," and `let` is listed in the reserved set (scope text and behavior 2). | In the parameter loop, add an explicit check for `Current.Kind == TokenKind.Let` (mirroring the binding-name check already added at line 72) and call `ReservedWordError("let", Current.Span)`. The ParseInlineBody/ParseIndentedBody body loops that start with `while (Current.Kind == TokenKind.Let)` run after the `=` sign is consumed and are unaffected. |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/ParserTests.cs` | 846–853 | `Parse_LetReservedWordParameter_ThrowsReservedWord` does not include `"let f let = 5"`. Without this test the correctness bug in finding #1 is invisible to the parser-layer regression suite. | Add `[InlineData("let f let = 5")]` to `Parse_LetReservedWordParameter_ThrowsReservedWord`. The test will be RED until finding #1 is fixed. |
| 3 | Medium | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 1107–1118 | `Cli_LetReservedWord_WritesStderrExit3` integration theory does not include `"let f let = 5"`. Without this test the wrong exit code goes undetected end-to-end. | Add `[InlineData("let f let = 5")]` to the theory. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.ReservedWord`, `SourceSpan`, and `Hint` used correctly throughout. `ReservedWords.Validate` single-sources the policy; `GuardName` backstop retained in `Evaluator`. Warning channel never throws and does not alter exit code. `SessionResult.SafeWarnings` safely handles the default-array case on the error path. |
| Input Validation | PASS | Empty/whitespace input handled in both `Interpreter.TryRun` and `Session.Evaluate`. All public methods take non-nullable strings. Nullable reference types enabled project-wide. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. No stuttering. XML doc comments on all new public types and members (`ReservedWords`, `CalcWarning`, `RunResult`, `SessionResult`, `EvaluateProgramWithWarnings`). |
| Code Organization | PASS | Module boundary respected — `Calc.Core` has no I/O. Dependency flow is one-way. `using Calc.Core.Ast` in `ReservedWords.cs` is required for `SourceSpan` (confirmed false positive from iteration 1). Warning loop in `ReplEngine` now has a comment explaining why it is safe to run unconditionally. |
| Correctness | FAIL | `let f let = body` produces `Error[parse]` (exit 2) instead of `Error[reserved-word]` (exit 3) — finding #1. All other reserved-word cases (if, then, else, true, false, NaN, for, in, ans, unit, load, _, and the previously-failing `let let = 5`) are correctly blocked with exit 3 and the correct error kind. Warning channel (`_warnings.Clear()` at start of `EvaluateProgramWithWarnings`) resets correctly per evaluation. The `SafeWarnings` property handles the `ImmutableArray<CalcWarning>.IsDefault` case. Exit-code mapping for `ReservedWord` is correct (`error.Kind == ErrorKind.Parse ? 2 : 3`). |
| Test Quality | FAIL | `let f let = body` missing from `Parse_LetReservedWordParameter_ThrowsReservedWord` (finding #2) and `Cli_LetReservedWord_WritesStderrExit3` (finding #3). All other test coverage is thorough: all 13 reserved words covered in `ReservedWordsTests`, all are in the parser theory, shadow-warning tests verify both `Kind` and `Message`, and REPL/CLI/Interpreter layers all have targeted tests. |

## Test Coverage

- Coverage: 94.6% (minimum 80%)
- Missing coverage: `let f let = body` does not exercise the reserved-word code path in the parameter loop — it exits via the parse-error branch instead. Once finding #1 is fixed, findings #2 and #3 add the missing tests.

## Summary

The iteration 1 `/improve` pass resolved the critical `let let = 5` binding-name regression and the false-positive `using` finding, and added a clarity comment to `ReplEngine`. However, the underlying gap — `let` used as a *function parameter* name (e.g. `let f let = body`) — was not fully addressed: the fix added a `TokenKind.Let` guard only at the binding-name position, not inside the parameter loop. The result is that `let f let = body` still exits 2 (`Error[parse]`) instead of 3 (`Error[reserved-word]`), violating the task behavior spec and the `calc-unified-spec.md §"Reserved Words"` reserved set. Two test gaps allow this to go undetected. All other reserved-word and warning behaviors are correctly implemented and well-tested.
