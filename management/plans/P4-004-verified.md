# Verification Report: P4-004

**Task:** JSON import: vars-seed shape with unit attachment and json-parse errors
**Verified by:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-004-json-vars-seed-units
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3014 tests (87 Repl + 150 IO + 338 Golden + 1995 Core + 444 Integration), 0 failed |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean — 21/21 scenarios pass |
| Coverage | 94.9% | Meets >= 80% threshold |

## Observable Output

```
calc(rad, p=12)> loaded 3 bindings: g (9.80665 m/s^2), t (2.5 s), samples (vector, 3 values)
calc(rad, p=12)> 9.80665 m/s^2
calc(rad, p=12)>
```

Expected: `loaded 3 bindings: g (9.80665 m/s^2), t (2.5 s), samples (vector, 3 values)` and then `9.80665 m/s^2`
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | Given a `{"vars": {...}}` seed file with value+unit entries, when loaded, then each becomes a binding WITH its declared unit | `Process_VarsSeed_WithUnit_AttachesUnit` (IO) + `Integration_LoadVarsSeed_UnitBearingBinding` | PASS |
| 2 | Given a vars entry with no `unit` key, when loaded, then the binding is dimensionless | `Process_VarsSeed_NoUnit_DimensionlessBinding` (IO) | PASS |
| 3 | Given a vars entry whose value is an array, when loaded, then it becomes a vector binding (with the declared unit if present) | `Process_VarsSeed_ArrayValue_BecomesVector` (IO) | PASS |
| 4 | Given the params.json seed example (spec §11), when `:load params.json`, the summary reads `loaded 3 bindings: g (9.80665 m/s^2), t (2.5 s), samples (vector, 3 values)` | `Golden_ParamsJson_VarsSeed_SummaryWithUnits` (Golden) + `Golden_ParamsJson_G_RendersWithUnit` (Golden) | PASS |
| 5 | Given the same data as plain object vs vars-seed shape, when each loaded, then only vars-seed shape attaches units | `Process_VarsSeed_OnlyVarsSeedAttachesUnits` (IO) | PASS |
| 6 | Given a syntactically invalid JSON file, when loaded, then `Error[json-parse] at line N: unexpected token 'T'` is raised with trailing-comma hint | `Process_InvalidJson_ThrowsJsonParse` (IO) + `Integration_LoadBadJson_ReportsJsonParseError` (Integration) | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test` — 3014 pass, 0 fail | PASS |
| 2 | Observable output works as specified | Exact match — see observable output above | PASS |
| 3 | Test coverage >= 80% | 94.9% — ci-local.sh coverage step | PASS |
| 4 | No build warnings or analyzer errors | Build: 0 Warnings, 0 Errors | PASS |
| 5 | Golden test for spec §11 params.json vars-seed example (summary with units) | `Golden_ParamsJson_VarsSeed_SummaryWithUnits` and `Golden_ParamsJson_G_RendersWithUnit` in Calc.Golden.Tests | PASS |
| 6 | Integration test exercises the real binary (load vars-seed fixture + json-parse error case) | `Integration_LoadVarsSeed_UnitBearingBinding` and `Integration_LoadBadJson_ReportsJsonParseError` in Calc.Integration.Tests | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Input validation | PASS |
| Naming conventions | PASS |
| Code organization | PASS |
| Test quality | PASS |

Branch A: Review PASS trusted (iteration 3, verdict PASS), spot-check clean. Error site: `JsonPipeline.cs` throws `CalcError(ErrorKind.JsonParse, ...)` — correct. XML docs: `UnitValueOps` has full `/// <summary>` on type and method. Test spot-check: `Golden_ParamsJson_VarsSeed_SummaryWithUnits` exercises exact spec §11 load summary string.

## Commits

| Hash | Message |
|------|---------|
| f3d5e51 | docs(review): add passing review for P4-004 |
| e3488ec | docs(review): update improvement report for P4-004 iteration 2 |
| 21376c5 | fix(io): add null-forgiving justification comment in JsonPipeline |
| 46fe797 | docs(review): add review with findings for P4-004 |
| 7d76e47 | docs(review): add improvement report for P4-004 |
| 31b4fc9 | fix(io): precise json-parse message with extracted token detail; add pipeline tests |
| 2e7ea37 | fix(units): explicit InvalidOperationException guard in UnitFold.Build; add loop-coverage tests |
| 2bdc86f | docs(review): add review with findings for P4-004 |
| a2990d9 | chore(task): mark P4-004 as review |
| 883ca31 | chore(task): update CHANGELOG for P4-004 |
| c4d39f0 | feat(io): add params.json fixture, golden tests, and integration tests |
| 5dc57f9 | feat(io): implement vars-seed Shape 1 and json-parse error in JsonPipeline |
| ee3997d | test(io): add failing tests for vars-seed Shape 1 and json-parse error |
| d119846 | feat(io): unit-aware ImportedBinding.Descriptor renders value+unit for scalars |
| 2294a06 | test(io): add failing tests for unit-aware ImportedBinding.Descriptor |
| eacaed5 | feat(eval): add UnitValueOps.AttachUnit and Parser.ParseUnitExpression |
| 17b31b4 | test(eval): add failing tests for UnitValueOps.AttachUnit |
| 531d63e | feat(errors): add ErrorKind.JsonParse for malformed JSON during load |
| 0daf0ce | test(errors): add failing test for ErrorKind.JsonParse kebab token |
| bfa7714 | chore(task): mark P4-004 as in_progress |
| 9d975f9 | chore(task): mark P4-004 as planned |
| 69bfa3c | docs(plan): add implementation plan for P4-004 |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modified — added `JsonParse` variant |
| `src/Calc.Core/Evaluation/UnitValueOps.cs` | added — `AttachUnit` for unit stamping |
| `src/Calc.Core/Parsing/Parser.cs` | modified — added `ParseUnitExpression` |
| `src/Calc.Core/Units/UnitFold.cs` | modified — added `Build` helper with explicit guard |
| `src/Calc.IO/ImportedBinding.cs` | modified — unit-aware `Descriptor` property |
| `src/Calc.IO/JsonPipeline.cs` | modified — vars-seed Shape 1, json-parse error handling |
| `testdata/bad.json` | added — integration test fixture |
| `testdata/params.json` | added — spec §11 params fixture |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modified — JsonParse kebab token test |
| `tests/Calc.Core.Tests/UnitValueOpsTests.cs` | added — AttachUnit unit tests |
| `tests/Calc.Golden.Tests/JsonLoadGoldenTests.cs` | added — golden tests for params.json |
| `tests/Calc.IO.Tests/ImportedBindingTests.cs` | modified — Descriptor unit tests |
| `tests/Calc.IO.Tests/JsonPipelineTests.cs` | modified — vars-seed and json-parse pipeline tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — integration tests for binary |
| `CHANGELOG.md` | modified — P4-004 entry |

## Issues Found
None

## Recommendation
PASS — ready for PR and merge
