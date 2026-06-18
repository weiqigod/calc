# Code Review: P3-015

**Task:** Statistics: median, variance, stdev
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-015-statistics-median-variance-stdev

## Verdict: PASS

## Findings

No findings. Code meets all standards.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with correct `ErrorKind` throughout: `EmptyCollection` for empty vector, `Domain` for n=1 sample variance, `Type` via `RequireVector`/`ToDecimal`. All have `SourceSpan` and contextual messages. The `Domain` error includes a `hint` explaining n-1=0. No bare exceptions for expected failures. |
| Input Validation | PASS | Validation ordering in `TrySampleVariance`: empty → NaN → single-element-Domain → compute. `variance []` → EmptyCollection, `variance [NaN]` → NaN (not Domain), `variance [5]` → Domain. Identical ordering in `Median`. Non-vector and non-numeric inputs rejected with `Type`. |
| Naming | PASS | `PascalCase` for all methods (`Median`, `Variance`, `Stdev`, `TrySampleVariance`). `camelCase` locals (`mean`, `sumSq`, `sorted`, `n`). XML doc comments on all four new private methods. No stuttering. |
| Code Organization | PASS | All code in `Calc.Core/Functions/BuiltinFunctions.cs` — zero I/O, console, or filesystem usage. Uses existing helpers (`RequireVector`, `ContainsNaN`, `ToDecimal`, `FromDecimal`). `TrySampleVariance` shared helper eliminates duplication between `Variance` and `Stdev`. |
| Correctness | PASS | Sample variance (n-1) verified: `variance [1,2,3,4,5]` = 2.5 ✓. Unsorted median sorts a copy: `median [3,1,2]` = 2 ✓. Even-count median averages two middle elements: `median [1,2,3,4]` = 2.5 ✓. Odd-count median preserves integer type (no `.0` suffix). NaN short-circuits before OrderBy (correct — ordering NaN is undefined). `stdev = sqrt(variance)` via `Math.Sqrt(double)` then cast back to decimal, matching `Norm` precedent; golden-locked at `1.58113883008`. |
| Test Quality | PASS | Theory-driven unit tests for happy paths, error paths, and edge cases. `[Property]` tests for stdev=sqrt(variance), variance≥0, and median order-independence. Integration tests cover median odd/even, variance, stdev, and empty-collection exit-3 for all three functions. Golden tests lock actual output. `EveryBuiltin_HasInfoMetadata` (pre-existing) now also covers the three new names. All 7 task YAML behaviors have test coverage. |

## Test Coverage
- Coverage: 95.2% (min 80%)
- Missing coverage: none in new code paths — all branches (empty, NaN, n=1, odd-count, even-count, type error) are exercised

## Correctness Spot-Checks (run against real binary)

| Expression | Expected | Actual | Result |
|-----------|----------|--------|--------|
| `median [1, 2, 3, 4, 5]` | `3` | `3` | ✓ |
| `median [1, 2, 3, 4]` | `2.5` | `2.5` | ✓ |
| `median [3, 1, 2]` | `2` | `2` | ✓ |
| `median [4, 2, 1, 3]` | `2.5` | `2.5` | ✓ |
| `variance [1, 2, 3, 4, 5]` | `2.5` | `2.5` | ✓ |
| `stdev [1, 2, 3, 4, 5]` | `1.58113883008` | `1.58113883008` | ✓ |
| `variance [NaN]` | `NaN` | `NaN` | ✓ (NaN wins over Domain) |
| `variance [5]` | Domain error | `Error[domain]` | ✓ |
| `median []` | EmptyCollection | `Error[empty-collection]` | ✓ |

## Summary

The implementation is a clean, additive vertical slice that follows every established pattern from P3-014. The `TrySampleVariance` shared helper is a well-designed abstraction that structurally guarantees stdev = sqrt(variance). All validation-ordering decisions (empty → NaN → single-element-Domain → compute) are correct and tested. All seven task behaviors have test coverage. CI passes at 95.2%.
