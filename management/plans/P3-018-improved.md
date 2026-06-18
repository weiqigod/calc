# Improvement Report: P3-018

**Task:** Unit-aware statistics and elementwise vector ops
**Date:** 2026-06-18
**Review:** management/reviews/P3-018-review.md

## Resolved Findings (Iteration 1 — 5 findings)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | Scalar broadcast `+`/`-` discards the `rightFactor` from `CombineAdditive`; `[10 m, 20 m] + 5 cm` returns `[15, 25] m` instead of `[10.05, 20.05] m` | Captured `(_, scalarFactor)` from `CombineAdditive` anchored on the vector's unit; pre-scales the scalar with `ScaleValue` before the elementwise loop. Guards NaN scalars. Added `Evaluate_UnitBroadcast_CrossScale_PreScalesScalar` theory. | ✓ tests pass |
| 2 | High | `FilterNaN` constructed bare `new VectorValue(...)` dropping `v.Unit`; `nansum`/`nanmean` on unit vectors silently lost the unit | Changed `FilterNaN` to copy `v.Unit` onto the filtered vector using the `v.Unit is { } u ? new VectorValue(kept) { Unit = u } : new VectorValue(kept)` pattern. Added `NanSum_UnitVector_CarriesUnit` and `NanMean_UnitVector_CarriesUnit` theories. | ✓ tests pass |
| 3 | Medium | No test for unit-bearing scalar broadcast with differing scales | Covered by the theory added for finding #1 (`Evaluate_UnitBroadcast_CrossScale_PreScalesScalar` — 4 cases). | ✓ tests pass |
| 4 | Medium | No test for `nansum`/`nanmean` on unit vectors | Covered by the theories added for finding #2. | ✓ tests pass |
| 5 | Low | Misleading `"4.0 m"` comments in `ReattachAggregateUnit` and `Sum` | Updated both comment sites to explain that unit-vector elements are normalised to non-float at construction, so `sum [1.5 m, 2.5 m] → "4 m"`; the float path applies only to dimensionless float vectors. | ✓ build passes |

## Resolved Findings (Iteration 2 — 1 finding)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `FilterNaN` doc-comment example uses bare `NaN` in a unit vector: `nansum [10 m, NaN, 20 m] → 30 m`. At runtime, constructing `[10 m, NaN, 20 m]` fails with `unit-mismatch` because bare `NaN` is dimensionless while other elements carry a unit. | Changed doc-comment example to `nansum [10 m, NaN m, 20 m] → 30 m` (added `m` unit to `NaN`). Scanned all nearby doc-comments and help text for any other bare-NaN-in-unit-vector examples — none found. | ✓ build + all 2738 tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2738 tests) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core) | 95.2% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `472bd3e` | fix(functions): preserve unit through FilterNaN for nan-* stats | Iter1 #2, #4 |
| `d83e3f8` | fix(eval): pre-scale scalar in unit-bearing +/- broadcast | Iter1 #1, #3 |
| `002d320` | docs(functions): fix misleading "4.0 m" comments in Sum/ReattachAggregateUnit | Iter1 #5 |
| `d652907` | chore(tests): fix whitespace in EvaluatorTests after dotnet format | — |
| `4467609` | fix(functions): correct FilterNaN doc-comment NaN unit example | Iter2 #1 |

## Summary

Iteration 1: 5/5 findings resolved. 0 deferred.
Iteration 2: 1/1 findings resolved. 0 deferred.
Total: 6/6 findings resolved across both review iterations.
