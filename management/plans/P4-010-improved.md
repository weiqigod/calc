# Improvement Report: P4-010

**Task:** `-o FILE`: write results (text or JSON) to a file instead of stdout
**Date:** 2026-06-18
**Review:** management/reviews/P4-010-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | No P4-010 entry in `CHANGELOG.md` under `[Unreleased] ### Added` | Added bullet documenting the `-o FILE` flag, its TextWriter routing, stderr-only warnings/errors, `--continue` behaviour, exit-4 file-open failure mapping, and missing-argument exit-2 | ✓ tests pass |
| 2 | Low | `management/tasks/P4-010.yaml` had `status: backlog` while `management/backlog.yaml` records `status: review` | Changed `status: backlog` → `status: review` in the task YAML to match the backlog (authoritative) | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (3159 total, 0 failed) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.6% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| eed4ba2 | fix(task): sync P4-010 status to review | #2 |
| 17e875b | docs(changelog): add P4-010 entry for -o FILE flag | #1 |

## Summary

2/2 findings resolved. 0 deferred.
