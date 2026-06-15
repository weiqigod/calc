# Verification Report: P1-002

**Task:** Power (right-assoc), floored modulo, unary minus, full arithmetic precedence
**Verified by:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-002-power-modulo-unary-minus
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` (unit) | PASS | 93 tests, 0 failures |
| `dotnet test` (golden) | PASS | 21 tests, 0 failures |
| `dotnet test` (integration) | PASS | 19 tests, 0 failures |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean |
| Coverage | 92.6% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "2 ^ 3 ^ 2"
512

$ dotnet run --project src/Calc.Cli -- -e "-2^2"
-4

$ dotnet run --project src/Calc.Cli -- -e "-7 % 3"
2
```

Expected: 512, -4, 2
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `2^3^2` = 512 (right-associative `^`) | `Parse_Power_IsRightAssociative` + golden | PASS |
| 2 | `-2^2` = -4 (unary minus looser than `^`), `(-2)^2` = 4 | `Eval_UnaryMinus_BeforePower_BindsLoose` | PASS |
| 3 | Floored modulo: 7%3=1, -7%3=2, 7%-3=-2, -7%-3=-1 | `Eval_Modulo_FlooredSemantics_AllSignCombinations` | PASS |
| 4 | `5%0` → Error[division-by-zero], exit 3 | `Cli_ModuloByZero_WritesStderrExit3` | PASS |
| 5 | `2*3%4` = 2 (left-assoc, same precedence) | `Parse_MultiplyModulo_SamePrecedence_LeftAssoc` | PASS |
| 6 | `5^-1` = 0.2 (negative exponent) | `Eval_Power_NegativeExponent_ReturnsDecimal` | PASS |
| 7 | `--2` = 2, `- 3 + 4` = 1 (double unary minus) | `Eval_DoubleUnaryMinus_ReturnsOriginal` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 133 total tests, 0 failures | PASS |
| 2 | Observable output works as specified | All 3 observables produce correct output | PASS |
| 3 | Test coverage >= 80% | 92.6% line coverage | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` 0 warnings, 0 errors | PASS |
| 5 | Golden test added for new spec examples | 21 golden tests covering P1-002 operators | PASS |
| 6 | Integration test exercises the real binary | 19 integration tests including exit-code assertions | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Naming conventions | PASS |
| Code organization | PASS |
| Test quality | PASS |
| Immutability | PASS |
| `decimal` (not `double`) | PASS |
| XML doc comments | PASS |
| `Calc.Core` isolation | PASS |

Branch A: Review PASS trusted (iteration 2 post-improve), spot-check clean.

Spot-checks performed:
1. `Evaluator.cs` — `% 0` raises `CalcError(ErrorKind.DivisionByZero, ...)` with span and hint. Correct.
2. `UnaryOp.cs` — XML doc comment with `<summary>`, `<param>` for Op/Operand/OperatorSpan. Correct.
3. `EvaluatorTests.cs` — `Eval_UnaryMinus_OnScalarOperand_NegatesDecimalValue` exercises the `ScalarValue` negation branch specifically. Correct.

## Commits

| Hash | Message |
|------|---------|
| 7c2ad6f | docs(review): add passing review for P1-002 |
| 78f9ad8 | docs(review): add improvement report for P1-002 |
| 7692273 | test(integration): lock span and hint in Cli_ModuloByZero_WritesStderrExit3 |
| ea33542 | test(evaluator): add test for ScalarValue branch of unary negation |
| 9088dbd | fix(lexing): update TokenKind doc comment to reflect six operators |
| ab30f89 | docs(review): add review with findings for P1-002 |
| 39baaed | chore(task): mark P1-002 as review |
| a2f91ea | docs(changelog): record P1-002 power/modulo/unary operators |
| 9cdff0f | test(golden): add golden examples and integration tests for P1-002 operators |
| 73eaf12 | feat(eval): implement power, floored modulo, and unary minus evaluation |
| ef74305 | test(eval): add failing tests for power, floored modulo, unary minus |
| 04bd195 | feat(parser): add right-assoc power, multiplicative modulo, prefix unary minus |
| b127d54 | test(parser): add failing tests for power, modulo, unary minus parsing |
| 02e3946 | feat(lexer): lex ^ as Caret and % as Percent |
| 708d4ac | test(lexer): add failing tests for Caret and Percent tokens |
| 54146747 | feat(types): add Pow/Mod BinaryOperator variants and UnaryOp/UnaryOperator AST nodes |
| 65ec94d | chore(task): mark P1-002 as in_progress |
| 13c77e9 | chore(task): mark P1-002 as planned |
| f8c4832 | docs(plan): add implementation plan for P1-002 |

TDD pattern verified: `test(...)` commits appear before corresponding `feat(...)` commits. All commits follow conventional commit format and include `Refs: P1-002`.

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Ast/BinaryOperator.cs` | modified — added Pow, Mod variants |
| `src/Calc.Core/Ast/UnaryOp.cs` | added — UnaryOp sealed record |
| `src/Calc.Core/Ast/UnaryOperator.cs` | added — UnaryOperator enum |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified — Power, Modulo, UnaryMinus evaluation |
| `src/Calc.Core/Lexing/Lexer.cs` | modified — lex ^ (Caret) and % (Percent) |
| `src/Calc.Core/Lexing/TokenKind.cs` | modified — added Caret, Percent; updated doc comment |
| `src/Calc.Core/Parsing/BindingPower.cs` | modified — Power (22,21) right-assoc, Modulo at mult level |
| `src/Calc.Core/Parsing/Parser.cs` | modified — power/modulo binary parselets, unary minus prefix parselet |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified — added power, modulo, unary minus tests |
| `tests/Calc.Core.Tests/LexerTests.cs` | modified — added Caret/Percent tests |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified — added power/modulo/unary parsing tests |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified — added P1-002 golden examples |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — added P1-002 integration tests |
| `docs/golden/examples.md` | modified — updated golden corpus |
| `CHANGELOG.md` | modified — P1-002 entry added |
| `management/backlog.yaml` | modified — P1-002 status → review |
| `management/plans/P1-002-plan.md` | added |
| `management/plans/P1-002-improved.md` | added |
| `management/reviews/P1-002-review.md` | added |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
