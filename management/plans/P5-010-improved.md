# Improvement Report: P5-010

**Task:** Startup script: run init.calc on REPL start
**Date:** 2026-06-19
**Review:** management/reviews/P5-010-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `Run_InitScriptBindsG_GResolvesOnFirstPrompt` and `Run_InitScriptDefinesFunction_CallableOnFirstPrompt` discard `err` with `_`; a regression emitting spurious stderr on success would go undetected. | Captured `err` in both tests; added `Assert.Equal(string.Empty, err)` to assert the success path produces no stderr noise. Mirrors the pattern in `Run_NoInitScript_NoWarning_StartsNormally`. | ✓ tests pass |
| 2 | Low | `Cli_Repl_InitScriptBindsG_GPrints_9p80665` (integration) discards stderr with `_`; same silent-on-success gap at the integration level. | Captured `stderr`; added `Assert.Equal(string.Empty, stderr.Trim())`. Used `.Trim()` at the integration level consistent with the sibling test `Cli_Repl_NoInitScript_NoWarning_Exit0`. | ✓ tests pass |
| 3 | Low | `Run_InitScriptParseError_WarnsOnceAndReplOpens` and `Run_InitScriptRuntimeError_WarnsOnceAndReplOpens` assert `Contains("Warning[init]")` but do not verify exactly one such line. The test names claim "WarnsOnce" but the assertion did not enforce it. | Added `Assert.Equal(1, err.Split('\n').Count(l => l.Contains("Warning[init]")))` to both tests. Used `Contains` (not total line count) because the `1 / 0` runtime case appends a hint line on a second physical line — a total-line-count assertion would incorrectly fail. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (3568 tests: 0 failed) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Repl) | 81.3% |
| Coverage (Calc.IO) | 87.6% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 708613e | test(repl): tighten init.calc test assertions | #1, #2, #3 |

## Summary

3/3 findings resolved. 0 deferred.

All three findings were Low-severity test quality gaps — no production code was changed. The key implementation decision for finding #3 was using `Count(l => l.Contains("Warning[init]"))` over a total-line count, because the `1 / 0` runtime error appends a hint line on a second stderr line, which would cause a naive "lines == 1" assertion to fail spuriously.
