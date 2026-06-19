# Code Review: P5-010 (Iteration 2)

**Task:** Startup script: run init.calc on REPL start
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-010-init-calc-startup-script

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.Repl.Tests/ReplEngineTests.cs` | 260–268 | `RunWithSettings` helper uses the 5-parameter `ReplEngine` constructor (`new ReplEngine(input, output, error, history, settings)`) which delegates to `fileSystem: null → FileSystem.Default`. Since `ReplEngine.Run()` now calls `RunInitScript`, this helper reads from the developer's real `~/.config/calc/init.calc` when it exists. The plan's Step 2 correctly documented and fixed this isolation gap for the `Run(string)` shared helper, but `RunWithSettings` was missed. Any developer with a real `~/.config/calc/init.calc` (e.g. `let sin x = x + 1`) will see `Run_WithDegPrecision6Settings_PromptShowsDegP6_AndSin90IsOne` produce unexpected output. The test is non-hermetic. | Inject `fileSystem: new InMemoryFiles()` into `RunWithSettings`. Change line 266 to use the 7-parameter constructor: `new ReplEngine(new StringReader(input), output, error, history, settings, interactive: false, fileSystem: new InMemoryFiles()).Run()`. Mirrors the fix applied to `Run(string)` at line 22. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `RunInitScript` correctly catches `CalcError` (file-level failures from `ScriptLoader`), `LoadResult.Error` (parse/runtime errors from script evaluation), `IOException`, and `UnauthorizedAccessException`. All three paths emit one `Warning[init]` line and keep the REPL open. No swallowed exceptions. |
| Input Validation | PASS | `_fileSystem.Exists(_fileSystem.GetFullPath(path))` guards the missing-file case silently. ScriptLoader is constructed with the same `_fileSystem` instance. Empty/comment-only file → no error (ScriptLoader handles gracefully). Partial-error → earlier bindings persist. |
| Naming | PASS | `ResolveInitScriptPath()`, `ResolveCalcConfigDir()`, `RunInitScript()` follow .NET conventions. XML doc comments on all new public members (`ResolveInitScriptPath`). Private helper `ResolveCalcConfigDir` has a block comment (appropriate for private). No stuttering. |
| Code Organization | PASS | Module boundaries intact: path resolution in `Calc.IO.ConfigLoader`, execution in `Calc.Repl.ReplEngine`, `Calc.Core` untouched. Dependency flow: `Calc.Repl → Calc.IO` already established. The `IDisposable` `ScriptCommands` uses `using`. No unused members introduced. |
| Correctness | PASS | Structural REPL-only gating is airtight — only `ReplEngine.Run()` calls `RunInitScript()`, and batch paths never construct `ReplEngine`. `:clear`/`:reset` semantics correctly pinned (no production change). `--help` documents init.calc path and REPL-only restriction. CHANGELOG updated. All three improvements from iteration 1 (stderr assertions, warning-count assertions) are confirmed applied. |
| Test Quality | FAIL | `RunWithSettings` helper (line 260–268) uses real `FileSystem.Default` after P5-010 wired `RunInitScript` into `Run()`. The shared `Run(string)` helper was correctly isolated; `RunWithSettings` was not. One `[Fact]` (`Run_WithDegPrecision6Settings_PromptShowsDegP6_AndSin90IsOne`) is environment-sensitive. All 6 behaviors are covered by unit + integration tests; DoD is otherwise met. |

## Test Coverage
- Coverage: 94.4% overall (min 80%) — passes gate
- Behaviors covered: 6/6 (unit + integration tests)
- DoD items verified: all
- Gap: `RunWithSettings` at line 266 does not inject an isolated filesystem

## Summary

The implementation is correct and complete. All three iteration-1 findings were resolved (stderr assertions on success, warning-count enforcement). One new finding (Medium): the `RunWithSettings` helper — which was correctly isolated for `Run(string)` in Step 2 of the plan — still uses `FileSystem.Default`, making `Run_WithDegPrecision6Settings_PromptShowsDegP6_AndSin90IsOne` non-hermetic on any developer machine with a real `~/.config/calc/init.calc`. The fix is one-line: pass `fileSystem: new InMemoryFiles()` to the 7-parameter constructor.
