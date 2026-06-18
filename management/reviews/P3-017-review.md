# Code Review: P3-017

**Task:** Vector display with shared and normalised units
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-017-vector-unit-display

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Error Handling | `src/Calc.Core/Evaluation/Evaluator.cs` | 2280 | `ToDecimal(element)` in `NormalizeVectorUnits` throws `InvalidOperationException` for `NaNValue` elements (e.g. `[NaN m, 5 m]`). `NaN m` is a valid user-constructable value; the input reaches `NormalizeVectorUnits` and crashes with a programmer-bug exception instead of a user-friendly `CalcError`. The top-level safety net in `Program.cs` catches it as `Error[runtime]` rather than the correct `ErrorKind.UnitMismatch` or NaN propagation. | Either (a) propagate NaN and produce `[NaN, 5] m` by treating `NaNValue` as a passthrough (magnitude = NaN), or (b) raise `CalcError(ErrorKind.UnitMismatch, …, "cannot normalise a NaN element")`. Either way, `ToDecimal` must not be called on a `NaNValue` in user-facing code paths. |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | 2184–2192 | The `Evaluate_IncompatibleVectorUnits_RaisesUnitMismatch` theory is missing the absolute-temperature case `[20 degC, 50 degF]` that was specified in the plan (plan §"Step 2 Tests"). The production code correctly rejects this case (verified manually: exits with `Error[unit-mismatch]`) but the test does not lock this behaviour, leaving the `Offset != 0` guard path uncovered by a named test. | Add `[InlineData("[20 degC, 50 degF]")] // absolute temperature` to `Evaluate_IncompatibleVectorUnits_RaisesUnitMismatch`. |
| 3 | Medium | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | ~1194–1196 | `ReattachVectorUnit` is applied to `Last`, `min`, and `max` in the deviation (plan §"Deviations"), but only `First_PreservesElementUnit` tests this path. There are no dedicated tests for `last [5 m, 300 cm]` → `3 m`, `min [3 m, 1 m]` → `1 m`, or `max [3 m, 1 m]` → `3 m`. Code coverage shows `ReattachVectorUnit` is 100% covered (all branches hit via `First_PreservesElementUnit`), but the `Last` and `MinMax` call sites are untested for unit-bearing vectors. A future regression in those paths would not be caught. | Add `Last_PreservesElementUnit`, `Min_PreservesElementUnit`, and `Max_PreservesElementUnit` tests mirroring the existing `First_PreservesElementUnit` test pattern. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | `ToDecimal` called on `NaNValue` in `NormalizeVectorUnits` (line 2280) throws `InvalidOperationException` — a programmer-bug exception — for a user-constructable input. All other error paths use `CalcError` correctly. |
| Input Validation | PASS | All other edge cases (empty vector, mixed dimensionless+unit, incompatible dimensions, absolute temperature) are handled and tested. |
| Naming | PASS | `NormalizeVectorUnits`, `MakeDimensionlessElement`, `ReattachVectorUnit` all follow PascalCase conventions. No stuttering or redundant qualifiers. XML doc comments on public-facing `FormatVector` and the `First`/`Last` public helpers. |
| Code Organization | PASS | All changes are in `Calc.Core`; no I/O or console dependency introduced. Dependency flow respected. `ReattachVectorUnit` is `private static` and correctly scoped to `BuiltinFunctions`. |
| Correctness | PASS | Construction-time normalisation (`eu.Scale / shared.Scale`) matches the formula in `EvaluateUnitConversion`; `300 cm → 3 m` = exact decimal. `MakeDimensionlessElement` returns `IntegerValue` for integral magnitudes (renders `3`, not `3.0`). Indexing re-attachment is correct. `First`/`Last`/`min`/`max` re-attachment logic is correct and produces expected output. |
| Test Quality | FAIL | Two test gaps: (1) absolute-temperature vector case not in the UnitMismatch theory; (2) `last`/`min`/`max` unit re-attachment not tested. |

## Test Coverage
- Coverage: 95.1% (well above the 80% minimum)
- `ReattachVectorUnit`: 100% line rate, 100% branch rate, 12 hits
- Missing coverage: absolute-temperature branch of `NormalizeVectorUnits` (reached via `[20 degC, 50 degF]` but not locked by a test); `Last` and `MinMax` call sites for `ReattachVectorUnit`

## Assessment of ReattachVectorUnit Correctness

The deviation (applying `ReattachVectorUnit` in `First`, `Last`, `min`, and `max`) is **architecturally correct**. After P3-017 construction-time normalisation, a homogeneous-unit vector stores dimensionless elements with the shared unit on `VectorValue.Unit`. Any function that extracts a single element must re-attach the shared unit, or the result will be bare. The `EvalIndexing` path (Step 3) and these four built-in functions all follow the same pattern consistently. The helper `ReattachVectorUnit` is a clean abstraction for this re-attachment. The correctness is sound; the gap is test coverage for `Last` and `MinMax`.

## Summary

The implementation is structurally correct: construction-time normalisation, the shared-unit display path, and the element-extraction re-attachment pattern are all implemented consistently and produce the specified output. The three findings are a High error-handling gap (`NaNValue` crashes `NormalizeVectorUnits`), and two Medium test gaps (missing absolute-temperature test case and missing `Last`/`min`/`max` unit re-attachment tests). All three are straightforward to fix before `/verify`.
