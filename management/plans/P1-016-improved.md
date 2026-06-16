# Improvement Report: P1-016

**Task:** Division-by-zero error, integer-overflow promotion, float-overflow error, power edge cases
**Date:** 2026-06-16
**Review:** management/reviews/P1-016-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `Tokenize_OutOfRangeFloatLiteral_ProducesFloatTokenNotParseError` only asserted `TokenKind.Float`; a refactor emitting a Float token with a zero decimal value (instead of the `ScalarOverflow` sentinel) would pass the test while breaking the parser path. | Added `Assert.IsType<ScalarOverflow>(tokens[0].Value)` to lock the sentinel type. Added `InternalsVisibleTo("Calc.Core.Tests")` to `Calc.Core.csproj` so the internal `ScalarOverflow` type is accessible from the test project. | ✓ tests pass |
| 2 | Low | No parser unit test for the `IsOverflow: true` path despite the plan explicitly listing `ParserTests.cs` as a file to modify. The Parser↔Lexer contract for the overflow sentinel had no direct guard. | Added two parser tests in `ParserTests.cs`: `Parse_OutOfRangeFloatLiteral_ProducesNumberLiteralWithIsOverflowTrue` (parses `"1e308"` end-to-end through lexer+parser, asserts `NumberLiteral.IsOverflow: true`, `IsFloat: true`, `IsInteger: false`) and `Parse_NormalFloatLiteral_HasIsOverflowFalse` (regression guard that an in-range float keeps `IsOverflow: false`). | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (569 core, 113 golden, 168 integration, 12 REPL) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.6% (well above 80% minimum) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 73a0f5b | fix(tests): strengthen overflow-sentinel assertions in lexer and parser tests | #1, #2 |

## Summary

2/2 findings resolved. 0 deferred.

Both findings were test-quality issues with no behaviour changes required. The fixes add three new assertions and two new test methods, locking the `ScalarOverflow` sentinel type at every layer of the lexer→parser→evaluator chain. `InternalsVisibleTo("Calc.Core.Tests")` was added to `Calc.Core.csproj` to give the test project access to the `internal` `ScalarOverflow` type — the same pattern already used in `Calc.Repl.csproj` for `HistoryFile.Path`.
