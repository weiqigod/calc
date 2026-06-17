# Verification Report: P3-008

**Task:** Arrow lambdas and underscore shorthand (parse + arity, inline-only)
**Verified by:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-008-arrow-lambdas
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 2036 tests (1437 Core + 309 Integration + 208 Golden + 73 Repl + 9 IO), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean (22 scenarios) |
| Coverage | 94.6% | Meets >= 80% threshold |
| `dotnet build` | PASS | 0 warnings, 0 errors |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "(x -> x * 2)"
Error[lambda-not-value] at col 1: lambdas are only valid as arguments to higher-order functions
  hint: use a lambda inline, e.g. map (x -> x * 2) [1, 2, 3]
Exit: 3

$ dotnet run --project src/Calc.Cli -- -e "let f = (x -> x * 2)"
Error[lambda-not-value] at col 9: lambdas cannot be assigned to names
  hint: use 'let f x = ...' to define a function instead
Exit: 3

$ dotnet run --project src/Calc.Cli -- -e "let make_adder n = (x -> x + n)"
Error[lambda-not-value] at col 20: lambdas cannot be returned from functions
  hint: lambdas are inline-only; pass them directly to map/filter, etc.
Exit: 3
```

Expected: All three produce `Error[lambda-not-value]` and exit 3.
Result: MATCH

## Behaviors Verified

| # | Behavior | Test(s) | Status |
|---|----------|---------|--------|
| 1 | `(x -> x * 2)` standalone → `LambdaNotValue` | `Evaluate_StandaloneArrowLambda_RaisesLambdaNotValue`, `Cli_StandaloneLambda_WritesLambdaNotValueExit3`, golden tests | PASS |
| 2 | `let f = (x -> x * 2)` → `LambdaNotValue` with hint | `Evaluate_LetBindingToLambda_RaisesLambdaNotValue`, `Cli_LetBoundLambda_WritesLambdaNotValueExit3`, golden tests | PASS |
| 3 | `let make_adder n = (x -> x + n)` → `LambdaNotValue` | `Evaluate_FunctionReturningLambda_RaisesLambdaNotValue`, `Cli_FunctionReturningLambda_WritesLambdaNotValueExit3` | PASS |
| 4 | `(x -> x * 2 + 1)` arrow binds whole body → `(x -> ((x*2)+1))` | `Parse_ArrowLambda_ArrowBindsWholeBody` | PASS |
| 5 | `(x y -> x + y)` two params → `ArrowLambda` with `[x, y]` | `Parse_ArrowLambda_TwoParams_ProducesTwoParamList` | PASS |
| 6 | `(_ * 2)` desugars to arity-1 lambda with `["_"]` | `Parse_UnderscoreLambda_DesugarsToSingleParam` | PASS |
| 7 | `(_ * _)` — both underscores bind same param (arity 1) | `Parse_UnderscoreLambda_BothUnderscoresBindSameParam` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 2036 tests, 0 fail | PASS |
| 2 | Observable output works as specified | All three commands produce `Error[lambda-not-value]` + exit 3 | PASS |
| 3 | Test coverage >= 80% | 94.6% | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` 0 warnings, 0 errors | PASS |
| 5 | Golden test added for spec §8a lambda-not-value error examples | `tests/Calc.Golden.Tests/LambdaGoldenTests.cs` — TryRun+ErrorFormatter hand-written golden | PASS |
| 6 | Integration test exercises real binary | `Cli_StandaloneLambda_WritesLambdaNotValueExit3`, `Cli_LetBoundLambda_WritesLambdaNotValueExit3`, `Cli_FunctionReturningLambda_WritesLambdaNotValueExit3` all pass | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS — all expected failures raise `CalcError` with `ErrorKind.LambdaNotValue`; context-specific hints per scenario |
| Naming conventions | PASS — `ArrowLambda`, `LambdaNotValue`, `SyntheticLambdaParam` follow project conventions; XML doc on all public types/members |
| Code organization | PASS — `Calc.Core` has no I/O dependency; `ArrowLambda` is a sealed record with `ImmutableArray<string> Params`; dependency flow one-way |
| Immutability | PASS — `ArrowLambda` is `sealed record` with `ImmutableArray<T>` |
| Test quality | PASS — 7/7 behaviors covered, golden tests for spec examples, integration tests verify real binary exit codes |

Branch A: Review PASS trusted (iteration 2 post-improve), spot-check clean — all 3 spot-checks pass.

## Commits

| Hash | Message |
|------|---------|
| 7855a32 | docs(review): add passing review for P3-008 |
| ca19d87 | docs(review): add improvement report for P3-008 |
| 1c69338 | fix(parsing): add Underscore to CanStartArgument inside lambda body |
| d20579c | docs(review): add review with findings for P3-008 |
| 124ad97 | chore(task): mark P3-008 as review |
| 36d8da2 | refactor(parser): fix whitespace formatting in Parser.cs |
| 62aaa61 | docs(changelog): add P3-008 lambda parsing and inline-only guard entry |
| ba4087a | test(verify): add golden tests for spec lambda-not-value error examples |
| 1925d52 | test(cli): add integration tests for lambda-not-value error and exit codes |
| d8717c1 | feat(eval): reject ArrowLambda with LambdaNotValue guard |
| 4849cd2 | test(eval): add failing tests for lambda-not-value guard in evaluator |
| 4ce694c | feat(parser): implement arrow lambda and underscore lambda parsing |
| 2b5e126 | test(parser): add failing tests for arrow lambda and underscore lambda parsing |
| d8b068b | feat(types): add ArrowLambda AST node for inline lambda expressions |
| f797a0c | feat(lexer): add Arrow (->) and Underscore (_) token kinds |
| f975c23 | test(lexer): add failing tests for Arrow and Underscore tokens |
| 6bde770 | feat(errors): add ErrorKind.LambdaNotValue enum member |
| ee5c40c | test(errors): add failing test for ErrorKind.LambdaNotValue kebab rendering |

TDD pattern visible: `test(...)` commits precede `feat(...)` commits throughout.

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Ast/ArrowLambda.cs` | created |
| `src/Calc.Core/Errors/ErrorKind.cs` | modified — added `LambdaNotValue` |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified — added `ArrowLambda` arm |
| `src/Calc.Core/Lexing/Lexer.cs` | modified — added `Arrow` and `Underscore` scanning |
| `src/Calc.Core/Lexing/TokenKind.cs` | modified — added `Arrow` and `Underscore` |
| `src/Calc.Core/Parsing/Parser.cs` | modified — lambda detection, parsing, underscore desugaring, inline-only guards |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modified |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified |
| `tests/Calc.Core.Tests/LexerTests.cs` | modified |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified |
| `tests/Calc.Golden.Tests/LambdaGoldenTests.cs` | created |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified |

## Issues Found

None.

## Recommendation

PASS — ready for PR and merge.
