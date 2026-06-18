# Code Review: P3-019

**Task:** Unit-aware sort and filtered comprehensions with unit predicates
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-019-unit-aware-collections
**Iteration:** 2 (post-improve)

## Verdict: PASS

## Findings

No findings.

## Review Summary

Both findings from iteration 1 were correctly resolved by the improve phase:

| Previous Finding | Resolution |
|-----------------|-----------|
| Medium — `ReattachElementUnit` NaN guard caused `UnitMismatch` in comprehensions over unit vectors containing NaN (e.g. `[x for x in [NaN m, 5 m]]`). | Guard removed. `ReattachElementUnit` now gives NaN the shared unit unconditionally, consistent with `BuiltinFunctions.ReattachVectorUnit`. `NormalizeVectorUnits` re-strips it to bare NaN in its unit-bearing path (lines 2328–2332). Round-trip verified: `[x for x in [NaN m, 5 m]]` → `[NaN, 5] m`. Three regression tests added (leading NaN, trailing NaN, NaN-filter-predicate). |
| Low — `management/tasks/P3-019.yaml` had `status: backlog`. | Updated to `status: review`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing errors use `CalcError` with `ErrorKind`, `SourceSpan`, and hints. `InvalidOperationException` used only for programmer-bug impossible states. No bare exceptions. |
| Input Validation | PASS | Empty vectors, dimensionless vectors, type mismatches all handled. `filter (_ > 99 m) [10 m, 20 m]` → `[] m` (empty unit vector). Dimension-incompatible `sort [5 m, 3 kg]` → `UnitMismatch`. |
| Naming | PASS | `ReattachElementUnit` follows `PascalCase`; private helper with plain `//` doc (no `///` required for private members). `EvalMap`/`EvalFilter`/`EvalSortBy` unchanged in signature. |
| Code Organization | PASS | All changes in `Calc.Core.Evaluation` and `Calc.Core.Functions`. Zero I/O or console dependencies. Dependency flow respected. |
| Correctness | PASS | All six task behaviors verified against the running binary. NaN round-trip (ReattachElementUnit → body → NormalizeVectorUnits) is closed and consistent with `BuiltinFunctions.ReattachVectorUnit`. `v with { Elements = ... }` pattern correctly preserves `VectorValue.Unit` in `filter` and `sortBy`. `map` intentionally returns per-element units (spec §8a), no re-normalization. |
| Test Quality | PASS | All 6 task behaviors covered by unit, golden (5 examples), and integration tests. Three NaN regression tests added. Comprehension no-filter and empty-filter edge cases covered. |

## Test Coverage

- Coverage: **95.2%** (well above the 80% minimum)
- All 6 task behaviors covered by:
  - Unit tests in `EvaluatorTests.cs` and `BuiltinFunctionsTests.cs`
  - Golden tests: 5 examples in `golden-examples.tsv`
  - Integration tests: `Cli_UnitAwareCollections_Succeeds` (4 cases) + `Cli_SortIncompatibleUnits_Exit3`
- NaN regression: 3 tests (`Eval_Comprehension_UnitVectorLeadingNaN_PreservesUnit`, `Eval_Comprehension_UnitVectorTrailingNaN_PreservesUnit`, `Eval_Comprehension_UnitPredicate_DropsNaN`)

## Summary

The implementation is clean, correct, and complete. The single shared helper (`ReattachElementUnit`) is applied consistently across all iteration sites (`EvalMap`, `EvalFilter`, `EvalSortBy`, `ExpandClause`) and correctly mirrors `BuiltinFunctions.ReattachVectorUnit`. The NaN issue identified in iteration 1 was fixed precisely as recommended. All six task behaviors, all spec-mandated observables, and the NaN edge case now work correctly and are locked by tests.

→ Run `/verify P3-019` to complete the task.
