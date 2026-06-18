# Improvement Report: P3-004

**Task:** Construction functions: zeros, ones, identity, linspace
**Date:** 2026-06-18
**Review:** management/reviews/P3-004-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `identity 0` edge case untested — plan stated "identity 0 → empty 0×0 MatrixValue, prints []" but no test covered it | Added `[InlineData("identity 0", "[]")]` to `Run_Construction_ProducesExpected` theory in `BuiltinFunctionsTests.cs` | ✓ tests pass |
| 2 | Low | `ones 2.5` fractional domain case absent — the other three functions each had a fractional-count test but `ones` only had a negative-integer test (`ones -3`) | Added `[InlineData("ones 2.5")]` to `Run_ConstructionBadCount_RaisesDomain` theory in `BuiltinFunctionsTests.cs` | ✓ tests pass |
| 3 | Low | No FsCheck property tests for construction invariants — CLAUDE.md mandates property tests for identities | Added four `[Property]` methods to `BuiltinFunctionPropertyTests` class: `Zeros_Length_EqualsCount`, `Ones_Length_EqualsCount`, `Linspace_Length_EqualsCount`, `Linspace_TwoPoints_AreEndpoints` | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (2456 total: 1728 Calc.Core, 270 Calc.Golden, 376 Calc.Integration, 73 Calc.Repl, 9 Calc.IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core) | 95.0% line / 87.8% branch (gate: 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 28e39d2 | test(construction): add missing edge-case and property tests (P3-004) | #1, #2, #3 |

## Summary

3/3 findings resolved. 0 deferred.

All fixes were test-only additions to `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs`. No implementation code was changed — the underlying behaviour was already correct. The `identity 0` edge case (finding #1) and `ones 2.5` fractional domain case (finding #2) were simple `[InlineData]` additions to existing `[Theory]` blocks. The FsCheck property tests (finding #3) add four invariant checks: length equality for `zeros`/`ones`/`linspace`, and the endpoint identity for `linspace a b 2 == [a, b]`.
