# Code Review: P3-014

**Task:** Statistics: sum, mean, count, min, max (vector + scalar min/max)
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-014-statistics
**Iteration:** 2 (post-improve)

## Verdict: PASS

## Findings

No findings. All three findings from the first review are confirmed resolved.

| # | Severity | Category | File | Line | Finding | Resolution |
|---|----------|----------|------|------|---------|------------|
| ~~1~~ | ~~Medium~~ | ~~Test Quality~~ | — | — | ~~No FsCheck property tests for statistics~~ | Fixed: 4 `[Property]` methods added to `BuiltinFunctionPropertyTests` (`Sum_SingleElement_EqualsElement`, `Mean_SingleElement_EqualsElement`, `ScalarMin_IsCommutative`, `Count_EqualsLength_WhenNoNaN`) |
| ~~2~~ | ~~Low~~ | ~~Test Quality~~ | — | — | ~~NaN in first position for two-scalar min/max untested~~ | Fixed: `[InlineData("min NaN 3", "NaN")]` and `[InlineData("max NaN 3", "NaN")]` added to `MinMax_WithNaN_PropagatesNaN` |
| ~~3~~ | ~~Low~~ | ~~Test Quality~~ | — | — | ~~No integration test for count and vector-form min~~ | Fixed: `[InlineData("count [1, NaN, 3]", "2")]` and `[InlineData("min [3, 1, 4, 1, 5]", "1")]` added to `Cli_Statistics_PrintsResultExit0` |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with correct `ErrorKind` (`EmptyCollection`, `Type`, `Arity`) on every failure path. Error messages include location (`col N`) and helpful hints. `ErrorKind.EmptyCollection` appended correctly without disturbing existing ordinals. `KindToken` renders it `"empty-collection"` (verified by test). |
| Input Validation | PASS | Empty vector → `EmptyCollection` for `mean`/`min`/`max`; zero-length vector → `0` for `sum`/`count`; non-vector args → `Type` via `RequireVector`; NaN elements propagate correctly; non-numeric elements (`true`, `bool`, `complex`) raise `Type` via `ToDecimal`. |
| Naming | PASS | `PascalCase` method names; `camelCase` parameters and locals. XML doc comments on all new public-surface additions and private helpers (`Sum`, `Mean`, `Count`, `MinMax`, `ContainsNaN`, `RequireVector`). No stuttering. |
| Code Organization | PASS | All new production code in `Calc.Core/Functions/BuiltinFunctions.cs`. Zero I/O dependencies. Helpers `RequireVector` and `ContainsNaN` are private. Dependency flow unchanged. |
| Correctness | PASS | `mean` always float-promotes; `sum` preserves natural type (float element → float, integer-only → integer). `min`/`max` return the original element (type preserved). NaN check precedes `ToDecimal` call so NaN values in mixed vectors do not trigger spurious type errors. Dual-arity dispatch is correct: 1 scalar arg → `Arity`, not `Type`. All six observables verified against the real binary and match the task YAML exactly. |
| Test Quality | PASS | 4 FsCheck `[Property]` tests cover statistics identities. NaN in both argument positions for 2-scalar min/max is tested. All eight task-YAML behaviors have explicit test coverage. Integration tests exercise the real binary for all five functions including error paths. Golden corpus has 12 locked `#=>` cases. `EveryBuiltin_HasInfoMetadata` guards `:info` completeness. |

## Test Coverage
- Coverage: 95.0% (above 80% minimum)
- All behavior tests pass (1695 core tests, 369 integration tests, 264 golden tests; 0 failures)

## Summary
All three findings from the first review have been addressed with targeted, correct test additions. The implementation was already functionally sound; the improve phase added 4 FsCheck property tests, 3 NaN-first-position inline data cases, and 2 CLI integration theory entries. Code quality is high throughout: error handling is consistent with the project's CalcError model, float-promotion semantics are correct and documented, and the dual-arity min/max dispatch handles every edge case correctly. No new issues were identified.
