# Improvement Report: P5-009

**Task:** Configuration file: load config.toml defaults for precision, notation, angle, history_size
**Date:** 2026-06-19
**Review:** management/reviews/P5-009-review.md

---

## Iteration 1 Findings (all resolved)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | Double config load on ParseArgs fall-through to RunRepl() — config warnings printed twice | Refactored `RunRepl()` to delegate to `RunReplWithSettings(CalcSettings)`. The fall-through path (line 62) now calls `RunReplWithSettings(request.Settings)` using the already-derived settings. `RunRepl()` (for bare `calc` and `--repl`) loads config once and delegates to `RunReplWithSettings`. | ✓ tests pass |
| 2 | Medium | `ConfigResult.Warnings` used `IReadOnlyList<string>` with pre-formatted strings, diverging from the project-standard `CalcWarning` record | Changed `ConfigResult.Warnings` to `IReadOnlyList<CalcWarning>`. Updated `ConfigLoader` (list type, all `warnings.Add(...)` sites, private method signatures, inline array). Updated `Program.cs` emit loops and all `Array.Empty<string>()` → `Array.Empty<CalcWarning>()`. Updated `ConfigLoaderTests` to assert `.Kind` / `.Message` / `.ToString()` on structured warnings. | ✓ tests pass |
| 3 | Low | `testdata/config-fixture/calc/config.toml` was unused dead weight — the test used an ad-hoc temp dir | Wired the fixture into `Calc.IO.Tests.csproj` via a `<None CopyToOutputDirectory="PreserveNewest">` item. Updated `Load_FixtureFile_MapsValues` to load the real fixture via `AppContext.BaseDirectory`, asserting all four keys (angle=deg, precision=6, notation=scientific, history_size=500). | ✓ tests pass |

---

## Iteration 2 Findings (all resolved)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | Unchecked `(int)precNode.Value` cast overflows for large TOML integers. Tommy's `AsInteger.Value` is `long`. `precision = 9999999999` wraps to `1410065407`, passes `>= 1` guard, then crashes the formatter with FormatException (exit 3 instead of Warning[config]). Violates behaviors #6 and #7. | Changed cast to `(long)precNode.Value`, added range check `v is >= 1 and <= 999` (999 = .NET F-specifier ceiling) in long domain, only cast to int after passing. Mirrors the correct `history_size` pattern. Warning message now prints the true long value. | ✓ tests pass |
| 2 | Medium | No test for oversized TOML integer for `precision` (e.g. `precision = 9999999999`) — the case that wraps to a positive int and caused the crash. | Added `Parse_PrecisionHuge_Rejected` unit test to `ConfigLoaderTests.cs` (TDD: RED before GREEN). Added `Cli_HugePrecisionInConfig_Rejected_WarnsDefaultUsed` integration test confirming exit 0 and `Warning[config]` on stderr. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved across both iterations.

## Quality Gate (Iteration 2)

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (3369 passed, 0 failed) |
| `dotnet format --verify-no-changes` | PASS |
| ConfigLoader coverage | 86.5% line / 86.4% branch (> 80% threshold) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 4a98822 | fix(config): use CalcWarning for ConfigResult.Warnings, not pre-formatted strings | iter1 #2 |
| 52bf66a | fix(cli): eliminate double config load on ParseArgs fall-through to REPL | iter1 #1 |
| 7a2b876 | fix(tests): wire Load_FixtureFile_MapsValues to the actual checked-in fixture | iter1 #3 |
| ba67409 | fix(config): use long range check for precision to prevent Int32 overflow | iter2 #1, #2 |

## Summary (Iterations 1 & 2)

5/5 findings resolved across 2 iterations. 0 deferred.

Iteration 1: eliminated double config load, standardized warnings to `CalcWarning`, wired test fixture.
Iteration 2: fixed Critical Int32 overflow bug in precision parsing — `precNode.Value` cast to `long` first with `[1, 999]` range check (mirrors correct `history_size` pattern); added unit + integration regression tests.

---

## Iteration 3 Findings (all resolved)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | No tests for `notation` wrong-type (`notation = 42`) and wrong-case (`notation = "SCIENTIFIC"`) rejection paths; lines 125–127 and 135–140 of ConfigLoader.cs uncovered. | Added `Parse_NotationWrongType_Rejected` and `Parse_NotationWrongCase_Rejected` to `ConfigLoaderTests.cs`, mirroring the `Parse_AngleWrongCase_Rejected` pattern. | ✓ tests pass |
| 2 | Low | No test for `angle` wrong-type rejection (`angle = 42`); lines 147–149 of ConfigLoader.cs uncovered. | Added `Parse_AngleWrongType_Rejected` to `ConfigLoaderTests.cs`. | ✓ tests pass |

## Quality Gate (Iteration 3)

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (3372 passed, 0 failed) |
| `dotnet format --verify-no-changes` | PASS |
| ConfigLoader coverage | 93.98% line / 95.45% branch (up from 86.5%/86.4%) |

## Fix Commits (Iteration 3)

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| b29e471 | test(config): add notation and angle wrong-type/wrong-case rejection tests | iter3 #1, #2 |

## Summary (All Iterations)

7/7 findings resolved across 3 iterations. 0 deferred.

Iteration 3: added three missing test cases for `notation` wrong-type, `notation` wrong-case, and `angle` wrong-type rejection paths. Implementation was already correct; tests now confirm coverage of all ConfigLoader rejection branches.
