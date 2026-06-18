# Improvement Report: P4-005

**Task:** CLI `-f` for .csv/.tsv/.json data files + shared-scope multi-file batch
**Date:** 2026-06-18
**Review:** management/reviews/P4-005-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `.calc` file-not-found used no-colon format (hand-rolled), while data-file `.csv/.tsv/.json` file-not-found routed through `ErrorFormatter.Format` which always emits `Error[file-not-found]: ...` (with colon). Task YAML observable requires no-colon: `Error[file-not-found] file '...' not found`. | Split the `catch (CalcError e)` block in `Program.cs:RunBatch` so `FileNotFound` is emitted directly as `Error[file-not-found] {e.Message}` (no colon), while `CsvParse`/`JsonParse`/`CircularLoad` continue to use `ErrorFormatter.Format` (correct for errors with location info). Tightened `Cli_BatchMissingFile_FileNotFound_Exit4` to assert the full exact string (no colon) instead of two separate loose `Contains` calls. | ✓ tests pass |
| 2 | Low | `management/tasks/P4-005.yaml` `status: backlog` not updated to reflect implementation state. | Updated to `status: in_progress`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (3037 tests: 0 failed) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.5% (min threshold: 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 7bfadb9 | fix(cli): emit file-not-found without colon for data-file batch path | #1, #2 |

## Summary
2/2 findings resolved. 0 deferred.
