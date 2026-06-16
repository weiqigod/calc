# Code Review: P1-012

**Task:** factorial, nCr, nPr with domain/overflow handling
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-012-factorial-ncr-npr

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with the correct `ErrorKind` and `SourceSpan`. `Factorial` uses a `hint`. `nCr`/`nPr` use the `OverflowFor` helper (consistent with `gcd`/`lcm`/`rem` overflow path). No swallowed exceptions. Non-numeric inputs raise `ErrorKind.Type` via `ToDecimal`. The `ToNonNegativeInteger` helper covers fractional (Domain), negative (Domain), and oversized (Domain) inputs. |
| Input Validation | PASS | Null not possible (non-nullable reference types). Negative → `Domain` with spec-exact wording. Fractional → `Domain`. Very large argument (> `long.MaxValue`) → `Domain`. `r > n` → `IntegerValue(0)`. Boolean/string inputs → `Type` via `ToDecimal`. All spec edge cases behave correctly. |
| Naming | PASS | `PascalCase` methods (`Factorial`, `Npr`, `Ncr`, `ToNonNegativeInteger`, `FromCountingResult`, `Render`, `OverflowFor`). `camelCase` locals throughout. All new helpers are `private`. XML `///` doc comments on `Factorial`, `Npr`, `Ncr`. No stuttering or redundant qualifiers. |
| Code Organization | PASS | All changes are pure numeric code in `Calc.Core.Functions.BuiltinFunctions`. No I/O, console, or filesystem dependency introduced. Module boundary preserved. New helpers (`ToNonNegativeInteger`, `FromCountingResult`, `Render`, `OverflowFor`) are `private`. `Calc.Core` boundary is maintained. |
| Correctness | PASS | `decimal` arithmetic throughout (not `double`). `checked(result * k)` correctly triggers `OverflowException` for `decimal` overflow. `factorial 27` = `1.08889e28` (largest fitting `decimal`); `factorial 28` raises Overflow. `FromCountingResult` correctly promotes over-long results to integer-origin `ScalarValue(IsFloat: false)`. `Render` helper guards `(long)d` cast with `d >= long.MinValue && d <= long.MaxValue`. `nCr` uses the incremental binomial identity (exact at every step, no rounding concern). Symmetry optimization `k = min(r, n-r)` defers overflow correctly. Spec error wording for `factorial -1` is exact match. |
| Test Quality | PASS | Happy-path `[Theory]` tables for `factorial`, `nCr`, `nPr`. Domain-error tests for negative, fractional, oversized, and both-args-negative cases. Overflow tests for `factorial 28`, `factorial 1000`, `nPr 30 30`, `nCr 10000 5000`. Arity tests for wrong-count invocations. `IsBuiltin` name-list fact. Two property tests (`Ncr_IsSymmetric`, `Npr_Equals_Ncr_Times_RFactorial`). 6 golden tests. Integration tests covering value output and `Error[domain]`/`Error[overflow]` with the real binary. All 6 task YAML behaviors covered. |

## Test Coverage
- Overall coverage: 94.7% (min 80%) — gate passes
- `Calc.Core` line coverage: 92.3%
- All previously flagged missing-coverage paths (nCr overflow handler, `ToNonNegativeInteger` oversized-argument branch) now have dedicated unit tests added in the improvement pass.

## Summary

The implementation is correct, complete, and well-tested. All six task behaviors from the YAML are verified end-to-end. The two test-coverage gaps identified in the prior review (iteration 1) — missing unit tests for `nCr` overflow and the `ToNonNegativeInteger` oversized-argument path — have been addressed and the CI gate passes cleanly with 94.7% coverage.
