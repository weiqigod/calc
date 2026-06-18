# Verification Report: P3-019

**Task:** Unit-aware sort and filtered comprehensions with unit predicates
**Verified by:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-019-unit-aware-collections
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 2763 tests (1939 Core + 423 Integration + 319 Golden + 73 Repl + 9 IO), 0 failed |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean (21 checks pass) |
| Coverage | 95.2% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "sort [5 m, 300 cm, 1 km]"
[3, 5, 1000] m
EXIT: 0

$ dotnet run --project src/Calc.Cli -- -e "let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]; sort speeds"
[60, 85, 120, 150, 200] km/h
EXIT: 0

$ dotnet run --project src/Calc.Cli -- -e "sort [5 m, 3 kg]"
Error[unit-mismatch] at col 6: cannot combine length and mass in a vector
  hint: all vector elements must share a compatible unit
EXIT: 3

$ dotnet run --project src/Calc.Cli -- -e "let r = [280 K, 350 K, 300 K]; [x for x in r if x > 320 K]"
[350] K
EXIT: 0
```

Note: Observable #2 uses `speeds` instead of `s` — the plan documents that `s` collides with the SI symbol for seconds (spec §8a limitation). `speeds` is the variable name the spec's own §16 example uses and the intent is identical.

Expected: all four observables produce specified output at specified exit codes.
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | sort [5 m, 300 cm, 1 km] normalises to first element's unit, yields [3, 5, 1000] m | `Sort_UnitVector_NormalisesAndSortsAscending` | PASS |
| 2 | sort [5 m, 3 kg] raises CalcError with ErrorKind.UnitMismatch | `Sort_IncompatibleUnits_RaisesUnitMismatch` | PASS |
| 3 | sort homogeneous unit vector sorts numerically, once-suffixed display | `Sort_UnitVector_NormalisesAndSortsAscending` (km/h case) | PASS |
| 4 | [x for x in r if x > 320 K] over Kelvin vector keeps only [350] K | `Eval_Comprehension_UnitPredicate_KeepsMatching` | PASS |
| 5 | filter (_ < 130 km/h) speeds keeps matching elements [120, 85, 60] km/h | `Evaluate_FilterUnitPredicate_KeepsUnitBearing` | PASS |
| 6 | sortBy (x -> abs (x - 100 km/h)) speeds sorts by unit-bearing key | `Evaluate_SortByUnitKey_OrdersByUnitBearingKey` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | dotnet test: 2763 pass, 0 fail | PASS |
| 2 | Observable output works as specified | All 4 observables match expected output | PASS |
| 3 | Test coverage >= 80% | 95.2% coverage | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build`: 0 Warnings, 0 Errors | PASS |
| 5 | Golden test added for spec §7/§16 unit-sort and unit-filter examples | 5 golden examples in golden-examples.tsv | PASS |
| 6 | Integration test exercises real binary | Cli_UnitAwareCollections_Succeeds (4 cases) + Cli_SortIncompatibleUnits_Exit3 | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Naming conventions | PASS |
| Code organization | PASS |
| Test quality | PASS |

Branch A: Review PASS trusted (iteration 2, post-improve), spot-check clean. `ReattachElementUnit` private helper correctly mirrors `BuiltinFunctions.ReattachVectorUnit`. Error paths use `CalcError` with `ErrorKind.UnitMismatch` + hints. All private helpers use `//` comments (XML `///` not required for private). Dependency flow respected — changes in `Calc.Core.Evaluation` and `Calc.Core.Functions` only.

## Commits

| Hash | Message |
|------|---------|
| 688d967 | docs(review): add passing review for P3-019 |
| 106c661 | docs(review): add improvement report for P3-019 |
| e3dc119 | fix(eval): remove NaN guard from ReattachElementUnit |
| fadaca2 | fix(task): update P3-019 status to review |
| ecf3207 | docs(review): add review with findings for P3-019 |
| 3b33454 | chore(task): mark P3-019 as review |
| e107510 | test(eval): golden and integration coverage for P3-019 |
| 62cc351 | feat(eval): unit-aware filter/sortBy/map via ReattachElementUnit (P3-019) |
| acd6505 | test(eval): add failing filter/sortBy/map unit-aware tests (P3-019) |
| 48fc73e | feat(eval): unit-aware comprehension binding via ReattachElementUnit (P3-019) |
| 369e2a0 | test(eval): add failing comprehension unit-predicate tests (P3-019) |
| d1039c2 | test(funcs): lock sort unit-aware behaviour (P3-019) |
| 14a7125 | chore(task): mark P3-019 as in_progress |
| 21d5bcd | chore(task): mark P3-019 as planned |
| 9a433fe | docs(plan): add implementation plan for P3-019 |

## Files Changed

| File | Action | Notes |
|------|--------|-------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified | Added `ReattachElementUnit` helper; applied to `EvalMap`, `EvalFilter`, `EvalSortBy`, `ExpandClause`; `EvalComprehension` routed through `NormalizeVectorUnits` |
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modified | Updated `sort` self-description and XML doc to reflect unit-awareness is live |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modified | Added `Sort_UnitVector_NormalisesAndSortsAscending` (4 cases) + `Sort_IncompatibleUnits_RaisesUnitMismatch` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified | Added comprehension, filter, sortBy, map, NaN regression tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | Added `Cli_UnitAwareCollections_Succeeds` (4 cases) + `Cli_SortIncompatibleUnits_Exit3` |
| `docs/golden/examples.md` | modified | Added 5 unit-aware-collections golden examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified | Regenerated to include 5 new golden examples (314 total) |

## Issues Found

None.

## Recommendation

PASS — ready for PR and merge.
