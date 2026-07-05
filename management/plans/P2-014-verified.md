# Verification Report: P2-014

**Task:** Allow general expressions as the coefficient in custom unit definitions
**Verified by:** AI
**Date:** 2026-07-05
**Branch:** feature/P2-014-general-expr-unit-coefficient
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3849 tests total (181+454+2393+187+634), 0 failed |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 22 smoke checks, all `ok`, `smoke: PASS` |
| Coverage | 94.7% | Meets >= 80% threshold |
| `python3 scripts/gen-golden.py --check` | PASS | 344 golden examples, corpus fresh |
| `scripts/validate-tasks.py` | PASS | 105 task file(s) valid |
| `scripts/reconcile-backlog.sh` | PASS | 105 task(s) consistent with git, 0 warnings |

Full gate: `./scripts/ci-local.sh` exited 0 (`=== ci-local: PASS ===`).

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "unit rpm = (2*pi/60) rad/s; 60 rpm => rad/s"
6.28318530718 rad/s
EXIT:0
```

Expected: `6.28318530718 rad/s`, exit 0 (previously: `Error[parse] at col 12/13: expected a unit name`, exit 2).
Result: MATCH

## Behaviors Verified

| # | Behavior | Test(s) | Status |
|---|----------|---------|--------|
| 1 | `unit rpm = (2*pi/60) rad/s` (spec §6, verbatim) parses and registers successfully | `ParseUnitDefinition_ParenExprCoefficient_ProducesNode`, `Evaluate_ParenExprCoefficient_ConvertsUserUnit`, `Cli_ExprCoefficientUnit_PrintsResultExit0` | PASS |
| 2 | `unit rpm2 = 0.1047197551 rad/s` (bare literal coefficient) behavior unchanged | `Evaluate_BareLiteralCoefficient_Unchanged` | PASS |
| 3 | `unit foo = 2*3 m` (unparenthesized expression coefficient) parses consistently with parenthesized form | `ParseUnitDefinition_UnparenExprCoefficient_Registers`, `Evaluate_ExprCoefficient_Consistent` (2 `[InlineData]` cases) | PASS |
| 4 | `unit bad = (1/0) s` (erroring expression coefficient) raises `CalcError`, not a crash | `Evaluate_DivByZeroCoefficient_RaisesDivisionByZero`, `Cli_DivByZeroCoefficient_WritesStderrExit3` | PASS |

Ran targeted filter across all 4 behaviors plus the review-fix regression and complex-coefficient
edge case (`dotnet test --filter "FullyQualifiedName~Evaluate_ParenExprCoefficient_ConvertsUserUnit|...`):
11 of 11 matched tests passed, 0 failed.

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | targeted `dotnet test --filter` run: 11/11 pass | PASS |
| 2 | Observable output works as specified | CLI run above: exact match, exit 0 | PASS |
| 3 | Test coverage >= 80% | `ci-local.sh` coverage step: 94.7% | PASS |
| 4 | No build warnings or analyzer errors | `ci-local.sh` build step: 0 Warning(s), 0 Error(s) | PASS |
| 5 | Golden test added for spec §6 `unit rpm = (2*pi/60) rad/s` example | `docs/golden/examples.md` new `#=>` line; `tests/Calc.Golden.Tests/golden-examples.tsv` regenerated (344 examples, corpus fresh) | PASS |
| 6 | Integration test exercises the real binary | `Cli_ExprCoefficientUnit_PrintsResultExit0`, `Cli_DivByZeroCoefficient_WritesStderrExit3` in `tests/Calc.Integration.Tests/CliTests.cs` (launch real binary via `RunCli`) | PASS |

## Code Review

Branch A: existing `management/reviews/P2-014-review.md` verdict is **PASS** (iteration 2, after
the iteration-1 High finding was fixed in commit `2f2b78e`). Trusted, with a spot-check of 3 items,
all clean:

| Check | Status |
|-------|--------|
| Error site: `CoerceUnitCoefficient` (`Evaluator.cs:844-856`) raises `CalcError(ErrorKind.Type, span, ...)` with a `hint` on both the unit-bearing and non-numeric arms — matches the codebase's `CalcError` discipline | PASS |
| Public symbol: `UnitDefinition.Coefficient` (`Ast/UnitDefinition.cs`) has an updated XML `<param>` doc describing the new `Expr` type and the eval-time fold | PASS |
| Test fidelity: `ParseUnitDefinition_ParenExprCoefficient_ProducesNode`, `Evaluate_ComplexCoefficient_RaisesType`, `Evaluate_IntegerUnitBearingCoefficient_RaisesType` in the actual test files match exactly what the plan/review describe (asserted node shape, `ErrorKind.Type`) | PASS |

No issues found in the spot-check; Branch B (full re-audit) was not required.

## Commits

| Hash | Message |
|------|---------|
| fb63b18 | docs(plan): add implementation plan for P2-014 |
| 0e0b50e | chore(task): mark P2-014 as planned |
| added7f | chore(task): mark P2-014 as in_progress |
| 51459a1 | test(parser): add failing tests for general expr unit coefficient |
| 4d4b05a | test(eval): add failing tests for general expr unit coefficient |
| 3e0fda6 | feat(parser): allow general expressions as unit-definition coefficients |
| 6d4ee9a | docs(plan): fix expected value in P2-014 coefficient consistency test |
| 68b8c4c | test(golden): add spec §6 rpm example for expr unit coefficient |
| d3ce9cc | docs(changelog): document general expr unit coefficient fix |
| 74ba7a0 | chore(task): mark P2-014 as review |
| c5a9314 | docs(review): add review with findings for P2-014 |
| 2f2b78e | fix(units): guard IntegerValue coefficient against unit-bearing values |
| 0d52e84 | docs(review): add improvement report for P2-014 |
| 070927b | docs(review): add passing review for P2-014 |

All 14 commits carry `Refs: P2-014`; conventional commit format throughout; TDD pattern visible
(`test(...)` commits `51459a1`/`4d4b05a` precede `feat(...)` commit `3e0fda6`).

## Files Changed

| File | Action | Lines +/- |
|------|--------|-----------|
| `src/Calc.Core/Ast/UnitDefinition.cs` | modified | +7/-1 |
| `src/Calc.Core/Parsing/Parser.cs` | modified | +/- (broadened coefficient gate, `_inUnitCoefficient` flag, `ParseCoefficientExpr`, dropped coefficient fold from dimension computation, removed `ReadNumericCoefficient`) |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified | +23/-6 (`RegisterUserUnit` folds coefficient at eval time via `CoerceUnitCoefficient`) |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified | +new parser tests for expr coefficients |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified | +46 (new evaluator tests, incl. regression fix) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | +22 (2 new CLI integration tests) |
| `docs/golden/examples.md` | modified | +1 (spec §6 golden example) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated | 344 examples, fresh |
| `CHANGELOG.md` | modified | +1 |
| `management/backlog.yaml`, `management/tasks/P2-014.yaml` | modified | status tracking |
| `management/plans/P2-014-plan.md`, `-improved.md`, `management/reviews/P2-014-review.md` | added | process artifacts |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
