# Code Review: P5-010

**Task:** Startup script: run init.calc on REPL start
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-010-init-calc-startup-script

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Test Quality | `tests/Calc.Repl.Tests/ReplEngineTests.cs` | 352–358 | `Run_InitScriptBindsG_GResolvesOnFirstPrompt` discards `err` with `_` and does not assert `Assert.Equal(string.Empty, err)`. A regression that emits spurious noise on a successful init.calc load would not be caught. Same issue in `Run_InitScriptDefinesFunction_CallableOnFirstPrompt` (line 360–367). | Add `Assert.Equal(string.Empty, err)` to both success-path tests. Mirrors the pattern already used in `Run_NoInitScript_NoWarning_StartsNormally` (line 376). |
| 2 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 4217–4224 | `Cli_Repl_InitScriptBindsG_GPrints_9p80665` discards stderr with `_`. Same silent-on-success gap as finding 1, but at the integration level. | Capture `stderr` and add `Assert.Equal(string.Empty, stderr.Trim())`. |
| 3 | Low | Test Quality | `tests/Calc.Repl.Tests/ReplEngineTests.cs` | 380–387 | `Run_InitScriptParseError_WarnsOnceAndReplOpens` (and the runtime variant at 389–397) asserts `Assert.Contains("Warning[init]", err)` but does not verify the count is exactly one. The test name says "WarnsOnce" but the assertion does not enforce it. | Add a line-count assertion: `Assert.Single(err.Trim().Split('\n').Where(l => l.StartsWith("Warning[init]")))` or equivalent. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `RunInitScript` correctly catches `CalcError` (file-level failures), `IOException`, and `UnauthorizedAccessException`. `LoadResult.Error` is checked for parse/runtime errors. No swallowed exceptions. All errors map to a single `Warning[init]` line with REPL continuing — matches behavior 4. |
| Input Validation | PASS | `_fileSystem.Exists(_fileSystem.GetFullPath(path))` guards the missing-file case silently. `ScriptLoader` is constructed with the same `_fileSystem` instance, maintaining consistency. |
| Naming | PASS | `ResolveInitScriptPath()`, `ResolveCalcConfigDir()`, `RunInitScript()` all follow .NET conventions. XML doc comments on all new public members. `ResolveCalcConfigDir()` private helper is undocumented as required (private members need no XML docs). |
| Code Organization | PASS | Module boundaries respected: path resolution stays in `Calc.IO.ConfigLoader`, execution stays in `Calc.Repl.ReplEngine`, `Calc.Core` untouched. Dependency flow: `Calc.Repl → Calc.IO` (already established). The `IDisposable` `ScriptCommands` uses `using`. No unused members. |
| Correctness | PASS | Structural REPL-only gating is airtight: only `ReplEngine.Run()` calls `RunInitScript()`; batch paths never instantiate `ReplEngine`. Partial-error semantics match spec: `ScriptLoader` commits each statement on success, stops at the first error, so earlier `let`s persist. `:clear` and `:reset` semantics are correctly pinned as-is (no production change). Help text updated. |
| Test Quality | FAIL | Two low-severity gaps: (1) success-path tests don't assert stderr is empty; (2) "warns once" tests don't count warning lines. All six task behaviors are covered by at least one test; DoD items are met. Coverage is 94.4% (well above 80%). |

## Test Coverage
- Coverage: 94.4% (min 80%) — passes gate
- Behaviors covered: 6/6 (unit + integration)
- DoD items verified: all
- Missing coverage: success-path stderr assertion (findings 1–2); single-warning count assertion (finding 3)

## Summary

The implementation is correct and complete: `ConfigLoader.ResolveInitScriptPath()` correctly extracts the shared `ResolveCalcConfigDir()` helper; `RunInitScript()` in `ReplEngine.Run()` properly handles missing files (silent), errors (one `Warning[init]` line), and success (no output), with all expected exceptions caught. The REPL-only gating is structural and airtight. All six task behaviors are covered by unit and integration tests, and the DoD is met. Three low-severity test quality gaps were found: the success-path tests do not assert that stderr is empty (a regression could emit spurious noise undetected), and the "warns once" tests do not count warning lines. These are the only findings.
