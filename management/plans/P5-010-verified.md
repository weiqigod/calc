# Verification Report: P5-010

**Task:** Startup script: run init.calc on REPL start
**Verified by:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-010-init-calc-startup-script
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3568 tests (182 IO, 412 Golden, 176 Repl, 2212 Core, 586 Integration), 0 failed |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | All 22 smoke tests clean |
| Coverage | 94.4% | Meets >= 80% threshold |

## Observable Output

```
calc(rad, p=12)> 9.80665
calc(rad, p=12)>
```

Command: `TMP=$(mktemp -d); mkdir -p "$TMP/calc"; echo 'let g = 9.80665' > "$TMP/calc/init.calc"; printf 'g\n' | XDG_CONFIG_HOME="$TMP" dotnet run --project src/Calc.Cli -- --repl`

Expected: `g` prints `9.80665` (from init.calc binding)
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | Given init.calc defines `let g = 9.80665`, when REPL starts, then `g` is bound and prints `9.80665` | `Run_InitScriptBindsG_GResolvesOnFirstPrompt`, `Cli_Repl_InitScriptBindsG_GPrints_9p80665` | PASS |
| 2 | Given init.calc defines a function, when REPL starts, then the function is callable on first prompt | `Run_InitScriptDefinesFunction_CallableOnFirstPrompt`, `Cli_Repl_InitScriptFunction_CallableFirstPrompt` | PASS |
| 3 | Given no init.calc present, when REPL starts, startup proceeds normally with no error or warning | `Run_NoInitScript_NoWarning_StartsNormally`, `Cli_Repl_NoInitScript_NoWarning_Exit0` | PASS |
| 4 | Given init.calc with a runtime/parse error, when REPL starts, a single Warning[init] line on stderr and REPL still opens | `Run_InitScriptParseError_WarnsOnceAndReplOpens`, `Run_InitScriptRuntimeError_WarnsOnceAndReplOpens`, `Cli_Repl_InitScriptError_WarnsStderr_ReplStillOpens` | PASS |
| 5 | Given init.calc bindings, when `:reset` or `:clear` is later run, the documented behaviour holds | `Run_InitScriptThenClear_GBecomesUndefined`, `Run_InitScriptThenReset_NoLoadedFile_GBecomesUndefined_NoReRun`, `Cli_Repl_InitThenClear_GUndefined` | PASS |
| 6 | Given batch mode (`-e`/`-f`, non-interactive), init.calc is NOT executed | `Cli_Batch_InitScriptNotRun_E_GUndefined`, `Cli_Batch_InitScriptNotRun_Piped` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 3568 tests, 0 failures | PASS |
| 2 | Observable output works as specified | `g` → `9.80665` with init.calc binding | PASS |
| 3 | Test coverage >= 80% | 94.4% overall | PASS |
| 4 | No build warnings or analyzer errors | `Build succeeded. 0 Warning(s), 0 Error(s)` | PASS |
| 5 | `--help`/docs note the init.calc startup path (REPL-only) | `Program.cs` help text lines 904–910 document path, fallback, error UX, and REPL-only scope | PASS |
| 6 | Fixture test added for init.calc bindings available on first prompt | `Cli_Repl_InitScriptBindsG_GPrints_9p80665` in CliTests.cs | PASS |
| 7 | Integration test exercises real binary with XDG_CONFIG_HOME pointed at fixture init.calc | `Cli_Repl_InitScriptBindsG_GPrints_9p80665` and 6 other integration tests in CliTests.cs | PASS |

## Code Review

| Check | Status | Notes |
|-------|--------|-------|
| Error handling | PASS | Three distinct catch paths in `RunInitScript`: `LoadResult.Error` (parse/runtime), `catch (CalcError)` (file-level), `catch (Exception)` when IOException/UnauthorizedAccessException. Missing file is silent return. |
| Naming conventions | PASS | `ResolveInitScriptPath()`, `ResolveCalcConfigDir()`, `RunInitScript()` follow PascalCase. XML doc on public `ResolveInitScriptPath()`. No stuttering. |
| Code organization | PASS | Module boundaries intact: path resolution in `Calc.IO.ConfigLoader`, execution in `Calc.Repl.ReplEngine`, `Calc.Core` untouched. REPL-only gating is structural. |
| Test quality | PASS | 6/6 behaviors covered by unit tests and integration tests. `InMemoryFiles` injected into all REPL unit test helpers preventing real-disk leakage. |
| Immutability / value types | PASS | No new value types introduced; existing patterns maintained. |
| `decimal` usage | PASS | No numeric type changes. |

Branch A: Review PASS trusted (iteration 3), spot-check clean. XML doc present on `ResolveInitScriptPath()`. Error handling verified in `ReplEngine.RunInitScript`. Integration test `Cli_Repl_InitScriptBindsG_GPrints_9p80665` confirms the observable.

## Commits

| Hash | Message |
|------|---------|
| 6ee6cee | docs(review): add passing review for P5-010 |
| c6a597f | docs(review): add improvement report for P5-010 (iteration 2) |
| 08c7757 | fix(repl-tests): inject InMemoryFiles into RunWithSettings helper |
| 6f0c546 | docs(review): add review with findings for P5-010 |
| c556660 | docs(review): add improvement report for P5-010 |
| 708613e | test(repl): tighten init.calc test assertions |
| 086cc26 | docs(review): add review with findings for P5-010 |
| 980be14 | chore(task): mark P5-010 as review |
| 7689ee1 | test(cli): add integration tests for init.calc startup behavior |
| cf22a13 | feat(cli): document init.calc startup path in --help; update CHANGELOG |
| 9a561ba | test(cli): add failing test for --help documenting init.calc |
| 33606d7 | test(repl): pin :clear/:reset semantics after init.calc binding |
| e831bcd | feat(repl): implement RunInitScript for init.calc startup behavior |
| 19699d4 | test(repl): add failing tests for init.calc startup behavior |
| 31fc4b1 | test(repl): isolate Run() helper from real disk with InMemoryFiles |
| 7ac17a2 | feat(io): add ConfigLoader.ResolveInitScriptPath and extract ResolveCalcConfigDir |
| a58f1bc | test(io): add failing tests for ConfigLoader.ResolveInitScriptPath |
| b6d3799 | chore(task): mark P5-010 as in_progress |
| c263009 | chore(task): mark P5-010 as planned |
| 9bd230b | docs(plan): add implementation plan for P5-010 |

## Files Changed

| File | Action | Notes |
|------|--------|-------|
| `src/Calc.IO/ConfigLoader.cs` | modified | Added `ResolveInitScriptPath()` and private `ResolveCalcConfigDir()` |
| `src/Calc.Repl/ReplEngine.cs` | modified | Added `RunInitScript(Session)` called after `ApplySettings` in `Run()` |
| `src/Calc.Cli/Program.cs` | modified | Extended `--help` Configuration block with init.calc documentation |
| `tests/Calc.IO.Tests/ConfigLoaderTests.cs` | modified | Added path resolver tests |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modified | Added init-script unit tests; isolated `Run()`/`RunWithSettings` helpers with `InMemoryFiles` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | Added 7 integration tests + `RunCliWithInitScript` helper |
| `CHANGELOG.md` | modified | Added P5-010 entry under `[Unreleased]` |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
