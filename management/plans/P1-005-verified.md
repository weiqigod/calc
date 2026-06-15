# Verification Report: P1-005

**Task:** ans holds the last bare-expression result
**Verified by:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-005-ans-last-result
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` (Core) | PASS | 158 tests, 65 ms |
| `dotnet test` (Golden) | PASS | 28 tests, 26 ms |
| `dotnet test` (Integration) | PASS | 35 tests, 1 s |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean (including `ans` assertion) |
| Coverage | 95.3% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "2 + 3; ans * 10"
5
50
EXIT: 0

$ dotnet run --project src/Calc.Cli -- -e "ans"
Error[undefined] at col 1: undefined variable 'ans'
EXIT: 3
```

Expected: `5` then `50` (exit 0); `Error[undefined]` (exit 3)
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `2 + 3; ans * 10` prints `5` then `50` | `EvaluateProgram_AnsHoldsPreviousBareResult`, `Run_Ans_TracksLastBareResult`, `Cli_Ans_TracksLastResult_PrintsBothLinesExit0` | PASS |
| 2 | `let x = 7; ans` with no bare expression raises `Error[undefined]` | `EvaluateProgram_LetDoesNotUpdateAns_ThrowsUndefined`, `TryRun_AnsBeforeAnyExpression_CapturesUndefined` | PASS |
| 3 | `ans` as very first statement raises `Error[undefined]`, exits 3 | `EvaluateProgram_AnsAsFirstStatement_ThrowsUndefined`, `Cli_AnsBeforeAnyExpression_WritesStderrExit3` | PASS |
| 4 | `2+2; 3+3; ans` final line prints `6` | `EvaluateProgram_AnsTracksMostRecentBareExpression`, `Run_Ans_TracksLastBareResult` | PASS |
| 5 | `let ans = 5` raises `Error[reserved-word]` | `EvaluateProgram_LetRebindingAns_ThrowsReservedWord`, `TryRun_LetRebindingAns_CapturesReservedWord`, `Cli_LetRebindingAns_WritesStderrExit3` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 221 tests, 0 fail | PASS |
| 2 | Observable output works as specified | Verified manually — both observables match | PASS |
| 3 | Test coverage >= 80% | 95.3% | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build`: 0 Warnings, 0 Errors | PASS |
| 5 | Golden test added for any new spec example | No corpus-representable single-line spec example added (multi-line / error outputs excluded by corpus format — documented in plan) | PASS |
| 6 | Integration test exercises real binary (ans across statements) | `Cli_Ans_TracksLastResult_PrintsBothLinesExit0`, `Cli_AnsBeforeAnyExpression_WritesStderrExit3`, `Cli_LetRebindingAns_WritesStderrExit3` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS — `CalcError` with `ErrorKind.ReservedWord`, `SourceSpan`, and `Hint` thrown for `let ans = …`; guard fires before RHS evaluation; no partial state leaks |
| Naming conventions | PASS — `AnsName` private const; all public members carry `///` doc comments |
| Code organization | PASS — `Calc.Core` zero-I/O boundary maintained; change entirely local to `EvaluateStatement` |
| Test quality | PASS — all 5 behaviors covered at evaluator, interpreter, integration, and smoke layers; hint assertion present in reserved-word test |
| `decimal` usage | PASS — no `double` introduced |
| Immutability | PASS — `ans` carried via immutable `Environment` |

Branch A: Review PASS trusted (verdict in `management/reviews/P1-005-review.md`), spot-check clean.

## Commits

| Hash | Message |
|------|---------|
| cb039bc | docs(review): add passing review for P1-005 |
| f70f502 | docs(review): add improvement report for P1-005 |
| 33fdd05 | fix(tasks): sync P1-005 status and assert hint in reserved-word test |
| 1f2a300 | docs(review): add review with findings for P1-005 |
| 8e5cd70 | chore(task): mark P1-005 as review |
| 6a9b2c1 | test(cli): add ans smoke assertion |
| ebeac4c | test(cli): add integration tests for ans tracking and reserved-word guard |
| d5a8be8 | test(eval): add interpreter-level ans tests (success + undefined + reserved-word) |
| a687512 | feat(eval): implement ans tracking and reserved-word guard for let ans |
| 0e42303 | test(eval): add failing tests for ans tracking and reserved-word guard |
| 7480857 | feat(errors): add ReservedWord to ErrorKind enum |
| a99116a | test(errors): add failing test for ReservedWord kind-token rendering |
| 43d0873 | chore(task): mark P1-005 as in_progress |
| 4d33f3a | chore(task): mark P1-005 as planned |
| d921000 | docs(plan): add implementation plan for P1-005 |

TDD pattern visible: `test(errors)` before `feat(errors)`; `test(eval)` before `feat(eval)`.

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modified — added `ReservedWord` member |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified — `ans` tracking + reserved-word guard in `EvaluateStatement` |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modified — `ReservedWord → reserved-word` InlineData row |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified — 6 new `ans` behavior tests |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | modified — 4 new interpreter-level `ans` tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — 3 new integration tests |
| `smoke/run.sh` | modified — `ans` smoke assertion added |
| `management/` | modified — plan, task YAML, backlog, review, improvement report |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
