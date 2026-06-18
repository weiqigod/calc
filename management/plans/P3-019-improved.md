# Improvement Report: P3-019

**Task:** Unit-aware sort and filtered comprehensions with unit predicates
**Date:** 2026-06-18
**Review:** management/reviews/P3-019-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `ReattachElementUnit` NaN guard (`element is not NaNValue`) caused `NormalizeVectorUnits` to throw `UnitMismatch` for comprehensions over unit vectors containing NaN (e.g. `[x for x in [NaN m, 5 m]]`) instead of producing `[NaN, 5] m`. | Removed the `&& element is not NaNValue` clause so NaN receives the shared unit before binding, consistent with `BuiltinFunctions.ReattachVectorUnit`. `NormalizeVectorUnits` already strips unit-bearing NaN back to bare NaN in its unit-bearing path (lines 2328–2332). Updated comment to document the round-trip safety. Added three regression tests (leading NaN, trailing NaN, NaN-filter-predicate). | ✓ tests pass |
| 2 | Low | `management/tasks/P3-019.yaml` `status: backlog` while `management/backlog.yaml` correctly showed `review`. | Updated `status` field from `backlog` to `review` in the task YAML file. | ✓ verified |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2763 tests: 0 failed) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core.Tests) | 95.5% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| fadaca2 | fix(task): update P3-019 status to review | #2 |
| e3dc119 | fix(eval): remove NaN guard from ReattachElementUnit | #1 |

## Summary
2/2 findings resolved. 0 deferred.
