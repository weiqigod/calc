# Improvement Report: P3-013

**Task:** Collection ops: sort, unique, zip, flatten, contains
**Date:** 2026-06-18
**Review:** management/reviews/P3-013-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `Sort` returned early for `Length <= 1` before the `ContainsNaN` guard, so `sort [NaN]` (single-element NaN vector) silently returned `[NaN]` instead of raising `ErrorKind.Domain`. | Moved the `ContainsNaN` check unconditionally before the `Length <= 1` early-return in `BuiltinFunctions.cs`. Added a clarifying comment explaining the reasoning. | ✓ tests pass |
| 2 | High | `Sort_VectorWithNaN_RaisesDomain` only covered `sort [1, NaN, 2]` (multi-element). Single-element `sort [NaN]` was untested, which allowed finding #1 to hide. | Converted the `[Fact]` to a `[Theory]` with two `[InlineData]` cases: the original multi-element and the new single-element `sort [NaN]`. The new case was RED before the fix and GREEN after. | ✓ tests pass |
| 3 | Low | `CollectionOps2_WrongArity_RaisesArity` was missing `unique [1] [2]` (two args to a unary op), leaving `unique` as the only collection op without a wrong-arity test. | Added `[InlineData("unique [1] [2]")]` to the theory, grouped next to the existing `sort [1] [2]` unary-excess case. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 95.1% (Calc.Core) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 8cd63dd | fix(sort): move ContainsNaN guard before Length<=1 early-return | #1, #2 |
| 911bab6 | test(sort): add unique wrong-arity case to arity theory | #3 |

## Summary
3/3 findings resolved. 0 deferred.

The critical correctness bug (NaN guard ordering in `Sort`) is fixed: `sort [NaN]` now correctly raises `ErrorKind.Domain` for all input sizes, consistent with the documented contract ("a NaN element raises `Error[domain]`") and the `sortBy` precedent. The test suite expanded from 2571 to 2572 tests; all pass at 95.1% coverage.
