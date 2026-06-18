# Code Review: P3-019

**Task:** Unit-aware sort and filtered comprehensions with unit predicates
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-019-unit-aware-collections

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | Medium | Correctness | `src/Calc.Core/Evaluation/Evaluator.cs` | 2532–2535 | `ReattachElementUnit` guards NaN (leaves it unit-free), but `NormalizeVectorUnits` called at the end of `EvalComprehension` cannot handle a mixed list of unit-free NaN elements and unit-bearing non-NaN elements. Both `[x for x in [NaN m, 5 m]]` and `[x for x in [5 m, NaN m]]` throw `UnitMismatch: vector mixes dimensionless and unit-bearing elements` instead of producing `[NaN, 5] m` / `[5, NaN] m`. | Remove the `element is not NaNValue` guard from `ReattachElementUnit` so NaN receives the shared unit (consistent with `BuiltinFunctions.ReattachVectorUnit` and with how indexing works: `[NaN m, 5 m][0]` → `NaN m`). `NormalizeVectorUnits` already correctly strips the unit back to bare NaN in its unit-bearing path (lines 2328–2332). Add a regression test: `[x for x in [NaN m, 5 m]]` → `[NaN, 5] m`. |
| 2 | Low | Process | `management/tasks/P3-019.yaml` | 3 | `status: backlog` — task was executed and is now in the review stage, but the YAML status field was never updated. `management/backlog.yaml` correctly shows `review` for P3-019. | Update `management/tasks/P3-019.yaml` `status` field to `review` to keep the task file consistent with the backlog index. |

## Detail on Finding #1

After P3-017 construction-time normalisation, `[NaN m, 5 m]` is stored as `VectorValue([NaN, 5]) { Unit = m }` — NaN is unit-free because `NormalizeVectorUnits` explicitly strips it (evaluator.cs lines 2328–2332) and stores `new NaNValue()` (no unit).

During comprehension iteration:
- `ReattachElementUnit` sees `NaN` and applies the guard `element is not NaNValue` → returns bare `NaN` (no unit).
- For `5`, it attaches `m` → returns `5 m`.
- The body emits `NaN` (unit-free) and `5 m` (unit-bearing).
- `NormalizeVectorUnits([NaN, 5 m])` → first element has no unit → enters the "require all dimensionless" path → fails when it finds `5 m`.

The NaN guard was intended to be "consistent with P3-017 NaN handling" but creates an inconsistency in the opposite direction: `BuiltinFunctions.ReattachVectorUnit` (used by `first`, `last`, indexing, `min`, `max`) does NOT guard NaN, so `[NaN m, 5 m][0]` correctly returns `NaN m`. The guard is the wrong fix; removing it means NaN gets `{ Unit = m }` before the body, and `NormalizeVectorUnits` handles it correctly in its unit-bearing path (which already strips NaN's unit back to bare NaN before storing it).

The fix is a one-line change:
```csharp
// Before (incorrect guard)
private static CalcValue ReattachElementUnit(VectorValue source, CalcValue element) =>
    source.Unit is { } shared && element is not NaNValue
        ? element with { Unit = shared }
        : element;

// After (remove NaN guard — NormalizeVectorUnits handles stripping correctly)
private static CalcValue ReattachElementUnit(VectorValue source, CalcValue element) =>
    source.Unit is { } shared
        ? element with { Unit = shared }
        : element;
```

This also makes `ReattachElementUnit` consistent with `BuiltinFunctions.ReattachVectorUnit`.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing errors use `CalcError` with `ErrorKind`, `SourceSpan`, and hints. No bare exceptions. |
| Input Validation | PASS | Empty vectors, dimensionless vectors, and type mismatches all handled correctly via existing infrastructure. |
| Naming | PASS | `ReattachElementUnit` follows `PascalCase`; private method with plain `//` doc (no `///` required). |
| Code Organization | PASS | All changes in `Calc.Core`; no I/O dependencies; dependency flow respected. |
| Correctness | FAIL | NaN-in-unit-vector comprehension throws `UnitMismatch` instead of propagating correctly (Finding #1). |
| Test Quality | PASS | All six task behaviors covered by unit, golden, and integration tests. Edge-case coverage for NaN is absent (a consequence of the bug). |

## Test Coverage

- Coverage: **95.2%** (well above the 80% minimum)
- All 6 task behaviors have unit tests, golden tests, and integration tests
- Missing: regression test for `[x for x in [NaN m, 5 m]]` → `[NaN, 5] m` (blocked by the NaN guard bug)

## Summary

The core implementation is clean and correct for all spec-required behaviors: `sort`, `filter`, `sortBy`, `map`, and comprehensions over unit-bearing vectors all work as specified. The code is well-structured, well-commented, and the pattern (shared helper, `v with { Elements = ... }`) is applied consistently. One correctness bug exists: the NaN guard in `ReattachElementUnit` is the wrong direction — removing it allows `NormalizeVectorUnits` to handle NaN correctly (as it already does in the vector-construction path). The task YAML status field also needs a one-line update.

---

*Run `/improve P3-019` to apply the two fixes, then `/review P3-019` again.*
