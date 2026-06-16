# Improvement Report: P1-012

**Task:** factorial, nCr, nPr with domain/overflow handling
**Date:** 2026-06-16
**Review:** management/reviews/P1-012-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `nCr` overflow code path (lines 548–550 of `BuiltinFunctions.cs`) had zero test coverage — `OverflowFor("nCr", span)` branch unreachable from any test | Added `Run_Ncr_Overflow_RaisesOverflow`: `Interpreter.TryRun("nCr 10000 5000")` → `ErrorKind.Overflow`. Verified against real binary first. | ✓ tests pass |
| 2 | Medium | `ToNonNegativeInteger` "argument is too large" branch (lines 574–577) had zero test coverage — `d > long.MaxValue` path unreachable from any test | Added `Run_Factorial_ArgumentTooLarge_RaisesDomain`: `Interpreter.TryRun("factorial 99999999999999999999")` → `ErrorKind.Domain`. Verified against real binary first. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (1022 tests, 0 failures) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core line / branch) | 94.7% / 89.1% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 2807cd9 | test(functions): add missing unit tests for nCr overflow and ToNonNegativeInteger too-large branch | #1, #2 |

## Summary

2/2 findings resolved. 0 deferred.

Both findings were pure test-coverage gaps — the implementation was already correct (confirmed by running the real binary before writing tests). The two new `[Fact]` tests are added to `BuiltinFunctionsTests` immediately after the existing `Run_Npr_Overflow_RaisesOverflow` test, following the established pattern.
