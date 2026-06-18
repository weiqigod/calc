# Code Review: P4-002

**Task:** CSV robustness: header sanitization, skipped columns, duplicates, csv-parse errors
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-002-csv-robustness

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Naming / Code Organization | `src/Calc.IO/HeaderSanitizer.cs` | 20 | `internal static class HeaderSanitizer` declares its primary method `Sanitize` as `public`. A `public` method on an `internal` class is effectively internal regardless, but CLAUDE.md states "Public surface is minimal — `internal` unless other projects need it". The access modifier is misleading and inconsistent with the class visibility. | Change `public static string Sanitize(...)` to `internal static string Sanitize(...)`. |
| 2 | Low | Naming / Code Organization | `src/Calc.IO/DelimitedTextReader.cs` | 30 | Same issue: `internal static class DelimitedTextReader` declares `ReadRows` as `public`. | Change `public static List<string[]> ReadRows(...)` to `internal static List<string[]> ReadRows(...)`. |
| 3 | Low | Test Quality | `tests/Calc.IO.Tests/CsvPipelineTests.cs` | 95–97 | `Process_TsvDelimiter_SplitsOnTab` is a `[Theory]` with exactly one `[InlineData('\t')]`. A single-case theory is an antipattern — it gives the impression of parameterised coverage but is functionally identical to a `[Fact]`. Either add a second case (e.g. `','` to confirm comma still works) or convert to `[Fact]`. | Convert to `[Fact]` (remove `[Theory]`/`[InlineData]`, use `'\t'` directly) or add a meaningful second case like `[InlineData(',')]`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError(ErrorKind.CsvParse, SourceSpan.None, …, hint: …)` thrown correctly for ragged rows. `InvalidOperationException` in `DataImporter.ProcessData` is intentional programmer-bug guard (documented in XML doc). All expected failures use `CalcError` with appropriate `ErrorKind`. |
| Input Validation | PASS | `CsvPipeline.Process` guards `null`/empty text via `IsNullOrEmpty`. `HeaderSanitizer.Sanitize` receives only non-null strings from split cells. Empty cells produce `NaNValue` as specified. Ragged rows throw with 1-based row number. |
| Naming | PASS (with findings) | PascalCase types/members, `camelCase` locals, `_camelCase` private fields — all correct. XML doc comments present on all public types and members. Findings #1 and #2 are about access-modifier inconsistency, not naming per se. |
| Code Organization | PASS | `Calc.Core` has no I/O dependency. `DelimitedTextReader` and `HeaderSanitizer` are pure functions with no I/O. Dependency flow respected: `Calc.IO` → `Calc.Core` only. `IDisposable` resources are properly released. |
| Correctness | PASS | Header sanitization algorithm verified correct for all spec §11 golden cases (`Sensor ID` → `sensor_id`, `Temp (°C)` → `temp_c`). Duplicate disambiguation correctly handles `value, value, value_2` → `value, value_2, value_3`. Non-numeric detection correctly skips before disambiguation so a skipped duplicate does not consume a suffix. BOM stripping, RFC-4180 quoting, mixed CRLF/LF all correctly implemented. Row numbering is 1-based with header as row 1 (matches spec §11 example `at row 15`). `decimal` used throughout (not `double`). |
| Test Quality | PASS (with findings) | All 7 task behaviors have test coverage. Error paths covered (ragged CSV, CsvParse kind, hint). Golden tests exercise the real filesystem. Integration tests launch the real binary. `CsvParse` kebab rendering tested. Finding #3 is a single-case `[Theory]` antipattern. No FsCheck property tests — none required for this slice (no algebraic identity to test). |

## Test Coverage
- Coverage: 94.9% (above 80% minimum)
- Missing coverage: No meaningful gaps identified. The single-case `[Theory]` (finding #3) doesn't affect coverage but is a test-quality issue.

## Summary

The implementation is correct, well-structured, and spec-compliant. All seven task behaviors are covered by tests, the CI gate passes cleanly at 94.9% coverage, and the full observable output (including warning ordering) matches the task YAML. The three findings are all Low severity: two access-modifier inconsistencies on internal helpers (`public` method on `internal` class), and one single-case `[Theory]` antipattern in the TSV test. Under the all-or-nothing rule these require a fix before the task is marked done.
