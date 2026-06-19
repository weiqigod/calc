# Code Review: P5-010 (Iteration 3)

**Task:** Startup script: run init.calc on REPL start
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-010-init-calc-startup-script

## Verdict: PASS

## Findings

No findings. Code meets all standards.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `RunInitScript` handles all three error paths: `LoadResult.Error` (parse/runtime error from script evaluation → one `Warning[init]` line, REPL proceeds), `catch (CalcError)` (file-level failures from `ScriptLoader` such as `CircularLoad`/`UnsupportedFormat`), and `catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)` (permission-denied/unreadable file). No swallowed exceptions. Missing file is a silent return (no warning — correct per behavior 3). |
| Input Validation | PASS | `_fileSystem.Exists(_fileSystem.GetFullPath(path))` guards the absent-file case. `ScriptLoader` is constructed with the injected `_fileSystem`, so tests with `InMemoryFiles` propagate the abstraction fully. Partial-error case (earlier `let`s persist) is exercised by `Run_InitScriptPartialError_EarlierBindingsPersist`. |
| Naming | PASS | `ResolveInitScriptPath()`, `ResolveCalcConfigDir()`, `RunInitScript()` all follow .NET PascalCase conventions. XML doc comments present on `ResolveInitScriptPath()` (public). Private `ResolveCalcConfigDir()` and `RunInitScript()` have inline block comments appropriate for private members. No stuttering. |
| Code Organization | PASS | Module boundaries intact: path resolution in `Calc.IO.ConfigLoader`, execution in `Calc.Repl.ReplEngine`, `Calc.Core` untouched. Dependency flow `Calc.Repl → Calc.IO` already established. `ScriptLoader` is local-scoped in `RunInitScript` (no long-lived resource). REPL-only gating is structural — only `ReplEngine.Run()` calls `RunInitScript()`, so batch paths (`-e`/`-f`/piped) are gated out without any conditional. |
| Correctness | PASS | Previous iteration's Medium finding — `RunWithSettings` helper using `FileSystem.Default` — is fixed (line 268 now passes `fileSystem: new InMemoryFiles()`). All five `ReplEngine` constructions in tests use `InMemoryFiles` for isolation (lines 21, 268, 294, 320, 343) except the two `RunWithInit`/`RunWithEmptyConfigDir` helpers (lines 320, 343) which correctly use `FileSystem.Default` since they are testing the init.calc filesystem-reading behavior with a controlled temp directory and pinned `XDG_CONFIG_HOME`. `:clear`/`:reset` semantics pinned in tests and unchanged in production. `--help` documents the init.calc startup path and REPL-only restriction. CHANGELOG updated. |
| Test Quality | PASS | All 6 task behaviors covered by unit tests in `ReplEngineTests.cs` and integration tests in `CliTests.cs`. DoD fixture test (`Cli_Repl_InitScriptBindsG_GPrints_9p80665`) exercises the observable. `Cli_Help_DocumentsInitScript` covers the DoD documentation requirement. Path resolution tested with `ResolveInitScriptPath_UsesXdgConfigHome_WhenSet` and `ResolveInitScriptPath_FallsBackToHomeConfig_WhenUnset`. Regression test `ResolvePath_Unchanged_StillReturnsConfigToml` guards the refactor. Partial-error, clear, reset, and error-warning-count assertions are all present and specific. |

## Test Coverage
- Coverage: 94.4% (min 80%) — passes gate
- Behaviors covered: 6/6
  - Behavior 1 (init.calc defines g → g resolves): `Run_InitScriptBindsG_GResolvesOnFirstPrompt`, `Cli_Repl_InitScriptBindsG_GPrints_9p80665`
  - Behavior 2 (init.calc defines function → callable): `Run_InitScriptDefinesFunction_CallableOnFirstPrompt`, `Cli_Repl_InitScriptFunction_CallableFirstPrompt`
  - Behavior 3 (no init.calc → silent): `Run_NoInitScript_NoWarning_StartsNormally`, `Cli_Repl_NoInitScript_NoWarning_Exit0`
  - Behavior 4 (init.calc error → Warning[init], REPL opens): `Run_InitScriptParseError_WarnsOnceAndReplOpens`, `Run_InitScriptRuntimeError_WarnsOnceAndReplOpens`, `Cli_Repl_InitScriptError_WarnsStderr_ReplStillOpens`
  - Behavior 5 (:reset/:clear semantics pinned): `Run_InitScriptThenClear_GBecomesUndefined`, `Run_InitScriptThenReset_NoLoadedFile_GBecomesUndefined_NoReRun`, `Cli_Repl_InitThenClear_GUndefined`
  - Behavior 6 (batch → init.calc NOT run): `Cli_Batch_InitScriptNotRun_E_GUndefined`, `Cli_Batch_InitScriptNotRun_Piped`

## Summary

The implementation is correct, complete, and all previous review findings have been resolved. The iteration-2 Medium finding (`RunWithSettings` using `FileSystem.Default`) is fixed — the helper now injects `new InMemoryFiles()` at line 268. All 6 task behaviors are covered by both unit and integration tests. Error handling is thorough with three distinct catch paths. Module boundaries are intact. The REPL-only gating is structural, not conditional. No findings.
