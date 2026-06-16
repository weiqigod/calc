# Code Review: P2-002

**Task:** Unit arithmetic: dimensional checking for + - * / ^
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-002-unit-arithmetic
**Iteration:** 6

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness | `src/Calc.Core/Evaluation/Evaluator.cs` | 660-671 | Boolean operands in additive (`+`/`-`) expressions where the other operand carries a unit surface the wrong error kind. `true + 5 m` raises `ErrorKind.UnitMismatch` ("cannot add length [L] and dimensionless [1]") instead of `ErrorKind.Type` ("arithmetic operands must be numbers, not booleans"). This occurs because `CombineAdditive(null, Meter)` throws `UnitMismatch` before `IntegerOrDecimalArithmetic` / `ToDecimalOperand` can raise the type error. The string-type guard placed earlier (lines 567-575) works correctly for strings but was not extended to booleans. The same bug affects `false - 5 m`, `5 m + true`, and `5 m - false`. Other operators (`*`, `/`, `^`) are unaffected because their code paths call `ToDecimalOperand` or `CombineMultiplicative` (which doesn't throw for dimensionless×unit) before the unit check that throws. | Add a boolean type guard before `CombineAdditive`, mirroring the existing string guard: `if (left is BooleanValue or right is BooleanValue) { ToDecimalOperand(left/right, span); }` |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | No evaluator-level test for the "unit-bearing exponent" path (`2 ^ (3 m)`). The `UnitArithmetic.Power_UnitExponent_RaisesUnitMismatch` test covers the helper in isolation, but no evaluator test verifies that the wiring from `EvaluateBinary` → `CombinePower` → error raises correctly end-to-end for this specific expression. Task behavior: "Given a unit-bearing exponent (`2 ^ (3 m)`), raises a `CalcError`." | Add `Eval_UnitBearingExponent_RaisesUnitMismatch` to `EvaluatorTests.cs` asserting `ErrorKind.UnitMismatch` for `"2 ^ (3 m)"`. |
| 3 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 1259-1265 | `Cli_IncompatibleUnits_WritesStderrExit3` asserts only `Contains("Error[unit-mismatch]")` and empty stdout. It does not assert: (a) the operator column in the error (`at col 5`), (b) the presence of `[L]` and `[T]` dimension summaries, or (c) the convert-first hint. The task YAML behavior explicitly requires "reporting left `[L]` and right `[T]` with the convert-first hint". These are verified by unit-level tests but not at the integration boundary. | Extend the assertion to also check `Assert.Contains("at col 5", result.Stderr)`, `Assert.Contains("[L]", result.Stderr)`, `Assert.Contains("[T]", result.Stderr)`, and `Assert.Contains("convert", result.Stderr)`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | Finding #1: additive path raises wrong `ErrorKind` (UnitMismatch instead of Type) for boolean + unit-bearing operand. All other error paths use correct `CalcError` with `ErrorKind`, `SourceSpan`, and `Hint`. |
| Input Validation | FAIL | Finding #1: boolean input is not validated before the unit check in the additive path; produces a misleading error message. |
| Naming | PASS | PascalCase types/members, camelCase locals. All public members have XML doc comments. No stuttering. |
| Code Organization | PASS | `Calc.Core` has no I/O dependencies. `UnitArithmetic` and `UnitNaming` are pure helpers in the right namespace. Dependency flow is correct. |
| Correctness | FAIL | Finding #1: wrong error kind for boolean+unit additive. All other unit arithmetic paths (add-same-unit, mul, div, pow, dimensionless collapse, scale conversion) produce correct results. |
| Test Quality | FAIL | Findings #2 and #3: missing evaluator-level test for unit-bearing exponent; integration test for unit-mismatch error is under-asserted. |

## Test Coverage
- Coverage: 94.6% (exceeds 80% minimum)
- Missing coverage: No material gaps in UnitArithmetic or UnitNaming. The `IsOnlyAngle` and `IsOnlyData` helpers are absent (angle/data units not yet in the seeded registry for this slice — acceptable for P2-002 scope). 

## Summary

The core unit arithmetic implementation is solid — dimension algebra, naming, golden tests, scale conversion, and dimensional collapse all work correctly. Three issues remain: a genuine correctness bug where boolean operands in additive expressions with a unit-bearing partner surface the wrong error kind (UnitMismatch instead of TypeError), and two under-specified tests (missing evaluator-level wiring test for unit-bearing exponent, and an integration test that doesn't assert the error detail required by the task behavior). The boolean/type ordering issue is the most impactful: it produces a misleading error message and violates the established error-classification contract.
