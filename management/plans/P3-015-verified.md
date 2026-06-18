# Verification Report: P3-015

**Task:** Statistics: median, variance, stdev
**Verified by:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-015-statistics-median-variance-stdev
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 2611 tests (1831 Core + 403 Integration + 295 Golden + 73 Repl + 9 IO), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean (22/22 ok) |
| Coverage | 95.2% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "median [1, 2, 3, 4, 5]"
3

$ dotnet run --project src/Calc.Cli -- -e "variance [1, 2, 3, 4, 5]"
2.5

$ dotnet run --project src/Calc.Cli -- -e "stdev [1, 2, 3, 4, 5]"
1.58113883008

$ dotnet run --project src/Calc.Cli -- -e "median [1, 2, 3, 4]"
2.5
```

Expected: 3, 2.5, 1.58113883008 (approx 1.58), 2.5
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `median [1,2,3,4,5]` (odd) → `3` | `Median_Vector` [InlineData] | PASS |
| 2 | `median [1,2,3,4]` (even) → `2.5` | `Median_Vector` [InlineData] | PASS |
| 3 | `variance [1,2,3,4,5]` → `2.5` (sample, n-1) | `Variance_Sample` [InlineData] | PASS |
| 4 | `stdev [1,2,3,4,5]` → `1.58113883008` | `Stdev_IsSqrtOfSampleVariance` | PASS |
| 5 | `median []`/`variance []`/`stdev []` → EmptyCollection | `Stats2_Empty_RaisesEmptyCollection` | PASS |
| 6 | `median [3,1,2]` → `2` (sorts copy) | `Median_Vector` [InlineData] | PASS |
| 7 | `stdev [1,NaN,3]` → NaN (propagates) | `Stats2_WithNaN_PropagatesNaN` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 27 targeted tests pass | PASS |
| 2 | Observable output works as specified | All 4 observables match | PASS |
| 3 | Test coverage >= 80% | 95.2% | PASS |
| 4 | No build warnings or analyzer errors | `Build succeeded. 0 Warning(s), 0 Error(s)` | PASS |
| 5 | `:help` text lists median/variance/stdev | Integration test `Cli_Help_AdvertisesStatistics` extended; help block updated in `Program.cs` | PASS |
| 6 | Golden test added for spec §7 examples | 8 golden examples in `docs/golden/examples.md`; 295 golden tests pass | PASS |
| 7 | Integration test exercises real binary | `Cli_Statistics2_PrintsResultExit0` (4 cases) + `Cli_Stats2Empty_WritesEmptyCollectionExit3` (3 cases) | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling (`CalcError` + `ErrorKind`) | PASS |
| Input validation ordering (empty → NaN → Domain → compute) | PASS |
| Naming conventions (PascalCase/camelCase/XML docs) | PASS |
| Code organization (Calc.Core, no I/O) | PASS |
| Test quality (Theory/Fact/Property/Integration/Golden) | PASS |

Branch A: Review PASS (2026-06-18) trusted; spot-check confirmed CalcError with ErrorKind.EmptyCollection and ErrorKind.Domain at correct sites, XML doc comments on all four new methods.

## Commits

| Hash | Message |
|------|---------|
| daf1461 | docs(review): add passing review for P3-015 |
| d945a2c | chore(task): mark P3-015 as review |
| d64efe2 | test(cli): add integration tests for median/variance/stdev (P3-015) |
| 2338b55 | test(golden): add P3-015 golden examples for median/variance/stdev |
| 20dc1b5 | feat(cli): extend Statistics help block with median/variance/stdev (P3-015) |
| f248822 | feat(funcs): implement median, variance, stdev built-ins (P3-015) |
| 1df9e34 | test(funcs): add failing tests for median/variance/stdev (P3-015) |
| 07ed8d2 | chore(task): mark P3-015 as in_progress |
| 7a437ca | chore(task): mark P3-015 as planned |
| 3eab273 | docs(plan): add implementation plan for P3-015 |

## Files Changed

| File | Action | Lines +/- |
|------|--------|-----------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modified | +119 |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modified | +116 |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | +29/-1 |
| `docs/golden/examples.md` | modified | +17 |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated | +54/-25 |
| `src/Calc.Cli/Program.cs` | modified | +2 |
| `management/backlog.yaml` | modified | task status |
| `management/plans/P3-015-plan.md` | added | +465 |
| `management/reviews/P3-015-review.md` | added | +45 |

## Issues Found
None

## Recommendation
PASS — ready for PR and merge
