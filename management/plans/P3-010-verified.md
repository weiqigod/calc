# Verification Report: P3-010

**Task:** Higher-order: map and filter (lambda + named function + underscore)
**Verified by:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-010-map-filter
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` (Core) | PASS | 1489 tests, 195 ms |
| `dotnet test` (Golden) | PASS | 220 tests, 76 ms |
| `dotnet test` (Integration) | PASS | 326 tests, 17 s |
| `dotnet test` (Repl) | PASS | 73 tests, 70 ms |
| `dotnet test` (IO) | PASS | 9 tests, 59 ms |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean |
| Coverage | 94.9% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "map (x -> x * 2) [1, 2, 3]"
[2, 4, 6]

$ dotnet run --project src/Calc.Cli -- -e "map (_ * 2) [1, 2, 3]"
[2, 4, 6]

$ dotnet run --project src/Calc.Cli -- -e "let double x = x * 2; map double [1, 2, 3]"
[2, 4, 6]

$ dotnet run --project src/Calc.Cli -- -e "filter (_ > 0) [-2, -1, 0, 1, 2]"
[1, 2]

$ dotnet run --project src/Calc.Cli -- -e "filter (_ > 100) [1, 2, 3]"
[]
```

Expected: all five outputs match task YAML observable specification
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | map (x -> x * 2) [1,2,3] → [2,4,6] (arrow lambda) | `Evaluate_Map*` theory cases | PASS |
| 2 | map (_ * 2) [1,2,3] → [2,4,6] (underscore shorthand) | `Evaluate_Map*` theory cases | PASS |
| 3 | let double x = x * 2; map double [1,2,3] → [2,4,6] (named function) | `Evaluate_MapNamedFunction_ProducesExpected` | PASS |
| 4 | filter (_ > 0) [-2,-1,0,1,2] → [1,2] | `Evaluate_Filter*` theory cases | PASS |
| 5 | filter (_ > 100) [1,2,3] → [] (empty result) | `Evaluate_Filter*` theory cases + integration | PASS |
| 6 | map (_ * 2) [1,2;3,4] → [2,4;6,8] (matrix element-wise) | `Evaluate_Map*` matrix theory cases | PASS |
| 7 | filter (_ + 1) [1,2,3] → CalcError(ErrorKind.Type) | `Evaluate_Filter*` non-boolean predicate | PASS |
| 8 | map (x y -> x + y) [1,2,3] → CalcError(ErrorKind.Arity) | `Evaluate_MapArityTwoLambda_RaisesArity` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 1489 core + 326 integration tests, 0 fail | PASS |
| 2 | Observable output works as specified | 5/5 commands matched expected output | PASS |
| 3 | Test coverage >= 80% | CI reported 94.9% line coverage | PASS |
| 4 | No build warnings or analyzer errors | Build: 0 Warning(s), 0 Error(s) | PASS |
| 5 | `:help` text lists map and filter | `--help` and `:help` updated in `Program.cs` / `ReplCommands.cs` | PASS |
| 6 | Golden test added for spec §7 map/filter examples | 6 rows added to `tests/Calc.Golden.Tests/golden-examples.tsv` | PASS |
| 7 | Integration test exercises the real binary | `Calc.Integration.Tests/CliTests.cs` covers happy paths + error exits | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Input validation | PASS |
| Naming conventions | PASS |
| Code organization | PASS |
| Test quality | PASS |

Branch A: Review PASS trusted (verdict from `management/reviews/P3-010-review.md`), spot-check clean:
- Error sites: `CalcError(ErrorKind.Type, ...)` and `CalcError(ErrorKind.Arity, ...)` with `hint:` in `Evaluator.cs` lines 652–655, 666–669, 678–681, 706–711, 716–720
- XML docs: All public members of `HigherOrderFunctions.cs` have `///` comments
- Test quality: `Evaluate_MapNamedFunctionRaising_WrapsWithCallFrame` tests `CallFrame` wrapping, not just absence of exception

## Commits

| Hash | Message |
|------|---------|
| 3d8d0e8 | docs(review): add passing review for P3-010 |
| 013ffc8 | docs(review): add improvement report for P3-010 (iteration 2) |
| 94f2c5e | test(evaluation): cover uncovered ApplyCallable paths and arity guard (P3-010) |
| 174a67a | fix(evaluation): warn when shadowing map/filter (spec §1578) |
| 944e247 | docs(review): add review with findings for P3-010 |
| 36ad6c8 | docs(review): add improvement report for P3-010 |
| a603beb | test(eval): add missing coverage for P3-010 review findings |
| 5d21696 | fix(eval): correct error handling in ApplyCallable for P3-010 |
| 1c83c18 | docs(review): add review with findings for P3-010 |
| beaf306 | chore(task): mark P3-010 as review |
| 4983812 | refactor(eval): fix whitespace formatting in Evaluator |
| 0be9a79 | test(golden): add map/filter golden examples and integration tests (P3-010) |
| bd9889d | feat(cli): add map/filter to --help and :help text |
| 5c358f1 | feat(eval): implement map/filter higher-order built-ins (P3-010) |
| 88cfb54 | test(eval): add failing tests for map/filter higher-order evaluation |
| 3f5b5ad | feat(parser): extend CanStartArgument to accept bracket arg for higher-order heads |
| b6598df | test(parser): add failing tests for map/filter bracket argument parsing |
| 728e47d | feat(funcs): implement HigherOrderFunctions name set (map, filter) |
| a6e4800 | test(funcs): add failing tests for HigherOrderFunctions name set |
| 4224de0 | chore(task): mark P3-010 as in_progress |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Functions/HigherOrderFunctions.cs` | added |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified |
| `src/Calc.Core/Parsing/Parser.cs` | modified |
| `src/Calc.Cli/Program.cs` | modified |
| `src/Calc.Repl/ReplCommands.cs` | modified |
| `tests/Calc.Core.Tests/HigherOrderFunctionsTests.cs` | added |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified |
| `docs/golden/examples.md` | modified |

## Issues Found
None

## Recommendation
PASS — ready for PR and merge
