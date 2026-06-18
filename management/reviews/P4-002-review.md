# Code Review: P4-002

**Task:** CSV robustness: header sanitization, skipped columns, duplicates, csv-parse errors
**Reviewer:** AI
**Date:** 2026-06-18 (iteration 3)
**Branch:** feature/P4-002-csv-robustness

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CsvParse` added to `ErrorKind`; `CsvPipeline.Process` throws `CalcError(CsvParse, SourceSpan.None, …)` with `hint:` on ragged rows; `ScriptCommands.Load` catches via existing `catch (CalcError)` and routes to `CommandOutcome.Fail`. `InvalidOperationException` used only for programmer-bug guard (impossible `ImportKind` in `DataImporter.ProcessData`). No bare exceptions for user-facing paths, no swallowed errors. |
| Input Validation | PASS | `string.IsNullOrEmpty` guard in `Process`; `string.IsNullOrWhiteSpace` guard in `ScriptCommands.Load`; nullable reference types enabled project-wide; non-nullable string parameters used consistently. BOM stripped before the state machine runs. Ragged-row check precedes all per-column work. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields — all correct. `HeaderSanitizer.Sanitize` and `DelimitedTextReader.ReadRows` correctly `internal`. XML doc comments on all public and `internal` types and members. No stuttering. |
| Code Organization | PASS | `Calc.Core` boundary respected (only an enum member added). Dependency flow `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core` maintained. `DelimitedTextReader` and `HeaderSanitizer` are `internal` to `Calc.IO`. `CsvParseResult` and updated `LoadResult` are `public` for cross-project use. `InternalsVisibleTo("Calc.IO.Tests")` gates test access to internals. |
| Correctness | PASS | `decimal` used throughout. `StripNumericSuffix` handles trailing `_` edge case correctly. RFC-4180 state machine handles all required edge cases (BOM, CRLF/LF, quoted delimiter, `""` escapes, embedded newlines). Warning ordering is now pinned by `Process_AllThreeWarningTypes_EmittedInPinnedOrder` (positional index assertions) and `Load_MessyCsv_AppendsSkippedAndRenamedWarnings` (`IndexOf` ordering assertion). Row numbering is 1-based with header as row 1, verified by the 15-row ragged test. |
| Test Quality | PASS | All 7 task behaviors have unit + integration coverage. `Process` has 28 focused tests including all plan-specified cases. `HeaderSanitizer` has 11 table-driven cases. `DelimitedTextReader` has 14 `[Fact]` cases. Warning order pinned positionally by `Process_AllThreeWarningTypes_EmittedInPinnedOrder`. Golden test against real `testdata/messy_data.csv`. Integration tests launch the real binary and assert stdout/stderr/exit code for messy, ragged, and TSV cases. Previous findings (access modifiers, single-case theory) resolved; iteration-2 finding (unpinned warning order) resolved. |

## Test Coverage

- Coverage: 94.9% (min 80%)
- Missing coverage: none meaningful; all new paths exercised.

## Summary

All three previous findings are resolved. The implementation is correct, spec-compliant, and structurally sound. The RFC-4180 state machine is well-structured and tested against all specified edge cases. The warning-ordering contract is now explicitly pinned by positional assertions in `CsvPipelineTests` and by `IndexOf` ordering in `ScriptCommandsTests`. The observable output was verified against the real binary and matches the task YAML exactly.
