# Improvement Report: P1-010

**Task:** Trig + inverse trig, exp/log/ln/log10, round(x[,n])
**Date:** 2026-06-16
**Review:** management/reviews/P1-010-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `tan(pi/4)` outputs `"1"` (integer) instead of `"1.0"` (float) per spec §8. `FromRoot` re-tightened because `(decimal)0.9999999999999999 == 1m`. | `FromRoot` now uses a two-stage check: (a) if the double itself is exactly integer (`d == Math.Truncate(d)`), re-tighten; OR (b) if the decimal has scale 0 (no fractional digit storage, via `Decimal.GetBits()[3] >> 16`) and is numerically a whole number, re-tighten. `tan(pi/4)` decimal has scale=1 → stays float `"1.0"`. `ln(exp 3)` and `log 1000` decimals have scale=0 → re-tighten to integer `"3"`. | ✓ tests pass; binary confirms `tan(pi/4)` → `1.0`, `log 1000` → `3` |
| 2 | Medium | `log10 -1` error message said "log is defined only for positive arguments" instead of "log10". | `Log10` private method now accepts a `name` parameter. Table entries pass `"log"` and `"log10"` via lambdas: `(arg, span) => Log10(arg, span, "log")` / `"log10"`. Error message uses `$"{name} is defined only for positive arguments"`. | ✓ tests pass; `log10 -1` → `Error[domain] at col 1: log10 is defined only for positive arguments` |
| 3 | Medium | No tests for `log10 -1` and `log10 0` domain violations. | Added `[InlineData("log10 -1")]` and `[InlineData("log10 0")]` to `Run_DomainViolation_RaisesDomain` theory. Added `Run_Log10OfNegative_ErrorMessageContainsLog10` fact asserting the message contains `"log10"`. | ✓ tests pass |
| 4 | Low | No tests for invalid `round` places (negative, non-integer, >28). | Added `Run_RoundInvalidPlaces_RaisesDomain` theory with `[InlineData("round 3.14 -1")]`, `[InlineData("round 3.14 1.5")]`, `[InlineData("round 3.14 29")]`. | ✓ tests pass |
| 5 | Low | `round(x, 0)` returned `ScalarValue` ("3.0") while `round(x)` returned `IntegerValue` ("3"). | In the 2-arg `Round` path, when `places == 0` and the result fits in `long` range, return `IntegerValue` instead of `ScalarValue(IsFloat: true)`. Added `Run_Round_ZeroPlaces_SameOutputAsOneArg` test locking `round 3.7 0` == `round 3.7` == `"4"`. Integration test adds `[InlineData("round 3.7 0", "4")]`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All 5 findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (660 tests: 437 Core, 134 Integration, 77 Golden, 12 Repl) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core.Tests) | 96.2% (≥80% gate) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| a2ce6a8 | fix(core): resolve review findings #1-#5 for P1-010 | #1, #2, #3, #4, #5 |

## Summary

5/5 findings resolved. 0 deferred.

Key technical insight for Finding #1: the `decimal` type's internal scale field (accessible via `Decimal.GetBits()[3] >> 16`) distinguishes values like `(decimal)tan(pi/4) = 1.0` (scale=1, fractional storage) from `(decimal)ln(exp(3)) = 3` (scale=0, integer storage). This is the correct discriminator: results with scale=0 are naturally integers; results with scale>0 were artefacts of double→decimal rounding and must remain floats. The `FromRoot` helper was updated with a comment explaining this invariant.
