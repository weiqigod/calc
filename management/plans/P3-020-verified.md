# Verification Report: P3-020

**Task:** JSON output for vectors and matrices, and sample scripts
**Verified by:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-020-json-vectors-matrices-samples
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 2814 tests (1974 Core + 324 Golden + 434 Integration + 73 Repl + 9 IO), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean (22 checks) |
| Coverage | 94.9% | Meets >= 80% threshold |
| Build | PASS | 0 warnings, 0 errors |

## Observable Output

Observable 1 — vector JSON:
```
{"results":[{"expr":"[1, 2, 3]","value":[1,2,3]}],"precision":12,"angle":"rad","errors":[]}
```
Expected: `{ "expr": "[1, 2, 3]", "value": [1, 2, 3] }` within results array
Result: MATCH

Observable 2 — homogeneous-unit vector JSON:
```
{"results":[{"expr":"[60, 85, 120] km/h","value":[60,85,120],"unit":"km/h"}],"precision":12,"angle":"rad","errors":[]}
```
Expected: `{ ..., "value": [60, 85, 120], "unit": "km/h" }` with single unit key
Result: MATCH

Observable 3 — sample/linear-algebra.calc:
```
-2.0
[1, 3; 2, 4]
[-2, 1; 1.5, -0.5]
[5, -6]
32
[-3, 6, -3]
5.0
EXIT:0
```
Expected: documented results with exit code 0
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `[1, 2, 3]` with `--format json` → value serialises as JSON array `[1,2,3]` | `Cli_JsonFormat_Vector_EmitsJsonArray` | PASS |
| 2 | Homogeneous-unit vector `[60, 85, 120] km/h` with `--format json` → single `"unit": "km/h"` key | `Cli_JsonFormat_UnitVector_EmitsSingleUnitKey` | PASS |
| 3 | Matrix `[1,2; 3,4]` with `--format json` → nested array `[[1,2],[3,4]]` | `Cli_JsonFormat_Matrix_EmitsNestedArray` | PASS |
| 4 | `sample/linear-algebra.calc` via `-f` → documented results, exit code 0 | `Cli_RunFile_LinearAlgebraSample_Exit0` | PASS |
| 5 | `sample/collections.calc` via `-f` → documented results, exit code 0 | `Cli_RunFile_CollectionsSample_Exit0` | PASS |
| 6 | Empty vector `[]` with `--format json` → serialises as `[]` | `Cli_JsonFormat_EmptyVector_EmitsEmptyArray` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 2814 tests, 0 fail | PASS |
| 2 | Observable output works as specified | All 3 observables match | PASS |
| 3 | Test coverage >= 80% | 94.9% | PASS |
| 4 | No build warnings or analyzer errors | Build: 0 warnings, 0 errors | PASS |
| 5 | Golden test added for spec §10 JSON vector/matrix output examples | `JsonOutputGoldenTests` (5 golden tests) | PASS |
| 6 | Integration test exercises real binary (`--format json` for unit vector + sample script run exit 0) | `Cli_JsonFormat_UnitVector_EmitsSingleUnitKey`, `Cli_RunFile_LinearAlgebraSample_Exit0`, `Cli_RunFile_CollectionsSample_Exit0` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Naming conventions | PASS |
| Code organization | PASS |
| Test quality | PASS |
| XML doc comments | PASS |
| Calc.Core I/O boundary | PASS |

Branch A: Review PASS trusted (verdict PASS with all 6 iteration-1 findings resolved). Spot-check clean:
- `JsonValueFormatter.cs` throws `InvalidOperationException` only on the programmer-bug path (FunctionValue filtered upstream in `TryRunJson`)
- XML doc comments present on all public types (`/// <summary>...`)
- `Cli_JsonFormat_ShowExpr_FunctionDef_DoesNotCrash` integration test passes and specifically exercises the crash-fix

## Commits

| Hash | Message |
|------|---------|
| 7f28b8c | docs(review): add passing review for P3-020 |
| bd00624 | docs(review): add improvement report for P3-020 |
| 9afc1cc | test(cli): add --show-expr, -f+json, and non-.calc extension tests |
| 7762da7 | fix(json): recover leading '(' in SourceSlice for parenthesized expressions |
| b269991 | fix(json): skip FunctionValue bindings in TryRunJson with --show-expr |
| 0d3cb58 | fix(json): remove unused System.Collections.Immutable using |
| ec1084b | docs(review): add review with findings for P3-020 |
| 936d24a | chore(task): mark P3-020 as review |
| e49e01d | feat(cli): add sample scripts for linear algebra and collections (P3-020) |
| 1174d5e | feat(cli): add --format json, -f FILE, --precision, --show-expr flags |
| 76f9cdc | test(cli): add failing integration tests for --format json and -f flag |
| 5fb0ef9 | feat(eval): add JSON output golden tests locking spec §10 shapes (P3-020) |
| 231dabb | feat(eval): implement TryRunJson, JsonRunResult, and JsonOutputFormatter |
| 49059ae | test(eval): add failing tests for JsonOutputFormatter and TryRunJson |
| aba524e | feat(eval): implement JsonValueFormatter for spec §10 JSON serialisation |
| 97303e9 | test(eval): add failing tests for JsonValueFormatter |
| a515951 | chore(task): mark P3-020 as in_progress |
| e50f88e | chore(task): mark P3-020 as planned |
| 4500a45 | docs(plan): add implementation plan for P3-020 |

TDD pattern verified: `test(eval)` commits appear before `feat(eval)` commits; `test(cli)` before `feat(cli)`.

## Files Changed

| File | Action | Notes |
|------|--------|-------|
| `src/Calc.Core/Evaluation/JsonValueFormatter.cs` | added | Core JSON value serializer (no I/O) |
| `src/Calc.Core/Evaluation/JsonOutputFormatter.cs` | added | Envelope formatter (results array, errors) |
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modified | Minor refactor reused by JsonValueFormatter |
| `src/Calc.Core/Interpreter.cs` | modified | TryRunJson, SourceSlice paren recovery fix |
| `src/Calc.Cli/Program.cs` | modified | --format json, -f FILE, --precision, --show-expr |
| `sample/linear-algebra.calc` | added | Living-doc sample (det/inv/dot/cross/solve) |
| `sample/collections.calc` | added | Living-doc sample (map/filter/reduce/comprehension) |
| `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | added | 35 unit tests |
| `tests/Calc.Core.Tests/JsonOutputFormatterTests.cs` | added | Unit tests for envelope formatter |
| `tests/Calc.Golden.Tests/JsonOutputGoldenTests.cs` | added | 5 golden tests locking spec §10 shapes |
| `tests/Calc.Golden.Tests/CalcRunner.cs` | modified | Minor helper additions |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | 7+ integration tests for all task behaviors |
| `management/tasks/P3-020.yaml` | modified | Status tracking |
| `management/backlog.yaml` | modified | Status tracking |
| `management/plans/P3-020-plan.md` | added | Implementation plan |
| `management/reviews/P3-020-review.md` | added | Code review (PASS) |
| `management/plans/P3-020-improved.md` | added | Improvement report |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
