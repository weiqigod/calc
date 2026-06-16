# Code Review: P1-016

**Task:** Division-by-zero error, integer-overflow promotion, float-overflow error, power edge cases
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-016-numeric-edge-cases

## Verdict: PASS

## Findings

No findings. Code meets all standards.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures use `CalcError` with `ErrorKind`, `SourceSpan`, and hints. `DecimalArithmeticChecked` wraps `OverflowException` into `ErrorKind.Overflow`. Division-by-zero and modulo-by-zero are anchored at the operator span with the correct hint. The overflow-sentinel literal raises `ErrorKind.Overflow` with the literal's own span (not the operator span). |
| Input Validation | PASS | Non-nullable types guard against null inputs. Zero-divisor checked before arithmetic. Malformed literals (`1e`, `0xG1`) still raise `ErrorKind.Parse` via `ScanExponent` before the range check is reached — `Cli_MalformedLiteral_WritesParseErrorExit2` regression test passes. |
| Naming | PASS | `ScalarOverflow`, `OverflowSentinel`, `ScientificSignificantDigits`, `DecimalArithmeticChecked`, `FormatScientific`, `Pow10` all follow .NET `PascalCase`/`camelCase` conventions. No stuttering or redundant qualifiers. |
| Code Organization | PASS | `Calc.Core` has zero I/O or console dependencies. `ScalarOverflow` is `internal` (same assembly as `Parser`). `InternalsVisibleTo("Calc.Core.Tests")` added to `Calc.Core.csproj` (same pattern as `Calc.Repl.csproj`). Dependency flow is one-way. All new private helpers have inline comments. Public API has XML doc comments. |
| Correctness | PASS | Scientific-notation threshold (`magnitude > precision` = 12 by default) preserves every locked golden (`100000000000 / 1 #=> 100000000000.0`; `1000000000000.0` stays fixed-point). Negative-large scalars correctly render (e.g. `-(9223372036854775807 + 1)` → `-9.22337e18`). `Pow10` is safe because `FormatScientific` is only called for magnitudes > 12 (always positive). `IntegerArithmetic` threads `SourceSpan` so long-overflow-then-decimal-overflow is correctly anchored. All six task behaviors verified against real binary output. |
| Test Quality | PASS | Previous finding (F1): lexer sentinel test now asserts `Assert.IsType<ScalarOverflow>(tokens[0].Value)` in addition to `TokenKind.Float`. Previous finding (F2): `ParserTests.cs` now has `Parse_OutOfRangeFloatLiteral_ProducesNumberLiteralWithIsOverflowTrue` and `Parse_NormalFloatLiteral_HasIsOverflowFalse`. Integration test `Cli_MalformedLiteral_WritesParseErrorExit2` guards the parse-error regression. All six task behaviors have integration coverage. Golden corpus has been regenerated and locked. |

## Test Coverage
- Coverage: 94.6% (well above the 80% minimum)
- Missing coverage: none identified

## Summary

The implementation correctly hardens all six numeric edge cases from the task YAML: division and modulo by zero raise `ErrorKind.DivisionByZero` at exit 3; integer overflow silently promotes to `ScalarValue` and the formatter switches to scientific notation for magnitudes above 12 (`9.22337e18`); decimal arithmetic overflow raises `ErrorKind.Overflow` at exit 3; out-of-range float literals are lexed as a `ScalarOverflow` sentinel and raise `ErrorKind.Overflow` at evaluation; and `0^0` returns `1`. Both medium and low findings from the first review iteration were fully resolved: the lexer sentinel test now asserts the sentinel type, and the parser `IsOverflow` path has two dedicated unit tests. The pre-audit CI gate passes cleanly at 94.6% coverage with 862 tests.
