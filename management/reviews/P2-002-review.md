# Code Review: P2-002

**Task:** Unit arithmetic: dimensional checking for + - * / ^
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-002-unit-arithmetic
**Iteration:** 7

## Verdict: PASS

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures (UnitMismatch, Type, DivisionByZero) raise `CalcError` with correct `ErrorKind`, `SourceSpan`, and `Hint`. Boolean type guard runs before unit checks; no error-kind masking. |
| Input Validation | PASS | Boolean and string operands guarded before unit and arithmetic paths. Null (dimensionless) cases handled cleanly throughout. |
| Naming | PASS | PascalCase types/members, camelCase locals/params, `_camelCase` private fields. All public types and members carry XML doc comments. No stuttering. |
| Code Organization | PASS | `Calc.Core` has no I/O dependencies. `UnitArithmetic` and `UnitNaming` are pure helpers in the correct namespace. Dependency flow `Calc.Cli → Calc.Core` is preserved. |
| Correctness | PASS | All 8 task behaviors verified against observable output. Scale conversion (`1 km + 500 m → 1.5 km`), dimensionless collapse (`10 m / 2 m → 5.0`), integer-type preservation (`10 m + 5 m` stays `IntegerValue`), and unary negation (`-(5 m) → -5 m`) are all correct. |
| Test Quality | PASS | Unit tests for `UnitNaming` and `UnitArithmetic` cover happy paths, error paths, and edge cases. FsCheck property tests present. Evaluator tests cover all behaviors including boolean-type guarding, unit-bearing exponent end-to-end, and scale conversion. Integration test for `3 m + 2 s` asserts exit code 3, error tag, operator column, dimension summaries `[L]`/`[T]`, and convert-first hint. Golden tests added for all 6 spec §6 examples. |

## Test Coverage
- Coverage: 94.6% (exceeds 80% minimum)
- No material gaps in `UnitArithmetic`, `UnitNaming`, or the evaluator unit-arithmetic paths.

## Previous Findings Resolution

All three findings from iteration 6 are resolved:

1. **Finding #1 (High, Correctness — fixed):** Boolean type guard added at `Evaluator.cs` lines 577–594 runs before any unit-combination call. `true + 5 m`, `5 m - true`, `true * 5 m`, `true / 5 m`, and `true ^ 5 m` all now raise `ErrorKind.Type` as required. Regression tests added (`Eval_BooleanPlusOrMinusUnit_RaisesType_NotUnitMismatch` and `Eval_BooleanArithmeticWithUnit_RaisesType`).

2. **Finding #2 (Low, Test — fixed):** `Eval_UnitBearingExponent_RaisesUnitMismatch` added at `EvaluatorTests.cs` line 1134, asserting `ErrorKind.UnitMismatch` for `"2 ^ (3 m)"` end-to-end.

3. **Finding #3 (Low, Test — fixed):** `Cli_IncompatibleUnits_WritesStderrExit3` now asserts `"at col 5"`, `"[L]"`, `"[T]"`, and `"convert"` in stderr, satisfying the task behavior's full error-detail requirement.

## Summary

All previous findings are resolved and no new issues were introduced. The unit arithmetic implementation is correct and complete: dimensional algebra (add/sub requires equal dimensions, mul/div combine vectors, pow requires integer exponent), scale conversion, dimensionless collapse, compound display naming, and error messages all match the spec and task behaviors. The test suite is thorough, with unit tests, property tests, golden tests, and integration tests covering every required behavior.
