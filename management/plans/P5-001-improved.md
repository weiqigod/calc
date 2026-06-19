# Improvement Report: P5-001

**Task:** Error rendering: caret/underline line and span-length completeness
**Date:** 2026-06-19
**Review:** management/reviews/P5-001-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `Cli_UnknownUnit_UnderlinesWholeToken_Exit3` missing `Assert.Equal(3, r.ExitCode)` | Added `Assert.Equal(3, r.ExitCode)` immediately after `RunCli` call, before stderr normalisation — consistent with sibling tests | ✓ tests pass |
| 2 | Low | `Cli_MultiLineScript_CaretOnOffendingLineWithFrame_Exit3` echoed-line assertion used 4 spaces; correct count is 6 (2-space caret-block prefix + 4-space source indent) | Changed substring from `"    let y = x / 0"` to `"      let y = x / 0"` (4→6 leading spaces); updated comment to explain the math | ✓ tests pass |
| 3 | Low | `management/tasks/P5-001.yaml` had `status: backlog` despite task being implemented | Changed to `status: in_progress` (matches schema enum and lifecycle state) | ✓ schema valid |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (3278 tests, 0 failed) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core.Tests) | 94.2% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 3b459af | fix(tests): tighten integration test assertions for caret rendering | #1, #2, #3 |

## Summary

3/3 findings resolved. 0 deferred. All findings were Low severity structural issues (two under-constrained test assertions and one metadata status field). No behaviour changes were required, so no TDD was needed — the tightened assertions were applied directly and both tests continued to pass (confirming the real binary already behaved correctly).
