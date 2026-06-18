# Code Review: P4-003

**Task:** JSON import: plain object, tabular, and number-array shapes with type mapping
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-003-json-import

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Spec Compliance | `src/Calc.Repl/ScriptCommands.cs` | 263–276 | Shape 3 (tabular array of objects) outputs `"loaded N bindings: name (vector, K values), ..."` but spec §11 says it should output `"loaded N columns: name (K values), ..."` matching CSV. The integration test at `CliTests.cs:2638` encodes the wrong format, causing test and implementation to agree on wrong behaviour. | Route tabular JSON through the column path (`IsDataLoad` / CSV branch), converting `ImportedBinding` rows to `ImportedColumn`, so the REPL renders `"loaded N columns: ..."` as the spec requires. Alternatively, update the spec interpretation — but the spec explicitly says "produces the same result as loading an equivalent CSV" and the §11 example shows the column format. |
| 2 | Medium | Naming | `src/Calc.IO/JsonPipeline.cs` | 416 | Private helper is named `WholFileSkip` (missing 'e') — should be `WholeFileSkip`. The typo is used in five call sites (lines 34, 47, 83, 97, 416). | Rename to `WholeFileSkip` at line 416 and all five call sites. |
| 3 | Medium | Code Quality | `src/Calc.IO/JsonPipeline.cs` | 34 | Unnecessary string interpolation `$"skipped JSON: top-level value is not an object or array"` — no interpolated expressions, so the `$` prefix is dead syntax. | Remove the `$` prefix: `WholFileSkip("skipped JSON: top-level value is not an object or array")`. |
| 4 | Low | Documentation | `src/Calc.Repl/ScriptCommands.cs` | 78–80 | The XML doc comment for `Load` describes the supported file types as "a `.calc` script, or a `.csv`/`.tsv` data file" — `.json` is not mentioned, despite being added in this slice. | Update the doc comment to include `.json`: "a `.calc` script, or a `.csv`/`.tsv`/`.json` data file". |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All user-facing failures flow as `CalcError`. `CalcCore` has no I/O. `JsonException` is documented as out-of-scope (P4-004 seam). No swallowed exceptions. |
| Input Validation | PASS | Empty string, empty arrays, null values, ragged arrays, mixed-type arrays, and unsupported JSON shapes all produce warnings rather than crashes. NaN propagated correctly for null tabular cells. |
| Naming | FAIL | `WholFileSkip` private helper has a spelling error (missing 'e'). |
| Code Organization | PASS | Module boundaries respected: `JsonPipeline` is pure over its inputs (no I/O); `ScriptLoader` owns the sole `IFileSystem` seam; `Calc.Core` is I/O-free. `using var doc = JsonDocument.Parse(text)` ensures disposal. All values materialised before `doc` is disposed. |
| Correctness | FAIL | Shape 3 tabular summary format deviates from spec §11 (`"bindings"` vs `"columns"`, `"vector, N values"` vs `"N values"`). All other type mappings (integer/float detection, complex, vector, matrix, boolean) are correct. Decimal precision preserved (no `double`). |
| Test Quality | FAIL | Tests for Shape 3 (integration test at `CliTests.cs:2638`, `ScriptCommandsTests.cs` indirectly via the bindings path) encode the incorrect summary format. The correctness of the wrong output is verified, not the spec-required output. |

## Test Coverage
- Coverage: 94.9%
- All behaviors from the task YAML have test coverage, modulo the Shape 3 summary format issue.

## Summary

The implementation is architecturally sound — the pure `JsonPipeline`, `ImportedBinding`/`JsonParseResult` types, and `LoadResult.Bindings` channel are well designed. The critical issue is a spec compliance violation: the §11 example for Shape 3 explicitly shows `"loaded N columns: name (K values), ..."` matching CSV output, but the implementation routes Shape 3 through the new bindings channel and renders `"loaded N bindings: name (vector, K values), ..."`. A private helper name has a spelling typo (`WholFileSkip` instead of `WholeFileSkip`) and there is one dead `$` interpolation prefix. The `Load` method XML doc comment omits `.json` from its supported-format list.
