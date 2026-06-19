# Verification Report: P5-002

**Task:** Hints and did-you-mean across all ErrorKind variants
**Verified by:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-002-hints-did-you-mean
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3398 tests (2156 Core + 553 Integration + 398 Golden + 179 IO + 112 Repl), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 21 smoke checks clean |
| Coverage | 94.3% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "factorial -1"
Error[domain] at col 1: 'factorial' requires a non-negative integer, got -1
  factorial -1
  ^^^^^^^^^
  hint: this function is defined only for non-negative integers

$ dotnet run --project src/Calc.Cli -- -e "inv [1,2; 2,4]"
Error[singular-matrix] at col 1: matrix is singular (determinant is 0); cannot invert
  inv [1,2; 2,4]
  ^^^
  hint: a singular matrix has no inverse / unique solution

$ dotnet run --project src/Calc.Cli -- -e "averge 42"
Error[undefined] at col 1: unknown function 'averge'; did you mean 'mean'?
  averge 42
  ^^^^^^
```

Expected: each prints the specified error with a `hint:` line (or inline did-you-mean)
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `factorial -1` → `Error[domain]` with non-negative hint | `Golden_Domain_Factorial_Negative_MessageAndHint`, `Run_Factorial_Negative_HasNonNegativeHint`, `Cli_FactorialNegative_PrintsDomainHint_Exit3` | PASS |
| 2 | `inv [1,2; 2,4]` → `Error[singular-matrix]` with hint | `Golden_SingularMatrix_HasHint` | PASS |
| 3 | `mean []` → `Error[empty-collection]` with hint | `Golden_EmptyCollection_Mean_MessageAndHint`, `Run_Mean_Empty_HasHint` | PASS |
| 4 | `1e308 * 10` → `Error[overflow]` with hint | `Golden_Overflow_HasHint` | PASS |
| 5 | `let if = 5` → `Error[reserved-word]` with hint | `Golden_ReservedWord_HasHint` | PASS |
| 6 | misspelled fn/unit/var → DYM inline in message | `Golden_UnknownFunction_DidYouMeanInMessage`, `Golden_UnknownUnit_DidYouMeanInMessage`, `Cli_UnknownFunction_PrintsDidYouMean_Exit3`, `Cli_MisspelledVariable_PrintsDidYouMeanInline_Exit3`, `Lookup_NearMiss_MessageIncludesDidYouMean` | PASS |
| 7 | `sin 1 2` → `Error[arity]` with hint | `Golden_Arity_Sin_MessageAndHint`, `Eval_Sin_WrongArity_HasArityHint` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 3398 tests pass, 0 fail | PASS |
| 2 | Observable output works as specified | All 3 observables match expected output | PASS |
| 3 | Test coverage >= 80% | 94.3% line coverage | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` 0 warnings, 0 errors | PASS |
| 5 | Golden test for each spec §13 example error | `HintsDidYouMeanGoldenTests.cs` covers 8 §13 error examples | PASS |
| 6 | Integration test exercises real binary | `Cli_FactorialNegative_PrintsDomainHint_Exit3`, `Cli_UnknownFunction_PrintsDidYouMean_Exit3`, `Cli_MisspelledVariable_PrintsDidYouMeanInline_Exit3` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS — all sites use `CalcError` with correct `ErrorKind`; no swallowed exceptions |
| Naming conventions | PASS — PascalCase/camelCase; no stuttering; XML doc comments on all new symbols |
| Code organization | PASS — `Calc.Core` boundary maintained; zero I/O deps introduced; `ErrorHints` in `Calc.Core.Errors` |
| Test quality | PASS — golden tests lock all 8 §13 examples; TDD pattern visible in commit history |

Branch A: Review PASS trusted (verdict PASS in `management/reviews/P5-002-review.md`). Spot-check: `BuildUnknownFunctionError` uses correct `ErrorKind.Undefined`; `ErrorHints.cs` has XML doc on every constant; `Golden_Domain_Factorial_Negative_MessageAndHint` asserts message + hint text.

## Commits

| Hash | Message |
|------|---------|
| 01937a2 | docs(review): add passing review for P5-002 |
| 980ed7e | docs(review): add improvement report for P5-002 |
| 0d28b91 | test(cli): add integration test for variable did-you-mean inline message |
| 1f104d1 | fix(task): update YAML observable from averge [1,2,3] to averge 42 |
| 8ca9dcc | fix(evaluator): add ErrorHints.Arity to all four HOF-specific arity throws |
| 11e19b6 | docs(review): add review with findings for P5-002 |
| 144a3c1 | chore(task): mark P5-002 as review |
| 6d65831 | refactor(errors): fix formatting in StringDistance synonym dictionary |
| 2a46062 | test(errors): golden and integration tests for P5-002 hints/did-you-mean |
| d1a6ca5 | feat(eval): inline DYM in undefined variable message (P5-002 behavior 6) |
| 3c21fcc | test(eval): add failing test for DYM inline in undefined variable message |
| ad91ac3 | feat(errors): did-you-mean inline in message for unknown function/unit |
| bd6b940 | test(errors): add failing tests for did-you-mean inline in message (Step 4) |
| e320fde | feat(errors): add missing hints for domain/empty-collection/arity errors |
| ce5d31f | test(errors): add failing tests for domain/empty-collection/arity hints |
| f8317e3 | feat(errors): add ErrorHints constants for canonical §13 hint strings |
| 409f648 | feat(errors): add StringDistance.Suggest with synonym-aware did-you-mean |
| d6ed107 | test(errors): add failing tests for StringDistance.Suggest |
| 682fbbe | chore(task): mark P5-002 as in_progress |
| e26a4bd | chore(task): mark P5-002 as planned |
| 495d739 | docs(plan): add implementation plan for P5-002 |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Errors/ErrorHints.cs` | created — canonical §13 hint constants |
| `src/Calc.Core/Errors/StringDistance.cs` | modified — added `Suggest` with synonym map |
| `src/Calc.Core/Evaluation/Environment.cs` | modified — DYM inline in undefined variable message |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified — `BuildUnknownFunctionError`, HOF arity hints |
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modified — domain/empty-collection/arity hints |
| `src/Calc.Core/Parsing/Parser.cs` | modified — unknown-unit DYM inline in message |
| `tests/Calc.Core.Tests/StringDistanceTests.cs` | modified — `Suggest` unit tests |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modified — hint assertions |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified — unknown-function/arity hint tests |
| `tests/Calc.Core.Tests/EnvironmentTests.cs` | modified — DYM inline message test |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified — unknown-unit DYM message test |
| `tests/Calc.Golden.Tests/HintsDidYouMeanGoldenTests.cs` | created — 8 §13 golden tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — 3 integration tests |
| `management/tasks/P5-002.yaml` | modified — status/observable |
| `management/backlog.yaml` | modified — status |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
