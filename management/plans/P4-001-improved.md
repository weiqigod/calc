# Improvement Report: P4-001

**Task:** CSV import via `load`: extension dispatch + named column vectors
**Date:** 2026-06-18
**Review:** management/reviews/P4-001-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `EvaluateLoad` + `Session.Evaluate` interaction allows stale bindings on second `load` of same file via `session.Evaluate` path (behavior 7 violated) | Changed `_mergeAction` from `Action<string, ImmutableArray<...>>` to `Func<Environment, string, ImmutableArray<...>, Environment>`; `EvaluateLoad` now uses the returned environment (`env = _mergeAction!(env, ...)`), threading the Unbind calls through the functional `env→next` snapshot pipeline. Added `Session.MergeImportInto` (env-in/env-out); public `MergeImport` delegates to it. Regression test `Session_LoadSameFileTwiceViaEvaluate_DropsRemovedColumns` added to `SessionTests`. | ✓ tests pass |
| 2 | High | No `ScriptLoaderTests` test for a `.calc` file with embedded `load "data.csv"` (behavior 6 IO wiring untested) | Added three tests to `ScriptLoaderTests`: `Load_CalcScriptWithEmbeddedCsvLoad_BindsColumns` (wiring test), `Load_CalcScriptWithEmbeddedCsvLoad_NotInCwd_StillFinds` (path resolution regression), and `Load_CalcScriptWithEmbeddedCsvLoad_SameFileTwice_DropsRemovedColumns` (end-to-end reload test). | ✓ tests pass |
| 3 | High | In-script path resolution uses CWD, not script directory (spec §11 violation): resolver closure used `_files.GetFullPath(resolvedPath)` (CWD-relative) | `ScriptLoader.Execute` now accepts the canonical script path (passed as `full` from `Load`), computes `scriptDir = Path.GetDirectoryName(scriptFullPath)`, and in the resolver closure: resolves relative paths via `Path.Combine(scriptDir, resolvedPath)` before calling `GetFullPath`. Absolute paths are honoured as-is. | ✓ tests pass |
| 4 | Low | Stale XML doc comment on `ScriptCommands.Load`: said "loads the `.calc` file" but now dispatches CSV/TSV too | Updated `<summary>` to "loads the file at `path` (a `.calc` script, or a `.csv`/`.tsv` data file)" and mentions the three entry points. | ✓ no behavioral change, structural fix |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (2853 tests: 1984 Core + 327 Golden + 76 Repl + 30 IO + 436 Integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | ~94.9% (Calc.Core; prior review baseline, gate is 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 810269e | fix(eval): thread MergeImport result through env snapshot to fix reload | #1 |
| 0b5c75e | fix(io): resolve in-script load paths relative to script directory | #2, #3 |
| 0b650e1 | docs(repl): update stale XML doc on ScriptCommands.Load | #4 |

## Summary

4/4 findings resolved. 0 deferred.

- Critical: 1 fixed — `EvaluateLoad` behavior-7 bug via the `Session.Evaluate` path.
- High: 2 fixed — IO-layer wiring test added; in-script path resolution now script-directory-relative per spec §11.
- Low: 1 fixed — Stale XML doc comment updated.
