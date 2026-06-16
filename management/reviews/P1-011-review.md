# Code Review: P1-011

**Task:** atan2, hypot, clamp, lerp, gcd, lcm, rem builtins
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-011-multi-arg-math-builtins
**Iteration:** 4

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with the correct `ErrorKind` and `SourceSpan`. `DivisionByZero` for `rem _ 0`, `Domain` for `clamp lo > hi` and `gcd`/`lcm` non-integer args, `Overflow` for `gcd`/`lcm` `long.MinValue` inputs and `lcm` arithmetic overflow. Hints present where appropriate. No swallowed exceptions. The `InvalidOperationException` in `Apply` is correctly reserved for the programmer-bug case (unregistered name). |
| Input Validation | PASS | `ToDecimal` rejects non-numeric values with `ErrorKind.Type`. `ToInteger` rejects fractional scalars with `ErrorKind.Domain`. `clamp` validates `lo <= hi` before comparison. `rem` checks divisor before modulo. `Gcd`/`Lcm` explicitly guard `long.MinValue` and raise `Overflow` before calling `GcdLong`. |
| Naming | PASS | `PascalCase` on all types/members, `camelCase` on locals/params. `Binary`/`Ternary` adapters mirror the existing `Unary` pattern. No stuttering. XML doc comments (`/// <summary>`) present on all seven new private method implementations and on all public members. |
| Code Organization | PASS | `Calc.Core` has zero I/O, console, or filesystem dependencies. P1-011 is a pure additive change to `BuiltinFunctions.cs`. Module boundaries respected. Inputs are immutable (`ImmutableArray<CalcValue>`). Dependency flow one-way. |
| Correctness | PASS | All seven builtins produce correct results. `rem` is Euclidean across all four sign combinations (both integer and scalar operand types). `clamp` returns the original `CalcValue` operand (type preserved, not reconstructed). `lerp` computed on `decimal` (exact). `hypot` uses `double.Hypot` (.NET 10, overflow-safe). `lcm` divides before multiplying to reduce overflow risk. `gcd`/`lcm` correctly raise `Overflow` for `long.MinValue` inputs (the substitution bug from iteration 2 is fixed). `FromDecimal` sets `IsFloat: true` for fractional results. |
| Test Quality | PASS | All three branch gaps identified in iteration 3 are fully resolved: `Rem` scalar return arm tested with `rem 7.0 3` and `rem -7.0 3`; `FromDecimal` non-integer else-arm tested with `lerp 0 1 0.3`; `Lcm` negative operand sign-correction path tested with `lcm -4 6` and `lcm -4 -6`. All seven YAML behaviors covered at unit and integration level. Property tests cover Euclidean contract (`Rem`), GCD divisibility, `hypot` symmetry, `clamp` idempotency. Integration tests cover `rem` sign correctness and `clamp` invalid-bounds error. `InvariantCulture` formatting used consistently in property tests to avoid locale-specific Unicode minus issues. |

## Test Coverage
- Coverage: 96.5% (above 80% minimum)
- All previously-uncovered P1-011 branches are now exercised:
  - `Rem` `ScalarValue` return arm (non-integer operands)
  - `FromDecimal` `ScalarValue` else-arm (non-integer `lerp` result)
  - `Lcm` `Math.Abs` negative-operand sign-correction path

## Summary

The implementation is correct and complete. All seven builtins (`atan2`, `hypot`, `clamp`, `lerp`, `gcd`, `lcm`, `rem`) produce spec-compliant results across all sign combinations, boundary values, and error cases. The three test coverage gaps identified in iteration 3 are fully addressed: six `[InlineData]` entries were added covering the scalar `Rem` path, fractional `lerp` result, and negative `lcm` operands. No further findings remain.
