# Improvement Report: P1-017

**Task:** String literals with equality-only semantics
**Date:** 2026-06-16
**Review:** management/reviews/P1-017-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `Cli_StringExpression_PrintsResultExit0` missing `Assert.Equal(string.Empty, result.Stderr.Trim())` — a spurious stderr write would not be caught | Added the stderr assertion after the Stdout assertion, matching the established pattern in all other success-path integration tests | ✓ tests pass |
| 2 | Low | `Evaluate_StringNonEqualityOperation_RaisesTypeError` theory missing `>=` ordering case — all four ordering operators route through `ToComparable` but only three were tested | Added `[InlineData("\"a\" >= \"b\"")]` to the theory | ✓ tests pass |
| 3 | Low | `TokenKind` enum-level `<summary>` doc comment did not mention the new `String` double-quoted string literal token kind | Added `double-quoted string literals (<c>"..."</c>)` to the category enumeration in the summary, after the `NaN` keyword mention | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (1103 tests across all projects) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.7% (Calc.Core) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| ee2a022 | fix(tests): address P1-017 review findings | #1, #2, #3 |

## Summary

3/3 findings resolved. 0 deferred. All three Low-severity findings were addressed in a single commit: the missing `>=` ordering test case, the missing stderr assertion in the success-path integration test, and the stale enum-level doc comment in `TokenKind.cs`.
