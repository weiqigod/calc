# Code Review: P1-011

**Task:** atan2, hypot, clamp, lerp, gcd, lcm, rem builtins
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-011-multi-arg-math-builtins
**Iteration:** 2

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 509–510 | `GcdLong` maps `long.MinValue` to `long.MaxValue` as a proxy for `abs(long.MinValue)`, but `long.MaxValue = 2^63 - 1` is ODD while `abs(long.MinValue) = 2^63` is EVEN. This produces wrong GCD results: `gcd -9223372036854775808 2` returns `1` but the correct answer is `2`. The input is reachable: `9223372036854775808` overflows `long` and is stored as `decimal`, then `ToInteger` accepts `-9223372036854775808m` (it is integral and exactly equals `long.MinValue`) and casts it to `long.MinValue`. | Replace the proxy with one of: (a) raise `ErrorKind.Domain` if either operand is `long.MinValue` (its absolute value is not representable as `long`); (b) compute GCD via `decimal` modulo to avoid the overflow entirely; or (c) use `ulong` internally. Option (a) is the smallest safe change, consistent with how other overflow edge cases are handled elsewhere. |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | The `long.MinValue` guard branches on lines 509–510 of `BuiltinFunctions.cs` have 0% branch coverage (coverage XML confirms `condition-coverage="50% (1/2)"` for both lines — only the false arm, `a != long.MinValue`, is exercised). The incorrect behavior introduced in Finding #1 was not caught because this path is never tested. | After fixing Finding #1: if the fix raises `Domain`, add `[Fact] public void Run_Gcd_LongMinValue_RaisesDomain()` asserting `ErrorKind.Domain`. If the fix computes the correct result via `decimal` or `ulong`, add `[InlineData("gcd -9223372036854775808 2", "2")]` to `Run_MultiArgBuiltins_ProducesExpected`. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with correct `ErrorKind` and `SourceSpan`. `DivisionByZero` for `rem _ 0`, `Domain` for `clamp lo > hi` and `gcd`/`lcm` non-integer args, `Overflow` for `lcm` overflow. Hints present where appropriate. |
| Input Validation | PASS | `ToDecimal` rejects non-numeric values with `ErrorKind.Type`. `ToInteger` rejects fractional scalars with `ErrorKind.Domain`. `clamp` validates bounds before comparison. `rem` validates divisor before modulo. `lcm` guards zero operands before GCD computation. |
| Naming | PASS | `PascalCase` on all types/members, `camelCase` on locals/params. `Binary`/`Ternary` adapters mirror the existing `Unary` pattern. No stuttering. XML doc comments on all public members; private method summaries present as well. |
| Code Organization | PASS | `Calc.Core` has zero I/O, console, or filesystem dependencies. P1-011 is a pure additive change to `BuiltinFunctions.cs`. Module boundaries respected. Immutable inputs (`ImmutableArray<CalcValue>`). |
| Correctness | FAIL | Finding #1: `GcdLong(long.MinValue, n)` produces mathematically incorrect output. All other functions verified correct: `rem` is Euclidean (all four sign combinations pass), `clamp` returns the original operand (type preserved), `lerp` on `decimal` (exact), `hypot` uses `double.Hypot` (overflow-safe), `lcm` divides before multiplying, `FromDecimal` correctly sets `IsFloat: true` for fractional results. |
| Test Quality | FAIL | Finding #2: the `long.MinValue` guard branches in `GcdLong` are not exercised. All previous-iteration findings resolved: `lcm` overflow path now tested (`Run_Lcm_Overflow_RaisesOverflow`), `lcm(n, 0) = 0` now covered by two `InlineData` entries. All seven task-YAML behaviors covered. 13 golden examples in TSV. Property tests cover `rem` Euclidean contract, `gcd` divisibility, `hypot` symmetry, and `clamp` idempotency. Integration tests cover `rem` sign and `clamp` invalid-bounds error. |

## Test Coverage
- Coverage: 96.5% overall (above 80% minimum)
- `BuiltinFunctions.cs` line coverage: 98.1%; branch coverage: 87.8%
- Missing branch coverage: `GcdLong` lines 509–510 — the `a == long.MinValue` true arm (0% on that branch)

## Summary

The implementation is correct and complete for all seven builtins except one edge case: `GcdLong` substitutes `long.MaxValue` for `abs(long.MinValue)`, which is mathematically wrong because `long.MaxValue = 2^63 - 1` is odd while `2^63` is even. This produces an incorrect GCD for inputs involving the minimum 64-bit integer value (reachable via `-9223372036854775808`). The companion finding is that neither guard branch on lines 509–510 is covered by tests, so the incorrect behaviour was never detected. All previous review findings have been resolved. Fixing Finding #1 (correct mathematical handling for `long.MinValue`) and adding a test for that path will clear this review.
