# Improvement Report: P3-017

**Task:** Vector display with shared and normalised units
**Date:** 2026-06-18
**Review:** management/reviews/P3-017-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | `ToDecimal(element)` in `NormalizeVectorUnits` throws `InvalidOperationException` for `NaNValue` elements (e.g. `[NaN m, 5 m]`), surfacing as `Error[runtime]` instead of correct NaN propagation. | Added NaN guard in `NormalizeVectorUnits` loop after compatibility checks: `if (element is NaNValue) { normalized.Add(new NaNValue()); continue; }`. `[NaN m, 5 m]` now produces `[NaN, 5] m`. Added `Evaluate_VectorWithNaNElement_PropagatesNaNAndSharedUnit` theory with two cases. | ✓ tests pass |
| 2 | Medium | `Evaluate_IncompatibleVectorUnits_RaisesUnitMismatch` theory missing `[20 degC, 50 degF]` absolute-temperature case. | Added `[InlineData("[20 degC, 50 degF]")] // absolute temperature` to the theory. Production code already rejected this case; this locks the behaviour as a named test. | ✓ tests pass |
| 3 | Medium | `ReattachVectorUnit` applied in `Last`, `min`, and `max` but only `First_PreservesElementUnit` tested this path. | Added `Last_PreservesElementUnit`, `Min_PreservesElementUnit`, and `Max_PreservesElementUnit` facts to `BuiltinFunctionsTests.cs`, mirroring the existing `First_PreservesElementUnit` pattern. All three pass immediately (production code was already correct). | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2697 total: 309 golden + 9 IO + 73 REPL + 1894 core + 412 integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (line rate) | 95.18% |
| Coverage (branch rate) | 88.12% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| ba7f91d | fix(evaluator): handle NaN elements in NormalizeVectorUnits | #1 |
| 11206f2 | test(evaluator): lock absolute-temperature vector rejection | #2 |
| a50cc97 | test(builtins): add Last/Min/Max unit re-attachment tests | #3 |

## Summary
3/3 findings resolved. 0 deferred.
