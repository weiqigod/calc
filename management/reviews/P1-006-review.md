# Code Review: P1-006

**Task:** if/then/else conditional expressions (with minimal true/false literals)
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-006-if-then-else

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness / Error Handling | `src/Calc.Core/Evaluation/Evaluator.cs` | 244–252 | `true % 3` (boolean as *left* modulo operand with a non-zero right) raises `Error[runtime]` instead of `Error[type]`. The zero-guard (line 174) calls `ToDecimalOperand(right, span)` which correctly rejects a boolean right operand, but the non-zero branch falls directly into `Modulo(left, right)` which uses the bare `ToDecimal(left)` — throwing `InvalidOperationException` that escapes as `Error[runtime]`. The plan identified this as a verification point during `/execute` ("if a boolean *can* reach `Modulo`/`Power` un-coerced, thread the operator span there too") but the implementation did not validate the left operand for the non-zero modulo path. Confirmed by running `dotnet run -- -e "true % 3"` → `Error[runtime] non-numeric value BooleanValue`. | Before calling `Modulo(left, right)`, add a type-check for the left operand via `ToDecimalOperand(left, node.OperatorSpan)` (or move the validation to a shared location). Alternatively, add a `BooleanValue` arm to `Modulo`'s call to `ToDecimal` — but the cleaner fix is to validate both operands explicitly before the dispatch to `Modulo()`, as is done for the `Power` path. |
| 2 | Low | Test Coverage | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | The test `Eval_ArithmeticOnBoolean_ThrowsType` covers `true + 1` and `-true` but does not include `true % 3` (the failing case). The modulo operator is entirely absent from the boolean arithmetic test suite. | Add `[InlineData("true % 3")]` (and optionally `[InlineData("true % false")]`) to `Eval_ArithmeticOnBoolean_ThrowsType`. |
| 3 | Low | Test Coverage | `tests/Calc.Integration.Tests/CliTests.cs` | — | The integration test `Cli_IfNonBooleanCondition_WritesStderrExit3` verifies `Error[type]` content in stderr but does not assert the `at col` span is present. Other integration tests for errors (e.g. `Cli_DivisionByZero_WritesStderrExit3`) assert `at col N` to confirm the error is correctly anchored. | Add `Assert.Contains("at col", result.Stderr)` to `Cli_IfNonBooleanCondition_WritesStderrExit3` so anchor regressions are caught. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | Critical: `true % <non-zero>` leaks `InvalidOperationException` as `Error[runtime]` instead of `CalcError(ErrorKind.Type)`. All other new error paths (`true + 1`, `-true`, `true ^ 2`, `if 1 then 2 else 3`, missing `else`) are correctly handled. |
| Input Validation | PASS | Boolean operands in division, power, additive, and multiplicative paths all raise `Error[type]` correctly. Only the modulo path (non-zero right, boolean left) is missing validation. |
| Naming | PASS | `BooleanValue`, `BooleanLiteral`, `IfExpr`, `KeywordKind`, `EvaluateIf`, `ToDecimalOperand` all follow .NET conventions. XML doc comments on all public types. |
| Code Organization | PASS | All new code lives in `Calc.Core`; no I/O dependencies. `BindingPower.Conditional` is `internal`; `BooleanValue`/`BooleanLiteral`/`IfExpr` are correctly `public`. |
| Correctness | FAIL | `true % 3` produces `Error[runtime]` instead of `Error[type]`. All other behaviors from the task YAML are correctly implemented and pass. Lazy evaluation, else-if chaining, and arithmetic precedence in branches all work correctly. |
| Test Quality | FAIL | The failing case (`true % 3`) has no test. The `Eval_ArithmeticOnBoolean_ThrowsType` theory covers `+` and unary `-` but not `%`. The integration `type`-error test lacks a span assertion. |

## Test Coverage
- Coverage: 95.5% (well above 80% minimum)
- Missing coverage: The untested boolean-left-operand modulo case (`true % 3`) is the only gap found.

## Summary

The implementation is well-structured and correct for the great majority of the slice. All six task behaviors pass, golden tests and integration tests are comprehensive, and the error-handling approach is sound in principle. There is one critical bug: a boolean left operand in a non-zero modulo expression (`true % 3`) bypasses the `ToDecimalOperand` type guard and reaches the bare `ToDecimal` helper inside `Modulo()`, which throws `InvalidOperationException` — surfacing as `Error[runtime]` rather than the correct `Error[type]`. The plan explicitly flagged this call-graph point for verification during `/execute` but the check was not applied to the modulo left-operand. Two low-severity gaps (missing test case, missing span assertion in integration test) accompany the critical finding.
