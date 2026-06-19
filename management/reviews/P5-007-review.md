# Code Review: P5-007

**Task:** --complex on|off and --strict mode: domain errors, dimensionless trig, comparison strictness, underflow warning
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-007-complex-strict-modes

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with correct `ErrorKind` values (Domain, UnitMismatch), spans, and hints. No bare exceptions for user-facing failures. `InvalidOperationException` reserved only for programmer bugs (unrecognised builtin names). |
| Input Validation | PASS | Null prevented by type system. Empty/blank handled by Session before evaluation. All task-specified inputs (`sqrt(-1)`, `sin(5 m)`, `5 m < 3 s`, underflow, `(-1) ^ 0.5`) handled correctly with clear errors. |
| Naming | PASS | `_complex`, `_strict`, `WithComplexStrict`, `WarnIfUnderflow`, `IsPureAngle`, `RequireAngleOrDimensionless`, `RequireDimensionless`, `IsZeroMagnitude`, `SetStrict`, `SetComplex` all follow conventions. XML doc comments on all public/internal types and members added in this task. |
| Code Organization | PASS | `Calc.Core` has no I/O dependencies. Underflow warning flows through `_warnings` builder; stderr writing stays in `Program.cs`. Dependency flow Cli→Repl→IO→Core respected. `readonly` fields and `With*` copy constructors maintain immutability. `complex`/`strict` are defaulted so all existing callers compile unchanged. |
| Correctness | PASS | All gating logic is correct. Previous review's High finding (Power operator negative-base fractional-exponent path not gated) is now fixed: `Power` accepts `bool complex, bool strict` parameters and gates `(!complex \|\| strict)` at Evaluator.cs:2264. The gate also flows through elementwise `.^` operations via `PowerElement`. `WarnIfUnderflow` correctly covers Mul/Div/Pow with the both-nonzero guard (excludes `0 * 5`). Underflow warning is non-fatal (exit 0). |
| Test Quality | PASS | Full coverage of all 7 behaviors via unit tests (BuiltinFunctionsTests, EvaluatorTests), golden tests (StrictComplexGoldenTests), integration tests (CliTests), and REPL tests (ReplCommandsTests). All three operator paths tested for underflow (Mul/Div/Pow). Power gate tested at both unit and integration level. |

## Test Coverage
- Coverage: 94.4% (well above 80% minimum)
- Missing coverage: none identified

## All Behaviors from Task YAML Verified

| Behavior | Test(s) |
|----------|---------|
| 1. Default `sqrt(-1)` → `0+1i` | `Sqrt_DefaultMode_PromotesToComplex` (golden), `Apply_SqrtNegative_DefaultParams_UnchangedPromotion` (unit), `Cli_Default_SqrtNegative_PromotesExit0` (integration) |
| 2. `--complex off` + `sqrt(-1)` → `Error[domain]` | `Sqrt_ComplexOff_RaisesDomain` (golden), `Apply_SqrtNegative_ComplexOffOrStrict_RaisesDomain` (unit), `Cli_ComplexOff_SqrtNegative_DomainErrorExit3` (integration) |
| 3. `--strict` + `sqrt(-1)` → `Error[domain]` | `Sqrt_StrictMode_RaisesDomain` (golden), `Cli_Strict_SqrtNegative_DomainErrorExit3` (integration) |
| 4. `--strict` + `sin(5 m)` → unit error | `Apply_StrictSin_UnitBearingNonAngle_RaisesUnitMismatch` (unit) |
| 5. `--strict` + `5 m < 3 s` → error | `Compare_IncompatibleUnits_RaisesUnitMismatch_DefaultAndStrict` (unit), `Cli_Strict_IncompatibleUnitComparison_Exit3` (integration) |
| 6. `--strict` underflow → `Warning[underflow]`, exit 0 | `Multiply_StrictUnderflowToZero_EmitsWarning_AndReturnsZero` (unit), `Cli_Strict_Underflow_WarnsToStderr_Exit0` (integration) |
| 7. REPL `:strict`/`:complex` share one code path | `Dispatch_StrictThenSqrtNegative_RaisesDomain`, `Dispatch_ComplexOffThenSqrtNegative_RaisesDomain` (REPL tests) |

## Definition of Done Verified

- [x] All behavior tests pass (7 behaviors, full test suite green)
- [x] Observable output works as specified (all three CLi observables verified manually)
- [x] Test coverage >= 80% (94.4%)
- [x] No build warnings or analyzer errors
- [x] `--help` text clarifies `--strict` and `--complex` behavioural effects (Program.cs lines 727-732)
- [x] Golden test added for `--complex off`/`--strict` `sqrt(-1)` domain errors and default promotion (`StrictComplexGoldenTests.cs`)
- [x] Integration test exercises the real binary: strict comparison error and underflow warning to stderr (`CliTests.cs` lines 3967-3983)

## Previous Findings Status

All findings from iterations 1 and 2 are resolved:
- Iteration 1: `atan2` strict param, sqrt `Info` description, Div/Pow underflow tests, `CommandNames` count — all fixed.
- Iteration 2 (High): `Power` operator negative-base fractional-exponent complex-promotion gate — **fixed**. `Power` now accepts `bool complex, bool strict`, gates at line 2264, tests at EvaluatorTests.cs lines 2545-2610, integration tests at CliTests.cs lines 3995-4022.

## Summary

The implementation is complete and correct. The single High finding from the previous review — the `Power` operator's complex-promotion gate for `(-1) ^ 0.5` — is resolved. All seven task behaviors are implemented and covered by tests at unit, golden, and integration levels. No new issues were found.
