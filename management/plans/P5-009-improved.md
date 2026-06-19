# Improvement Report: P5-009

**Task:** Configuration file: load config.toml defaults for precision, notation, angle, history_size
**Date:** 2026-06-19
**Review:** management/reviews/P5-009-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | Double config load on ParseArgs fall-through to RunRepl() — config warnings printed twice | Refactored `RunRepl()` to delegate to `RunReplWithSettings(CalcSettings)`. The fall-through path (line 62) now calls `RunReplWithSettings(request.Settings)` using the already-derived settings. `RunRepl()` (for bare `calc` and `--repl`) loads config once and delegates to `RunReplWithSettings`. | ✓ tests pass |
| 2 | Medium | `ConfigResult.Warnings` used `IReadOnlyList<string>` with pre-formatted strings, diverging from the project-standard `CalcWarning` record | Changed `ConfigResult.Warnings` to `IReadOnlyList<CalcWarning>`. Updated `ConfigLoader` (list type, all `warnings.Add(...)` sites, private method signatures, inline array). Updated `Program.cs` emit loops and all `Array.Empty<string>()` → `Array.Empty<CalcWarning>()`. Updated `ConfigLoaderTests` to assert `.Kind` / `.Message` / `.ToString()` on structured warnings. | ✓ tests pass |
| 3 | Low | `testdata/config-fixture/calc/config.toml` was unused dead weight — the test used an ad-hoc temp dir | Wired the fixture into `Calc.IO.Tests.csproj` via a `<None CopyToOutputDirectory="PreserveNewest">` item. Updated `Load_FixtureFile_MapsValues` to load the real fixture via `AppContext.BaseDirectory`, asserting all four keys (angle=deg, precision=6, notation=scientific, history_size=500). | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (ConfigLoader) | 86.5% line, 85.9% branch |
| Coverage (ConfigResult) | 100% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 4a98822 | fix(config): use CalcWarning for ConfigResult.Warnings, not pre-formatted strings | #2 |
| 52bf66a | fix(cli): eliminate double config load on ParseArgs fall-through to REPL | #1 |
| 7a2b876 | fix(tests): wire Load_FixtureFile_MapsValues to the actual checked-in fixture | #3 |

## Summary

3/3 findings resolved. 0 deferred.

All review findings addressed:
- Finding #1 (double load): eliminated by refactoring `RunRepl` to use a settings-accepting `RunReplWithSettings` helper; the fall-through path reuses the already-derived settings from `ParseArgs`.
- Finding #2 (warning type): `ConfigResult.Warnings` now uses `IReadOnlyList<CalcWarning>` throughout, matching every other warning surface in the project.
- Finding #3 (unused fixture): the `testdata/config-fixture` file is now a real test asset, copied to the test output and asserted by `Load_FixtureFile_MapsValues`.
