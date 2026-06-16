# Code Review: P1-016

**Task:** Division-by-zero error, integer-overflow promotion, float-overflow error, power edge cases
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-016-numeric-edge-cases

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.Core.Tests/LexerTests.cs` | 99–109 | `Tokenize_OutOfRangeFloatLiteral_ProducesFloatTokenNotParseError` only asserts `TokenKind.Float`; it does NOT assert that `tokens[0].Value` is a `ScalarOverflow` sentinel. A future refactor that emits a Float token with a zero decimal value (instead of the sentinel) would pass this test while breaking the parser path. | Add `Assert.IsType<Calc.Core.Lexing.ScalarOverflow>(tokens[0].Value);` to lock the sentinel type as well as the token kind. |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/ParserTests.cs` | — | No parser unit test for the `IsOverflow: true` path. The plan (Step 3) explicitly listed `ParserTests.cs` as a file to modify. The path is covered indirectly by evaluator tests, but a direct unit test guards the Parser↔Lexer contract in isolation. | Add a test that creates a `Float` token with a `ScalarOverflow` payload, runs it through `Parser.ParseProgram()`, and asserts the resulting `NumberLiteral` has `IsOverflow: true`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures use `CalcError` with `ErrorKind`, `SourceSpan`, and hints. `DecimalArithmeticChecked` wraps `OverflowException` correctly. Division-by-zero and modulo-by-zero are properly anchored at the operator span. |
| Input Validation | PASS | Null inputs guarded by non-nullable types. Zero-division checked before arithmetic. Overflow sentinel is emitted cleanly by the lexer; malformed literals still reach `ScanExponent`/radix-digit validation first and raise `ErrorKind.Parse`. |
| Naming | PASS | `PascalCase` types, `camelCase` locals, `_camelCase` private fields. `ScalarOverflow`, `OverflowSentinel`, `ScientificSignificantDigits`, `DecimalArithmeticChecked`, `FormatScientific`, `Pow10` all follow conventions. |
| Code Organization | PASS | `Calc.Core` has zero I/O or console dependencies. `ScalarOverflow` is `internal` (same assembly as `Parser`). `OverflowSentinel` is `internal static readonly`. Dependency flow is one-way. All new private helpers have inline comments. Public API has XML doc comments. |
| Correctness | PASS | Scientific-notation threshold (`magnitude > precision` = 12) correctly preserves every locked golden (`100000000000 / 1 #=> 100000000000.0`, `1000000000000.0 #=> 1000000000000.0`). Negative values handled correctly by `FormatScientific` (uses `Math.Abs` for magnitude, then divides the signed value to preserve the negative mantissa). `Pow10` is safe for the always-positive magnitudes that reach `FormatScientific`. `IntegerArithmetic` now threads `SourceSpan` so long-overflow-then-decimal-overflow is correctly anchored. All observables produce the expected output and exit codes. |
| Test Quality | FAIL | Two gaps noted above: (1) lexer sentinel test is incomplete; (2) no parser unit test for `IsOverflow` path, despite the plan explicitly listing `ParserTests.cs` as a file to modify. |

## Test Coverage
- Coverage: 94.6% (well above 80% minimum)
- Missing coverage: Parser `IsOverflow` path has no dedicated unit test (covered indirectly by evaluator tests).

## Summary

The implementation is functionally correct — all six task behaviors work, all observables produce the right output and exit codes, the scientific-notation threshold is calibrated to preserve every existing locked golden, and overflow handling follows the `CalcError`/`ErrorKind` contract. Two test-quality findings exist: the lexer sentinel test does not assert the `Value` type (only the `Kind`), and the parser's `IsOverflow` arm has no direct unit test despite being called out in the implementation plan. Both are Low/Medium severity but are findings under the All-or-Nothing Rule and should be addressed before task completion.
