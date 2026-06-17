# Code Review: P3-008

**Task:** Arrow lambdas and underscore shorthand (parse + arity, inline-only)
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-008-arrow-lambdas

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness | `src/Calc.Core/Parsing/Parser.cs` | 630–649 | `CanStartArgument` does not include `TokenKind.Underscore` in its match arms. Inside an underscore-lambda body (where `_inUnderscoreLambdaBody` is true) a `_` cannot appear as an argument to a function call. `(abs _)` and `(sqrt _)` produce `Error[parse] at col N: expected ')' to close the lambda` instead of parsing as `ArrowLambda(["_"], App(abs, Identifier("_")))`. The spec grammar (line 2149–2151) states that `underscore_expr` is "any expr containing `_` as a placeholder", explicitly not restricted to binary operators. | Add `TokenKind.Underscore => _inUnderscoreLambdaBody` (or simply always true when inside the body) to the `CanStartArgument` switch. Add a test: `Parse_UnderscoreLambda_UnderscoreAsArgument_Parses` asserting `(abs _)` produces `ArrowLambda(["_"], App(abs,"_"))`. |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/ParserTests.cs` | — | Missing test for `(x ->)` (arrow lambda with empty body). The plan's D7 documents this as a required parse error, and it does produce `Error[parse]` correctly, but no test locks the behaviour. | Add `Parse_ArrowLambda_EmptyBody_IsParseError`: `Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("(x ->)")).Kind)`. |
| 3 | Low | Test Quality | `tests/Calc.Core.Tests/ParserTests.cs` | — | Missing test for reserved-word rejection in arrow lambda parameter position. `(ans -> x)` raises `Error[reserved-word]` (exit 3) but is untested. `ReservedWords.Validate` is called in `ParseArrowLambda`, which is the right place; a test would lock this behaviour. | Add `Parse_ArrowLambda_ReservedWordParam_ThrowsReservedWord`: assert `ErrorKind.ReservedWord` for `(ans -> ans)`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with correct `ErrorKind`. `LambdaNotValue` is used for both eval-time and parse-time inline-only guards. Hints are present and context-specific. |
| Input Validation | PASS | Null inputs are non-nullable by the public API. Empty, malformed, and degenerate lambda forms (`(-> x)`, `(x ->)`, bare `1 + _`) all produce correct `ErrorKind.Parse`. Reserved-word params (e.g. `(ans -> x)`) raise `ErrorKind.ReservedWord`. |
| Naming | PASS | `ArrowLambda`, `LambdaNotValue`, `SyntheticLambdaParam`, `_inUnderscoreLambdaBody` all follow project conventions. XML doc comments present on all public types and members. `SyntheticLambdaParam` is a descriptive constant, not a magic string. |
| Code Organization | PASS | `Calc.Core` has no I/O. Dependency flow is respected. `_inUnderscoreLambdaBody` is save/restored via `try/finally` in `ParseUnderscoreLambda`, preventing state leaks in nested scenarios. |
| Correctness | FAIL | Finding #1: `(abs _)` — and any form where `_` is passed as an argument to a function call inside a underscore lambda body — produces a spurious parse error instead of the correct `ArrowLambda` node. All 7 task-YAML behaviors work correctly. Observable outputs confirmed: all three produce `Error[lambda-not-value]` exit 3. |
| Test Quality | FAIL | Findings #2 and #3: Two edge cases from D7/ParseArrowLambda are not covered by tests, though both behave correctly at runtime. |

## Test Coverage

- Coverage: 94.6% (min 80%) — well above threshold.
- Missing coverage: `(abs _)` path (CanStartArgument with Underscore inside lambda body), `(x ->)` empty-body rejection, reserved-word-in-lambda-param rejection.

## Summary

The implementation is solid: all 7 specified behaviors work correctly, the observable outputs match the task YAML, golden tests and integration tests are thorough, and the error messages are accurate with helpful hints. The core correctness issue (finding #1) is that `CanStartArgument` doesn't include `TokenKind.Underscore`, so underscore lambdas can't pass `_` as a function call argument (e.g., `(abs _)` fails). The spec grammar explicitly requires this to work ("any expr containing `_` as a placeholder"). Two low-severity test coverage gaps round out the findings. All three issues are straightforward to fix.
