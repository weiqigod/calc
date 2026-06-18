# Improvement Report: P4-011

**Task:** --timeout flag, exit codes 4/5/130, and cross-cutting IO error audit
**Date:** 2026-06-18
**Review:** management/reviews/P4-011-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | CHANGELOG.md had no entry for P4-011 — missing `--timeout`, SIGINT 130, `ErrorKind.Timeout`, and `ErrorFormatter` colon-removal IO unification | Added P4-011 bullet at the top of `### Added` covering all four required items in the project's established dense house style | ✓ tests pass |
| 2 | Medium | `RunSource()` used hardcoded `error.Kind == ErrorKind.Parse ? 2 : 3` instead of the central `ExitCodeFor()` contract. IO-family and timeout errors on the bare-stdin path exited 3 instead of 4/5 | Replaced hard-coded mapping with `ExitCodeFor(error.Kind)`; updated the doc-comment to reflect the full exit-code contract | ✓ tests pass |
| 3 | Medium | `sigintRequested` flag written by `Console.CancelKeyPress` handler (different thread) and read on main thread with no memory barrier — data race | Changed handler write to `Volatile.Write(ref sigintRequested, true)`; changed both read sites in `RunBatch` to `Volatile.Read(ref sigintRequested)` into a local. `Volatile` from `System.Threading` was already imported | ✓ tests pass |
| 4 | Low | When `--timeout` is given but no `-e` and no `-f` and stdin is redirected, the code fell through to `RunStdinScript()` / `RunSource()` without a cancellation token — timeout was silently ignored on piped stdin | Two coordinated edits: (1) extended the dispatch condition to also route through `RunBatch` when `req.TimeoutMs is not null && Console.IsInputRedirected`; (2) extended `TrailingSource` guard to consume bare piped stdin in the timeout-only case. Both edits are required — dispatch alone leaves `TrailingSource` returning null so RunBatch reads nothing | ✓ tests pass |
| 5 | Low | Behavior 5 ("consistent across all entry points") had no piped-stdin `load` test — only the `-f FILE` path was exercised | Added `Cli_PipedScript_LoadCall_IoErrorExit4` that pipes `load "MISSING"` via stdin and asserts exit 4 + `Error[(unsupported-format|file-not-found)]`; written as a failing test first (TDD: RED before fix #2, GREEN after) | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All 5 findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (3193 passed across all projects; 506 integration tests) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.3% (unchanged from review; reported by reviewer) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `3f820df` | fix(cli): use ExitCodeFor in RunSource; add piped-stdin IO-error test | #2, #5 |
| `c4e41ae` | fix(cli): use Volatile.Write/Read for sigintRequested cross-thread flag | #3 |
| `f88362b` | fix(cli): route --timeout + piped-stdin through RunBatch for token threading | #4 |
| `57d636c` | docs(changelog): add P4-011 entry for --timeout, exit codes 5/130, IO unification | #1 |

## Key Decisions

- **Fix #2 + #5 paired (TDD):** The new piped-stdin test was written as a RED first (confirmed exit 3 on the old code), then fixed green by replacing the hardcoded mapping with `ExitCodeFor`. This is the regression guard for #2.
- **Fix #3 `Volatile` approach:** Used `Volatile.Read/Write` rather than `Interlocked` because `sigintRequested` is a one-way latch (never reset), needing visibility only — not atomicity. `Volatile` is idiomatic for this pattern in .NET.
- **Fix #4 two-edit rule:** Extending only the dispatch condition (without also extending `TrailingSource`) would route `--timeout`+piped-stdin into `RunBatch` but `TrailingSource` would return null — RunBatch reads nothing, exits 0, silent wrong behavior. Both edits are required.
- **Fix #5 expected error kind:** The bare-stdin path (`Interpreter.TryRun`) has no import resolver wired, so `load "MISSING"` raises `ErrorKind.UnsupportedFormat` ("load is not available in this context"). The test uses a regex match accepting either `unsupported-format` or `file-not-found` for forward compatibility.

## Summary

5/5 findings resolved. 0 deferred.
