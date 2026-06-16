# Code Review: P1-011

**Task:** atan2, hypot, clamp, lerp, gcd, lcm, rem builtins
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-011-multi-arg-math-builtins

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | No test for `lcm` overflow. The code correctly catches `OverflowException` from the `checked(Math.Abs(ai / g * bi))` expression and raises `ErrorKind.Overflow`, but there is no test asserting this path. The plan explicitly identifies this as a risk (`lcm uses checked and raises ErrorKind.Overflow on a too-large result`). | Add `[Fact] public void Run_Lcm_Overflow_RaisesOverflow()` using a pair that produces a result exceeding `long.MaxValue`, e.g. `lcm 4611686018427387903 3` (two large coprimes). Assert `ErrorKind.Overflow`. |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | No test for `lcm(n, 0) = 0` (or `lcm 0 n = 0`). The code handles it via an early-return guard (`if (ai == 0 || bi == 0) return new IntegerValue(0)`), which is correct per the spec, but the zero-operand case is not tested. | Add `[InlineData("lcm 4 0", "0")]` and `[InlineData("lcm 0 6", "0")]` to `Run_MultiArgBuiltins_ProducesExpected`. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with correct `ErrorKind` and `SourceSpan`. `DivisionByZero` for `rem _ 0`, `Domain` for `clamp lo > hi` and `gcd`/`lcm` non-integer args, `Overflow` for `lcm` overflow and `Math.Abs(long.MinValue)`. No bare exceptions for user-facing failures. Hints present where appropriate. |
| Input Validation | PASS | `ToDecimal` rejects non-numeric values with `ErrorKind.Type`. `ToInteger` rejects fractional scalars with `ErrorKind.Domain`. `clamp` validates bounds before comparison. `rem` validates divisor before modulo. |
| Naming | PASS | `PascalCase` on all types/methods, `camelCase` on locals/params. Private adapters (`Binary`, `Ternary`) follow the existing `Unary` pattern. No stuttering. XML doc comments on all public members; private method docs present as well (bonus). |
| Code Organization | PASS | `Calc.Core` has zero I/O, console, or filesystem dependencies. P1-011 is a pure additive change to `BuiltinFunctions.cs`. Module boundaries respected. Immutable inputs (`ImmutableArray<CalcValue>`). `sealed record` types used throughout. |
| Correctness | PASS | All four `rem` cases (`rem ±7 ±3`) verified manually and by tests — Euclidean property holds. `clamp` returns the original `CalcValue` operand (preserving `IntegerValue`/`ScalarValue` distinction). `lerp` computed on `decimal` for exactness. `hypot` uses `double.Hypot` (.NET 10) for overflow safety. `gcd`/`lcm` guard `long.MinValue` in `GcdLong` to avoid `Math.Abs` overflow. `lcm` divides before multiplying to reduce overflow risk. `FromDecimal` correctly uses `IsFloat: true` for fractional lerp results. |
| Test Quality | FAIL | Two gaps identified: (1) no test for `lcm` overflow path (`ErrorKind.Overflow`), which is a documented risk; (2) no test for `lcm(n, 0) = 0` zero-operand edge case. All task YAML behaviors are tested. All spec golden examples present in TSV (13 cases). Property tests cover `rem` Euclidean contract, `gcd` divisibility, `hypot` symmetry, and `clamp` idempotency. Integration tests cover `rem` sign and `clamp` invalid-bounds error as required by DoD. |

## Test Coverage
- Coverage: 96.0% (min 80%)
- Missing coverage: `lcm` overflow branch and `lcm(n, 0)` early-return path are not explicitly exercised.

## Summary

The implementation is correct, clean, and well-structured. All seven builtins work as specified: `rem` is Euclidean (always non-negative), `clamp` preserves operand types, `lerp` uses `decimal` for exactness, and `gcd`/`lcm` guard against `long.MinValue`. The error handling, naming, and module boundaries are all compliant with the project standards. Two test coverage gaps prevent a PASS verdict: the `lcm` overflow path (a documented risk in the plan) has no test, and the `lcm(n, 0) = 0` zero-operand case is unexercised. Both are straightforward one-line additions.
