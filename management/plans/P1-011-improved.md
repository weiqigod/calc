# Improvement Report: P1-011

**Task:** atan2, hypot, clamp, lerp, gcd, lcm, rem builtins
**Date:** 2026-06-16
**Review:** management/reviews/P1-011-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | No test for `lcm` overflow path — the `checked(Math.Abs(ai / g * bi))` overflow guard raises `ErrorKind.Overflow` but was untested | Added `Run_Lcm_Overflow_RaisesOverflow` using the coprime pair `(2^62, 3)` whose lcm exceeds `long.MaxValue`. The test calls `Interpreter.TryRun("lcm 4611686018427387904 3")` and asserts `ErrorKind.Overflow`. | ✓ tests pass |
| 2 | Low | No test for `lcm(n, 0) = 0` (zero-operand early-return guard) | Added `[InlineData("lcm 4 0", "0")]` and `[InlineData("lcm 0 6", "0")]` to `Run_MultiArgBuiltins_ProducesExpected` theory | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (BuiltinFunctions) | 98.1% |
| Coverage (overall) | 96.5% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 708f590 | fix(tests): add missing lcm overflow and lcm-zero tests | #1, #2 |

## Summary

2/2 findings resolved. 0 deferred.

Both findings were test coverage gaps (no behaviour changes). The overflow test required selecting a valid coprime pair: `4611686018427387903` (used initially) is divisible by 3 so `lcm = ai` (no overflow), whereas `4611686018427387904` (2^62) is coprime with 3, giving `lcm = 3 * 2^62` which overflows `long.MaxValue` as intended. Coverage on `BuiltinFunctions` rose from 96.0% to 98.1%.
