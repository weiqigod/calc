# Code Review: P1-012

**Task:** factorial, nCr, nPr with domain/overflow handling
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-012-factorial-ncr-npr

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | The `nCr` overflow code path (lines 548–550 of `BuiltinFunctions.cs`) has **zero test coverage**. The `OverflowFor("nCr", span)` branch is confirmed reachable (`nCr 10000 5000` → `Error[overflow]`) but no unit test exercises it. Only `nPr` overflow is covered. | Add a unit test: `Assert.Equal(ErrorKind.Overflow, Interpreter.TryRun("nCr 10000 5000").Error!.Kind)` (or similar large n/r). |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | The `ToNonNegativeInteger` "argument is too large" branch (lines 574–577 of `BuiltinFunctions.cs`) has **zero test coverage**. This path triggers when the argument is a positive integer exceeding `long.MaxValue` (e.g. `factorial 99999999999999999999`). The branch is confirmed reachable and produces the correct `Error[domain]`, but no unit test covers it. | Add a unit test: `Assert.Equal(ErrorKind.Domain, Interpreter.TryRun("factorial 99999999999999999999").Error!.Kind)` |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with the correct `ErrorKind` and `SourceSpan`. Factorial uses a `hint`. `nCr`/`nPr` use `OverflowFor` helper (no hint — consistent with gcd/lcm/rem overflow path). No swallowed exceptions. Non-numeric inputs correctly raise `ErrorKind.Type` via `ToDecimal`. |
| Input Validation | PASS | Null not possible (non-nullable types). Empty expression handled upstream. Negative → `Domain`. Fractional → `Domain`. Complex → `Type`. Boolean → `Type`. Very large argument → `Domain`. `r > n` → `0`. All spec edge cases behave correctly. |
| Naming | PASS | `PascalCase` types, `camelCase` locals, private helpers appropriately named. No stuttering. XML `///` doc comments on all three new private methods (`Factorial`, `Npr`, `Ncr`) and the `OverflowFor` helper (no doc needed, it's private). |
| Code Organization | PASS | All changes are pure numeric code in `Calc.Core.Functions`. No I/O, console, or filesystem dependency introduced. Module boundary preserved. New helpers (`ToNonNegativeInteger`, `FromCountingResult`, `Render`, `OverflowFor`) are all `private`. |
| Correctness | PASS | `decimal` arithmetic throughout (not `double`). `checked` keyword correctly triggers `OverflowException` on decimal multiplication. `factorial 27` computes correctly (`1.08889e28`), `factorial 28` overflows. `nCr 52 5 = 2598960` (poker hands verified). `nCr 50 25 = 126410606437752` (verified). Symmetry identity holds. `nPr n r = nCr n r * r!` identity holds (property test). Ordering of validation checks (fractional before negative) is correct. The `Render` helper safely handles values outside `long` range via the `d >= long.MinValue && d <= long.MaxValue` guard. |
| Test Quality | FAIL | Happy-path, domain-error, overflow, and arity tests are present. Property tests (`Ncr_IsSymmetric`, `Npr_Equals_Ncr_Times_RFactorial`) verify mathematical invariants. Golden tests added (6 examples). Integration tests cover value output and `Error[domain]`/`Error[overflow]` with real binary. **Missing:** unit test for `nCr` overflow (lines 548–550 uncovered) and for `ToNonNegativeInteger` argument-too-large path (lines 574–577 uncovered). |

## Test Coverage
- Overall coverage: 94.3% (min 80%) — gate passes
- `BuiltinFunctions.cs` line coverage: 96.25%, branch coverage: 93.07%
- Missing coverage (P1-012 specific):
  - Lines 548–550: `nCr` `OverflowException` catch block — no unit test for `nCr` overflow
  - Lines 574–577: `ToNonNegativeInteger` `d > long.MaxValue` branch — no unit test for oversized argument

## Summary

The implementation is correct and well-structured. All six task behaviors from the YAML are covered by tests, and the mathematical edge cases (symmetry, `r > n`, `n = 0`, `r = 0`) are validated. Two code paths introduced by this task have zero unit test coverage: the `nCr` overflow handler and the `ToNonNegativeInteger` oversized-argument guard. Both paths work correctly (verified manually), but the completeness contract requires tests for both happy and sad paths before a task is marked done.
