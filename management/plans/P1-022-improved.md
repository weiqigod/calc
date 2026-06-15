# Improvement Report: P1-022

**Task:** Interactive REPL loop: prompt, evaluate, history, --repl flag
**Date:** 2026-06-15
**Review:** management/reviews/P1-022-review.md

## Resolved Findings (Iteration 2)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `public string Path => _path;` in `HistoryFile.cs` violated the "public surface is minimal" standard from CLAUDE.md — the property is only used in tests, not in any production code in the solution. | Changed `public string Path => _path;` to `internal string Path => _path;`. Added `InternalsVisibleTo("Calc.Repl.Tests")` via an `AssemblyAttribute` item in `Calc.Repl.csproj` so the test project retains access to the property. | ✓ tests pass |

## Resolved Findings (Iteration 1 — carried forward)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 2 | Medium | `ResolvePath()` XDG fallback branch untested. | Added `ResolvePath_FallsBackToHomeLocalState_WhenXdgNotSet` test. | ✓ tests pass |
| 3 | Low | `UnauthorizedAccessException` catch block had 0 hits. | Added `Append_OnReadOnlyDirectory_DoesNotThrow` test (Unix/macOS only, conditionally skipped). | ✓ tests pass |
| 4 | Low | Default constructor `HistoryFile()` was untested. | Added `DefaultCtor_UsesResolvedPath` test. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (390 tests total) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (`Calc.Repl` package) | 100% line-rate, 100% branch-rate |
| Coverage (`Calc.Core` package) | ~95.9% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 5683aef | test(repl): add missing HistoryFile coverage tests (iteration 1) | #2, #3, #4 |
| 6425478 | fix(repl): reduce HistoryFile.Path visibility to internal (iteration 2) | #1 |

## Summary

1/1 remaining finding resolved in this iteration. 0 deferred.

The only open finding from the iteration-2 review was the `public` visibility of `HistoryFile.Path`. This was fixed by making it `internal` and exposing it to the test project via `InternalsVisibleTo`. All four original findings from iteration 1 remain resolved.
