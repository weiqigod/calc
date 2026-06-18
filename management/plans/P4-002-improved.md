# Improvement Report: P4-002

**Task:** CSV robustness: header sanitization, skipped columns, duplicates, csv-parse errors
**Date:** 2026-06-18
**Review:** management/reviews/P4-002-review.md

## Resolved Findings

### Iteration 1 (prior review)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `HeaderSanitizer.Sanitize` declared `public` on an `internal` class — misleading access modifier inconsistent with CLAUDE.md guidance | Changed `public static string Sanitize(...)` to `internal static string Sanitize(...)` in `src/Calc.IO/HeaderSanitizer.cs` | ✓ tests pass |
| 2 | Low | `DelimitedTextReader.ReadRows` declared `public` on an `internal` class — same access-modifier inconsistency | Changed `public static List<string[]> ReadRows(...)` to `internal static List<string[]> ReadRows(...)` in `src/Calc.IO/DelimitedTextReader.cs` | ✓ tests pass |
| 3 | Low | `Process_TsvDelimiter_SplitsOnTab` was a single-case `[Theory]` antipattern — functionally identical to a `[Fact]` | Converted `[Theory]` + `[InlineData('\t')]` to `[Fact]` with `'\t'` used directly in the test body in `tests/Calc.IO.Tests/CsvPipelineTests.cs` | ✓ tests pass |

### Iteration 2 (current review)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | Warning output order not pinned by any test — all assertions used `Assert.Contains` (order-insensitive), so a future reorder would not be caught | Added `Process_AllThreeWarningTypes_EmittedInPinnedOrder` to `CsvPipelineTests` asserting `result.Warnings[0]` starts with `"skipped"`, `[1]` starts with `"renamed duplicate columns:"`, and `[2]` starts with `"warning: renamed columns:"`. Added `IndexOf`-based order assertion to `Load_MessyCsv_AppendsSkippedAndRenamedWarnings` in `ScriptCommandsTests` as a secondary guard at the output layer. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2909 tests: 74 IO, 329 Golden, 82 Repl, 1985 Core, 439 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | >= 94.9% (additive test changes only; coverage unchanged or higher) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| b3c7485 | fix(io): correct access modifiers and test antipattern for P4-002 | iter1 #1, #2, #3 |
| 438119b | fix(tests): pin warning output order in CSV pipeline tests | iter2 #1 |

## Summary

4/4 total findings resolved across 2 review iterations. 0 deferred.

Iteration 2 fixed the single remaining Medium finding: the implementation plan explicitly required order-sensitive assertions for the warning-emission sequence (skipped → renamed-duplicate → header-rename), but all tests used `Assert.Contains` which is order-insensitive. Two complementary fixes were applied:

1. **Unit-level (primary):** A new test `Process_AllThreeWarningTypes_EmittedInPinnedOrder` in `CsvPipelineTests` constructs a CSV that triggers all three warning types and asserts each `result.Warnings[index]` has the correct prefix. This guards the `CsvPipeline.Process` Step 9 ordering directly.

2. **Integration-level (secondary):** The existing `Load_MessyCsv_AppendsSkippedAndRenamedWarnings` test in `ScriptCommandsTests` was hardened with an `IndexOf` assertion confirming `"skipped"` appears before `"renamed columns:"` in the formatted output, guarding the `ScriptCommands.FormatLoadResult` output layer.
