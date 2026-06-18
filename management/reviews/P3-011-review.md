# Code Review: P3-011

**Task:** Higher-order: reduce, zipWith, sortBy
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-011-reduce-zipwith-sortby
**Iteration:** 3 (post-improve, iteration 2)

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Stale Help Text | `src/Calc.Repl/ReplCommands.cs` | 159 | The introductory sentence of the higher-order block reads `"Higher-order functions: map and filter take a lambda (x -> ...)..."` — this is the heading sentence users read first, but it names only `map` and `filter`. The section actually covers five higher-order functions (`map`, `filter`, `reduce`, `zipWith`, `sortBy`). `reduce`, `zipWith`, and `sortBy` appear only in subsequent sub-sentences. This is the same stale-text category fixed in iterations 1 and 2. | Update the intro sentence to name all five (or use a neutral umbrella phrase, e.g. `"Higher-order functions (map, filter, reduce, zipWith, sortBy) take a lambda (x -> ...)..."`). |
| 2 | Low | Stale Help Text | `src/Calc.Cli/Program.cs` | 205 | Same issue: `"Higher-order: map and filter apply a function to a collection. The function may be a lambda..."` is the introductory sentence for the higher-order section in the CLI `--help` output. Three paragraphs for `reduce`, `zipWith`, and `sortBy` follow, but the section header only advertises `map` and `filter`. | Update the opening sentence to cover all five higher-order built-ins. |

## Previously Reported Findings — Resolved

All four findings from iterations 1 and 2 were correctly fixed and verified:

| # | Iter | Finding | Fix Verified |
|---|------|---------|-------------|
| 1 | 1 | Medium — `ApplyCallable` default-arm said "map/filter" when `sortBy` was also a consumer | Fixed at Evaluator.cs line 861: now `"the first argument to map/filter/sortBy must be a function or lambda"` |
| 2 | 1 | Low — Test `Names_ContainsMapAndFilter` stale name and assertions | Fixed: renamed `Names_ContainsAllHigherOrderBuiltins`, three new `Assert.Contains` calls added |
| 3 | 1 | Low — Two inline comments in Evaluator.cs listing only "map/filter" | Fixed: both updated to list all five names `map/filter/reduce/zipWith/sortBy` |
| 4 | 2 | Low — `ApplyCallable` arity-mismatch hint said "map and filter pass one element" | Fixed at line 819: now `"map, filter, and sortBy pass one element at a time; use a single-parameter lambda"` |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures raised as `CalcError` with correct `ErrorKind`, `SourceSpan`, and `hint`. `SortKeyComparer` guards the NaN-key path correctly with `CalcError(ErrorKind.Domain, …)`. `InvalidOperationException` used only for impossible-state switch arms. |
| Input Validation | PASS | Empty vectors, non-vector arguments, arity mismatches, and unknown identifiers are all guarded. `reduce f init [] → init` (engineering §14.4) correct. Null guarded by type system (non-nullable). |
| Naming | PASS | `PascalCase`/`camelCase` consistent throughout. `EvalReduce`, `EvalZipWith`, `EvalSortBy`, `ApplyCallable2`, `SortKeyComparer` are clear, non-stuttering names. XML doc comments present. |
| Code Organization | PASS | `Calc.Core` boundary intact — zero I/O dependency added. Dependency direction unchanged. `SortKeyComparer` is a private nested class inside `Evaluator`. All new public surface confined to `HigherOrderFunctions.cs` additions. |
| Correctness | PASS | Logic is correct: left-fold, stable sort (LINQ `OrderBy`), Schwartzian transform (keys computed once), `DimensionMismatch` on unequal lengths, ternary vs binary arity split. `decimal` used throughout. All five task observables produce expected output. |
| Test Quality | PASS | All 8 task behaviors are covered. Happy path, error path, and edge cases tested. `[Theory]` used for multi-case tables. Parser AST-shape facts added for all three new functions. 6 golden examples locked in TSV. Integration tests exercise the real binary for all five observables, two error exits, and `--help`. Stability test present. Named-function paths tested for both `zipWith` (named 2-arg success) and arity failures. |

## Test Coverage
- Coverage: 94.8% (well above the 80% minimum)
- Missing coverage: None identified for the P3-011 scope

## Summary

The implementation is functionally complete, correct, and all 2336 tests pass with 94.8% coverage. The four findings from the first two review iterations were all fixed correctly. Two Low-severity stale-text instances remain: the introductory sentence in both `ReplCommands.cs` (line 159) and `Program.cs` (line 205) introduces the higher-order section as being about "map and filter" only, while the section actually documents all five higher-order built-ins. This is the same stale-text category caught in the previous two iterations but in the section opening sentence rather than inline comments or error hints. Fix these two sentences and the task is ready to verify.
