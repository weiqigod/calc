# Improvement Report: P3-011

**Task:** Higher-order: reduce, zipWith, sortBy
**Date:** 2026-06-18
**Review:** management/reviews/P3-011-review.md

## Resolved Findings

### Iteration 1 (first review)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `ApplyCallable`'s default-arm error message named only "map/filter" but `sortBy` is also a consumer; users calling `sortBy` with a non-function first arg saw a misleading error. | Changed the message from `"the first argument to map/filter must be a function or lambda"` to `"the first argument to map/filter/sortBy must be a function or lambda"` in `Evaluator.cs` line 861. | ✓ tests pass |
| 2 | Low | Test `Names_ContainsMapAndFilter` was stale — the `Names` set now contains five elements (`map`, `filter`, `reduce`, `zipWith`, `sortBy`). | Renamed to `Names_ContainsAllHigherOrderBuiltins` and added three `Assert.Contains` calls for `reduce`, `zipWith`, and `sortBy`. | ✓ tests pass |
| 3 | Low | Two inline comments in `Evaluator.cs` (lines 486 and 956) listed only "map/filter" after three more higher-order names were registered. | Updated both comments to list all five names: `map/filter/reduce/zipWith/sortBy`. | ✓ tests pass |

### Iteration 2 (second review)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `ApplyCallable`'s arity-mismatch hint (line 819) said `"map and filter pass one element at a time; use a single-parameter lambda"` — `sortBy` also calls `ApplyCallable` and passes one element at a time, so a user writing `sortBy (x y -> x + y) [3, 1, 4]` saw a hint that did not mention `sortBy`. | Changed hint to `"map, filter, and sortBy pass one element at a time; use a single-parameter lambda"`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2336 total: 1640 core, 252 golden, 362 integration, 73 repl, 9 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.8% (Calc.Core line rate 0.9479) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 23fb8cc | fix(eval): correct stale error message and comments for P3-011 review | Iter-1 #1, #2, #3 |
| 3c18548 | fix(eval): update ApplyCallable hint to include sortBy | Iter-2 #1 |

## Summary

4/4 findings resolved across two review iterations. 0 deferred.
