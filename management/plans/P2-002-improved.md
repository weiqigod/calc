# Improvement Report: P2-002

**Task:** Unit arithmetic: dimensional checking for + - * / ^
**Date:** 2026-06-16
**Review:** management/reviews/P2-002-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | Boolean operands in additive (`+`/`-`) expressions with a unit-bearing partner raised `ErrorKind.UnitMismatch` instead of `ErrorKind.Type` (`true + 5 m`, `5 m - false`, etc.). `CombineAdditive(null, m, ...)` fired before type validation. | Added a boolean type guard in `EvaluateBinary` immediately after the existing string guard (lines ~567-590), mirroring it exactly. The guard calls `ToDecimalOperand` on any `BooleanValue` operand, raising `ErrorKind.Type` before ANY unit-dimension combination logic runs — protecting all operators (`+`, `-`, `*`, `/`, `^`, `%`) uniformly. | ✓ tests pass (6 new `Eval_BooleanPlusOrMinusUnit_RaisesType_NotUnitMismatch` cases + 5 `Eval_BooleanArithmeticWithUnit_RaisesType` for mul/div/pow) |
| 2 | Low | No evaluator-level test for the unit-bearing-exponent path (`2 ^ (3 m)`) end-to-end. | Added `Eval_UnitBearingExponent_RaisesUnitMismatch` asserting `ErrorKind.UnitMismatch` for `"2 ^ (3 m)"`. | ✓ tests pass |
| 3 | Low | `Cli_IncompatibleUnits_WritesStderrExit3` integration test did not assert the operator column, dimension summaries, or the convert-first hint. | Extended the test to also assert `Assert.Contains("at col 5", result.Stderr)`, `Assert.Contains("[L]", result.Stderr)`, `Assert.Contains("[T]", result.Stderr)`, and `Assert.Contains("convert", result.Stderr)`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (1385 total: 928 Core, 234 Integration, 144 Golden, 70 Repl, 9 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 96.5% (Calc.Core line-rate) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 49fd609 | fix(evaluation): boolean type guard before all unit-dimension checks | #1, #2, #3 |

## Summary

3/3 findings resolved. 0 deferred.

The key fix (finding #1) places a boolean type guard early in `EvaluateBinary` — mirroring the existing string guard — so that a type error is always raised before any unit-dimension combination logic for ALL arithmetic operators. This ensures the error classification contract holds regardless of which operands carry units.
