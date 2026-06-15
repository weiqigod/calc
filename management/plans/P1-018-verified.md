# Verification Report: P1-018

**Task:** Single-line function definitions and application
**Verified by:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-018-function-definitions-application
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` (Calc.Core.Tests) | PASS | 322 tests, 83 ms |
| `dotnet test` (Calc.Golden.Tests) | PASS | 67 tests, 37 ms |
| `dotnet test` (Calc.Integration.Tests) | PASS | 88 tests, 3 s |
| `dotnet test` (Calc.Repl.Tests) | PASS | 12 tests, 26 ms |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean |
| Coverage | 94.4% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "let f x y = x + y; f 2 3"
5

$ dotnet run --project src/Calc.Cli -- -e "let area r = pi * r^2; area 5"
78.5398163397

$ dotnet run --project src/Calc.Cli -- -e "let g x = x^2; g(4)"
16
```

Expected: `5`, `78.5398163397`, `16`
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `f 2 3` → `5` (space-separated multi-arg call) | `Cli_UserFunction_PrintsResultExit0`, `EvaluateProgram_UserFunction_ReturnsExpected`, golden | PASS |
| 2 | `g(4)` and `g 4` → `16` (paren and space-separated single-arg calls) | Same theory rows | PASS |
| 3 | `quadratic 1 -2 1 3` → `4` (negative arg in application chain) | Theory row + golden | PASS |
| 4 | `myabs (-7)` → `7` (conditional body; negative first arg parenthesised) | Theory row + golden | PASS |
| 5 | Bare `f` → `Error[arity]`, exit 3 | `Cli_FunctionArityError_WritesStderrExit3`, `BareFunctionReference_ThrowsArity` | PASS |
| 6 | `fac 5` → `Error[undefined]` (recursion unsupported) | `Cli_RecursiveFunction_WritesUndefinedErrorExit3`, `RecursiveCall_ThrowsUndefined` | PASS |
| 7 | `let f x = let y = x * 2; y + 1; f 5` → `11` (local-let body) | Theory row + integration test | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 489 tests pass, 0 fail | PASS |
| 2 | Observable output works as specified | All 3 observable commands match expected output | PASS |
| 3 | Test coverage >= 80% | 94.4% line coverage | PASS |
| 4 | No build warnings or analyzer errors | Build: 0 Warning(s), 0 Error(s) | PASS |
| 5 | Golden test added for new spec examples | 67 golden examples including all 7 P1-018 cases | PASS |
| 6 | Integration test exercises real binary (function call + arity error) | `Cli_UserFunction_PrintsResultExit0`, `Cli_FunctionArityError_WritesStderrExit3`, `Cli_RecursiveFunction_WritesUndefinedErrorExit3` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Naming conventions | PASS |
| Code organization | PASS |
| Test quality | PASS |
| Value types immutable | PASS |
| Calc.Core has no I/O dependencies | PASS |
| `decimal` used (not `double`) | PASS |
| XML doc comments on all public symbols | PASS |

Branch A: Review PASS trusted (3rd iteration review, verdict PASS), spot-check clean.

## Commits

| Hash | Message |
|------|---------|
| 1a8ac79 | docs(review): add passing review for P1-018 (iteration 3) |
| 9074570 | docs(review): append iteration 2 improvement report for P1-018 |
| ffb7fc3 | fix(task): update behavior #4 to use myabs (-7) in P1-018 YAML |
| f674f27 | docs(review): add iteration-2 review with findings for P1-018 |
| cef566f | docs(review): add improvement report for P1-018 |
| 349058b | fix(parser): revert CanStartArgument to builtin-or-in-chain strategy |
| fef9dbf | docs(review): add review with findings for P1-018 |
| 569d699 | chore(task): mark P1-018 as review; document deviations in plan |
| abf3153 | feat(cli): wire P1-018 help text, golden examples, integration tests, smoke |
| 0ebf4ba | feat(parser): widen CanStartArgument for user-defined function callees |
| f3dc2a3 | feat(eval): implement user function definition, application, and arity errors |
| eba277d | test(eval): add failing tests for user-defined function evaluation |
| e2fba75 | feat(parser): extend ParseLet for function defs, widen CanStartArgument |
| ba2ac99 | test(parser): add failing tests for function defs and multi-arg application |
| 185be81 | feat(types): add FunctionBody, FunctionDefinition AST nodes and FunctionValue runtime type |
| b29687e | feat(errors): add ErrorKind.Arity for over- and under-application |
| 3810920 | test(errors): add failing test for ErrorKind.Arity rendering as 'arity' |
| 6cecf52 | chore(task): mark P1-018 as in_progress |
| c02e388 | chore(task): mark P1-018 as planned |
| a33f3fc | docs(plan): add implementation plan for P1-018 |

## Files Changed

| File | Action | Lines +/- |
|------|--------|-----------|
| `src/Calc.Core/Ast/FunctionBody.cs` | added | +18 |
| `src/Calc.Core/Ast/FunctionDefinition.cs` | added | +18 |
| `src/Calc.Core/Errors/ErrorKind.cs` | modified | +4 |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified | +137/-? |
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modified | +6 |
| `src/Calc.Core/Parsing/Parser.cs` | modified | +107/-? |
| `src/Calc.Core/Types/FunctionValue.cs` | added | +24 |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modified | +1 |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified | +78/-? |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified | +103/-? |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified | +7 |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | +71/-? |
| `smoke/run.sh` | modified | +4 |
| `src/Calc.Cli/Program.cs` | modified | +2 |
| `docs/golden/examples.md` | modified | +12 |
| `management/...` | modified | various |
| `CHANGELOG.md` | modified | +10 |

## Issues Found

None.

## Recommendation

PASS — ready for PR and merge. All 7 behaviors verified, 489 tests pass, 94.4% coverage, 3-iteration review with final PASS verdict, all DoD items complete.
