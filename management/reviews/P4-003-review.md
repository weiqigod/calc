# Code Review: P4-003

**Task:** JSON import: plain object, tabular, and number-array shapes with type mapping
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-003-json-import
**Iteration:** 2 (all iteration-1 findings resolved)

## Verdict: PASS

## Findings

No new findings. All four findings from iteration 1 have been resolved:

| Original # | Severity | Finding (Iteration 1) | Fix Commit | Status |
|---|----------|---------|------------|--------|
| 1 | High | Shape 3 tabular used `"loaded N bindings: ..."` instead of spec §11 `"loaded N columns: ..."` | 4e6ad38 | Resolved |
| 2 | Medium | Private helper `WholFileSkip` misspelled (missing 'e') | a4ebaa5 | Resolved |
| 3 | Medium | Dead `$` interpolation prefix on non-interpolated string | a4ebaa5 | Resolved |
| 4 | Low | `Load()` XML doc comment omitted `.json` from supported-format list | a4ebaa5 | Resolved |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures flow through `CalcError`. `JsonException` is documented as out-of-scope (P4-004 seam, noted in XML doc). No swallowed exceptions. No bare `Exception` for expected failures. |
| Input Validation | PASS | Empty object, empty array, null values, ragged arrays, mixed-type arrays, vars-seed shape, and all unsupported JSON shapes produce warnings rather than crashes. NaN propagated for null tabular cells. |
| Naming | PASS | All public types/members use `PascalCase`; locals use `camelCase`; the `WholFileSkip` typo is corrected to `WholeFileSkip`. No stuttering or redundant qualifiers. |
| Code Organization | PASS | Module boundaries respected: `JsonPipeline` is pure over text inputs (no file I/O); `ScriptLoader` owns the sole `IFileSystem` seam; `Calc.Core` is I/O-free. `using var doc = JsonDocument.Parse(text)` ensures disposal; all `CalcValue`s materialised before `doc` is disposed. |
| Correctness | PASS | Shape 3 (tabular) now routes through the column channel and renders `"loaded N columns: name (K values), ..."` matching spec §11 and CSV. Shapes 2 and 4 use the bindings channel. Integer/float detection uses `GetRawText()` + `decimal.Parse`; no `double`. Complex requires exactly `{re, im}` both numbers. Ragged arrays rejected. |
| Test Quality | PASS | All seven task behaviors have test coverage across unit, golden, and integration tests. Shape 3 tabular format is asserted at all three layers (ScriptCommandsTests, JsonLoadGoldenTests, CliTests). Property `Process_Decimal_PreservesExactValue` guards against double precision creep. U+00D7 multiplication sign checked explicitly. |

## Shape 3 Fix Consistency Verification

The iteration-1 critical finding (Shape 3 format) has been fixed consistently across all layers:

1. **`JsonPipeline.ProcessTabularArrayClean`** — emits `ImportedColumn` objects, not `ImportedBinding`, and returns `JsonParseResult(Bindings: Empty, Columns: columns)`.
2. **`JsonParseResult.IsColumnar`** — `true` when `Columns` is not the default uninitialized array (Shape 3 result always sets `Columns` via `columns.ToImmutable()`).
3. **`ScriptLoader.ExecuteJson`** — routes `parsed.IsColumnar` to `LoadResult(Columns: parsed.Columns)`, never sets `Bindings`.
4. **`ScriptCommands.FormatLoadResult`** — `IsBindingLoad` (false for Shape 3) checked first; falls through to `IsDataLoad` (true) → renders `"loaded N columns: ..."`.
5. **`ScriptCommandsTests.Load_JsonTabular_PrintsColumnSummary`** — asserts `"loaded 2 columns: time (2 values), temp (2 values)"`.
6. **`JsonLoadGoldenTests.Golden_MeasurementsJson_TabularColumnVectors`** — asserts `IsDataLoad && !IsBindingLoad`, column count and names.
7. **`CliTests.Cli_Repl_LoadJson_Tabular_Exit0`** (line 2638) — asserts `"loaded 2 columns: time (4 values), temp (4 values)"`.

All layers are internally consistent and align with spec §11.

## Test Coverage
- Coverage: 94.9% (well above 80% threshold)
- All behaviors from the task YAML are covered by at least one test at each of the three levels: unit (JsonPipelineTests), integration via ScriptLoader (ScriptLoaderTests), REPL formatting (ScriptCommandsTests), golden (JsonLoadGoldenTests), and real-binary integration (CliTests).

## Summary

The implementation is complete and correct. The Shape 3 tabular path is now internally consistent across all layers — pipeline, loader, REPL formatter, golden tests, and integration tests all agree on `"loaded N columns: name (K values), ..."`. The three other iteration-1 findings (typo, dead interpolation, doc comment) were also cleanly resolved. No new issues were found.
