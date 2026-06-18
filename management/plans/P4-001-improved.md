# Improvement Report: P4-001 (Iteration 2)

**Task:** CSV import via `load`: extension dispatch + named column vectors
**Date:** 2026-06-18
**Review:** management/reviews/P4-001-review.md (iteration 2)

## Prior Improvements (Iteration 1)

These findings were resolved in the first improvement iteration (report above was overwritten here):

| # | Severity | Finding (Iteration 1) | Fix Applied |
|---|----------|----------------------|-------------|
| 1 | Critical | Behavior-7 bug: stale bindings on second `load` of same file via `session.Evaluate` path | Thread `MergeImport` result through env snapshot; added `Session.MergeImportInto` |
| 2 | High | IO-layer wiring test missing for `.calc` with embedded `load "data.csv"` | Added three `ScriptLoaderTests` covering wiring, path resolution, and reload |
| 3 | High | In-script path resolution used CWD, not script directory | `ScriptLoader.Execute` now uses `scriptDir` from canonical path |
| 4 | Low | Stale XML doc on `ScriptCommands.Load` | Updated to reflect CSV/TSV dispatch |

## Resolved Findings (Iteration 2)

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | Resolver closure crashes with `InvalidOperationException` for in-script `load "other.calc"`: `DataImporter.ProcessData` only handles CSV/TSV; passing `ImportKind.Calc` throws an unhandled programmer exception | Added explicit `ImportKind.Calc` branch in the resolver closure that raises `CalcError(ErrorKind.UnsupportedFormat, "nested .calc load from a script is not yet supported")` with a hint pointing to `:load`. Full recursive `.calc`-in-script support is deferred (requires protocol changes to `ImportResult`/`_mergeAction`). Added `Load_CalcScriptWithEmbeddedCalcLoad_ReturnsUnsupportedFormat` test. | ✓ tests pass |
| 2 | Low | `IsDataLoad` expression is needlessly complex: two-step form with private `IsEmptyDataLoad` helper when the whole expression simplifies to `!Columns.IsDefault` | Simplified to `!Columns.IsDefault` with an expanded doc comment explaining why `IsDefault` (not `IsDefaultOrEmpty`) is tested — zero-column data loads must still use the "columns" noun. Removed the private `IsEmptyDataLoad` helper. No behavior change. | ✓ tests pass |
| 3 | Low | Zero-column data load produces `"loaded 0 columns: "` — trailing `": "` with an empty list is malformed. No test covered this path. | Added `var suffix = n > 0 ? $": {list}" : string.Empty;` and emit `$"loaded {n} {noun}{suffix}"` — mirrors the existing script-load branch. Added `Load_EmptyCsv_NoTrailingColon` test (uses empty CSV `""` as fixture — a header-only CSV yields 1 column with 0 values, NOT 0 columns, so only a truly empty file exercises this path). | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (2855 tests: 1984 Core + 327 Golden + 77 Repl + 31 IO + 436 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | ~94.6% overall (min 80% — gate passes) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `0ee82d2` | fix(io): simplify IsDataLoad to !Columns.IsDefault | #2 |
| `7f0a8a3` | fix(repl): trim trailing colon from zero-column data-load summary | #3 |
| `31f3d0e` | fix(io): replace InvalidOperationException with CalcError for nested .calc load | #1 |

## Summary
3/3 findings resolved. 0 deferred.

- High: 1 fixed — Resolver crash (`InvalidOperationException`) replaced with modelled `CalcError(UnsupportedFormat)` for nested `.calc` loads.
- Low: 2 fixed — `IsDataLoad` simplified to `!Columns.IsDefault`; trailing `": "` removed from zero-column summary.
