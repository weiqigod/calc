# Code Review: P2-002

**Task:** Unit arithmetic: dimensional checking for + - * / ^
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-002-unit-arithmetic

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness | `src/Calc.Core/Evaluation/Evaluator.cs` | 676 | `Mul` path discards `MagnitudeScaleFixup` with `_`. When multiplication causes full dimension cancellation with different-scale units (e.g., `inverted_km × m → dimensionless`), the residual scale ratio is silently lost. Concrete example: `let x = 1 / (1 km); x * (5 m)` evaluates to `5` instead of `0.005` (correct: 5 m / 1000 m·km⁻¹). The plan's D6 explicitly required applying this fixup "on full cancellation". | Apply `mulFixup` to the result: `var (mulUnit, mulFixup) = ...; var mulResult = IntegerOrDecimalArithmetic(...); return ApplyScale(mulResult, mulFixup) with { Unit = mulUnit };` (mirrors the working `Div` path). |
| 2 | Critical | Correctness | `src/Calc.Core/Units/UnitArithmetic.cs` | 98–111 | `null / unit` path (dimensionless ÷ unit) sets `DisplayName = null` on the inverted dimension and returns early, before the `displayName` reconstruction block. Result: `1 / (5 m)` computes a unit with `Length = -1` but no `DisplayName`, so the value renders as bare `0.2` (the unit is invisible). Every `null / unit` division silently drops the unit from output. | Set `DisplayName` on the inverted unit: `DisplayName = UnitNaming.Divide("1", r.DisplayName ?? UnitNaming.DimensionSummary(r))`. |
| 3 | High | Spec Compliance | `management/tasks/P2-002.yaml` | 13, 14 | Task YAML `observable` section states `10 m / 5 s` prints `2 m/s` and `10 m / 2 m` prints `5`. Actual binary output is `2.0 m/s` and `5.0` (correct per spec §1539: "all division produces float results"). Behavior #5 also says "the dimensionless `5`" but the result is `5.0`. The test and golden files are correct; the task YAML is the inconsistency. | Update task YAML observables: `2 m/s` → `2.0 m/s`, `5` → `5.0`, and behavior #5: `5 (Unit is null)` → `5.0 (Unit is null)`. |
| 4 | Medium | Test Quality | `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | — | No test for multiplication cancellation with different-scale units. `Multiplicative_KmOverM_CancelsToDimensionless_WithScaleFixup` tests `sign = -1` (division) but there is no corresponding test for `sign = +1` (multiplication). The discarded-fixup bug (finding #1) would have been caught by: `CombineMultiplicative(km_inverted, m, sign=+1) → fixup = 0.001`. | Add `Multiplicative_InvertedKmTimesM_CancelsWithScaleFixup`: assert `fixup == 0.001` and `unit == null`. |
| 5 | Medium | Test Quality | `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | 92–99 | `Multiplicative_NullDividedByUnit_KeepsRightUnitNegated` asserts `Length = -1` but does NOT assert `DisplayName`. The `null / unit` DisplayName bug (finding #2) is directly untested here. | Add `Assert.NotNull(unit!.Value.DisplayName)` and assert the display name is `/m` or equivalent. |
| 6 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | No evaluator test for `1 / (5 m)` (dimensionless divided by unit). This end-to-end case would detect both finding #1 and finding #2. The omission leaves two critical correctness paths untested through the full evaluator. | Add `Eval_DimensionlessOverUnit_ProducesInverseDimension` asserting both the display output and that the result unit is non-null. |
| 7 | Medium | Coverage | `src/Calc.Core/Units/UnitArithmetic.cs` | 221–261 | `DimensionCategory` has only 28.57% branch coverage. `IsOnlyMass`, `IsOnlyCurrent`, `IsOnlyTemperature`, `IsOnlyAmount`, `IsOnlyLuminosity` have 0% line and branch coverage. With only m/km/s/h in the seeded registry these helpers are dead code, but they ARE reachable production code and are completely untested. | Add unit tests for DimensionCategory with mass (kg), current, temperature dimensions to exercise these branches, or mark them as covered-by-design with a comment if out-of-scope for this slice. |
| 8 | Medium | Test Quality | — | No FsCheck property tests for `UnitArithmetic`. CLAUDE.md standards require property tests for "arithmetic identities, unit algebra, conversion round-trips". Examples: `CombineAdditive(d, d) → (d, 1)` for all dimensions (additive identity); `CombineMultiplicative(d, null, +1) → (d, 1)` for all d. | Add at least one `[Property]` test exercising commutativity or round-trip. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.UnitMismatch`, correct `SourceSpan`, `Hint` present on all mismatch paths. Messages include `[L]`/`[T]` summaries. No bare exceptions for expected failures. |
| Input Validation | FAIL | `null / unit` path (finding #2) drops the unit DisplayName, causing incorrect silent output rather than a correct result. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields. No stuttering. XML doc comments on all public types and members. |
| Code Organization | PASS | All new code in `Calc.Core/Units` and `Calc.Core/Evaluation`. No I/O or console dependencies in `Calc.Core`. Module boundary respected. |
| Correctness | FAIL | Finding #1 (Mul fixup discarded) and finding #2 (null/unit DisplayName lost) are correctness bugs that produce wrong answers silently. |
| Test Quality | FAIL | Missing tests for the two critical edge cases (mul cancellation with different scales, null/unit inversion with DisplayName), no FsCheck property tests, and several IsOnly* helper methods have 0% coverage. |

## Test Coverage
- Coverage: 94.0% (line) — passes the 80% gate
- UnitArithmetic branch coverage: 47.59% — well below full confidence
- IsOnlyMass / IsOnlyCurrent / IsOnlyTemperature / IsOnlyAmount / IsOnlyLuminosity: 0% coverage

## Summary

The core arithmetic paths for `+`, `-`, `^`, and the common `*`/`/` cases (same-dimension, same-scale) are correctly implemented and well-tested. However, two correctness bugs exist in less-exercised edge cases: (1) the `*` path silently discards the scale fixup when multiplication causes full dimension cancellation with different-scale units, producing wrong numeric results; (2) the `null / unit` division case sets `DisplayName = null` on the inverted dimension, causing the resulting unit to be invisible in output. Both bugs are reachable via the current evaluator and produce silent wrong answers. Additionally, the task YAML observable section documents incorrect expected output (missing `.0` float suffix), and the test suite lacks coverage for these edge cases and has no FsCheck property tests as required by project standards.
