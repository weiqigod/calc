# Verification Report: P3-011

**Task:** Higher-order: reduce, zipWith, sortBy
**Verified by:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-011-reduce-zipwith-sortby
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 2336 tests (1640 core, 252 golden, 362 integration, 73 repl, 9 IO), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean, 22 scenarios |
| Coverage | 94.8% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "reduce (x y -> x + y) 0 [1, 2, 3, 4]"
10

$ dotnet run --project src/Calc.Cli -- -e "reduce (x y -> x * y) 1 [1, 2, 3, 4]"
24

$ dotnet run --project src/Calc.Cli -- -e "zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]"
[5, 7, 9]

$ dotnet run --project src/Calc.Cli -- -e "sortBy (_ * -1) [3, 1, 4]"
[4, 3, 1]

$ dotnet run --project src/Calc.Cli -- -e "reduce (x y -> x + y) 0 []"
0
```

Expected: 10, 24, [5, 7, 9], [4, 3, 1], 0
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | reduce (x y -> x + y) 0 [1, 2, 3, 4] yields 10 | `Evaluate_HigherOrderReduceZipSort_ProducesExpected` | PASS |
| 2 | reduce (x y -> x * y) 1 [1, 2, 3, 4] yields 24 | `Evaluate_HigherOrderReduceZipSort_ProducesExpected` | PASS |
| 3 | reduce (acc x -> acc + x^2) 0 [1, 2, 3] yields 14 | `Evaluate_HigherOrderReduceZipSort_ProducesExpected` | PASS |
| 4 | reduce f init [] → init (empty collection) | `Evaluate_HigherOrderReduceZipSort_ProducesExpected` | PASS |
| 5 | zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6] → [5, 7, 9] | `Evaluate_HigherOrderReduceZipSort_ProducesExpected` | PASS |
| 6 | zipWith unequal lengths → CalcError DimensionMismatch | `Evaluate_ZipWithUnequalLengths_RaisesDimensionMismatch` | PASS |
| 7 | sortBy (_ * -1) [3, 1, 4] → [4, 3, 1] | `Evaluate_HigherOrderReduceZipSort_ProducesExpected` | PASS |
| 8 | reduce (x -> x) 0 [1,2,3] (arity-1) → CalcError Arity | `Evaluate_ReduceArityOneLambda_RaisesArity` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 2336 tests, 0 fail | PASS |
| 2 | Observable output works as specified | All 5 observables match | PASS |
| 3 | Test coverage >= 80% | 94.8% (Calc.Core line rate) | PASS |
| 4 | No build warnings or analyzer errors | Clean build, 0 warnings | PASS |
| 5 | `:help` text lists reduce/zipWith/sortBy | ReplCommands.cs and Program.cs updated; CLI integration test `Cli_Help_AdvertisesReduceZipSort` passes | PASS |
| 6 | Golden test added for spec §7/§16 reduce/zipWith/sortBy examples | 6 golden examples in `docs/golden/examples.md`; 247 total in TSV | PASS |
| 7 | Integration test exercises the real binary | `Cli_ReduceZipSort_PrintsResultExit0` covers all 5 observables + 2 error exits | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Naming conventions | PASS |
| Code organization | PASS |
| Test quality | PASS |

Branch A: Review PASS trusted (iteration 4, post-improve). Spot-check confirmed:
- `EvalZipWith` raises `CalcError(ErrorKind.DimensionMismatch, …)` with hint
- `ApplyCallable2` has XML doc comment; `EvalReduce`/`EvalZipWith`/`EvalSortBy` are well-named private members
- `Evaluate_ZipWithUnequalLengths_RaisesDimensionMismatch` tests exactly what it claims

## Commits

| Hash | Message |
|------|---------|
| 364b7cb | docs(review): add passing review for P3-011 |
| 36bb477 | docs(review): update improvement report for P3-011 iteration 3 |
| fe1b958 | fix(help): update higher-order section headings to list all five builtins |
| 6596616 | docs(review): add review with findings for P3-011 |
| 0ed8dbf | docs(review): update improvement report for P3-011 (iteration 2) |
| 3c18548 | fix(eval): update ApplyCallable hint to include sortBy |
| 3055a57 | docs(review): add review with findings for P3-011 (iteration 2) |
| 000936f | docs(review): add improvement report for P3-011 |
| 23fb8cc | fix(eval): correct stale error message and comments for P3-011 review |
| fb0d2cc | docs(review): add review with findings for P3-011 |
| 080d20c | chore(task): mark P3-011 as review |
| 221b403 | docs(changelog): add P3-011 reduce/zipWith/sortBy entry |
| 497f2a3 | test(cli): add integration tests for reduce/zipWith/sortBy (P3-011) |
| 6d203c7 | test(golden): add golden examples and error cases for reduce/zipWith/sortBy |
| 74ff965 | feat(repl): add reduce/zipWith/sortBy to help text |
| 405c7d8 | feat(eval): implement reduce, zipWith, sortBy higher-order built-ins |
| 6c2976a | test(eval): add failing tests for reduce/zipWith/sortBy higher-order built-ins |
| 51ac36b | test(parser): add AST-shape tests for reduce/zipWith/sortBy (P3-011) |
| 27aa9e8 | feat(funcs): register reduce, zipWith, sortBy as higher-order built-ins |
| ece277b | test(funcs): add failing tests for reduce/zipWith/sortBy as higher-order |
| 70b9f16 | chore(task): mark P3-011 as in_progress |
| 453e875 | chore(task): mark P3-011 as planned |
| abec845 | docs(plan): add implementation plan for P3-011 |

## Files Changed

| File | Action | Lines +/- |
|------|--------|-----------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified | +210/-1 |
| `src/Calc.Core/Functions/HigherOrderFunctions.cs` | modified | +6/-1 |
| `src/Calc.Cli/Program.cs` | modified | +12/-1 |
| `src/Calc.Repl/ReplCommands.cs` | modified | +10/-1 |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified | +87 |
| `tests/Calc.Core.Tests/HigherOrderFunctionsTests.cs` | modified | +9/-1 |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified | +35 |
| `tests/Calc.Golden.Tests/ReduceZipWithGoldenTests.cs` | created | +23 |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified | +6 |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | +44 |
| `docs/golden/examples.md` | modified | +13 |
| `CHANGELOG.md` | modified | +1 |
| `management/backlog.yaml` | modified | +4/-1 |
| `management/plans/P3-011-plan.md` | created | +657 |
| `management/plans/P3-011-improved.md` | created | +61 |
| `management/reviews/P3-011-review.md` | created | +63 |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
