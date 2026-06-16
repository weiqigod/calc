# Verification Report: P1-012

**Task:** factorial, nCr, nPr with domain/overflow handling
**Verified by:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-012-factorial-ncr-npr
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 1022 tests (645 Core + 190 Integration + 119 Golden + 59 Repl + 9 IO), 0 failures |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | All 21 smoke checks clean |
| Coverage | 94.7% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "factorial 5"
120
EXIT:0

$ dotnet run --project src/Calc.Cli -- -e "nCr 10 3"
120
EXIT:0

$ dotnet run --project src/Calc.Cli -- -e "factorial -1"
Error[domain] at col 1: 'factorial' requires a non-negative integer, got -1
EXIT:3
```

Expected: `factorial 5` → `120` (exit 0), `nCr 10 3` → `120` (exit 0), `factorial -1` → `Error[domain]` + exit 3
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `factorial 5` → 120, `factorial 0` → 1 | `Run_Factorial_ProducesExpected` | PASS |
| 2 | `nCr 10 3` → 120, `nPr 10 3` → 720 | `Run_Combinatorics_ProducesExpected` | PASS |
| 3 | `factorial -1` → `Error[domain]` + exit 3 | `Run_Factorial_NegativeOne_MessageMatchesSpec`, `Cli_FactorialNegative_WritesDomainErrorExit3` | PASS |
| 4 | `factorial 3.5` → `Error[domain]` | `Run_Factorial_BadDomain_RaisesDomain` | PASS |
| 5 | `nCr 3 5` → 0, `nPr 3 5` → 0 (r > n convention) | `Run_Combinatorics_ProducesExpected` | PASS |
| 6 | `factorial 1000` → `Error[overflow]` | `Run_Factorial_TooLarge_RaisesOverflow`, `Cli_FactorialTooLarge_WritesOverflowErrorExit3` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 1022 tests, 0 failures | PASS |
| 2 | Observable output works as specified | All 3 observables match expected | PASS |
| 3 | Test coverage >= 80% | 94.7% coverage | PASS |
| 4 | No build warnings or analyzer errors | 0 warnings, 0 errors | PASS |
| 5 | Golden test for new spec examples | 119 golden examples (6 new for P1-012) | PASS |
| 6 | Integration test exercises real binary | `Cli_Combinatorics_*` tests in CliTests.cs | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Input validation | PASS |
| Naming conventions | PASS |
| Code organization | PASS |
| Test quality | PASS |

Branch A: Review verdict was PASS (see `management/reviews/P1-012-review.md`). Spot-checks confirmed: `CalcError` with correct `ErrorKind` at all error sites, XML doc comments on `Factorial`, `Ncr`, `Npr`, and tests exercise actual behavior.

## Commits

| Hash | Message |
|------|---------|
| 72ce097 | docs(review): add passing review for P1-012 |
| 557e64b | docs(review): add improvement report for P1-012 |
| 2807cd9 | test(functions): add missing unit tests for nCr overflow and ToNonNegativeInteger too-large branch |
| ddc79cd | docs(review): add review with findings for P1-012 |
| d881a38 | chore(task): mark P1-012 as review |
| ddd4804 | test(funcs): add integration + golden tests for P1-012 |
| bd768c2 | feat(funcs): implement factorial/nCr/nPr with domain/overflow handling (P1-012) |
| e38f1fa | test(funcs): add failing tests for factorial/nCr/nPr (P1-012) |
| 35c0de1 | chore(task): mark P1-012 as in_progress |
| 12e1662 | chore(task): mark P1-012 as planned |
| 85cf9a2 | docs(plan): add implementation plan for P1-012 |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modified — added `factorial`/`nCr`/`nPr` registry entries + `Factorial`, `Ncr`, `Npr`, `ToNonNegativeInteger`, `FromCountingResult`, `Render`, `OverflowFor` helpers |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modified — added factorial/nCr/nPr theory + fact tests + property tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — added `Cli_Combinatorics_*` integration tests |
| `docs/golden/examples.md` | modified — added P1-012 combinatorics examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated — 119 golden rows |
| `management/tasks/P1-012.yaml` | status updates through lifecycle |
| `management/plans/P1-012-plan.md` | added |
| `management/reviews/P1-012-review.md` | added |
| `management/plans/P1-012-improved.md` | added |

## Issues Found

None.

## Recommendation

PASS — ready for PR and merge.
