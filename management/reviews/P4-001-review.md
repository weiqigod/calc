# Code Review: P4-001 (Iteration 2)

**Task:** CSV import via `load`: extension dispatch + named column vectors
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-001-csv-import-load

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness | `src/Calc.IO/ScriptLoader.cs` | 109–131 | **Resolver closure crashes with `InvalidOperationException` for in-script `load "other.calc"`**: The resolver wired by `Execute` calls `DataImporter.Classify(resolvedPath)` and, after ruling out `Unsupported`, falls through to `DataImporter.ProcessData(text, kind)`. `ProcessData` only handles `Csv` and `Tsv`; passing `ImportKind.Calc` throws a programmer `InvalidOperationException` that surfaces as an unhandled exception to the user. Spec §11 (line 1839) explicitly shows `load "constants.calc"` in a script as a valid use. The task scope says "route `.csv` (and `.calc` as today)" — routing `.calc` through the resolver is not wired. | Add a `kind == ImportKind.Calc` branch to the resolver closure that calls `ScriptLoader.Execute(text, full, session)` recursively (re-using the existing `.calc` execution path). If recursion isn't desired here, add a `CalcError(ErrorKind.UnsupportedFormat, …, "nested .calc load from a script is not yet supported")` so the failure is a user-facing modelled error, not an unhandled exception. Add a test `Load_CalcScriptWithEmbeddedCalcLoad_ThrowsOrExecutes` to cover the case. |
| 2 | Low | Code Quality | `src/Calc.IO/LoadResult.cs` | 34 | **`IsDataLoad` expression is needlessly complex**: `!Columns.IsDefault && !Columns.IsEmpty \|\| IsEmptyDataLoad` where `IsEmptyDataLoad = !Columns.IsDefault && Columns.IsEmpty` simplifies to just `!Columns.IsDefault`. The two-step form obscures the logic and the private `IsEmptyDataLoad` property exists only to document intent, but without parentheses around the `&&`/`\|\|` the expression relies on implicit precedence rules that most readers do not have memorized, creating a latent misread risk. | Simplify to `!Columns.IsDefault` with a doc comment `// true when this was set from a data-file load (Columns was explicitly initialized, even if empty)`. Alternatively keep the two properties but add explicit parentheses: `(!Columns.IsDefault && !Columns.IsEmpty) \|\| IsEmptyDataLoad`. |
| 3 | Low | Code Quality | `src/Calc.Repl/ScriptCommands.cs` | 263–267 | **Zero-column data load produces malformed summary text**: When a header-only CSV is loaded (0 columns), `FormatLoadResult` produces `"loaded 0 columns: "` — a trailing `": "` with an empty list looks like a formatting bug in the REPL. No test covers this path. | Trim the trailing `": "` when there are zero columns: use `var suffix = n > 0 ? $": {list}" : string.Empty;` and emit `$"loaded {n} {noun}{suffix}"`. Add a `Load_HeaderOnlyCsv_SingularOrPluralAndNoTrailingColon` test to the Repl tests. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | Finding #1: `load "other.calc"` in a script throws an unhandled `InvalidOperationException` instead of a `CalcError`. All other user-facing failures correctly use `CalcError` with `ErrorKind`. |
| Input Validation | PASS | `CsvPipeline.Process` handles null/empty text, CRLF, whitespace cells, trailing newlines, header-only CSV. `Session.Evaluate` guards whitespace-only input. `ScriptCommands.Load` guards empty path. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields throughout. No stuttering. XML doc comments on all public types and members. |
| Code Organization | PASS | `Calc.Core` has zero I/O dependency — import resolver is injected via delegate. `CsvPipeline` is a pure function. Module dependency flow is one-way. |
| Correctness | FAIL | Finding #1: resolver closure crashes instead of raising a user-facing error for `load "constants.calc"` inside a `.calc` script (spec §11 explicitly supports this). |
| Test Quality | FAIL | Finding #1 implies a missing test. Finding #3 implies no test for header-only CSV formatting. |

## Test Coverage
- Coverage: 94.9% overall (min 80% — gate passes)
- All 7 task behaviors are covered by at least one test each
- Missing coverage: in-script `load "other.calc"` recursive/error path; header-only CSV REPL summary text

## Summary

All four findings from the previous review have been correctly resolved (the critical behavior-7 env-snapshot bug, the IO-layer wiring gap, the script-relative path resolution, and the stale XML doc comment). The core implementation — CsvPipeline, DataImporter, LoadResult, the resolver-delegate pattern, per-file provenance tracking, and the golden + integration tests — is clean and correct for the CSV-import happy path.

One new High finding remains: the import resolver wired inside `ScriptLoader.Execute` does not handle `ImportKind.Calc`, so attempting `load "constants.calc"` from within a `.calc` script crashes with an unhandled `InvalidOperationException` rather than a modelled `CalcError`. Spec §11 explicitly shows this as a valid use case. Two Low findings cover a misleading boolean expression in `LoadResult.IsDataLoad` and a trailing `": "` in the zero-column summary string.
