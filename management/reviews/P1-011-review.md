# Code Review: P1-011

**Task:** atan2, hypot, clamp, lerp, gcd, lcm, rem builtins
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-011-multi-arg-math-builtins
**Iteration:** 3

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 431 | `Rem` returns `new ScalarValue(r, IsFloat: false)` when at least one operand is a `ScalarValue` (e.g. `rem 7.0 3`). This branch is never exercised — all unit tests pass integer operands, and the property test (`Rem_ResultIsNonNegativeAndBelowAbsDivisor`) also uses `int` values which become integer literals in the expression. | Add `[InlineData("rem 7.0 3", "1")]` and `[InlineData("rem -7.0 3", "2")]` to `Run_MultiArgBuiltins_ProducesExpected`, verifying that the scalar path returns the correct Euclidean result and that the output format is `1` (not `1.0`, since `IsFloat: false`). |
| 2 | Medium | Test Quality | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 507 | `FromDecimal` is used by `Lerp`. Its `ScalarValue` else-arm (when the result is non-integer or outside `long` range) is never tested. E.g. `lerp 0 1 0.3` → `0.3`, and `lerp 0 79228162514264337593543950335 0.5` → a large out-of-range result — both exercise the else-branch and produce correct output at the CLI level, but zero unit or integration tests assert on them. | Add `[InlineData("lerp 0 1 0.3", "0.3")]` and `[InlineData("lerp 0 10 0.3", "3")]` (or another fractional case) to `Run_MultiArgBuiltins_ProducesExpected` to cover the non-integer `ScalarValue` path in `FromDecimal`. |
| 3 | Low | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | `lcm` with negative non-`MinValue` inputs (e.g. `lcm -4 6`) exercises the `Math.Abs(ai / g * bi)` sign-correction path, but no test asserts on this. The `long.MinValue` tests cover the Overflow guard; `lcm 4 6` covers the positive path; no test covers the negative sign path. | Add `[InlineData("lcm -4 6", "12")]` and optionally `[InlineData("lcm -4 -6", "12")]` to `Run_MultiArgBuiltins_ProducesExpected`. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with the correct `ErrorKind` and `SourceSpan`. `DivisionByZero` for `rem _ 0`, `Domain` for `clamp lo > hi` and `gcd`/`lcm` non-integer args, `Overflow` for `gcd`/`lcm` `long.MinValue` inputs and `lcm` overflow. Hints present where appropriate. No swallowed exceptions. |
| Input Validation | PASS | `ToDecimal` rejects non-numeric values with `ErrorKind.Type`. `ToInteger` rejects fractional scalars with `ErrorKind.Domain`. `clamp` validates bounds before comparison. `rem` validates divisor before modulo. `Gcd`/`Lcm` guard `long.MinValue` and raise `Overflow` before calling `GcdLong`. `GcdLong` has no more `long.MinValue` substitution bug (fixed in iteration 2). |
| Naming | PASS | `PascalCase` on all types/members, `camelCase` on locals/params. `Binary`/`Ternary` adapters mirror the existing `Unary` pattern. No stuttering. XML doc comments on all private method implementations; `/// <summary>` present on all seven new bodies. |
| Code Organization | PASS | `Calc.Core` has zero I/O, console, or filesystem dependencies. P1-011 is a pure additive change to `BuiltinFunctions.cs`. Module boundaries respected. Immutable inputs (`ImmutableArray<CalcValue>`). |
| Correctness | PASS | All seven builtins produce correct results for all inputs reachable in tests and verified at the CLI. `rem` is Euclidean across all four sign combinations. `clamp` returns the original `CalcValue` operand (type preserved). `lerp` computed on `decimal` (exact, not `double`). `hypot` uses `double.Hypot` (overflow-safe, .NET 10). `lcm` divides before multiplying. `GcdLong` `long.MinValue` substitution bug (iter 2 Finding #1) is fixed — callers guard and raise `Overflow`. `FromDecimal` sets `IsFloat: true` for fractional results. |
| Test Quality | FAIL | Three branch gaps in P1-011-introduced code (Findings #1–#3 above). Previous-iteration findings fully resolved: `lcm` overflow path tested, `lcm(n,0)=0` tested, `long.MinValue` guard tested. All seven YAML behaviors covered. Property tests cover `rem` Euclidean contract, `gcd` divisibility, `hypot` symmetry, `clamp` idempotency. Integration tests cover `rem` sign, `clamp` invalid-bounds error. |

## Test Coverage
- Coverage: 96.5% overall (above 80% minimum)
- `BuiltinFunctions.cs` line coverage: 98.2%; branch coverage: 90.2%
- Missing branch coverage in P1-011 code:
  - Line 431: `ScalarValue` return arm of `Rem` (non-integer operands) — uncovered
  - Line 507: `ScalarValue` else-arm of `FromDecimal` (non-integer or out-of-range result) — uncovered

## Summary

The implementation is correct and complete for all seven builtins, including the `long.MinValue` correctness fix from iteration 2. Error handling, module boundaries, naming, and all seven task-YAML behaviors are fully compliant. Three test quality gaps remain in P1-011-introduced code: the scalar operand path in `Rem`, the non-integer/large-result path in `FromDecimal` (used by `Lerp`), and the negative operand path in `Lcm`. None represent bugs — the code is correct — but uncovered code paths violate the completeness contract. Adding three to four `InlineData` entries resolves all findings.
