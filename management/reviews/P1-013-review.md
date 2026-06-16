# Code Review: P1-013

**Task:** Scientific notation + hex/binary integer literals
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-013-scientific-hex-binary-literals

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Test Quality | `tests/Calc.Core.Tests/LexerTests.cs` | 413-419 | `Tokenize_WholeValuedScientific_ProducesIntegerToken` asserts `IsType<long>` but never asserts the actual numeric value. The comment says "value 150 → whole" and "value 2000 → whole" but neither `150L` nor `2000L` is verified. By contrast, the hex and binary tests do call `Assert.Equal(expected, Assert.IsType<long>(tokens[0].Value))`. | Add value assertions: `Assert.Equal(150L, Assert.IsType<long>(tokens[0].Value))` for `1.5e2` and `Assert.Equal(2000L, ...)` for `2e3`. Use `[InlineData]` with a third parameter for the expected long value to match the hex/binary test pattern. |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/LexerTests.cs` | 424-429 | `Tokenize_FractionalScientific_ProducesFloatToken` asserts `IsType<decimal>` but never asserts the actual decimal value. If the exponent conversion produced the wrong magnitude (e.g., `1.23e-4` becoming `0.00123m` instead of `0.000123m`), no lexer-level test would catch it. | Add value assertions: `Assert.Equal(0.000123m, Assert.IsType<decimal>(tokens[0].Value))` for `1.23e-4` and `Assert.Equal(0.15m, ...)` for `1.5e-1`. |
| 3 | Low | Test Quality | `tests/Calc.Core.Tests/LexerTests.cs` | 432-437 | `Tokenize_DecimalPointLiteral_ProducesFloatToken` checks `TokenKind.Float` but omits a value assertion for the migrated `3.7` case. Consistent with findings 1 and 2. | Add `Assert.Equal(3.7m, Assert.IsType<decimal>(tokens[0].Value))`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with `ErrorKind.Parse` and accurate `SourceSpan`. Error messages are descriptive (WHERE and WHAT). No swallowed exceptions, no bare `throw new Exception`. The `OverflowException` catch in `ParseRadixDigits` re-throws as `CalcError` — correct. |
| Input Validation | PASS | Empty radix prefix (`0x`, `0b`) → `CalcError`. Missing exponent digits (`1e`, `1e+`, `2.5e`) → `CalcError`. Out-of-range exponent (`1e400`) → `CalcError`. Malformed hex/binary digits (`0xG1`, `0b102`) → `CalcError`. All spans are anchored at the literal start. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals/params, `_camelCase` private fields. No stuttering. New private helpers (`ScanRadixInteger`, `ScanExponent`, `MakeNumberToken`, `ParseRadixDigits`) follow naming conventions. XML doc comments present on all public types and members; private helpers use `//` prose comments which is acceptable. |
| Code Organization | PASS | All changes confined to `Calc.Core/Lexing` and `Calc.Core/Parsing`. No I/O, console, or filesystem dependencies added to `Calc.Core`. Dependency flow respected. |
| Correctness | PASS | Value-based Integer/Float discrimination works correctly: `1.5e2` → `150L` (Integer), `1.23e-4` → `0.000123m` (Float), `2e3` → `2000L` (Integer). Hex is case-insensitive for digits. Uppercase `0X`/`0B` prefixes correctly produce a parse error (two separate tokens). `0` alone is not misidentified as a radix prefix. `0e2` correctly produces `0` (Integer). The old `Lexeme.Contains('.')` sniff in the parser is replaced by the clean kind-dispatch (`TokenKind.Float` arm). `CanStartArgument` correctly includes `TokenKind.Float`. |
| Test Quality | FAIL | Lexer unit tests for scientific notation (both whole-valued and fractional) and the migrated decimal-point form check token kind and payload type but not the actual numeric value. Hex and binary tests consistently assert the value. This inconsistency is the sole category failing. All behaviors from the task YAML are otherwise covered. Golden corpus, evaluator tests, and integration tests DO verify value correctness end-to-end, so this is not a runtime risk — but lexer tests lack isolation-level value coverage. |

## Test Coverage
- Coverage: 96.3% (well above 80% minimum)
- Missing coverage: Lexer-level value assertions for scientific notation tokens (covered at higher levels)

## Summary

The implementation is architecturally sound, error handling is rigorous, and all seven task behaviors are covered by integration tests and the golden corpus. The only deficiency is an inconsistency in the lexer unit-test suite: `Tokenize_WholeValuedScientific_ProducesIntegerToken` and `Tokenize_FractionalScientific_ProducesFloatToken` verify token kind and payload type but not the actual numeric value — while the analogous hex/binary tests do assert the value. A mutation that produced `150000L` for `1.5e2` instead of `150L` would pass all three lexer-level tests undetected (though it would be caught by the evaluator and integration tests). Adding value assertions to these three tests closes the isolation gap and makes the lexer test suite self-consistent.
