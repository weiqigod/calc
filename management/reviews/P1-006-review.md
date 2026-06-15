# Code Review: P1-006 (Iteration 2)

**Task:** if/then/else conditional expressions (with minimal true/false literals)
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-006-if-then-else

## Verdict: PASS

## Findings

No findings. All three issues from Iteration 1 have been resolved:

- **Critical (was #1):** `true % 3` now correctly raises `Error[type]` via explicit
  `ToDecimalOperand(left, node.OperatorSpan)` validation before the `Modulo()` dispatch,
  mirroring the existing `Power` path. Verified: `dotnet run -- -e "true % 3"` →
  `Error[type] at col 6` (exit 3).
- **Low (was #2):** `[InlineData("true % 3")]` added to `Eval_ArithmeticOnBoolean_ThrowsType`
  theory in `EvaluatorTests.cs`.
- **Low (was #3):** `Assert.Contains("at col", result.Stderr)` added to
  `Cli_IfNonBooleanCondition_WritesStderrExit3` in `CliTests.cs`.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All boolean-operand arithmetic paths (`+`, `-`, `*`, `/`, `%`, `^`, unary `-`) raise `CalcError(ErrorKind.Type)` with operator span and hint. Non-boolean condition in `if` raises `CalcError(ErrorKind.Type)` anchored at condition span. Missing `else`/`then` raises `CalcError(ErrorKind.Parse)`. No bare exceptions for user-facing failures. |
| Input Validation | PASS | Null excluded by nullable-enabled types. Boolean in every arithmetic path (including both operands for modulo and power) validated via `ToDecimalOperand` before dispatch. Missing branches caught by `Expect`. |
| Naming | PASS | `BooleanValue`, `BooleanLiteral`, `IfExpr`, `ErrorKind.Type`, `KeywordKind`, `EvaluateIf`, `ToDecimalOperand` all follow .NET conventions. XML doc comments on all public types and members. |
| Code Organization | PASS | All new logic in `Calc.Core` — zero I/O/console dependency. `BindingPower` is `internal`. Dependency flow unviolated. |
| Correctness | PASS | All 6 task behaviors correct. Lazy evaluation confirmed (untaken branch not evaluated). Else-if chaining works via recursive `ParseExpr`. Branch arithmetic precedence correct (`if false then 10 else 20 * 2` → `40`). `decimal` used throughout. |
| Test Quality | PASS | All 6 YAML behaviors covered by unit + integration tests. Lazy evaluation locked. Keyword-prefix identifiers locked. Golden corpus (7 new examples) regenerated and verified fresh. Integration tests assert exit code, stdout, stderr, and span anchoring for both happy and error paths. |

## Test Coverage
- Coverage: 95.5% (well above 80% minimum)
- Missing coverage: none identified

## Summary

All findings from Iteration 1 are fully resolved. The modulo left-operand type guard
is now in place and tested, the test theory covers the `%` operator, and the integration
test asserts span anchoring for the type error. The implementation is correct, well-tested,
and meets all project standards.
