# Code Review: P1-002

**Task:** Power (right-assoc), floored modulo, unary minus, full arithmetic precedence
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-002-power-modulo-unary-minus
**Iteration:** 2 (post-improve)

## Verdict: PASS

## Findings

No findings. All three issues from the iteration-1 review have been resolved:

| # | Severity | Finding (from iter 1) | Status |
|---|----------|-----------------------|--------|
| 1 | Medium | `TokenKind.cs` doc comment said "four arithmetic operators" after adding `Caret`/`Percent` | Fixed — commit 9088dbd updates to "six arithmetic operators (`+ - * / ^ %`)" |
| 2 | Medium | `EvaluateUnary`'s `ScalarValue` branch untested (`-(5/2)` path) | Fixed — `Eval_UnaryMinus_OnScalarOperand_NegatesDecimalValue` added (commit ea33542) |
| 3 | Low | `Cli_ModuloByZero_WritesStderrExit3` missing span and hint assertions | Fixed — `Assert.Contains("at col 3", ...)` and `Assert.Contains("hint: ...", ...)` added (commit 7692273) |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures use `CalcError` with `ErrorKind`, `SourceSpan`, and `Hint`. `% 0` anchored at the operator span with `ErrorKind.DivisionByZero` and hint. Programmer-bug paths use `InvalidOperationException` correctly. No swallowed exceptions. |
| Input Validation | PASS | Non-nullable types prevent null inputs. `% 0` → `DivisionByZero`. `0^0 = 1` (empty product). `5^-1 = 0.2` (negative exponent → float). `--2 = 2` (double negation). All sign combinations of floored modulo correct. |
| Naming | PASS | `TokenKind.cs` doc updated to "six arithmetic operators". All public types/members: `PascalCase`. All locals/params: `camelCase`. Private fields: `_camelCase`. XML docs (`///`) on all public symbols. No stuttering qualifiers. `BindingPower` correctly `internal`. |
| Code Organization | PASS | `Calc.Core` has zero I/O/console/filesystem dependencies. Dependency flow respected. `UnaryOp`/`UnaryOperator` are sealed records. `Power`/`Modulo`/`IntegerPow` are private static helpers. No unused usings/fields/members. All new types are immutable. |
| Correctness | PASS | `decimal` used throughout (no `double`). Right-associativity correct via `Power = (22, 21)` with `R < L`. Unary prefix at `21` sits below `^`'s left bp (`22`) so `-2^2 = -(2^2) = -4`. Floored modulo implemented as `a - floor(a/b)*b` (not C#'s truncated `%`). All four sign combinations produce correct results. Integer power stays `IntegerValue` unless overflows `long`. |
| Test Quality | PASS | All seven task behaviors covered by unit + golden + integration tests. ScalarValue negation branch now tested. Modulo-by-zero integration test now asserts operator span and hint. 93 unit tests, 21 golden tests, 19 integration tests. 92.6% line coverage. `[Theory]` used for multi-case scenarios. |

## Test Coverage
- Coverage: 92.6% (well above 80% minimum)
- All reachable branches for P1-002 operators are now exercised.

## Summary

All three findings from the first review iteration have been fixed cleanly. The implementation is correct, well-organized, and fully tested across unit, golden, and integration layers. No new issues found in this iteration.
