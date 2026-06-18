# Code Review: P3-016

**Task:** NaN-skipping statistics (nansum/nanmean/nanmedian/nanstdev) and any/all
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-016-nansum-nanmean-nanmedian-nanstdev-any-all
**Iteration:** 2 (post-improve)

## Verdict: PASS

## Findings

No findings. The two Medium issues from iteration 1 are fully resolved.

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|

*(No findings.)*

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All error messages now correctly name the nan-variant function the user called. `nanmean [NaN, NaN]` → `'nanmean' requires a non-empty vector`; `nanstdev [NaN, NaN]` → `'nanstdev' requires a non-empty vector`; `nanstdev [1, NaN]` → `'nanstdev' requires at least 2 elements`. `nansum [true, NaN]` → `nansum expects numeric elements, not a boolean`. Plain `mean`/`median`/`stdev` error messages are unaffected by the parameterization (default parameter values preserve the original behaviour). |
| Input Validation | PASS | Non-vector inputs rejected with correct function name and hint. Matrix inputs rejected. Empty vector handled correctly. All-NaN edge cases verified. |
| Naming | PASS | PascalCase methods, private static throughout. No stuttering. XML doc comments on all new public/private methods and `FilterNaN`. |
| Code Organization | PASS | Pure `Calc.Core` additions only. No I/O or console dependencies. Dependency flow respected. `Calc.Core` boundary intact. |
| Correctness | PASS | All-NaN policy asymmetry intentional and correct: `nansum [NaN,NaN]`→`0` (additive identity); `nanmean/nanmedian/nanstdev` all-NaN → `EmptyCollection`. `any`/`all` empty identities correct (false/true). No short-circuit type validation correct (`any [true, 1]`→Type). `FilterNaN` preserves element types (float nature of `nansum [1.5, NaN, 2.5]`→`4.0` preserved). `BoolAggregate` visits all elements before returning. |
| Test Quality | PASS | All 8 task YAML behaviors covered. New tests from improve phase: `NanStats_AllNaN_ErrorNamesNanVariant` (verifies error message names the nan-variant for all three); `NanStdev_OneRealElement_ErrorNamesNanStdev` (domain error names nanstdev); `NanSum_NonNumericSurvivor_ErrorNamesNanSum` (type error names nansum). Golden corpus regenerated; all 9 golden examples present and correct. Integration test exercises real binary with exit-code assertion. |

## Verification of Resolved Findings

### Finding #1 (iteration 1): Delegated error messages named the base function

**Fixed via:** `Mean(CalcValue, SourceSpan, string fn = "mean")`, `Median(...)`, `Stdev(...)` — optional `fn` parameter added. `NanMean`/`NanMedian`/`NanStdev` pass their own name at the call site.

**Confirmed live:**
- `nanmean [NaN, NaN]` → `Error[empty-collection]: 'nanmean' requires a non-empty vector` ✓
- `nanmedian [NaN, NaN]` → `Error[empty-collection]: 'nanmedian' requires a non-empty vector` ✓
- `nanstdev [NaN, NaN]` → `Error[empty-collection]: 'nanstdev' requires a non-empty vector` ✓
- `nanstdev [1, NaN]` → `Error[domain]: 'nanstdev' requires at least 2 elements for sample variance` ✓

**Plain functions unaffected:**
- `mean []` → `Error[empty-collection]: 'mean' requires a non-empty vector` ✓
- `median []` → `Error[empty-collection]: 'median' requires a non-empty vector` ✓
- `stdev []` → `Error[empty-collection]: 'stdev' requires a non-empty vector` ✓
- `stdev [1]` → `Error[domain]: 'stdev' requires at least 2 elements for sample variance` ✓

### Finding #2 (iteration 1): nansum non-numeric survivor error had no function name

**Fixed via:** pre-check loop in `NanSum` validates every non-NaN survivor is `IntegerValue or ScalarValue`, throwing `CalcError(ErrorKind.Type, span, $"nansum expects numeric elements, not a {TypeName.Of(e)}")` before delegating to `Sum`.

**Confirmed live:**
- `nansum [true, NaN]` → `Error[type]: nansum expects numeric elements, not a boolean` ✓

## Test Coverage
- Coverage: 95.2% (well above 80% minimum)
- Missing coverage: None. All new behaviors, error paths, and edge cases are exercised by unit + integration + golden tests.

## Summary

The improve phase cleanly resolved both iteration-1 findings. The parameterization of `Mean`, `Median`, and `Stdev` with an optional function-name parameter follows the existing `TrySampleVariance` pattern already in the codebase — it is minimal, non-breaking, and structurally sound. The `NanSum` pre-check is surgical and correctly names the calling function. All 8 task YAML behaviors produce the correct output and correct error kinds. The implementation is correct, well-tested, and spec-compliant.
