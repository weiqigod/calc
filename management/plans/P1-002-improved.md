# Improvement Report: P1-002

**Task:** Power (right-assoc), floored modulo, unary minus, full arithmetic precedence
**Date:** 2026-06-15
**Review:** management/reviews/P1-002-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `TokenKind.cs` class-level doc comment said "four arithmetic operators" after `Caret` and `Percent` were added — stale after P1-002. | Updated summary to "six arithmetic operators (`+ - * / ^ %`)" in `src/Calc.Core/Lexing/TokenKind.cs`. | ✓ tests pass |
| 2 | Medium | `EvaluateUnary`'s `ScalarValue` branch (negating a decimal result such as `-(5/2)`) was reachable but untested. | Added `Eval_UnaryMinus_OnScalarOperand_NegatesDecimalValue` to `EvaluatorTests.cs` asserting `-(5/2)` → `ScalarValue(-2.5m)`. | ✓ tests pass |
| 3 | Low | `Cli_ModuloByZero_WritesStderrExit3` did not assert the operator span (`"at col 3"`) or hint text, unlike the analogous division test. | Added `Assert.Contains("at col 3", ...)` and `Assert.Contains("hint: check that the divisor is non-zero", ...)` to `CliTests.cs`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (133 tests: 21 golden + 93 core + 19 integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (line) | 92.6% |
| Coverage (branch) | 84.8% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 9088dbd | fix(lexing): update TokenKind doc comment to reflect six operators | #1 |
| ea33542 | test(evaluator): add test for ScalarValue branch of unary negation | #2 |
| 7692273 | test(integration): lock span and hint in Cli_ModuloByZero_WritesStderrExit3 | #3 |

## Summary

3/3 findings resolved. 0 deferred.
