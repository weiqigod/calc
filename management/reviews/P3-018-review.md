# Code Review: P3-018

**Task:** Unit-aware statistics and elementwise vector ops
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-018-unit-aware-stats-elementwise
**Iteration:** 2 (post-improve)

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Documentation | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 2027 | `FilterNaN` doc-comment example uses bare `NaN` in a unit vector: `nansum [10 m, NaN, 20 m] → 30 m`. At runtime, constructing `[10 m, NaN, 20 m]` fails with `unit-mismatch` at `NormalizeVectorUnits` because bare `NaN` is dimensionless while the other elements carry a unit. The correct usage is `[10 m, NaN m, 20 m]`. A future maintainer running the example in the REPL would get an error rather than `30 m`. | Change the doc-comment example to `nansum [10 m, NaN m, 20 m] → 30 m` (add the unit to NaN). |

## Resolved Findings from Iteration 1

All 5 findings from the previous review were resolved:

| # | Severity | Fix | Verified |
|---|----------|-----|---------|
| 1 | Critical | Scalar broadcast `+`/`-` now captures `(_, scalarFactor)` from `CombineAdditive` and pre-scales the scalar with `ScaleValue`. `[10 m, 20 m] + 5 cm` → `[10.05, 20.05] m`. | ✓ confirmed by running the binary |
| 2 | High | `FilterNaN` now preserves the source vector's unit: `v.Unit is { } u ? new VectorValue(kept) { Unit = u } : new VectorValue(kept)`. `nansum [10 m/s, NaN m/s, 30 m/s]` → `40 m/s`. | ✓ confirmed by running the binary |
| 3 | Medium | Cross-scale broadcast theory added (`Evaluate_UnitBroadcast_CrossScale_PreScalesScalar`, 4 cases). | ✓ passes |
| 4 | Medium | `NanSum_UnitVector_CarriesUnit` and `NanMean_UnitVector_CarriesUnit` theories added. | ✓ passes |
| 5 | Low | `ReattachAggregateUnit` and `Sum` comments updated to reflect `sum [1.5 m, 2.5 m] → "4 m"`. | ✓ comments are accurate |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with correct `ErrorKind`. `UnitMismatch` raised for incompatible dimensions on vector⊕vector and scalar-broadcast `+`/`-`. Hints present and descriptive. |
| Input Validation | PASS | Empty vector, NaN propagation, incompatible units, dimensionless/unit mixing all handled. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, no stuttering. Helpers named clearly. |
| Code Organization | PASS | All changes stay within `Calc.Core`. Zero I/O. Module boundary respected. |
| Correctness | PASS | Broadcast pre-scaling fix verified at runtime; `FilterNaN` unit preservation verified at runtime; all 7 observable YAML behaviors pass. |
| Test Quality | PASS | Unit-stats, cross-scale broadcast, and nan-* unit theories added; regression guards maintained; integration tests cover all 4 observables plus 2 error/exit-3 cases; 5 golden examples locked. |

## Behavior Coverage (task YAML)

| Behavior | Test | Status |
|----------|------|--------|
| `mean [180 cm, 175 cm, 183 cm, 178 cm]` → `179 cm` | `Stats_UnitVector_CarriesUnit`, `Cli_UnitStatsAndElementwise_Succeeds`, golden | PASS |
| `sum [10 m/s, 20 m/s, 30 m/s]` → `60 m/s` | `Stats_UnitVector_CarriesUnit`, `Cli_UnitStatsAndElementwise_Succeeds`, golden | PASS |
| `[10 m/s, 20 m/s] + [5 m/s, 5 m/s]` → `[15, 25] m/s` | `Evaluate_UnitElementwise_CarriesUnit`, `Cli_UnitStatsAndElementwise_Succeeds`, golden | PASS |
| `[10 m, 20 m] + [5 s, 5 s]` → `UnitMismatch` | `Evaluate_UnitElementwiseMismatch_RaisesUnitMismatch`, `Cli_VectorAddMismatchedUnits_Exit3` | PASS |
| `sum [5 m, 3 kg]` → `UnitMismatch` (exit 3) | `Stats_IncompatibleUnitVector_RaisesUnitMismatch`, `Cli_SumIncompatibleElementUnits_Exit3` | PASS |
| `mean [5 m, 300 cm]` → `4 m` (normalise before aggregating) | `Stats_UnitVector_CarriesUnit` | PASS |
| `[10 m, 20 m] * 2` → `[20, 40] m` (scalar broadcast) | `Evaluate_UnitBroadcast_PreservesUnit`, `Cli_UnitStatsAndElementwise_Succeeds`, golden | PASS |

## Test Coverage
- Coverage: 95.2% (min 80%) — passes gate
- Golden examples: 5 locked in `golden-examples.tsv`
- Integration tests: 4 success cases + 2 exit-3 error cases

## Summary

All 5 findings from iteration 1 are resolved and verified at the binary level. The implementation is functionally correct: scalar broadcast pre-scaling works (`[10 m, 20 m] + 5 cm → [10.05, 20.05] m`), `FilterNaN` now carries the unit through for `nansum`/`nanmean`, and all 7 task behaviors pass. One new Low finding was introduced: the `FilterNaN` private doc-comment example uses bare `NaN` in a unit vector (which fails at construction), where `NaN m` is the correct form. This is a single-word fix.
