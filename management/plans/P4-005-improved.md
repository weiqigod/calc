# Improvement Report: P4-005

**Task:** CLI `-f` for .csv/.tsv/.json data files + shared-scope multi-file batch
**Date:** 2026-06-18
**Review:** management/reviews/P4-005-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | `CombineForJson` at `src/Calc.Cli/Program.cs` line 303 mutated its `StringBuilder` argument as a side-effect: `accumulated.Append('\n').Append(trailing).ToString()` appended to the caller's `StringBuilder`, while all other branches treated `accumulated` as read-only. | Replaced with the non-mutating expression `accumulated.ToString() + '\n' + trailing`, making all branches consistent. | ✓ tests pass |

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
| 5d49959 | fix(cli): eliminate CombineForJson StringBuilder side-effect | #1 |

## Summary
1/1 findings resolved. 0 deferred.
