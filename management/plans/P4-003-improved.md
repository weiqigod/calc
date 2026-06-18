# Improvement Report: P4-003

**Task:** JSON import: plain object, tabular, and number-array shapes with type mapping
**Date:** 2026-06-18
**Review:** management/reviews/P4-003-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | Shape 3 tabular output used `"loaded N bindings: name (vector, K values), ..."` instead of spec §11's `"loaded N columns: name (K values), ..."` (CSV format). Integration test encoded wrong format. | Added `Columns` channel to `JsonParseResult`; `ProcessTabularArrayClean` now emits `ImportedColumn` objects; `ScriptLoader.ExecuteJson` routes columnar results to `LoadResult.Columns`; in-script resolver merges both channels; all Shape 3 tests corrected to spec format; added new tests `Load_JsonTabular_PrintsColumnSummary` and `Load_CalcScriptWithEmbeddedJsonTabularLoad_BindsColumns`. | ✓ tests pass |
| 2 | Medium | Private helper `WholFileSkip` misspelled (missing 'e'), used in 5 call sites. | Renamed to `WholeFileSkip` at definition (line 416) and all 5 call sites (lines 34, 47, 83, 97). | ✓ tests pass |
| 3 | Medium | Dead `$` string interpolation prefix on a string with no interpolated expressions. | Removed `$` prefix from the `"skipped JSON: top-level value is not an object or array"` string. | ✓ tests pass |
| 4 | Low | XML doc comment for `Load()` in `ScriptCommands.cs` omitted `.json` from the supported-format list. | Updated doc to list `<c>.csv</c>/<c>.tsv</c>/<c>.json</c>`. | ✓ build succeeds |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.IO from IO tests) | 87.1% |

Total tests: 2,984 passed, 0 failed.

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| a4ebaa5 | fix(io): rename WholFileSkip, remove dead interpolation, update doc comment | #2, #3, #4 |
| 4e6ad38 | fix(io): route Shape 3 tabular JSON through column channel (spec §11) | #1 |

## Summary
4/4 findings resolved. 0 deferred.
