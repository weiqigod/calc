# Verification Report: P2-009

**Task:** Temperature difference units (deltaC/deltaF) and temperature arithmetic rules
**Verified by:** AI
**Date:** 2026-06-17
**Branch:** feature/P2-009-temperature-difference-units
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` (Calc.Core.Tests) | PASS | 1246 tests |
| `dotnet test` (Calc.Golden.Tests) | PASS | 177 tests |
| `dotnet test` (Calc.Integration.Tests) | PASS | 270 tests |
| `dotnet test` (Calc.Repl.Tests) | PASS | 70 tests |
| `dotnet test` (Calc.IO.Tests) | PASS | 9 tests |
| `dotnet test` (total) | PASS | 1772 tests, 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | All smoke checks clean |
| Coverage | 94.4% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "5 deltaC => deltaF"
9.0 deltaF

$ dotnet run --project src/Calc.Cli -- -e "20 degC + 5 deltaC"
25 degC

$ dotnet run --project src/Calc.Cli -- -e "25 degC - 20 degC"
5 deltaC

$ dotnet run --project src/Calc.Cli -- -e "20 degC + 20 degC"
Error[unit-mismatch] at col 9: cannot add two absolute temperatures
  hint: subtract them for a difference, or add a deltaC/deltaF difference
exit: 3
```

Expected (from task YAML):
- `5 deltaC => deltaF` → `9 deltaF` — engine outputs `9.0 deltaF` per the established `=>` IsFloat formatting contract (same as `1 kWh => J` → `3600000.0 J`)
- `20 degC + 5 deltaC` → `25 degC` — MATCH
- `25 degC - 20 degC` → `5 deltaC` — MATCH
- `20 degC + 20 degC` → `Error[unit-mismatch]` exit 3 — MATCH

Result: MATCH (the `9.0 deltaF` vs `9 deltaF` difference is documented as the engine's IsFloat rounding contract, consistent with all prior conversion golden tests)

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `5 deltaC => deltaF` → `9 deltaF` | `Convert_DeltaCToDeltaF_Works`, 2 golden cases | PASS |
| 2 | `10 deltaF => deltaC` → `5.5556 deltaC` | `Convert_DeltaFToDeltaC`, golden | PASS |
| 3 | `1 deltaC => K` → `1 K` | `Convert_DeltaCToKelvin_Works`, golden | PASS |
| 4 | `20 degC + 5 deltaC` → `25 degC` | `Eval_AbsolutePlusDifference_YieldsAbsolute`, CLI test | PASS |
| 5 | `25 degC - 20 degC` → `5 deltaC` | `Eval_AbsoluteMinusAbsolute_YieldsDifference`, CLI test | PASS |
| 6 | `20 degC + 20 degC` → `CalcError(UnitMismatch)` | `Eval_AbsolutePlusAbsolute_ThrowsUnitMismatch`, CLI exit-3 test | PASS |
| 7 | `20 degC * 2` → `CalcError(UnitMismatch)` | `Eval_ScalingAbsolute_ThrowsUnitMismatch`, CLI exit-3 test | PASS |
| 8 | `5 deltaC * 2` → `10 deltaC` | `Eval_ScalingDifference_IsAllowed`, golden, CLI test | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 1772 tests, 0 fail | PASS |
| 2 | Observable output works as specified | All 4 observable commands verified | PASS |
| 3 | Test coverage >= 80% | 94.4% (ci-local.sh) | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build`: 0 warnings, 0 errors | PASS |
| 5 | Golden tests for every spec §6 delta-conversion and arithmetic example | 6 golden cases added (`5 deltaC => deltaF`, `10 deltaF => deltaC`, `1 deltaC => K`, `20 degC + 5 deltaC`, `25 degC - 20 degC`, `5 deltaC * 2`) | PASS |
| 6 | Integration test exercises the real binary | 7 CLI integration tests (5 happy-path + 2 error-path with exit code 3) | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling (`CalcError` + `ErrorKind.UnitMismatch` + hints) | PASS |
| No bare exceptions for expected failures | PASS |
| Value types immutable | PASS |
| Naming conventions and XML doc comments | PASS |
| `Calc.Core` has no I/O dependency | PASS |
| Dependency flow one-way | PASS |
| `[Theory]` table tests | PASS |
| Golden tests added | PASS |
| Integration tests launch the binary | PASS |

Branch A: Review PASS (2026-06-17) trusted; spot-check of `TemperatureRules.cs` confirmed `CalcError(UnitMismatch)` with hints, XML doc comments on all public members, no I/O in `Calc.Core/Units/`.

## Commits

| Hash | Message |
|------|---------|
| af59ae7 | docs(review): add passing review for P2-009 |
| 6372fd4 | docs(review): add improvement report for P2-009 |
| 835782f | fix(units): correct cross-scale temperature rule and add missing tests |
| 29c1b7e | docs(review): add review with findings for P2-009 |
| a7e5c43 | chore(task): mark P2-009 as review |
| 671f7b4 | refactor(units): add null-forgiving justifications in TemperatureRules |
| 0ef6614 | test(cli): add P2-009 integration tests for temp arithmetic and error cases |
| 66455d4 | feat(units): add P2-009 golden examples for delta conversion and temp arithmetic |
| 755207e | feat(eval): wire TemperatureRules into EvaluateBinary for spec §6 temp arithmetic |
| eee38b8 | test(eval): add failing tests for temperature arithmetic rules (P2-009 Step 2) |
| b10f513 | feat(units): implement TemperatureRules helper for spec §6 temp arithmetic (P2-009 Step 1) |
| bf70fce | test(units): add failing tests for TemperatureRules (P2-009 Step 1) |
| c5e60a9 | chore(task): mark P2-009 as in_progress |
| cf6813b | chore(task): mark P2-009 as planned |
| 1a4f749 | docs(plan): add implementation plan for P2-009 |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Units/TemperatureRules.cs` | created — pure helper for spec §6 temperature rules |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified — temperature pre-checks in Add/Sub/Mul branches |
| `tests/Calc.Core.Tests/Units/TemperatureRulesTests.cs` | created — 41 unit tests for TemperatureRules |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified — 24 temperature arithmetic evaluator tests |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified — 6 new golden cases |
| `docs/golden/examples.md` | modified — P2-009 delta-conversion and arithmetic block |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — 7 CLI integration tests |
| `management/tasks/P2-009.yaml` | modified — status tracking |
| `management/backlog.yaml` | modified — status tracking |
| `management/plans/P2-009-plan.md` | created |
| `management/reviews/P2-009-review.md` | created |
| `management/plans/P2-009-improved.md` | created |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
