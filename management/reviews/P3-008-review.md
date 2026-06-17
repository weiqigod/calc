# Code Review: P3-008

**Task:** Arrow lambdas and underscore shorthand (parse + arity, inline-only)
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-008-arrow-lambdas
**Iteration:** 2 (post-improve)

## Verdict: PASS

## Findings

No findings.

## Previous Findings — Verified Fixed

| # | Severity | Finding (Iteration 1) | Fix Verified |
|---|----------|-----------------------|-------------|
| 1 | High | `CanStartArgument` missing `TokenKind.Underscore` — `(abs _)` produced spurious parse error inside underscore-lambda body | `TokenKind.Underscore => _inUnderscoreLambdaBody` arm added at `Parser.cs:647`. Test `Parse_UnderscoreLambda_FunctionApplicationBody_DesugarsToSingleParam` confirms `(abs _)` parses as `ArrowLambda(["_"], App(abs, Identifier("_")))`. |
| 2 | Low | Missing test for `(x ->)` empty-body parse error | `Parse_ArrowLambda_EmptyBody_IsParseError` added at `ParserTests.cs:974`. Asserts `ErrorKind.Parse`. |
| 3 | Low | Missing test for reserved-word rejection in arrow lambda param position | `Parse_ArrowLambda_ReservedWordParam_ThrowsReservedWord` added at `ParserTests.cs:979`. Asserts `ErrorKind.ReservedWord` for `(ans -> x)`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with correct `ErrorKind`. `LambdaNotValue` used for both eval-time and parse-time inline-only guards. Hints are context-specific and accurate. |
| Input Validation | PASS | Null inputs are non-nullable by the public API. Empty, malformed, and degenerate forms (`(-> x)`, `(x ->)`, bare `1 + _`) all produce correct `ErrorKind.Parse`. Reserved-word params raise `ErrorKind.ReservedWord`. |
| Naming | PASS | `ArrowLambda`, `LambdaNotValue`, `SyntheticLambdaParam`, `_inUnderscoreLambdaBody` follow project conventions. XML doc comments present on all public types and members. |
| Code Organization | PASS | `Calc.Core` has no I/O. Dependency flow respected. `_inUnderscoreLambdaBody` is save/restored via `try/finally` in `ParseUnderscoreLambda`, preventing state leaks in nested scenarios. |
| Correctness | PASS | All 7 task-YAML behaviors verified. `(abs _)` and similar underscore-lambda function applications now parse correctly. Observable outputs confirmed for all three `lambda-not-value` exit-3 cases. |
| Test Quality | PASS | All 7 behaviors covered by unit tests. Golden tests for spec §8a error examples. Integration tests verify real binary output and exit codes. New tests for `(x ->)` empty body and reserved-word-in-lambda-param round out edge-case coverage. |

## Behavior Coverage (Task YAML)

| # | Behavior | Test(s) |
|---|----------|---------|
| 1 | Standalone `(x -> x * 2)` → `LambdaNotValue` | `Evaluate_StandaloneArrowLambda_RaisesLambdaNotValue`, `Cli_StandaloneLambda_WritesLambdaNotValueExit3`, golden tests |
| 2 | `let f = (x -> x * 2)` → `LambdaNotValue` with hint | `Evaluate_LetBindingToLambda_RaisesLambdaNotValue`, `Cli_LetBoundLambda_WritesLambdaNotValueExit3`, golden tests |
| 3 | `let make_adder n = (x -> x + n)` → `LambdaNotValue` | `Evaluate_FunctionReturningLambda_RaisesLambdaNotValue`, `Cli_FunctionReturningLambda_WritesLambdaNotValueExit3`, golden tests |
| 4 | `(x -> x * 2 + 1)` body precedence | `Parse_ArrowLambda_ArrowBindsWholeBody` |
| 5 | `(x y -> x + y)` two-param | `Parse_ArrowLambda_TwoParams_ProducesTwoParamList` |
| 6 | `(_ * 2)` desugars to arity-1 lambda | `Parse_UnderscoreLambda_DesugarsToSingleParam` |
| 7 | `(_ * _)` — both underscores bind same param (arity 1) | `Parse_UnderscoreLambda_BothUnderscoresBindSameParam` |

## Test Coverage
- Coverage: 94.6% (min 80%) — well above threshold.
- Total tests: 2036 (1437 Core + 309 Integration + 208 Golden + 73 Repl + 9 IO), all passing.
- Missing coverage: none identified in the changed files.

## Summary

All three findings from the previous review iteration have been correctly resolved. The high-severity correctness fix (adding `TokenKind.Underscore => _inUnderscoreLambdaBody` to `CanStartArgument`) enables underscore lambdas to pass `_` as a function call argument (`(abs _)`, `(sqrt _)`), and is protected by a new regression test. The two low-severity test additions lock the `(x ->)` empty-body and reserved-word-in-param behaviors that were already working but untested. The implementation is complete, correct, and well-covered.
