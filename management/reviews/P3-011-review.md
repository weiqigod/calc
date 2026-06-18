# Code Review: P3-011

**Task:** Higher-order: reduce, zipWith, sortBy
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-011-reduce-zipwith-sortby
**Iteration:** 4 (post-improve, iteration 3)

## Verdict: PASS

## Findings

No findings. All issues from prior iterations are confirmed resolved.

## Previously Reported Findings — All Resolved

| # | Iter | Finding | Fix Verified |
|---|------|---------|-------------|
| 1 | 1 | Medium — `ApplyCallable` default-arm said "map/filter" when `sortBy` was also a consumer | Fixed at Evaluator.cs line 861: now `"the first argument to map/filter/sortBy must be a function or lambda"` |
| 2 | 1 | Low — Test `Names_ContainsMapAndFilter` stale name and assertions | Fixed: renamed `Names_ContainsAllHigherOrderBuiltins`, three new `Assert.Contains` calls added |
| 3 | 1 | Low — Two inline comments in Evaluator.cs listing only "map/filter" | Fixed: both updated to list all five names `map/filter/reduce/zipWith/sortBy` |
| 4 | 2 | Low — `ApplyCallable` arity-mismatch hint said "map and filter pass one element" | Fixed at line 819: now `"map, filter, and sortBy pass one element at a time; use a single-parameter lambda"` |
| 5 | 3 | Low — `ReplCommands.cs` line 159 intro sentence named only "map and filter" | Fixed: now reads `"Higher-order functions (map, filter, reduce, zipWith, sortBy) take a lambda (x -> ...)..."` |
| 6 | 3 | Low — `Program.cs` line 205 intro sentence named only "map and filter" | Fixed: now reads `"Higher-order: map, filter, reduce, zipWith, and sortBy apply a function to a collection."` |

## Verification of Key Items (iteration 4 focus)

### Help-text sentences (the iteration 3 FAIL trigger)

- `ReplCommands.cs` line 159: `"Higher-order functions (map, filter, reduce, zipWith, sortBy) take a lambda (x -> ...)..."` — all five functions named. **PASS**
- `Program.cs` line 205: `"Higher-order: map, filter, reduce, zipWith, and sortBy apply a function to a collection."` — all five functions named. **PASS**

### Stale "map and filter" / "map/filter" enumeration check

Repo-wide grep of C# source for "map and filter", "map/filter", "map, filter" confirmed:
- All occurrences in `Evaluator.cs` correctly list the binary subset (`map/filter/sortBy`) where the context is the binary-vs-ternary dispatch distinction — accurate, not stale.
- `HigherOrderFunctions.cs` XML doc lists all five.
- `Parser.cs` has a stale `"(map/filter)"` comment at line 675 in `HeadIsHigherOrder` — but `Parser.cs` is NOT in the P3-011 changed file set; this is pre-existing P3-010 scope and was explicitly confirmed as out-of-scope in the pipeline instructions.
- No stale enumerations in P3-011-changed files. **PASS**

### Golden corpus

- `docs/golden/examples.md` contains 6 `#=>` assertions for P3-011 (reduce ×4, zipWith ×1, sortBy ×1).
- `scripts/gen-golden.py --check` reports `fresh — 247 golden example(s)`. **PASS**

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures raised as `CalcError` with correct `ErrorKind`, `SourceSpan`, and `hint`. `SortKeyComparer` guards the NaN-key path with `CalcError(ErrorKind.Domain, …)`. `InvalidOperationException` used only for impossible-state switch arms. |
| Input Validation | PASS | Empty vectors, non-vector arguments, arity mismatches, and unknown identifiers all guarded. `reduce f init [] → init` (engineering §14.4) correct. Null guarded by type system (non-nullable). |
| Naming | PASS | `PascalCase`/`camelCase` consistent throughout. `EvalReduce`, `EvalZipWith`, `EvalSortBy`, `ApplyCallable2`, `SortKeyComparer` are clear, non-stuttering names. XML doc comments present on all public types and members. |
| Code Organization | PASS | `Calc.Core` boundary intact — zero I/O dependency added. Dependency direction unchanged. `SortKeyComparer` is a private nested class inside `Evaluator`. All new public surface confined to `HigherOrderFunctions.cs` additions. |
| Correctness | PASS | Left-fold logic correct. Stable sort via LINQ `OrderBy`. Schwartzian transform (keys computed exactly once). `DimensionMismatch` on unequal lengths. Ternary vs binary arity split correct. `decimal` used throughout. All five task observables produce expected output. |
| Test Quality | PASS | All 8 task behaviors covered. Happy path, error path, and edge cases tested. `[Theory]` used for multi-case tables. Parser AST-shape facts added for all three new functions. 6 golden examples locked in TSV. Integration tests exercise the real binary for all five observables, two error exits, and `--help`. Stability test present. Named-function paths tested. |

## Test Coverage
- Coverage: 94.8% (minimum 80%)
- Missing coverage: None identified for P3-011 scope

## Summary

The implementation is functionally complete, correct, and fully consistent with the task spec. All 2336 tests pass with 94.8% coverage. The six findings from the three prior review iterations were all resolved correctly: the two iteration-3 findings (help-text intro sentences in `ReplCommands.cs` and `Program.cs`) are confirmed fixed — both sentences now enumerate all five higher-order built-ins. No stale enumerations remain in any P3-011-changed source file. The code is ready for `/verify`.
