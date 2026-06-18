# Code Review: P3-011

**Task:** Higher-order: reduce, zipWith, sortBy
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-011-reduce-zipwith-sortby

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness / Error Message | `src/Calc.Core/Evaluation/Evaluator.cs` | 861 | `ApplyCallable`'s default-arm error says `"the first argument to map/filter must be a function or lambda"`, but P3-011 added `sortBy` as a third consumer of `ApplyCallable`. A user passing a non-function to `sortBy` sees a message naming the wrong functions. Confirmed: `sortBy 5 [3, 1, 4]` emits `Error[type]: the first argument to map/filter must be a function or lambda`. | Change the message to `"the first argument to map/filter/sortBy must be a function or lambda"` |
| 2 | Low | Naming / Test Name | `tests/Calc.Core.Tests/HigherOrderFunctionsTests.cs` | 24 | `Names_ContainsMapAndFilter` — the test name is stale; the `Names` set now contains five elements (`map`, `filter`, `reduce`, `zipWith`, `sortBy`). The test itself passes and its assertions are still valid, but the name is misleading to future readers. | Rename to `Names_ContainsAllHigherOrderBuiltins` and extend the assertions to also `Assert.Contains` the three new names. |
| 3 | Low | Comment / Code Organization | `src/Calc.Core/Evaluation/Evaluator.cs` | 486, 956 | Two stale inline comments say "Higher-order built-ins (map/filter)" — P3-011 registered three additional names. These are non-functional but degrade searchability and readability. | Line 486: update to `"(map, filter, reduce, zipWith, sortBy)"`. Line 956: update to `"higher-order names like map/filter/sortBy"`. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures raised as `CalcError` with correct `ErrorKind`, `SourceSpan`, and `hint`. `SortKeyComparer` guards the NaN-key path correctly. `InvalidOperationException` used only for impossible-state arms as intended. Finding #1 is the wrong *message* text, not the wrong error kind. |
| Input Validation | PASS | Empty vectors, null-guarded by type, non-vector arguments, arity mismatches, and unknown identifiers are all guarded. `reduce f init [] → init` (engineering §14.4) is correct. |
| Naming | PASS (with Low finding) | `PascalCase`/`camelCase` consistent. `EvalReduce`, `EvalZipWith`, `EvalSortBy`, `ApplyCallable2`, `SortKeyComparer` are clear, non-stuttering names. `Names_ContainsMapAndFilter` is stale (finding #2). |
| Code Organization | PASS | `Calc.Core` boundary is intact — zero I/O dependency added. Dependency direction unchanged. `SortKeyComparer` is a private nested class. LINQ `using` was already present. |
| Correctness | PASS (with Medium finding) | Logic is correct: left-fold, stable sort (LINQ `OrderBy`), Schwartzian transform, DimensionMismatch on unequal lengths, ternary vs binary arity split. Finding #1 is a wrong error *string*, not wrong behavior. `decimal` used throughout. |
| Test Quality | PASS | All 8 task behaviors are covered. Happy path + error path + edge cases tested. `[Theory]` used for the multi-case table. Parser AST-shape facts added. Golden examples locked in TSV. Integration tests exercise the real binary for all five observables + error exits. Stability test present. |

## Deviation Assessment: `reduce namedFn scalarInit [vec]` parsing ambiguity

The plan documents a deviation where `reduce add 0 [1,2,3,4]` (bare named function + scalar init) is parsed ambiguously: `App(App(reduce, App(add, 0)), [1,2,3,4])` — 2 args to reduce, not 3. All five task YAML observables use lambda syntax (`reduce (x y -> ...) …`) which is unambiguous. The task's behaviors list likewise uses lambda syntax for every example. The deviation was handled by replacing the named-function reduce test with a `zipWith add [v1] [v2]` test (named function + bracket args parses correctly). This is an acceptable documented limitation — the task's required behaviors are fully met by the lambda path.

## Test Coverage
- Coverage: 94.8% (well above the 80% minimum)
- Missing coverage: None identified for the P3-011 scope

## Summary

The implementation is correct and complete. All five task observables produce the right output, all eight behaviors are tested, coverage is 94.8%, and the CI gate passes cleanly. Three findings must be fixed: one Medium (wrong function names in `ApplyCallable`'s default error message — the user sees "map/filter" when they call `sortBy` with a non-function), and two Low (a stale test name and two stale inline comments). The Medium finding is user-visible and should be corrected before marking the task done.
