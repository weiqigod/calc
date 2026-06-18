# Improvement Report: P3-016

**Task:** NaN-skipping statistics (nansum/nanmean/nanmedian/nanstdev) and any/all
**Date:** 2026-06-18
**Review:** management/reviews/P3-016-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `nanmean [NaN,NaN]` error said `'mean' requires a non-empty vector`; `nanstdev [NaN,NaN]` said `'stdev' requires a non-empty vector`; `nanstdev [1, NaN]` said `'stdev' requires at least 2 elements`. Error names the base function, not the nan-variant the user called. | Parameterized `Mean`, `Median`, `Stdev` with an optional `fn` string parameter (defaulting to `"mean"`, `"median"`, `"stdev"`). `NanMean`/`NanMedian`/`NanStdev` pass their own name (`"nanmean"`, `"nanmedian"`, `"nanstdev"`) into the base. Error messages now correctly say `'nanmean' requires a non-empty vector`, etc. Registration lambdas updated so method group conversion still works. | ✓ tests pass |
| 2 | Medium | `nansum [true, NaN]` produced `Error[type]: this function expects a number, not a BooleanValue` with no function name. Error comes from `DomainOrType` inside `Sum`→`ToDecimal`. | Added a pre-check loop in `NanSum` that validates every non-NaN survivor is `IntegerValue or ScalarValue`, throwing `Error[type]: nansum expects numeric elements, not a boolean` (naming `nansum`) before delegating to `Sum`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2664 total: 1869 core + 304 golden + 409 integration + 73 repl + 9 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 95.2% (unchanged from pre-fix; new test code adds to both numerator and denominator) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 2e81b22 | fix(stats): nan-variant error messages now name the nan-function | #1, #2 |

## Summary

2/2 findings resolved. 0 deferred.

The root cause for finding #1 was that the nan-variants called the base functions without a way to override the hardcoded function name in error messages. The fix follows the existing `TrySampleVariance(v, fn, span, ...)` pattern already used in the codebase: parameterize with an optional `fn` name. The default value preserves all existing direct-call behavior and existing tests.

Finding #2 was caused by `DomainOrType` (a shared low-level helper) producing a nameless error. The surgical fix is a pre-check in `NanSum` that names the function explicitly before delegating.

New tests added:
- `NanStats_AllNaN_ErrorNamesNanVariant` — verifies `nanmean`/`nanmedian`/`nanstdev` all-NaN errors name the nan-variant
- `NanStdev_OneRealElement_ErrorNamesNanStdev` — verifies the Domain error (one real element) names `nanstdev`
- `NanSum_NonNumericSurvivor_ErrorNamesNanSum` — verifies the Type error for non-numeric survivors names `nansum`
