# Code Review: P1-013

**Task:** Scientific notation + hex/binary integer literals
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-013-scientific-hex-binary-literals

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Test Quality | `tests/Calc.Core.Tests/LexerTests.cs` | 441–449 | `Tokenize_ScientificMissingExponentDigits_ThrowsParse` asserts `ErrorKind.Parse` but does not assert the span column, unlike the parallel `Tokenize_MalformedRadixLiteral_ThrowsParse` test which explicitly asserts `Assert.Equal(1, error.Span.Column)`. A mutation that anchored the span at the wrong column would pass this test undetected. | Add `Assert.Equal(1, error.Span.Column)` to mirror the radix malformed test's span assertion. |
| 2 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 798–808 | `Cli_MalformedLiteral_WritesParseErrorExit2` does not assert that the error output contains a span (`"col"`). Task YAML behavior 6 says "Error[parse] is raised **with a span**". The existing `Cli_ParseError_WritesStderrExit2` test for `"2 +"` does assert `Assert.Contains("col", result.Stderr)`. The P1-013 test omits this, creating an inconsistency and leaving span-dropping bugs at the integration level undetected. | Add `Assert.Contains("col", result.Stderr)` to match the existing parse-error integration test pattern. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with `ErrorKind.Parse` and accurate `SourceSpan`. Error messages describe WHERE (column) and WHAT (invalid digit, missing exponent digits, out-of-range). The `OverflowException` catch in `ParseRadixDigits` is correctly re-thrown as `CalcError`. No swallowed exceptions, no bare `throw new Exception` for expected failures. |
| Input Validation | PASS | Empty radix prefix (`0x`, `0b`) → `CalcError`. Missing exponent digits (`1e`, `1e+`, `2.5e`) → `CalcError`. Out-of-range exponent (`1e400`) → `CalcError`. Malformed hex/binary digits (`0xG1`, `0b102`, `0x_F`) → `CalcError`. All spans anchored at the literal start column. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals/params, `_camelCase` private fields. No stuttering. New private helpers (`ScanRadixInteger`, `ScanExponent`, `MakeNumberToken`, `ParseRadixDigits`) follow naming conventions. XML doc comments (`///`) on all public types and members. Private helpers use `//` prose comments (acceptable). |
| Code Organization | PASS | All changes confined to `Calc.Core/Lexing` and `Calc.Core/Parsing`. No I/O, console, or filesystem dependencies introduced into `Calc.Core`. Dependency flow respected. |
| Correctness | PASS | Value-based Integer/Float discrimination works correctly: `1.5e2` → `150L` (Integer, bare), `1.23e-4` → `0.000123m` (Float), `2e3` → `2000L` (Integer). `0xFF`/`0xff` case-insensitive hex → `255L`. `0b1010` → `10L`. Hex overflowing `long` falls back to `decimal`. Scientific notation above `long.MaxValue` (e.g. `9.9e18`) correctly produces `ScalarValue`. `0` alone is not misidentified as a radix prefix. Old fragile `Lexeme.Contains('.')` parser sniff replaced by clean `TokenKind.Float` arm. `CanStartArgument` correctly includes `TokenKind.Float`. All three prior review findings (missing value assertions in lexer tests) were resolved in the improvement pass. |
| Test Quality | FAIL | Two remaining inconsistencies (see findings #1 and #2): the scientific-error lexer test omits a span column assertion unlike the analogous radix-error test; and the malformed-literal integration test omits a `"col"` span presence assertion unlike the existing `Cli_ParseError_WritesStderrExit2` test. All seven task behaviors are otherwise covered end-to-end. Coverage is 96.3%. |

## Test Coverage
- Coverage: 96.3% (well above 80% minimum)
- Missing coverage: Span assertions in `Tokenize_ScientificMissingExponentDigits_ThrowsParse` and `Cli_MalformedLiteral_WritesParseErrorExit2` (both exercise the error path but do not verify span accuracy)

## Summary

The implementation is architecturally sound and all seven task behaviors are fully exercised end-to-end. Error handling is rigorous and all three findings from the first review were correctly resolved. Two Low-severity test-quality inconsistencies remain: (1) the lexer unit test for missing exponent digits does not assert the error span column, unlike the analogous radix-literal error test; (2) the malformed-literal integration test does not assert that the error output contains a span column marker, while the task YAML explicitly requires "with a span" and the pre-existing parse-error integration test does include this assertion. Adding two one-line assertions closes both gaps.
