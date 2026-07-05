# Improvement Report: P2-014

**Task:** Allow general expressions as the coefficient in custom unit definitions
**Date:** 2026-07-05
**Review:** management/reviews/P2-014-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | `CoerceUnitCoefficient`'s `IntegerValue i => i.Value` switch arm had no `Unit: null` guard (unlike the `ScalarValue { Unit: null } s => s.Value` arm), so a unit-bearing `IntegerValue` coefficient (e.g. `unit z2 = (withUnit rad 5) m`) silently had its unit dropped instead of raising `ErrorKind.Type`. | Changed the `IntegerValue` arm to `IntegerValue { Unit: null } i => i.Value` and merged the two unit-bearing throw arms into `IntegerValue or ScalarValue => throw new CalcError(ErrorKind.Type, ...)`, so both cases share one error path with the existing "a unit coefficient must be dimensionless" message/hint. Added regression test `Evaluate_IntegerUnitBearingCoefficient_RaisesType` in `tests/Calc.Core.Tests/EvaluatorTests.cs`, next to the existing `Evaluate_ComplexCoefficient_RaisesType`. | ✓ tests pass; manually reproduced before/after against the real binary (`unit z2 = (withUnit rad 5) m; 1 z2 => m` now raises `Error[type] ... a unit coefficient must be dimensionless`, exit 3, instead of printing `5.0 m`) |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (Calc.Core.Tests 2393/2393, Calc.Golden.Tests 454/454, Calc.IO.Tests 187/187, Calc.Repl.Tests 181/181, Calc.Integration.Tests 634/634) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.68% (Calc.Core.Tests, the project containing the fixed code; matches the review's reported 94.6%, well above the 80% gate) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 2f2b78e | fix(units): guard IntegerValue coefficient against unit-bearing values | #1 |

## Summary
1/1 findings resolved. 0 deferred.

TDD note: the regression test was confirmed RED first (`Assert.Throws<CalcError>` failed with "No exception was thrown" against the pre-fix code, since `Interpreter.Run("unit z2 = (withUnit rad 5) m")` completed without error), then the `CoerceUnitCoefficient` guard was applied, turning the test GREEN. An independent Plan-agent review of the diagnosis and fix confirmed the root cause (the shared `Unit` property on the `CalcValue` base record, `src/Calc.Core/Types/CalcValue.cs:18`, is inherited by `IntegerValue` but wasn't guarded), confirmed no regression risk (no existing test or golden example relies on a unit-bearing integer coefficient being silently accepted), and confirmed the merged-arm approach matches the codebase's established `Unit is { }` / `Unit: null` guard idiom used elsewhere in `Evaluator.cs` (e.g. `EvaluateWithUnit`, line 607).
