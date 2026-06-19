# Improvement Report: P5-007

**Task:** --complex on|off and --strict mode: domain errors, dimensionless trig, comparison strictness, underflow warning
**Date:** 2026-06-19
**Review:** management/reviews/P5-007-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `atan2` dispatched in the strict path without forwarding `strict` to `Atan2()`, so unit-bearing non-angle args (e.g. `5 m`) were silently accepted in strict mode | Added `bool strict = false` parameter to `Atan2()`, calls `RequireAngleOrDimensionless` on both y and x args when `strict = true`; forwarded `strict` from the dispatch arm at line 413. Added 5 tests covering both-arg validation, allowed dimensionless and angle-unit cases, and the non-strict regression path (TDD: RED → GREEN). | ✓ tests pass |
| 2 | Medium | `Info["sqrt"]` description still said "Promotes a negative real argument to complex" — now misleading in `--complex off` / `--strict` mode | Updated to "Square root. In the default mode, promotes a negative real to complex; in strict or --complex off mode, a negative argument raises Error[domain]." | ✓ tests pass |
| 3 | Low | Underflow warning tests only covered `Mul`. `WarnIfUnderflow` also at `Div` and `Pow` branch points but untested. | Added `Divide_StrictUnderflowToZero_EmitsWarning` (`1e-28 / 1e28 → 0`), `Divide_NonStrictUnderflow_NoWarning`, `Power_StrictUnderflowToZero_EmitsWarning` (`1e-15 ^ 2 → 1e-30 underflows`), and `Power_NonStrictUnderflow_NoWarning` to lock all three operator paths. Test values verified empirically to underflow in decimal. | ✓ tests pass |
| 4 | Low | `CommandNames_ContainsAllDispatchedCommands` did not assert `:complex` or `:strict` in its exhaustive list | Added `":complex"` and `":strict"` to the list in the test. Both are already in `CommandNames` and dispatched; this ensures future regressions are caught. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (3492 total: 2181 Core + 403 Golden + 561 Integration + 179 IO + 168 Repl) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core) | 94.18% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 3b0f5f6 | fix(functions): forward strict flag to Atan2 for unit validation | #1 |
| c5c228f | docs(functions): update sqrt :info description to reflect strict/complex-off behavior | #2 |
| b8e95f5 | test(evaluator): add underflow warning tests for Div and Pow operators | #3 |
| 97b66cf | test(repl): add :complex and :strict to CommandNames exhaustive list test | #4 |

## Summary

4/4 findings resolved. 0 deferred.
