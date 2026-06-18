# Code Review: P3-017

**Task:** Vector display with shared and normalised units
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-017-vector-unit-display
**Iteration:** 2 (post-improve)

## Verdict: PASS

## Findings

No findings.

## Previous Findings — Verification

| # | Severity | Finding | Fix Status | Verification |
|---|----------|---------|-----------|--------------|
| 1 | High | `ToDecimal(element)` in `NormalizeVectorUnits` throws `InvalidOperationException` for `NaNValue` elements | Fixed | NaN guard inserted at line 2284 of `Evaluator.cs`, after unit-compatibility checks and before `ToDecimal` call. Order is correct: unit presence and dimension compatibility are verified first (a unitless NaN in a unit vector still raises UnitMismatch), then NaN is passed through as a dimensionless `NaNValue` into the result. Two theory cases lock both leading (`[NaN m, 5 m]`) and non-leading (`[5 m, NaN m]`) positions. |
| 2 | Medium | `Evaluate_IncompatibleVectorUnits_RaisesUnitMismatch` missing `[20 degC, 50 degF]` case | Fixed | `[InlineData("[20 degC, 50 degF]")]` added at line 2188 of `EvaluatorTests.cs`. |
| 3 | Medium | `last`, `min`, `max` unit re-attachment not tested | Fixed | `Last_PreservesElementUnit`, `Min_PreservesElementUnit`, `Max_PreservesElementUnit` facts added at lines 1199, 1203, 1207 of `BuiltinFunctionsTests.cs`. |

## NaN Fix Soundness Assessment

The NaN propagation fix was verified across all code paths that handle elements of unit-bearing vectors:

- **`NormalizeVectorUnits`** (Evaluator.cs ~2284): NaN guard placed after compatibility checks — correct, because a unitless NaN in a unit vector must still raise `UnitMismatch`; only a NaN that already carries a compatible unit bypasses `ToDecimal`.
- **`EvalIndexing`** (Evaluator.cs ~2565): returns `element with { Unit = shared }` — produces `NaNValue { Unit = shared }` for a NaN element, which is well-typed and renders as `NaN <unit>` via `ValueFormatter`. Sound.
- **`sum`, `mean`, `median`, `std`** (BuiltinFunctions.cs): all guard with `ContainsNaN(v)` before iterating elements with `ToDecimal`. After P3-017 normalisation the elements are dimensionless, so `ToDecimal` succeeds on non-NaN elements. NaN propagation is handled.
- **`min`, `max`** (BuiltinFunctions.cs ~1951): `ContainsNaN` guard present before `ToDecimal` loop; `ReattachVectorUnit` applied to the result.
- **`sort`** (BuiltinFunctions.cs ~1272): rejects NaN entirely before ordering; never calls `ToDecimal` on a NaN element.
- No other code path calls `ToDecimal` directly on vector elements without a NaN guard or NaN-safe check upstream.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with `ErrorKind` and hint. NaN elements handled without reaching programmer-bug paths. |
| Input Validation | PASS | Empty vector, mixed dimensionless+unit, incompatible dimensions, absolute temperatures, and NaN elements all handled. |
| Naming | PASS | `NormalizeVectorUnits`, `MakeDimensionlessElement`, `ReattachVectorUnit` follow PascalCase. No stuttering. XML doc on public members. |
| Code Organization | PASS | All changes in `Calc.Core`; no I/O/console dependency. Dependency flow respected. `ReattachVectorUnit` is `private static`. |
| Correctness | PASS | Construction-time normalisation formula (`eu.Scale / shared.Scale`) is correct. `MakeDimensionlessElement` returns `IntegerValue` for integral magnitudes. Indexing re-attachment correct. NaN propagation consistent with IEEE and spec. |
| Test Quality | PASS | Golden tests present for `[60, 85, 120] km/h` and `[5 m, 300 cm]` → `[5, 3] m`. Integration tests cover homogeneous vector, normalised vector, and incompatible-unit error. Evaluator theory covers normalisation, incompatible units (incl. absolute temperatures), NaN, and indexing. `First`/`Last`/`Min`/`Max` unit re-attachment all tested. |

## Test Coverage
- Coverage: 95.2% (well above the 80% minimum)
- All task YAML behaviors covered by named tests

## Summary

All three findings from iteration 1 are correctly resolved. The NaN fix is architecturally sound: compatibility checks run before the NaN bypass, so invalid NaN inputs (wrong unit or no unit in a unit vector) still surface as `UnitMismatch`; only a NaN with a compatible unit is passed through dimensionlessly. No new issues were found. Code meets all project standards.
