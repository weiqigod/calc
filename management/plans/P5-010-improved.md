# Improvement Report: P5-010 (Iteration 2)

**Task:** Startup script: run init.calc on REPL start
**Date:** 2026-06-19
**Review:** management/reviews/P5-010-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `RunWithSettings` helper in `tests/Calc.Repl.Tests/ReplEngineTests.cs` (line 260–268) used the 5-parameter `ReplEngine` constructor (`fileSystem: null → FileSystem.Default`), making `Run_WithDegPrecision6Settings_PromptShowsDegP6_AndSin90IsOne` non-hermetic on any developer machine with a real `~/.config/calc/init.calc`. | Changed `RunWithSettings` to use the 7-parameter constructor with `interactive: false, fileSystem: new InMemoryFiles()`, mirroring the isolation fix already applied to the `Run(string)` shared helper in Step 2. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (3568 passed, 0 failed) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.4% overall (Calc.Core.Tests line-rate) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 08c7757 | fix(repl-tests): inject InMemoryFiles into RunWithSettings helper | #1 |

## Summary

1/1 findings resolved. 0 deferred.

The single Medium finding was a test hermeticity gap: `RunWithSettings` was not updated when Step 2 of the plan isolated the `Run(string)` helper. The fix is a one-line constructor change that passes `fileSystem: new InMemoryFiles()` so the helper never reads the developer's real `~/.config/calc/init.calc`.
