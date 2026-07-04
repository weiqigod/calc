# Verification Report: P3-023

**Task:** Make median, variance, and stdev unit-aware like mean and sum
**Verified by:** AI
**Date:** 2026-07-04
**Branch:** feature/P3-023-unit-aware-median-variance-stdev
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet build` | PASS | 0 Warning(s), 0 Error(s) |
| `dotnet test` | PASS | 3804 tests (176+451+2362+187+628), 0 failures |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 21/21 smoke checks OK |
| Coverage | 94.6% | Meets >= 80% threshold |
| `./scripts/ci-local.sh` | PASS | Full authoritative gate, exit 0 (`=== ci-local: PASS ===`) |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "median [180 cm, 175 cm, 183 cm]"
180 cm
```

Expected: `180 cm` (task YAML observable field: "currently: `180`, unit dropped").
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `median [180 cm, 175 cm, 183 cm]` → `180 cm` (same unit as `mean`) | `UnitStats2_CarriesUnit("median [180 cm, 175 cm, 183 cm]", "180 cm")`; confirmed live via CLI | PASS |
| 2 | `stdev [180 cm, 175 cm, 183 cm]` carries `cm` unit | `UnitStats2_CarriesUnit("stdev [180 cm, 175 cm, 183 cm]", "4.04145188433 cm")`; confirmed live via CLI | PASS |
| 3 | `variance [180 cm, 175 cm, 183 cm]` carries SQUARED unit `cm^2` | `UnitStats2_CarriesUnit("variance [180 cm, 175 cm, 183 cm]", "16.3333333333 cm^2")`; confirmed live via CLI | PASS |
| 4 | Empty collection (`median []`/`variance []`/`stdev []`) unit-awareness does not alter existing error/NaN behavior | `UnitStats2_Empty_StillRaisesEmptyCollection`; confirmed live via CLI (`Error[empty-collection]`, exit 3, for all three) | PASS |
| 5 | `median [1, 2, 3]` (dimensionless) unchanged, no spurious unit | `UnitStats2_Dimensionless_Unchanged`; confirmed live via CLI (`median [1, 2, 3]` → `2`) | PASS |

Additional edge cases verified by the same theory family (not required by task behaviors but part of the completeness contract): single-element domain error (`UnitStats2_SingleElement_StillRaisesDomain`), NaN propagation with units (`UnitStats2_WithNaN_StillPropagatesNaN`), incompatible-unit mismatch (`UnitStats2_IncompatibleUnits_RaisesUnitMismatch`). CLI integration test `Cli_UnitStats2_PrintsResultExit0` exercises the real binary for all three functions.

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test --filter "FullyQualifiedName~UnitStats2"` — 25/25 Core theories + 3/3 CLI integration tests pass | PASS |
| 2 | Observable output works as specified | `median [180 cm, 175 cm, 183 cm]` → `180 cm` (see above) | PASS |
| 3 | Test coverage >= 80% | 94.6% overall (ci-local.sh coverage step) | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` — 0 Warning(s), 0 Error(s) | PASS |
| 5 | Golden test added for unit-bearing median/variance/stdev, incl. squared-unit case | `tests/Calc.Golden.Tests/golden-examples.tsv` + `docs/golden/examples.md` updated; golden corpus fresh (`gen-golden: fresh — 341 golden example(s)`) | PASS |
| 6 | Integration test exercises the real binary | `Cli_UnitStats2_PrintsResultExit0` in `tests/Calc.Integration.Tests/CliTests.cs` | PASS |

## Code Review

Branch A: an existing `management/reviews/P3-023-review.md` with verdict **PASS** was found and trusted, with a spot-check:

| Check | Status | Notes |
|-------|--------|-------|
| Error site uses `CalcError` with correct `ErrorKind` | PASS | Live-verified `median []` / `variance []` / `stdev []` all raise `Error[empty-collection]` with hint text, exit code 3, unchanged from pre-existing behavior |
| Public/documented symbol has XML doc comment | PASS | `Median`, `Variance`, `Stdev` doc comments updated in the diff to describe unit behavior (stale "deferred to P3-019" comment on `Median` removed) |
| Test tests what it claims | PASS | Re-ran `UnitStats2_*` theory family (25 cases) directly — each input/expected pair matches live CLI output |
| Naming / no stuttering | PASS | New `ReattachAggregateUnit(UnitDimension?, CalcValue, bool)` overload is a legitimate overload, not stuttering |
| `Calc.Core` I/O boundary | PASS | Only `src/Calc.Core/Functions/BuiltinFunctions.cs` touched in `src/`; no I/O/console/filesystem dependency introduced |
| `decimal` used (not `double` off float64 path) | PASS | `Variance`/`Stdev`/`Median` all operate on `decimal` (sqrt uses `double` internally only as pre-existing `Norm`-style computation, unchanged by this diff) |

Spot-check clean — no issues found beyond what the original review already covered.

## Commits

| Hash | Message |
|------|---------|
| `36b787e` | docs(plan): add implementation plan for P3-023 |
| `9ca6828` | chore(task): mark P3-023 as planned |
| `4f5bba3` | chore(task): mark P3-023 as in_progress |
| `cd0ad4f` | refactor(funcs): split ReattachAggregateUnit into unit-taking overload |
| `606d588` | test(funcs): add failing tests for unit-aware median/variance/stdev |
| `203f3ce` | feat(funcs): make median, variance, and stdev unit-aware |
| `b4203a2` | test(funcs): add golden corpus, CLI integration tests, and docs for P3-023 |
| `efa7e21` | chore(task): mark P3-023 as review |
| `ae5e68e` | docs(review): add passing review for P3-023 |

All 9 commits carry `Refs: P3-023`; conventional commit format throughout; TDD pattern visible (`test` commit `606d588` precedes `feat` commit `203f3ce`).

## Files Changed

| File | Action | Lines +/- |
|------|--------|-----------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modified | +40/-16 |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modified | (new `UnitStats2_*` theory family) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | (new `Cli_UnitStats2_PrintsResultExit0` theory) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified | (new golden rows) |
| `docs/golden/examples.md` | modified | (new documented examples) |
| `CHANGELOG.md` | modified | (Fixed entry for P3-023) |
| `management/backlog.yaml` | modified | (task status tracking) |
| `management/tasks/P3-023.yaml` | modified | (task status tracking) |
| `management/plans/P3-023-plan.md` | added | implementation plan |
| `management/reviews/P3-023-review.md` | added | code review (verdict PASS) |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
