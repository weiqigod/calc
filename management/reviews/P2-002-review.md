# Code Review: P2-002

**Task:** Unit arithmetic: dimensional checking for + - * / ^
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-002-unit-arithmetic
**Iteration:** 4 (post-improve × 3)

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness | `src/Calc.Core/Units/UnitArithmetic.cs` | 189 | `UnitArithmetic.CombinePower` embeds the `decimal exponentValue` in its error message using a plain `$"...{exponentValue}..."` interpolation. C# uses `Thread.CurrentCulture` for `decimal.ToString()` in interpolated strings, so on `sv-SE` (the dev machine's system locale) the message reads `"a non-integer exponent (2,5) cannot be applied…"` (comma as decimal separator) instead of `"…(2.5)…"`. Confirmed live: `calc -e "(10 m) ^ 2.5"` produces `(2,5)` on this machine. Iteration 3 fixed the same class of bug in `UnitNaming.Power` (integer exponent) but this decimal case was missed. | Change to `exponentValue.ToString(System.Globalization.CultureInfo.InvariantCulture)` in the interpolated string, i.e. `$"a non-integer exponent ({exponentValue.ToString(System.Globalization.CultureInfo.InvariantCulture)}) cannot be applied…"`. |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | ~272 | `Power_UnitBaseFractionalExponent_RaisesUnitMismatch` only asserts `ErrorKind.UnitMismatch` but does not assert the message content. The locale bug in finding #1 is therefore not caught by the test suite. A companion test asserting `Assert.Contains("2.5", ex.Message)` would have caught this immediately. | Add an assertion `Assert.Contains("2.5", ex.Message)` to the existing `Power_UnitBaseFractionalExponent_RaisesUnitMismatch` test (or a new `Power_FractionalExponent_MessageUsesInvariantDecimal` test). This locks the invariant-culture requirement for the exponent value in the diagnostic. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.UnitMismatch`, correct `SourceSpan`, `Hint` present on all mismatch paths. Messages include `[L]`/`[T]` dimension summaries. No bare exceptions for expected failures. |
| Input Validation | PASS | `null / unit` DisplayName is set correctly (`"1/m"`). Null-dimensionless fast paths are handled. NaN dominance path short-circuits before unit checking. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields. No stuttering. XML doc comments on all public types and methods. |
| Code Organization | PASS | All new code in `Calc.Core/Units` and `Calc.Core/Evaluation`. No I/O or console dependencies in `Calc.Core`. Module boundary respected. Dependency flow is correct. |
| Correctness | FAIL | `UnitArithmetic.CombinePower` formats the `decimal exponentValue` with culture-sensitive formatting in its error message, producing `"(2,5)"` on sv-SE. Verified live on the dev machine. |
| Test Quality | FAIL | No test asserts the error message content for the fractional exponent case, leaving the locale bug undetected. |

## Test Coverage
- Coverage: 94.6% line (passes the 80% gate)
- Total tests: 1367 (910 core, 144 golden, 234 integration, 70 REPL, 9 IO)
- All tests pass
- All 8 task behaviors are covered by at least one test

## Summary

The two findings from iteration 3 are correctly fixed: `UnitNaming.Power` now uses `InvariantCulture` for the integer exponent, and negative-exponent tests are present in both `UnitNamingTests` and `UnitArithmeticTests`. However, the same class of locale-sensitive formatting bug recurs in `UnitArithmetic.CombinePower` at line 189, where the `decimal exponentValue` is embedded in the error message without `InvariantCulture`. This is confirmed on the dev machine (sv-SE system locale): `calc -e "(10 m) ^ 2.5"` outputs `(2,5)` in the error message. No test checks the message content of this error path, which is why the bug was not caught. The fix and companion test are the same pattern as iteration 3.
