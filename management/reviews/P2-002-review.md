# Code Review: P2-002

**Task:** Unit arithmetic: dimensional checking for + - * / ^
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-002-unit-arithmetic
**Iteration:** 3 (post-improve × 2)

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness | `src/Calc.Core/Units/UnitNaming.cs` | 38 | `UnitNaming.Power` uses `$"{baseName}^{exponent}"` with culture-sensitive integer formatting. On `sv-SE` (and any locale whose `NumberFormatInfo.NegativeSign` is U+2212 instead of ASCII `-`), `Power("m", -2)` produces `"m^−2"` (Unicode minus U+2212) instead of `"m^-2"` (ASCII hyphen-minus). This was verified: `(5 m)^-1` outputs `0.2 m^−1` on the dev machine. The display name is baked into the `UnitDimension` record and propagated verbatim to output, so all users on non-ASCII-minus locales see incorrect unit suffix characters. | Change to `$"{baseName}^{exponent.ToString(System.Globalization.CultureInfo.InvariantCulture)}"`, or equivalently use `FormattableString.Invariant($"{baseName}^{exponent}")`. |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/Units/UnitNamingTests.cs` | — | `UnitNaming.Power` has no test for negative exponents (e.g. `Power("m", -2)` → `"m^-2"`). The bug in finding #1 is directly untested. `UnitArithmetic.CombinePower` with a negative integer exponent (e.g. `(5 m)^-2`) is also not tested end-to-end. | Add `[InlineData("m", -2, "m^-2")]` to the `Power_AppendsCaret_WhenExponentAboveOne` theory (or a new `Power_NegativeExponent_UsesAsciiMinus` test). Add `Power_UnitBaseNegativeExponent_ProducesInverseDimension` in `UnitArithmeticTests`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.UnitMismatch`, correct `SourceSpan`, `Hint` present on all mismatch paths. Messages include `[L]`/`[T]` dimension summaries. No bare exceptions for expected failures. |
| Input Validation | PASS | `null / unit` DisplayName is set correctly (`"1/m"`). Null-dimensionless fast paths are handled. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields. No stuttering. XML doc comments on all public types and methods. |
| Code Organization | PASS | All new code in `Calc.Core/Units` and `Calc.Core/Evaluation`. No I/O or console dependencies in `Calc.Core`. Module boundary respected. Dependency flow is correct. |
| Correctness | FAIL | `UnitNaming.Power` formats the integer exponent with culture-sensitive formatting, producing a Unicode minus sign instead of ASCII `-` on `sv-SE` locale. Output contains U+2212 instead of U+002D for negative exponents. |
| Test Quality | FAIL | No test for `UnitNaming.Power` with a negative exponent. The `CombinePower` path with a negative integer exponent is not tested. |

## Test Coverage
- Coverage: 94.6% line (passes the 80% gate)
- Total tests: 1363 (906 core, 144 golden, 234 integration, 70 REPL, 9 IO)
- All tests pass

## Summary

All previously identified findings (8 from iteration 1, 1 from iteration 2) have been resolved. The code is structurally sound — error handling, module boundaries, naming, and main-path correctness are all in good shape. One new medium-severity correctness issue was identified on this pass: `UnitNaming.Power` uses culture-sensitive integer formatting for the exponent, producing a Unicode minus sign (U+2212) instead of the ASCII hyphen-minus (U+002D) on `sv-SE` and similar locales. Verified on the dev machine: `(5 m)^-1` outputs `0.2 m^−1`. A companion test gap means this bug is not caught by the test suite.
