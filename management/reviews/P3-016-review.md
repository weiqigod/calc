# Code Review: P3-016

**Task:** NaN-skipping statistics (nansum/nanmean/nanmedian/nanstdev) and any/all
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-016-nansum-nanmean-nanmedian-nanstdev-any-all

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Error Handling | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 1996–2008 | Delegated error messages name the base function, not the nan-variant. `nanmean [NaN, NaN]` produces `'mean' requires a non-empty vector`; `nanstdev [NaN, NaN]` → `'stdev' requires a non-empty vector`; `nanstdev [1, NaN]` → `'stdev' requires at least 2 elements`. CLAUDE.md requires "Add context that says WHERE, not just WHAT" — a user who typed `nanmean` seeing an error about `mean` is confused. | Re-check the count of non-NaN elements before delegating and throw a context-correct `CalcError` naming the nan-variant. E.g. `if (filtered.Elements.Length == 0) throw new CalcError(ErrorKind.EmptyCollection, span, "'nanmean' requires at least one non-NaN element")`. Alternatively, catch and rethrow from `NanMean`/`NanMedian`/`NanStdev` with the correct caller name. |
| 2 | Medium | Error Handling | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 1990–1991 | `nansum [true, NaN]` produces `Error[type]: this function expects a number, not a BooleanValue` with no function name at all. This is inherited from `DomainOrType` inside `Sum`→`ToDecimal`. CLAUDE.md: error context must say WHERE (which function). | Guard non-numeric survivors in `NanSum` before delegating to `Sum`, or wrap the delegation in a try/catch that enriches the error with `"nansum"`. At minimum, the error should say which function the user called. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | Two error paths (all-NaN delegation and non-numeric survivor after FilterNaN) produce error messages naming the wrong function. ErrorKinds are correct. |
| Input Validation | PASS | Non-vector inputs rejected at the outer `RequireVector` with correct function name. Matrix inputs rejected. Empty vector handled correctly. |
| Naming | PASS | PascalCase methods, private static throughout. No stuttering. XML doc comments on all new methods. |
| Code Organization | PASS | Pure `Calc.Core` additions. No I/O or console dependencies. Dependency flow respected. |
| Correctness | PASS | All-NaN policy asymmetry (nansum→0 vs nanmean/nanmedian/nanstdev→EmptyCollection) is correct and intentional — delegation faithfully inherits base function semantics. any/all empty identities correct. No short-circuit type validation correct. FilterNaN preserves element types. |
| Test Quality | PASS | All task behaviors covered. Edge cases: empty, all-NaN, one-real-element (nanstdev), non-boolean element, non-vector, matrix all tested. Golden corpus regenerated. Integration test exercises real binary. |

## Test Coverage
- Coverage: 95.2% (well above 80% minimum)
- Missing coverage: None of the new behaviors lack tests; the two findings above affect error message quality, not missing coverage.

## Summary

The implementation is functionally correct — all six new functions produce the right values, the all-NaN policy asymmetry is well-reasoned and encoded in both tests and documentation, and the test suite is thorough. The two findings are both Medium-severity error-message attribution issues: when a nan-variant delegates to its base function after filtering, any error thrown by the base function names the base function (`'mean'`, `'stdev'`) rather than the nan-variant the user typed. This violates the project's "error context must say WHERE" standard. No correctness bugs were found.
