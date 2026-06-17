# Improvement Report: P3-005

**Task:** Matrix literals, indexing, transpose, and display
**Date:** 2026-06-17
**Review:** management/reviews/P3-005-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `shape` and `length` error paths not tested — both `_` arms (non-collection argument → `ErrorKind.Type`) had no test coverage, unlike the analogous `Transpose_NonMatrix_RaisesType` tests | Added `Shape_NonCollection_RaisesType` and `Length_NonCollection_RaisesType` `[Theory]` tests in `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs`, each with `[InlineData("... 5")]` (scalar) and `[InlineData("... true")]` (bool) cases asserting `ErrorKind.Type` | ✓ tests pass (4 new cases, all green) |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2001 tests, 0 failures) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | ~94–96% (Calc.Core.Tests line-rate; exceeds 80% minimum) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| ba6a164 | fix(builtins): add missing error-path tests for shape and length | #1 |

## Summary
1/1 findings resolved. 0 deferred.
