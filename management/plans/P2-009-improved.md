# Improvement Report: P2-009

**Task:** Temperature difference units (deltaC/deltaF) and temperature arithmetic rules
**Date:** 2026-06-17
**Review:** management/reviews/P2-009-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `ApplyAdditive` "absolute on right" branch produced silently wrong results for cross-scale combinations (e.g. `5 deltaF + 20 degC` → `41 degC` instead of error). Root cause: the Evaluator contract applies `left op (right * rightFactor)`, which cannot correctly handle cross-scale `difference ± absolute` (where the absolute is the right operand). | Detect cross-scale in the "absolute on right" path and throw `CalcError(UnitMismatch)` with message "cannot mix temperature scales when adding a difference to an absolute temperature". Same-scale pairs (deltaC + degC, deltaF + degF) retain rightFactor = 1 and work correctly. Added 4 new `[Fact]` tests in `TemperatureRulesTests.cs` covering all cross-scale orderings (deltaF+degC, deltaC+degF, deltaF-degC, deltaC-degF) and 4 in `EvaluatorTests.cs`. | ✓ tests pass |
| 2 | Low | Missing test for `5 deltaC - 20 degC` (difference − absolute, same scale) promised in the plan. | Added `Eval_DifferenceMinusAbsolute_SameScale_DeltaCMinusDegC_YieldsDegC` and `Eval_DifferenceMinusAbsolute_SameScale_DeltaFMinusDegF_YieldsDegF` in `EvaluatorTests.cs`. Binary output verified: `5 deltaC - 20 degC` → `-15 degC`. | ✓ tests pass |

## Additional Coverage (beyond review scope)

Added comprehensive tests for all 4 operand orderings × all scale combinations:
- `TemperatureRulesTests.cs`: 22 new tests covering scale factor assertions, same-scale orderings (absolute+diff, absolute-diff, diff+absolute, diff-absolute × degC/degF variants), and cross-scale rejection.
- `EvaluatorTests.cs`: 14 new tests covering numeric correctness for all 4 orderings in same-scale and cross-scale, plus the 4 cross-scale UnitMismatch cases at the evaluator integration level.

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS — 1772 tests (177 golden + 9 IO + 70 REPL + 1246 core + 270 integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (line) | 94.4% |
| Coverage (branch) | 85.97% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 835782f | fix(units): correct cross-scale temperature rule and add missing tests | #1, #2 |

## Summary

2/2 findings resolved. 0 deferred. All tests pass; build and format clean.
