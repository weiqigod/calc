# Improvement Report: P5-011

**Task:** Performance warnings: large collections, large files, deep recursion
**Date:** 2026-06-19
**Review:** management/reviews/P5-011-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Low | Misleading test name `Eval_TwoDifferentLargeSizes_WarnsTwice` — test made two separate `Evaluate()` calls (each resetting the dedup set) and only asserted the second call produced one warning, not two warnings in a single evaluation as the name implied. The actual "two distinct sizes in one evaluation → two warnings" path was untested. | Renamed the existing test to `Eval_SecondEvalWithDifferentSize_ProducesItsOwnWarning` with a corrected comment. Added a new test `Eval_TwoDifferentLargeSizesInOneEvaluation_WarnsTwice` that evaluates `zeros(20000)\nzeros(30000)` in a single `Evaluate()` call and asserts exactly 2 performance warnings (one for each distinct message). | ✓ tests pass |
| 2 | Low | `PerfFileSizeBytes = 10L * 1024 * 1024` (10 MiB = 10,485,760 bytes) but every user-visible surface displays "10 MB" (SI = 10,000,000 bytes). The MB formatter also divided by `1024.0 * 1024.0` while labelling the result "MB". The effective soft limit was 4.86% higher than documented. | Changed `PerfFileSizeBytes` to `10L * 1000 * 1000` (SI) and the divisor to `1_000_000.0`. Updated all test size literals in `ScriptLoaderTests.cs` (4 occurrences) and `CliTests.cs` (2 occurrences) to use the SI constant. The boundary test `Load_FileExactly10MB_NoWarning` was the critical update — without it the test would have broken (10 MiB is now over the 10 MB threshold). | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (3609 tests total) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.4% (Calc.Core) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 6cb86f4 | fix(io): use SI megabytes for 10 MB file-size threshold | #2 |
| 908d569 | test(core): fix misleading test name and add dedup coverage | #1 |

## Summary
2/2 findings resolved. 0 deferred.
