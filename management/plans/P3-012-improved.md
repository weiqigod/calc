# Improvement Report: P3-012

**Task:** Collection ops: length, first, last, reverse, take, drop
**Date:** 2026-06-18
**Review:** management/reviews/P3-012-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `RequireVector` hint for `take`/`drop` omitted the count argument, causing users to get an arity error if they followed the hint | Added optional `hint` parameter to `RequireVector`; `Take` and `Drop` now pass `"take is defined for vectors with a count, e.g. take 3 [1, 2, 3]"` and `"drop is defined for vectors with a count, e.g. drop 3 [1, 2, 3]"` respectively | ✓ tests pass |
| 2 | Low | Task YAML behavior #7 used `take -1 [1,2,3]` (without parens) which raises a parse error, not a Domain error | Updated behavior #7 to use `take (-1) [1,2,3]` — the form that actually raises `ErrorKind.Domain` | ✓ tests pass |
| 3 | Low | Missing `Cli_LastEmpty_WritesEmptyCollectionExit3` integration test parallel to `Cli_FirstEmpty` | Added `Cli_LastEmpty_WritesEmptyCollectionExit3` fact in `CliTests.cs`, asserting exit 3 and `Error[empty-collection]` | ✓ tests pass |
| 4 | Low | No tests for vector-level unit preservation on `take`, `drop`, `reverse` | Added `TakeDropReverse_PreservesVectorUnit` `[Theory]` in `BuiltinFunctionsTests.cs` covering `take 2 [1, 2, 3] cm` → `[1, 2] cm`, `drop 1 [1, 2, 3] cm` → `[2, 3] cm`, `reverse [1, 2, 3] cm` → `[3, 2, 1] cm` | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (2,517 tests: 1768 Core + 388 Integration + 279 Golden + 73 Repl + 9 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core.Tests) | 95.47% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 61ca707 | fix(collection-ops): fix take/drop hint, add unit-preservation and last-empty tests | #1, #2, #3, #4 |

## Summary
4/4 findings resolved. 0 deferred.
