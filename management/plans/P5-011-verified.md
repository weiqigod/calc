# Verification Report: P5-011

**Task:** Performance warnings: large collections, large files, deep recursion
**Verified by:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-011-performance-warnings
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3609 tests (2231 Core + 417 Golden + 187 IO + 176 Repl + 594 Integration), 0 failures |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | All 18 smoke tests green |
| Coverage | 94.4% | Meets >= 80% threshold |
| `gen-golden.py --check` | PASS | 316 golden examples fresh |
| validate-tasks | PASS | 81 task files valid |
| reconcile-backlog | PASS | 81 tasks consistent |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "sum(zeros(20000))"
stdout: 0
stderr: Warning[performance] vector has 20000 elements (over 10000); operations may be slow
exit: 0

$ dotnet run --project src/Calc.Cli -- -e "sum(zeros(5000))"
stdout: 0
stderr: (empty)
exit: 0
```

Expected: warning to stderr for 20000 elements, no warning for 5000 elements, exit 0 both cases.
Result: MATCH

## Behaviors Verified

| # | Behavior | Test(s) | Status |
|---|----------|---------|--------|
| 1 | Vector >10,000 elements produces `Warning[performance]` note, result still computed | `Eval_LargeVector_EmitsPerformanceWarning`, `Cli_SumZeros20000_WarnsToStderr_Exit0` | PASS |
| 2 | Collection <=10,000 elements — no performance warning | `Eval_BelowThreshold_NoPerformanceWarning`, `Cli_SumZeros5000_NoWarning` | PASS |
| 3 | Data file over 10 MB triggers performance warning, load still succeeds | `Load_LargeDataFile_Over10MB_CarriesPerformanceWarning`, `Cli_LargeDataFile_WarnsToStderr_Exit0` | PASS |
| 4 | Recursive call chain >500 levels triggers advisory stack warning once | `Eval_DeepCallChain_Over500_EmitsStackWarningOnce` | PASS |
| 5 | Performance warnings go to stderr, do NOT change exit code | `Cli_SumZeros20000_WarnsToStderr_Exit0` (exit 0 asserted), `Cli_SumZeros5000_NoWarning` | PASS |
| 6 | Same oversized collection repeated — warning deduplicated | `Eval_SameLargeVectorTwice_WarnsOnce`, `Eval_TwoDifferentLargeSizesInOneEvaluation_WarnsTwice` | PASS |
| 7 | `--log-level error` suppresses performance warning | `Cli_LargeVector_LogLevelError_SuppressesWarning` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test`: 3609 pass, 0 fail | PASS |
| 2 | Observable output works as specified | Both observable commands match expected output | PASS |
| 3 | Test coverage >= 80% | 94.4% (Calc.Core) | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build`: 0 Warning(s), 0 Error(s) | PASS |
| 5 | Help/docs note performance-warning thresholds | `Cli_Help_DocumentsPerformanceWarnings` passes; `--help` contains "performance" and "10,000" | PASS |
| 6 | Golden test added for warning text and below-threshold case | `PerformanceWarningGoldenTests.cs`: `Golden_OversizedVector_WarningText`, `Golden_BelowThreshold_NoWarning` | PASS |
| 7 | Integration test exercises real binary (warning to stderr; stdout/exit unaffected) | `Cli_SumZeros20000_WarnsToStderr_Exit0`, `Cli_LargeDataFile_WarnsToStderr_Exit0`, `Cli_LargeCalcScript_WarnsToStderr` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS — `CalcWarning("performance", ...)` non-fatal; structural errors still raise `CalcError` |
| Input validation | PASS — boundary cases (exactly 10,000 / 10 MB) tested and correct |
| Naming conventions | PASS — PascalCase/camelCase throughout; XML doc comments on all public members |
| Code organization | PASS — `Calc.Core` I/O-free; `PerfWarningFor` in `Calc.IO`; `EmitWarnings` in `Calc.Cli`; dependency flow unviolated |
| Correctness | PASS — dedup set resets at all 3 entry points; `_callDepth` decremented in `finally`; SI megabytes consistent |
| Test quality | PASS — all 7 behaviors covered; boundary, dedup, matrix, recursion, log-level, integration, golden |

Branch A: Review PASS trusted (management/reviews/P5-011-review.md — verdict PASS), spot-check clean on 3 random sites.

## Commits

| Hash | Message |
|------|---------|
| 3528f45 | docs(review): add passing review for P5-011 |
| 5cb0884 | docs(review): add improvement report for P5-011 |
| 908d569 | test(core): fix misleading test name and add dedup coverage |
| 6cb86f4 | fix(io): use SI megabytes for 10 MB file-size threshold |
| f9daa76 | docs(review): add review with findings for P5-011 |
| d2a07b7 | chore(task): mark P5-011 as review |
| 5874c59 | feat(output): P5-011 golden tests + spec §17 performance warning examples |
| 2e09f63 | feat(cli): P5-011 log-level gating, warning routing, help text |
| 01aa2d9 | test(cli): add failing P5-011 integration tests (perf warnings, log-level, help) |
| 340e2d7 | feat(io): P5-011 file-size performance warning in LoadResult/ScriptLoader |
| 110491f | test(io): add failing tests for P5-011 file-size performance warnings |
| b386a08 | feat(eval): P5-011 collection-size and recursion-depth performance warnings |
| 631adf4 | test(eval): add failing tests for P5-011 performance warnings (collection + recursion) |
| 3bbf5c8 | chore(task): mark P5-011 as in_progress |
| 7ab6d85 | chore(task): mark P5-011 as planned |
| c186db0 | docs(plan): add implementation plan for P5-011 |

TDD pattern visible: `test(...)` commits precede `feat(...)` commits throughout.

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified — `WarnIfLargeCollection`, `_callDepth`/`_stackWarned`, dedup set |
| `src/Calc.IO/LoadResult.cs` | modified — `PerformanceWarnings` parameter + `SafePerformanceWarnings` |
| `src/Calc.IO/ScriptLoader.cs` | modified — `PerfWarningFor`, `PerfFileSizeBytes`, threaded into `Load` |
| `src/Calc.Cli/Program.cs` | modified — `EmitWarnings`, log-level gating, `.calc -f` gap closed |
| `calc-unified-spec.md` | modified — spec §17 `#=>` examples added |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified — performance warning tests |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | modified — file-size warning tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — P5-011 integration tests |
| `tests/Calc.Golden.Tests/PerformanceWarningGoldenTests.cs` | created — golden warning-text + no-warning tests |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated — 316 examples |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
