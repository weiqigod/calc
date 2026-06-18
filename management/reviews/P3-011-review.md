# Code Review: P3-011

**Task:** Higher-order: reduce, zipWith, sortBy
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-011-reduce-zipwith-sortby
**Iteration:** 2 (post-improve)

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Error Message / Stale Text | `src/Calc.Core/Evaluation/Evaluator.cs` | 819 | `ApplyCallable`'s arity-mismatch arm (for a lambda with the wrong number of params) emits the hint `"map and filter pass one element at a time; use a single-parameter lambda"`. `sortBy` also calls `ApplyCallable` and also passes one element at a time, so a user writing `sortBy (x y -> x + y) [3, 1, 4]` sees a hint that does not mention `sortBy` and may be confused. | Change the hint to `"map, filter, and sortBy pass one element at a time; use a single-parameter lambda"`. |

## Previously Reported Findings — Resolved

All three findings from the first review (iteration 1) were correctly fixed:

| # | Finding | Fix Verified |
|---|---------|-------------|
| 1 | Medium — `ApplyCallable` default-arm said "map/filter" when `sortBy` was also a consumer | Fixed at line 861: now `"the first argument to map/filter/sortBy must be a function or lambda"` |
| 2 | Low — Test `Names_ContainsMapAndFilter` stale name and assertions | Fixed: renamed `Names_ContainsAllHigherOrderBuiltins`, three new `Assert.Contains` calls added |
| 3 | Low — Two inline comments listing only "map/filter" | Fixed: both updated to list all five names `map/filter/reduce/zipWith/sortBy` |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures raised as `CalcError` with correct `ErrorKind`, `SourceSpan`, and `hint`. `SortKeyComparer` guards the NaN-key path correctly. `InvalidOperationException` used only for impossible-state switch arms. Finding #1 is a stale hint *text*, not the wrong error kind or missing error. |
| Input Validation | PASS | Empty vectors, null-guarded by type, non-vector arguments, arity mismatches, and unknown identifiers are all guarded. `reduce f init [] → init` (engineering §14.4) is correct. |
| Naming | PASS | `PascalCase`/`camelCase` consistent. `EvalReduce`, `EvalZipWith`, `EvalSortBy`, `ApplyCallable2`, `SortKeyComparer` are clear, non-stuttering names. `Names_ContainsAllHigherOrderBuiltins` is correct after the improve phase. |
| Code Organization | PASS | `Calc.Core` boundary intact — zero I/O dependency added. Dependency direction unchanged. `SortKeyComparer` is a private nested class. |
| Correctness | PASS | Logic is correct: left-fold, stable sort (LINQ `OrderBy`), Schwartzian transform, `DimensionMismatch` on unequal lengths, ternary vs binary arity split. `decimal` used throughout. All five observables produce expected output via the real binary. |
| Test Quality | PASS | All 8 task behaviors are covered. Happy path, error path, and edge cases tested. `[Theory]` used for multi-case tables. Parser AST-shape facts added. Golden examples locked in TSV (6 entries). Integration tests exercise the real binary for all five observables + two error exits + `:help` check. Stability test present. Named-function paths tested for both `zipWith` (named 2-arg) and arity failures (named 1-arg). |

## Test Coverage
- Coverage: 94.8% (well above the 80% minimum)
- Missing coverage: None identified for the P3-011 scope

## Summary

The implementation is complete, correct, and all 2336 tests pass with 94.8% line coverage. The three findings from the first review were all fixed correctly. One new Low finding remains: the arity-mismatch hint text in `ApplyCallable` (line 819) says "map and filter pass one element at a time" but `sortBy` also uses this path and passes one element at a time — a user calling `sortBy` with a 2-param lambda sees a hint that doesn't mention `sortBy`. This is a cosmetic hint-text issue; fix it and the task is ready to verify.
