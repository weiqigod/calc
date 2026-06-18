# Improvement Report: P4-002

**Task:** CSV robustness: header sanitization, skipped columns, duplicates, csv-parse errors
**Date:** 2026-06-18
**Review:** management/reviews/P4-002-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `HeaderSanitizer.Sanitize` declared `public` on an `internal` class — misleading access modifier inconsistent with CLAUDE.md guidance | Changed `public static string Sanitize(...)` to `internal static string Sanitize(...)` in `src/Calc.IO/HeaderSanitizer.cs` | ✓ tests pass |
| 2 | Low | `DelimitedTextReader.ReadRows` declared `public` on an `internal` class — same access-modifier inconsistency | Changed `public static List<string[]> ReadRows(...)` to `internal static List<string[]> ReadRows(...)` in `src/Calc.IO/DelimitedTextReader.cs` | ✓ tests pass |
| 3 | Low | `Process_TsvDelimiter_SplitsOnTab` was a single-case `[Theory]` antipattern — functionally identical to a `[Fact]` | Converted `[Theory]` + `[InlineData('\t')]` to `[Fact]` with `'\t'` used directly in the test body in `tests/Calc.IO.Tests/CsvPipelineTests.cs` | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2908 tests: 73 IO, 329 Golden, 82 Repl, 1985 Core, 439 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.9% (unchanged from review — access modifier changes have no coverage impact) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| b3c7485 | fix(io): correct access modifiers and test antipattern for P4-002 | #1, #2, #3 |

## Summary
3/3 findings resolved. 0 deferred.
