# Code Review: P3-018

**Task:** Unit-aware statistics and elementwise vector ops
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-018-unit-aware-stats-elementwise

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness | `src/Calc.Core/Evaluation/Evaluator.cs` | 1507-1511 | Scalar broadcast `+`/`-` discards the `rightFactor` returned by `CombineAdditive`. `[10 m, 20 m] + 5 cm` returns `[15, 25] m` instead of `[10.05, 20.05] m`. The call `Units.UnitArithmetic.CombineAdditive(lu, ru, ...)` validates compatibility and returns the scale factor, but the return value is discarded (underscore implicit). The pre-scaled scalar is never created; vector elements are dimensionless magnitudes so `ApplyScalarBinary(IntegerValue(10), ScalarValue(5_cm))` just computes `10 + 5 = 15`. | Capture `(_, rightFactor)` from `CombineAdditive`, then build a pre-scaled effective scalar: `var effectiveScalar = rightFactor == 1m ? scalar : ScaleValue(scalar, rightFactor);` and pass `effectiveScalar` (not `scalar`) to `ApplyScalarBinary`. Mirror the pattern used in the vector⊕vector branch (lines 1477-1487). |
| 2 | High | Correctness | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 2022-2023 | `FilterNaN` constructs a new `VectorValue` without preserving the source vector's `Unit`. `nansum [10 m/s, NaN m/s, 30 m/s]` returns `40` (drops unit); `nanmean [180 cm, NaN cm, 183 cm]` returns `181.5` (drops unit). `nansum`/`nanmean` delegate to `Sum`/`Mean` via `FilterNaN`, but the filtered vector has `Unit = null`. | Change `FilterNaN` to use `with` to preserve the unit: `private static VectorValue FilterNaN(VectorValue v) => v with { Elements = v.Elements.Where(e => e is not NaNValue).ToImmutableArray() };` |
| 3 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | No test covers unit-bearing scalar broadcast where scales differ. `[10 m, 20 m] + 5 cm` is not tested, so the wrong output (`[15, 25] m`) passes silently. All existing broadcast tests use same-unit or dimensionless scalars. | Add `[InlineData("[10 m, 20 m] + 5 cm", "[10.05, 20.05] m")]` and `[InlineData("5 cm + [10 m, 20 m]", "[10.05, 20.05] m")]` to `Evaluate_UnitBroadcast_PreservesUnit` (or a separate theory). |
| 4 | Medium | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | No test covers `nansum`/`nanmean` on unit vectors. The unit-loss bug (finding #2) is undetected by the test suite. | Add `[InlineData("nansum [10 m/s, NaN m/s, 30 m/s]", "40 m/s")]` and `[InlineData("nanmean [180 cm, NaN cm, 183 cm]", "181.5 cm")]` to `Stats_UnitVector_CarriesUnit` or a new `Stats_NanFunctions_UnitVector_CarriesUnit` theory. |
| 5 | Low | Correctness | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 1190-1191 and 1806 | Misleading comment: `// "4.0 m" when summing 1.5 m + 2.5 m` appears in both `ReattachAggregateUnit`'s block comment and in `Sum`. The actual output is `"4 m"` (not `"4.0 m"`), because vector elements `1.5` and `2.5` are stored as `ScalarValue(x, IsFloat: false)` by `MakeDimensionlessElement`, so `hasFloat` remains `false` and `FromDecimal(4.0)` returns `IntegerValue(4)`. The `tightenIntegral: false` param on Sum does not matter here because the scalar-ness is lost at element storage time. | Update the comment to `// sum [1.5 m, 2.5 m] → "4 m" (elements stored as non-float scalars; no float promotion)`. Also update the analogous comment in the `ReattachAggregateUnit` block. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with correct `ErrorKind`. `UnitMismatch` is raised for incompatible element units at construction time (pre-existing `NormalizeVectorUnits`) and at vector⊕vector / scalar-broadcast `+`/`-` ops. Hints are present and descriptive. |
| Input Validation | PASS | Empty vector, NaN propagation, incompatible units, dimensionless vs unit-bearing mixing all handled. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, no stuttering. `ReattachAggregateUnit` and `ReattachVectorUnit` are well-named private helpers. |
| Code Organization | PASS | All changes stay within `Calc.Core` (Evaluation, Functions). Zero I/O. `Calc.Core` boundary respected. |
| Correctness | FAIL | Bug #1 (scalar broadcast pre-scaling discarded) produces wrong magnitudes for cross-unit broadcasts. Bug #2 (`FilterNaN` drops unit) breaks `nansum`/`nanmean` on unit vectors. |
| Test Quality | FAIL | Missing tests for the two correctness bugs; code comments imply incorrect output for `sum [1.5 m, 2.5 m]`. |

## Test Coverage
- Coverage: 95.2% (gate: min 80%) — passes gate
- Missing coverage: unit-bearing scalar broadcast with scale conversion; `nansum`/`nanmean` on unit vectors

## Summary

The core deliverables (sum/mean carrying the unit, vector⊕vector unit-checking with pre-scaling, scalar broadcast `* /` unit preservation, and `UnitMismatch` on incompatible vectors) are all correct and passing. Two correctness bugs remain: (1) the scalar broadcast `+`/`-` branch validates unit compatibility correctly but discards the returned scale factor, giving wrong magnitudes for cross-scale cases like `[10 m, 20 m] + 5 cm`; (2) `FilterNaN` constructs a bare `VectorValue` that drops the unit, silently breaking `nansum`/`nanmean` on unit vectors. Both bugs lack test coverage.

## Gate Output

```
=== ci-local: PASS ===
line coverage: 95.2%
All 2730 tests passed
```
