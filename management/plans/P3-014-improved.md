# Improvement Report: P3-014

**Task:** Statistics: sum, mean, count, min, max (vector + scalar min/max)
**Date:** 2026-06-18
**Review:** management/reviews/P3-014-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | No FsCheck property tests for statistics identities (`sum([x])==x`, `min a b == min b a`, `count v == length v` when NaN-free, `mean([x])==x` as float) | Added 4 `[Property]` methods to `BuiltinFunctionPropertyTests`: `Sum_SingleElement_EqualsElement`, `Mean_SingleElement_EqualsElement`, `ScalarMin_IsCommutative`, `Count_EqualsLength_WhenNoNaN` | ✓ tests pass |
| 2 | Low | `MinMax_WithNaN_PropagatesNaN` did not test NaN in first-arg position for two-scalar form (`min NaN 3`, `max NaN 3`) | Added `[InlineData("min NaN 3", "NaN")]`, `[InlineData("max NaN 3", "NaN")]`, and `[InlineData("max 3 NaN", "NaN")]` to the theory | ✓ tests pass |
| 3 | Low | `Cli_Statistics_PrintsResultExit0` lacked integration coverage for `count` and vector-form `min` | Added `[InlineData("count [1, NaN, 3]", "2")]` and `[InlineData("min [3, 1, 4, 1, 5]", "1")]` to the CLI theory | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2410 tests; 0 failures) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 95.0% (Calc.Core) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 0c5a022 | test(statistics): add FsCheck property tests and expand edge-case coverage | #1, #2, #3 |

## Summary

3/3 findings resolved. 0 deferred. All fixes are test-only additions — no production code was changed. The implementation was already correct; the review findings identified missing characterization/regression tests. Quality gate passes cleanly.
