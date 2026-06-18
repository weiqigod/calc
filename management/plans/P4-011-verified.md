# Verification Report: P4-011

**Task:** --timeout flag, exit codes 4/5/130, and cross-cutting IO error audit
**Verified by:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-011-timeout-exit-codes-io-audit
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3193 tests (2081 Core, 368 Golden, 506 Integration, 151 IO, 87 Repl), 0 failures |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 22 smoke checks all passed |
| Coverage | 94.3% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- --timeout 1 -e "reduce (x y -> x + y) 0 [1..1000000]"
Error[timeout] evaluation timed out
exit=5

$ dotnet run --project src/Calc.Cli -- -e "reduce (x y -> x + y) 0 [1..1000000]"
500000500000
exit=0
```

Expected: `Error[timeout] ...` printed to stderr, exit 5 with timeout; completes normally without --timeout.
Result: MATCH

## Behaviors Verified

| # | Behavior | Test(s) | Status |
|---|----------|---------|--------|
| 1 | `calc --timeout 500 -e "<long>"`, evaluation exceeds 500ms → `Error[timeout]`, exit 5 | `Cli_Timeout_ExpiredEvaluation_Exit5` | PASS |
| 2 | `--timeout` with fast expression → completes normally, exit 0 | `Cli_Timeout_FastExpression_Exit0` | PASS |
| 3 | Invalid `--timeout` (non-integer or negative) → usage error, exit 2 | `Cli_Timeout_InvalidArg_Exit2` (theory: 0, -5, abc) | PASS |
| 4 | SIGINT (Ctrl-C) → exit 130 | `MapCancellation_DistinguishesSigintFromTimeout` (pure unit test) | PASS |
| 5 | Each data-import error via -e/-f/in-script/piped stdin → consistent message, exit 4 | `Cli_DataImportError_ConsistentMessageAndExit4`, `Cli_PipedScript_LoadCall_IoErrorExit4` | PASS |
| 6 | No `--timeout` supplied → no time limit (spec §3 default) | `Cli_Timeout_FastExpression_Exit0` (no flag), normal evaluation test | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 3193 tests pass, 0 fail | PASS |
| 2 | Observable output works as specified | `Error[timeout]` on stderr, exit 5 with --timeout 1; exit 0 without | PASS |
| 3 | Test coverage >= 80% | 94.3% reported by ci-local.sh | PASS |
| 4 | No build warnings or analyzer errors | `Build succeeded. 0 Warning(s) 0 Error(s)` | PASS |
| 5 | `--help` text updated for --timeout and full exit-code table (0/2/3/4/5/130) | `--timeout MS` documented; `5 timeout (--timeout exceeded), 130 interrupted (SIGINT / Ctrl-C)` visible in --help | PASS |
| 6 | Golden test added for spec §11 data-import error messages | `tests/Calc.Golden.Tests/DataImportErrorGoldenTests.cs` added; 368 golden tests all pass | PASS |
| 7 | Integration test exercises the real binary (--timeout expiry exits 5; data-import error exits 4) | `Cli_Timeout_ExpiredEvaluation_Exit5`, `Cli_DataImportError_ConsistentMessageAndExit4` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS — `CalcError(Timeout)` raised at all seams; `OperationCanceledException` never escapes Core |
| Naming conventions | PASS — PascalCase types/members, camelCase locals, XML docs on public symbols |
| Code organization | PASS — Core boundary respected; token not persisted on shared `_evaluator` |
| Correctness | PASS — `Volatile.Write/Read` on `sigintRequested` flag; `ExitCodeFor` called consistently including `RunSource` |
| Test quality | PASS — golden tests lock spec §11 strings; integration tests exercise real binary |

Branch A: Review PASS trusted (iteration 2), spot-check confirmed:
- `ErrorKind.Timeout` has XML doc in `ErrorKind.cs`
- `ErrorFormatter.Format` uses `separator = span.Line == 0 ? " " : ": "` (spec §11 fix)
- `Volatile.Write/Read` used on `sigintRequested` flag in `Program.cs`
- `ExitCodeFor(error.Kind)` used in `RunSource` (no hardcoded mapping)

## Commits

| Hash | Message |
|------|---------|
| 3f191de | docs(review): add passing review for P4-011 (iteration 2) |
| efae06c | docs(review): add improvement report for P4-011 |
| 57d636c | docs(changelog): add P4-011 entry for --timeout, exit codes 5/130, IO unification |
| f88362b | fix(cli): route --timeout + piped-stdin through RunBatch for token threading |
| c4e41ae | fix(cli): use Volatile.Write/Read for sigintRequested cross-thread flag |
| 3f820df | fix(cli): use ExitCodeFor in RunSource; add piped-stdin IO-error test |
| 1c293dc | docs(review): add review with findings for P4-011 |
| e6f7667 | chore(task): mark P4-011 as review |
| 6bfca01 | test(errors): add golden tests locking spec §11 IO error strings |
| 55f8d99 | refactor(eval): fix indentation in Evaluate switch expression close |
| 7e5dda0 | feat(cli): add --timeout MS flag with exit 5, SIGINT exit 130, help text |
| a0ed74b | feat(errors): unify IO error formatting — spec §11 no-colon form for None-span errors |
| ccbf3f1 | feat(eval): thread CancellationToken through Session evaluation methods |
| 2b4658c | feat(eval): add CancellationToken to Interpreter.Run/TryRun/TryRunJson |
| 1e75c48 | feat(eval): thread CancellationToken through Evaluator for --timeout support |
| 5f73eec | test(errors): add failing test for ErrorKind.Timeout kind token |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modified — added `ErrorKind.Timeout` |
| `src/Calc.Core/Errors/ErrorFormatter.cs` | modified — space separator for None-span errors (spec §11) |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified — `CancellationToken` threading + range check |
| `src/Calc.Core/Evaluation/Session.cs` | modified — token overloads on all eval methods |
| `src/Calc.Core/Interpreter.cs` | modified — token params on Run/TryRun/TryRunJson |
| `src/Calc.IO/ScriptLoader.cs` | modified — unified unsupported-format message |
| `src/Calc.Cli/Program.cs` | modified — `--timeout` parse, CTS, SIGINT handler, exit codes, help |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modified — updated no-colon expectation + Timeout token |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified — cancellation unit tests |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | modified — timeout error test |
| `tests/Calc.Core.Tests/SessionTests.cs` | modified — session cancellation test |
| `tests/Calc.Golden.Tests/DataImportErrorGoldenTests.cs` | added — spec §11 golden strings |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | modified — updated unsupported-format message tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — timeout / SIGINT / data-import integration tests |
| `CHANGELOG.md` | modified — P4-011 entry |
| `management/tasks/P4-011.yaml` | modified |
| `management/backlog.yaml` | modified |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
