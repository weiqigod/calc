# Code Review: P2-012

**Task:** Complex numbers with units and REPL `:units` command
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P2-012-complex-numbers-with-units

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.UnitMismatch` raised for incompatible units (complex+unit mismatch). `AbsInteger` overflow is handled before unit-preservation runs. No swallowed exceptions. |
| Input Validation | PASS | Dimensionless + unit-bearing complex raises `UnitMismatch`. Complex `=>` conversion raises `Type`. Cross-scale additive case correctly handled via `ScaleComplex`. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals. `CombineComplexUnit`, `ScaleComplex`, `RenderUnits`, `UnitCategories`, `UserDefinedUnits` all follow conventions. XML docs on all public members. |
| Code Organization | PASS | All Core changes stay in `Calc.Core` (zero I/O). `UnitCatalog` reads embedded resource only. `:units` rendering lives in `Calc.Repl`, reaching data only through `Session.UnitCategories`/`UserDefinedUnits`. Dependency flow intact. |
| Correctness | PASS | All five task observables produce correct output. Cross-scale complex addition `(1+1i) km + (1+1i) m` → `(1.001+1.001i) km` verified manually. Full dimensional cancellation `(4+4i) m / (2 m)` → `2+2i` (dimensionless, no parens) correct. `Ohm*A → V` normalization works. `abs` unit-preservation correct across `IntegerValue`, `ScalarValue`, `ComplexValue`. Parenthesization guard `Imaginary: not 0m` prevents `(3) Ohm` for zero-imaginary collapse. `decimal` used throughout (no `double` off the float64 path). |
| Test Quality | PASS | All six task behaviors covered. `[Theory]` used for multi-case arithmetic and formatter tests. Error kind asserted directly (`ErrorKind.UnitMismatch`). Integration tests exercise real binary for all four arithmetic observables plus mismatch exit code 3. REPL `:units` listing tested at unit-test and integration level. Golden corpus freshly regenerated (193 examples, 4 new P2-012 cases). Property tests for `abs` idempotence/negation unaffected by unit-preservation change (dimensionless inputs). |

## Test Coverage
- Coverage: 94.0% (min 80%)
- Missing coverage: None identified for the new P2-012 paths.

## Behavior Verification

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `(3+4i) Ohm` evaluates with unit on both parts, displays `(3+4i) Ohm` | `Evaluate_ComplexWithUnit_CombinesChannels`, `Format_ComplexWithUnit_Parenthesizes`, golden | PASS |
| 2 | `(3+4i) Ohm + (1+2i) Ohm` → `(4+6i) Ohm` | `Evaluate_ComplexWithUnit_CombinesChannels`, `Cli_ComplexWithUnit_PrintsExpected_Exit0`, golden | PASS |
| 3 | `(3+4i) Ohm * (2 A)` → `(6+8i) V` (Ohm*A normalization) | `Evaluate_ComplexWithUnit_CombinesChannels`, `Cli_ComplexWithUnit_PrintsExpected_Exit0`, golden | PASS |
| 4 | `abs((3+4i) Ohm)` → `5 Ohm` (unit preserved) | `Evaluate_AbsComplexWithUnit_PreservesUnit`, `Cli_ComplexWithUnit_PrintsExpected_Exit0`, golden | PASS |
| 5 | `(3+4i) Ohm + (1+2i) V` → `CalcError(UnitMismatch)` | `Evaluate_ComplexUnitMismatch_RaisesUnitMismatch`, `Cli_ComplexUnitMismatch_ErrorsExit3` | PASS |
| 6 | REPL `:units` lists built-in categories | `Dispatch_Units_ListsBuiltinCategories`, `Cli_Repl_UnitsCommand_ListsCategories_Exit0` | PASS |
| 7 | REPL `:units` shows user-defined units after `unit foo = 2 m` | `Dispatch_Units_ListsUserDefinedAfterBuiltins`, `Cli_Repl_UnitsCommand_ShowsUserDefined_Exit0` | PASS |

## Summary

The implementation correctly threads the unit channel through complex-domain arithmetic using the same `UnitArithmetic` helpers as the real paths, so unit compatibility checks, scale factors, and derived-unit normalization (`Ohm*A → V`) all apply consistently. The formatter parenthesization is guarded correctly (only for non-zero imaginary, so zero-imaginary complex collapses to a bare real without spurious parens). The `:units` REPL command follows the established `:vars` pattern cleanly. All observables verified end-to-end on the real binary; all 1885 tests pass; coverage is 94%.
