# Verification Report: P4-010

**Task:** `-o FILE`: write results (text or JSON) to a file instead of stdout
**Verified by:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-010-output-to-file
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3159 tests (2072 Core + 357 Golden + 492 Integration + 151 IO + 87 Repl), 0 failed |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 21/21 checks |
| Coverage | 94.6% | Meets >= 80% threshold |

## Observable Output

**Observable 1:** `dotnet run --project src/Calc.Cli -- -e "2+2" -o /tmp/out.txt`
```
(stdout: empty)
/tmp/out.txt contains: 4
exit=0
```
Expected: `/tmp/out.txt` contains `4`, stdout empty. Result: MATCH

**Observable 2:** `dotnet run --project src/Calc.Cli -- -f sample/analysis.calc --format json -o /tmp/out.json`
```
(stdout: empty)
/tmp/out.json: {"results":[{"expr":"mean_voltage","value":0.005006,...}],"errors":[]}
exit=0
```
Expected: JSON envelope written to file, stdout empty. Result: MATCH

**Observable 3 (bad path):** `dotnet run --project src/Calc.Cli -- -e "2+2" -o /nonexistent_dir_xyz/out.txt`
```
Error[io] cannot write to '/nonexistent_dir_xyz/out.txt': Could not find a part of the path '/nonexistent_dir_xyz/out.txt'.
exit=4
```
Expected: IO error on stderr, exit 4. Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `-o /tmp/out.txt` writes `4` to file, stdout empty | `Cli_OutputFile_TextMode_WritesFileAndEmptyStdout_Exit0` | PASS |
| 2 | `--format json -o file` writes JSON envelope | `Cli_OutputFile_JsonMode_WritesEnvelope_Exit0` | PASS |
| 3 | Bad directory → IO error on stderr, exit 4 | `Cli_OutputFile_BadDirectory_Exit4`, `Cli_OutputFile_PathIsDirectory_Exit4` | PASS |
| 4 | `-o` + `--continue` → results to file, errors to stderr, exit reflects error | `Cli_OutputFile_Continue_WritesResults_ErrorsToStderr` | PASS |
| 5 | No `-o` → stdout unchanged | `Cli_NoOutputFlag_GoesToStdout_Unchanged` | PASS |
| 6 | Warnings go to stderr, not the file | `Cli_OutputFile_TextMode_WarningsToStderrNotFile` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 3159 tests, 0 failed | PASS |
| 2 | Observable output works as specified | All 3 observables match exactly | PASS |
| 3 | Test coverage >= 80% | 94.6% | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build`: 0 warnings, 0 errors | PASS |
| 5 | `--help` text updated to document `-o FILE` | `Cli_Help_DocumentsOutputFlag` passes; `--help` output contains `-o FILE` | PASS |
| 6 | Integration test for text/JSON `-o` and bad-path exit 4 | 11 integration tests cover all cases | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling (`CalcError`, no swallowed exceptions) | PASS |
| `StreamWriter` lifecycle (flush/dispose on all paths) | PASS |
| Error/warning routing (stderr stays on `Console.Error`) | PASS |
| Naming conventions | PASS |
| `Calc.Core` I/O boundary preserved | PASS |
| XML doc comments on public symbols | PASS |
| Test quality (GUID temp paths, try/finally cleanup) | PASS |

(Branch A: Review PASS trusted, spot-check clean — implementation matches plan exactly, `RunBatch`/`RunBatchTo` split correct, all `Console.Out.WriteLine` result calls replaced with `output.WriteLine`, `Console.Error` calls untouched)

## Commits

| Hash | Message |
|------|---------|
| `57c0b88` | docs(plan): add implementation plan for P4-010 |
| `fd36a76` | chore(task): mark P4-010 as planned |
| `a566a12` | chore(task): mark P4-010 as in_progress |
| `c17a19f` | test(cli): add failing integration tests for -o FILE output flag |
| `e3104d5` | feat(cli): implement -o FILE output routing |
| `5232c21` | chore(task): mark P4-010 as review |
| `949b2c5` | docs(review): add review with findings for P4-010 |
| `eed4ba2` | fix(task): sync P4-010 status to review |
| `17e875b` | docs(changelog): add P4-010 entry for -o FILE flag |
| `e484383` | docs(review): add improvement report for P4-010 |
| `a748ff0` | docs(review): add passing review for P4-010 |

## Files Changed

| File | Action | Lines +/- |
|------|--------|-----------|
| `src/Calc.Cli/Program.cs` | modified | +78/-18 |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | +169/0 |
| `CHANGELOG.md` | modified | +1/0 |
| `management/backlog.yaml` | modified | +4/-1 |
| `management/tasks/P4-010.yaml` | modified | +2/-1 |
| `management/plans/P4-010-plan.md` | added | +542/0 |
| `management/plans/P4-010-improved.md` | added | +36/0 |
| `management/reviews/P4-010-review.md` | added | +41/0 |

## Issues Found

None.

## Recommendation

PASS — ready for PR and merge. All behaviors verified, CI clean (94.6% coverage, 3159 tests, 0 failures), observable output matches spec exactly.
