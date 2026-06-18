# Code Review: P4-002

**Task:** CSV robustness: header sanitization, skipped columns, duplicates, csv-parse errors
**Reviewer:** AI
**Date:** 2026-06-18 (iteration 2)
**Branch:** feature/P4-002-csv-robustness

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.IO.Tests/CsvPipelineTests.cs`, `tests/Calc.Repl.Tests/ScriptCommandsTests.cs`, `tests/Calc.Golden.Tests/CsvLoadGoldenTests.cs` | — | Warning output order is not pinned by any test. The implementation emits warnings in the specified order (skipped → duplicate-rename → header-rename), the spec §11 example and task observable require this order, and the implementation plan explicitly said "Pin the order in tests" — but every warning assertion uses `Assert.Contains`, which is order-insensitive. A future refactor could silently reorder warnings and all tests would remain green. | Add at least one order-sensitive assertion. Option A (unit-level): in `CsvPipelineTests`, call `Process` with a CSV that triggers all three warning types and assert `result.Warnings[0].Contains("skipped")`, `result.Warnings[1].Contains("renamed duplicate")`, `result.Warnings[2].Contains("warning: renamed columns:")`. Option B (integration-level): in `ScriptCommandsTests.Load_MessyCsv_AppendsSkippedAndRenamedWarnings`, assert `outcome.Output.IndexOf("skipped") < outcome.Output.IndexOf("renamed columns:")`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError(ErrorKind.CsvParse, SourceSpan.None, …, hint: …)` raised correctly on ragged rows. `InvalidOperationException` used only for programmer-bug guards (impossible `ImportKind` values in `DataImporter.ProcessData`). No swallowed exceptions. Error propagates correctly through `ScriptLoader.Load` → `ScriptCommands.Load` catch. |
| Input Validation | PASS | Empty/null text guarded at both `CsvPipeline.Process` and `DelimitedTextReader.ReadRows`. BOM stripped before state machine runs. Non-numeric columns classified and skipped. Ragged-row check precedes all per-column work. `decimal.TryParse` with `NumberStyles.Float` and `InvariantCulture` used throughout. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields — all correct. Iteration-1 findings fixed: `HeaderSanitizer.Sanitize` and `DelimitedTextReader.ReadRows` are now correctly `internal`. XML doc comments present on all public types and members. |
| Code Organization | PASS | `Calc.Core` boundary respected. Dependency flow `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core` maintained. `DelimitedTextReader` and `HeaderSanitizer` are `internal` to `Calc.IO`. `CsvParseResult` and updated `LoadResult` are appropriately `public` for cross-project use. |
| Correctness | PASS | Header sanitization verified for all spec §11 golden cases (`Sensor ID` → `sensor_id`, `Temp (°C)` → `temp_c`). Duplicate disambiguation correctly handles `value, value, value_2` → `value, value_2, value_3`. Non-numeric columns skipped before disambiguation so a skipped duplicate does not consume a suffix slot. Row numbering is 1-based with header as row 1 (matches spec §11 `at row 15` example). `decimal` used throughout, not `double`. RFC-4180 state machine handles quoted fields, embedded delimiters, BOM, and mixed CRLF/LF correctly. |
| Test Quality | FAIL | All 7 task behaviors have at least one test. Error paths covered (ragged CSV raises `CalcError(CsvParse)` with `Hint`). Golden tests exercise the real filesystem. Integration tests launch the real binary. `CsvParse` kebab rendering tested. Single-case `[Theory]` antipattern from iteration 1 fixed. Finding #1 above: warning output order not pinned by any test, despite the implementation plan explicitly requiring it. |

## Test Coverage
- Coverage: 94.9% (min 80%) — passes.
- Missing coverage: Warning ordering is behaviorally correct but unguarded by any test.

## Summary

The implementation is correct, spec-compliant, and structurally sound. All three iteration-1 findings (two `public`-on-`internal` access modifiers and one single-case `[Theory]`) have been fixed. One Medium finding remains: the plan explicitly required tests to pin the order of advisory warnings (skipped → duplicate-rename → header-rename), but every warning assertion uses order-insensitive `Assert.Contains`. A single order-asserting test in `CsvPipelineTests` or `ScriptCommandsTests` would close this gap.
