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
| 5 (iter 3) | Medium | `Rem` ScalarValue return arm (line 431) never exercised — all tests used integer operands, leaving the scalar output path uncovered. | Added `[InlineData("rem 7.0 3", "1")]` and `[InlineData("rem -7.0 3", "2")]` to `Run_MultiArgBuiltins_ProducesExpected`; expected values verified against real binary. | ✓ tests pass |
| 6 (iter 3) | Medium | `FromDecimal` ScalarValue else-arm (line 507, used by `Lerp`) never exercised — no test produced a non-integer `lerp` result. | Added `[InlineData("lerp 0 1 0.3", "0.3")]` (fractional result) and `[InlineData("lerp 0 10 0.3", "3")]` (integer result) to `Run_MultiArgBuiltins_ProducesExpected`; expected values verified against real binary. | ✓ tests pass |
| 7 (iter 3) | Low | `lcm` with negative non-`MinValue` inputs not covered — `Math.Abs` sign-correction path untested. | Added `[InlineData("lcm -4 6", "12")]` and `[InlineData("lcm -4 -6", "12")]` to `Run_MultiArgBuiltins_ProducesExpected`; expected values verified against real binary. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (731 tests: 481 unit, 148 integration, 90 golden, 12 REPL) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (overall, Calc.Core.Tests) | 96.52% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 708f590 | fix(tests): add missing lcm overflow and lcm-zero tests | iter 1 #1, #2 |
| 7cf6a41 | fix(core): raise Overflow for gcd/lcm when operand is long.MinValue | iter 2 #3, #4 |
| 6a2fd27 | test(builtins): cover rem scalar, lerp fractional, lcm negative paths | iter 3 #5, #6, #7 |

## Summary

7/7 findings resolved across 3 iterations. 0 deferred.

All three iterations fixed test-coverage gaps; only iteration 2 fixed a correctness bug
(`GcdLong` long.MinValue substitution). Iteration 3 adds six `[InlineData]` entries to
cover the remaining uncovered branches: the `Rem` scalar return arm, the `FromDecimal`
non-integer else-arm (used by `Lerp`), and the `Lcm` negative-operand sign-correction
path. All expected values were verified against the running binary before locking them in.
