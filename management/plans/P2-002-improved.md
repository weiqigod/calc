# Improvement Report: P2-002

**Task:** Unit arithmetic: dimensional checking for + - * / ^
**Date:** 2026-06-16
**Review:** management/reviews/P2-002-review.md

## Resolved Findings (Iteration 1 — 8 findings)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `Mul` path discarded `MagnitudeScaleFixup` with `_`, silently producing wrong numeric results when multiplication caused full dimension cancellation with different-scale units | Applied `mulFixup` via `ScaleValue(mulResult, mulFixup)` on the Mul path, mirroring the working Div path. The fast path (`mulFixup == 1m`) avoids any work for same-scale cancellations. | ✓ tests pass |
| 2 | Critical | `null / unit` path set `DisplayName = null` on the inverted dimension, causing `1/(5 m)` to render as a bare number with invisible unit | Set `DisplayName = UnitNaming.Divide("1", invertedName)` on the inverted unit record, so `1/m` renders correctly. Variable renamed `invertedName` to avoid conflict with outer scope `rightName`. | ✓ tests pass |
| 3 | High | Task YAML `observable` section documented `2 m/s` and `5` as expected output, but division always produces floats (`2.0 m/s`, `5.0`) per spec §1539 | Updated task YAML observables to `2.0 m/s` and `5.0`; updated behavior #5 description to note float result. | ✓ tests pass |
| 4 | Medium | No test for multiplication cancellation with different-scale units (the path that triggered finding #1) | Added `Multiplicative_InvertedKmTimesM_CancelsWithScaleFixup`: constructs an inverted-km dimension and multiplies by m, asserting `unit == null` and `fixup == 0.001`. | ✓ tests pass |
| 5 | Medium | `Multiplicative_NullDividedByUnit_KeepsRightUnitNegated` did not assert `DisplayName`, leaving finding #2 directly untested | Added `Assert.NotNull(unit!.Value.DisplayName)` and `Assert.Equal("1/m", unit!.Value.DisplayName)` to the existing test. | ✓ tests pass |
| 6 | Medium | No evaluator test for `1 / (5 m)` (dimensionless divided by unit), leaving both critical correctness paths untested end-to-end | Added `Eval_DimensionlessOverUnit_ProducesInverseDimension` asserting the result carries a non-null unit with a visible `DisplayName` containing `"1/m"`. | ✓ tests pass |
| 7 | Medium | `DimensionCategory` helpers `IsOnlyMass`, `IsOnlyCurrent`, `IsOnlyTemperature`, `IsOnlyAmount`, `IsOnlyLuminosity` had 0% branch coverage with only m/km/s/h in the seeded registry | Added five `DimensionCategory_*_MismatchMessage*` tests using hand-constructed `UnitDimension` values, triggering mismatch messages for mass, current, temperature, amount, and luminosity. `UnitArithmetic` branch coverage improved from 47.59% to 72.8%. | ✓ tests pass |
| 8 | Medium | No FsCheck property tests for `UnitArithmetic`, violating CLAUDE.md requirement for property tests covering arithmetic identities and unit algebra | Added two `[FsCheck.Xunit.Property]` tests: `Additive_SameDimension_AlwaysReturnsFactorOne` (same-dimension + always returns scale factor 1 for arbitrary exponents) and `Multiplicative_UnitTimesNull_AlwaysReturnsSameUnit` (unit × dimensionless preserves unit unchanged). | ✓ tests pass |

## Resolved Findings (Iteration 2 — 1 finding)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `behaviors[2]` description still read `` `2 m/s` `` instead of `` `2.0 m/s` `` (float-suffix form), inconsistent with the `observable` field and all test assertions (both of which already used the correct form) | Updated `behaviors[2]` text in `management/tasks/P2-002.yaml` to read `` `2.0 m/s` `` | ✓ tests pass |

## Resolved Findings (Iteration 3 — 2 findings)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `UnitNaming.Power` formatted integer exponents using ambient culture, producing U+2212 (Unicode minus) instead of U+002D (ASCII hyphen-minus) on locales such as sv-SE. Verified: `(5 m)^-1` printed `0.2 m^−1` | Changed to `exponent.ToString(System.Globalization.CultureInfo.InvariantCulture)` so exponents are always ASCII | ✓ tests pass |
| 2 | Medium | No test for `UnitNaming.Power` with a negative exponent; `UnitArithmetic.CombinePower` with a negative integer exponent was also not tested end-to-end | Added `Power_NegativeExponent_UsesAsciiMinus` theory (covering -1, -2, -3) to `UnitNamingTests`; added `Power_UnitBaseNegativeIntegerExponent_ProducesInverseDimension` to `UnitArithmeticTests` | ✓ tests pass |

## Resolved Findings (Iteration 4 — 2 findings)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `UnitArithmetic.CombinePower` at line 189 embedded `decimal exponentValue` via plain interpolation, producing `"(2,5)"` on sv-SE locales | Changed to `exponentValue.ToString(System.Globalization.CultureInfo.InvariantCulture)` so the decimal separator is always a period | ✓ tests pass |
| 2 | Medium | `Power_UnitBaseFractionalExponent_RaisesUnitMismatch` only checked `ErrorKind` but not message content, leaving the locale bug undetectable | Added `Power_FractionalExponent_MessageUsesInvariantDecimal` asserting `Assert.Contains("2.5", ex.Message)` and `Assert.DoesNotContain("2,5", ex.Message)` | ✓ tests pass |

## Resolved Findings (Iteration 5 — 2 findings)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | Double-space in mismatch messages for compound/higher-power dimensions (`DimensionCategory` returns `""` for e.g. `m/s`, `m^2`; format strings produced `"cannot add  [L/T] and length [L]"` with two consecutive spaces). Both call-sites in `CombineAdditive` (lines 45 and 61) were affected. | Introduced `CategoryPrefix(dim)` private helper that appends `"<category> "` (with trailing space) only when a category name is non-empty, returning `""` for compound/uncategorised dimensions. Replaced both mismatch format-string call-sites to use `{CategoryPrefix(x)}{summary}` — producing e.g. `"cannot add [L/T] and length [L]"` (single space) for all dimension shapes. | ✓ tests pass |
| 2 | Medium | No test asserted mismatch message content for compound or higher-power dimension operands; the double-space defect was not caught by the existing test suite which only exercised simple single-base units (`m`, `s`). | Added five targeted tests in `UnitArithmeticTests.cs` covering compound left (`m/s + m`), higher-power left (`m^2 + s`), compound right (`m + m/s`), compound right acceleration (`m + m/s^2`), and compound unit vs dimensionless (`m/s + null`). Each asserts `DoesNotContain("  ", ex.Message)` and `Contains` the correct bracket summary. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (1373 tests: 916 core, 144 golden, 234 integration, 70 REPL, 9 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Core) | 94.6% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 5e7514e | fix(units): apply Mul scale fixup and restore null/unit DisplayName | iter1 #1, #2, #3 |
| c6d38e6 | test(units): add missing tests for mul-cancel fixup, null/unit DisplayName, and inverse dimension | iter1 #4, #5, #6 |
| 1a68a43 | test(units): add DimensionCategory coverage and FsCheck property tests | iter1 #7, #8 |
| 17c848f | fix(tasks): correct behaviors[2] division result to 2.0 m/s | iter2 #1 |
| a73c319 | fix(units): use invariant culture for UnitNaming.Power exponent formatting | iter3 #1, #2 |
| bfd167c | fix(units): use InvariantCulture for decimal exponent in CombinePower error message | iter4 #1, #2 |
| fcb71c6 | fix(units): eliminate double-space in mismatch messages for compound/higher-power dimensions | iter5 #1, #2 |

## Summary
15/15 total findings resolved across 5 iterations. 0 deferred.
