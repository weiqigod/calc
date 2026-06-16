# Improvement Report: P1-013

**Task:** Scientific notation + hex/binary integer literals
**Date:** 2026-06-16
**Review:** management/reviews/P1-013-review.md

## Resolved Findings (Iteration 1 — from first review)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `Tokenize_WholeValuedScientific_ProducesIntegerToken` asserted `IsType<long>` but never asserted the actual numeric value (`150L` for `1.5e2`, `2000L` for `2e3`). | Added `long expected` parameter to `[InlineData]` entries (`150L`, `2000L`) and replaced `Assert.IsType<long>` with `Assert.Equal(expected, Assert.IsType<long>(tokens[0].Value))`, matching the hex/binary test pattern. | ✓ tests pass |
| 2 | Low | `Tokenize_FractionalScientific_ProducesFloatToken` asserted `IsType<decimal>` but never asserted the actual decimal value (`0.000123m` for `1.23e-4`, `0.15m` for `1.5e-1`). | Added `double expectedDouble` parameter to `[InlineData]` entries (using `double` because `decimal` literals are not valid in attributes) and cast to `decimal` inside the test body before calling `Assert.Equal(expected, Assert.IsType<decimal>(tokens[0].Value))`. | ✓ tests pass |
| 3 | Low | `Tokenize_DecimalPointLiteral_ProducesFloatToken` checked `TokenKind.Float` but omitted a value assertion for the `3.7` case. | Added `Assert.Equal(3.7m, Assert.IsType<decimal>(tokens[0].Value))`. | ✓ tests pass |

## Resolved Findings (Iteration 2 — from second review)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `Tokenize_ScientificMissingExponentDigits_ThrowsParse` asserted `ErrorKind.Parse` but did not assert the span column, unlike the parallel `Tokenize_MalformedRadixLiteral_ThrowsParse` test. | Added `Assert.Equal(1, error.Span.Column)` to mirror the radix malformed test's span assertion. | ✓ tests pass |
| 2 | Low | `Cli_MalformedLiteral_WritesParseErrorExit2` did not assert that the error output contains a span (`"col"`), unlike the existing `Cli_ParseError_WritesStderrExit2` test and the task YAML behavior requirement. | Added `Assert.Contains("col", result.Stderr)` to match the existing parse-error integration test pattern. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (780 total: 511 core, 98 golden, 159 integration, 12 repl) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 96.3% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 3112d89 | fix(lexer-tests): add value assertions to scientific/decimal lexer tests | Iter 1 #1, #2, #3 |
| e98d6c8 | test(lexer): add span column assertions to malformed-literal tests | Iter 2 #1, #2 |

## Summary
5/5 total findings resolved across 2 improvement iterations. 0 deferred.
