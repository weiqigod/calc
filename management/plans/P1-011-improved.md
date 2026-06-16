# Improvement Report: P1-011

**Task:** atan2, hypot, clamp, lerp, gcd, lcm, rem builtins
**Date:** 2026-06-16
**Review:** management/reviews/P1-011-review.md

## Resolved Findings (all iterations)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 (iter 1) | Medium | No test for `lcm` overflow path — `checked(Math.Abs(ai / g * bi))` raises `ErrorKind.Overflow` but was untested | Added `Run_Lcm_Overflow_RaisesOverflow` using coprime pair `(2^62, 3)` whose lcm exceeds `long.MaxValue`. | ✓ tests pass |
| 2 (iter 1) | Low | No test for `lcm(n, 0) = 0` (zero-operand early-return guard) | Added `[InlineData("lcm 4 0", "0")]` and `[InlineData("lcm 0 6", "0")]` to `Run_MultiArgBuiltins_ProducesExpected`. | ✓ tests pass |
| 3 (iter 2) | High | `GcdLong` mapped `long.MinValue` to `long.MaxValue` as proxy for `abs(long.MinValue)`, but `long.MaxValue = 2^63-1` is odd while `2^63` is even. This produced incorrect results: `gcd -9223372036854775808 2` returned `1` instead of `2`. | Added `long.MinValue` guards in `Gcd` and `Lcm` bodies to raise `ErrorKind.Overflow` before calling `GcdLong`. Removed dead guard lines from `GcdLong` and updated its precondition comment. TDD: failing test written first (RED), then implementation fixed (GREEN). | ✓ tests pass; binary verified |
| 4 (iter 2) | Medium | `GcdLong` lines 509-510 (`a == long.MinValue` true arm) had 0% branch coverage — incorrect behaviour was never detected. | Added `Run_GcdLcm_LongMinValue_RaisesOverflow` `[Theory]` with three cases: `long.MinValue` as first operand to `gcd`, as second operand to `gcd`, and as first operand to `lcm`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (725 tests) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (BuiltinFunctions.cs lines) | ~98% |
| Coverage (overall) | 96.5% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 708f590 | fix(tests): add missing lcm overflow and lcm-zero tests | #1, #2 |
| 7cf6a41 | fix(core): raise Overflow for gcd/lcm when operand is long.MinValue | #3, #4 |

## Summary

4/4 findings resolved across 2 iterations. 0 deferred.

Iteration 1 fixed two test coverage gaps (no behaviour changes). Iteration 2 fixed a
correctness bug: `GcdLong`'s `long.MinValue` substitution produced mathematically wrong
results because `long.MaxValue (2^63-1)` is odd while `abs(long.MinValue) = 2^63` is
even. The fix raises `ErrorKind.Overflow` for `long.MinValue` operands in `gcd`/`lcm`,
consistent with how overflow edge cases are handled elsewhere in the codebase.
Binary verification: `calc -e "gcd -9223372036854775808 2"` prints
`Error[overflow]` and exits 3.
