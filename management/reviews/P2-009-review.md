# Code Review: P2-009

**Task:** Temperature difference units (deltaC/deltaF) and temperature arithmetic rules
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P2-009-temperature-difference-units

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness | `src/Calc.Core/Units/TemperatureRules.cs` | 103–106 | Cross-scale "absolute on right" branch produces wrong results. `5 deltaF + 20 degC` evaluates to `41 degC` instead of the correct `22.78 degC`. Root cause: when the absolute is on the right, the code computes `rightFactor = right.Scale / left.Scale` (e.g. `degC.Scale / deltaF.Scale = 9/5`) and scales the RIGHT (absolute) operand, but the Evaluator always applies `effectiveRight = ScaleValue(right, rightFactor)`. In this case the LEFT (difference) should be scaled to the result unit's scale instead. For same-scale pairs (deltaC + degC, deltaF + degF) the scale ratio is 1 and the error cancels out, which is why same-scale spec examples all pass. | In `ApplyAdditive`, when the absolute is on the right, either: (a) compute `rightFactor` from the perspective of the Evaluator's "scale right" contract (i.e. set `rightFactor` to `right.Scale / right.Scale = 1` and separately apply left-to-result rescaling), or (b) document and test that cross-scale "difference + absolute" is explicitly unsupported (raise `ErrorKind.UnitMismatch`). A simpler fix: when the absolute is on the right, swap operands conceptually and delegate to the "absolute on left" branch. |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/Units/TemperatureRulesTests.cs` | — | The plan explicitly committed to a test for the "difference − absolute" secondary case (e.g. `5 deltaC - 20 degC`) asserting "it does not crash and yields a degC result." No such test was written. The plan states: *"covered by a test asserting it does not crash and yields a degC result."* | Add a `[Fact]` test (in `TemperatureRulesTests` or `EvaluatorTests`) for `5 deltaC - 20 degC`, asserting exit-0, no crash, and result unit = degC. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.UnitMismatch`, `SourceSpan`, and `hint` for both rejection paths. No bare exceptions. |
| Input Validation | PASS | Null units handled throughout; `IsAbsolute(null)` returns false. Dimensionless operands handled correctly for same-scale cases. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals. No stuttering. XML doc comments on all public types and members. `UnitResolution` follows project convention (consistent with `UnitArithmetic`, `UnitDimension` being public). |
| Code Organization | PASS | `TemperatureRules` is a pure static class in `Calc.Core/Units/` with no I/O or console dependencies. Evaluator wiring is a thin call before the generic path. Module boundary preserved. |
| Correctness | FAIL | All 8 task behaviors produce correct output. The cross-scale "absolute on right" path (Finding 1) produces wrong magnitude for `5 deltaF + 20 degC` and `5 deltaC + 20 degF` style expressions. These cases are not in the spec or task behaviors but are reachable code paths. |
| Test Quality | FAIL | All 8 task behaviors are covered by unit, golden, and integration tests. Finding 2: the plan's promised test for the "difference − absolute" secondary case is absent. Branch coverage for `TemperatureRules` is 72% (the uncovered branches are the cross-scale paths in lines 97 and 105). |

## Test Coverage
- Overall line coverage: **94.4%** (CI gate: min 80%) — PASS
- `TemperatureRules` class line coverage: **96.7%**
- `TemperatureRules` class branch coverage: **72%** — two branches on lines 97 and 105 (the null-right and null-left short-circuits within the cross-scale path) have no test

## Summary

The implementation is well-structured and correctly handles all eight task behaviors and observable outputs. The `TemperatureRules` helper cleanly isolates the spec §6 logic, error handling uses `CalcError` with proper `ErrorKind` and hints, and golden + integration coverage is comprehensive. Two findings prevent a PASS: the "absolute on right" branch in `ApplyAdditive` computes an incorrect scale factor for cross-scale operands (e.g. `5 deltaF + 20 degC` → wrong magnitude), and a test promised in the plan for the "difference − absolute" secondary case was not written.
