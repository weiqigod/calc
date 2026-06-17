# Code Review: P3-005

**Task:** Matrix literals, indexing, transpose, and display
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-005-matrix-literals-indexing-transpose-display

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | — | `shape` and `length` error paths are not tested. Both functions have a `_` arm that raises `ErrorKind.Type` for non-collection arguments (e.g. `shape 5`, `length true`), but no test exercises this path. `transpose` has error-path tests (`Transpose_NonMatrix_RaisesType`) but the analogous tests for `shape` and `length` are absent. | Add `[InlineData("shape 5")]` / `[InlineData("shape true")]` and `[InlineData("length 5")]` / `[InlineData("length true")]` negative-case `[Theory]` tests asserting `ErrorKind.Type` is raised. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with the correct `ErrorKind`, `SourceSpan`, message, and `hint`. `DimensionMismatch` is raised for ragged rows; `IndexOutOfBounds` for out-of-range row/column; `Type` for rank mismatches and non-collection `shape`/`length`/`transpose` arguments. No bare exceptions for user-facing failures. |
| Input Validation | PASS | Null/empty vectors handled (empty `[]` is a vector, never a matrix). Ragged rows raise `DimensionMismatch`. Negative indices, out-of-range row/col raise `IndexOutOfBounds`. Non-integer indices raise `Type` via `RequireIndex`. 2-D indexing on a vector and 1-D indexing on a matrix both raise `Type`. |
| Naming | PASS | `PascalCase` for types and members; `camelCase` for locals; private helpers are `camelCase`. No stuttering. XML doc comments on all public types and members. |
| Code Organization | PASS | `Calc.Core` has no I/O or console dependencies. `MatrixValue`, `MatrixLiteral`, `Indexing` are in their correct namespaces. `BuiltinFunctions` is unchanged in terms of module boundary. `ValueFormatter` and `Evaluator` changes are additive. |
| Correctness | PASS | Flat row-major storage is correct; `At(r, c)` computes `r*Cols + c`. Transpose loops over cols-then-rows correctly. Shape returns `[n]` for vectors and `[rows, cols]` for matrices. Length returns `Rows * Cols` for matrices. `CanStartArgument` for `LBracket` is correctly gated on known builtin identifiers only (not `FunctionApplication`), preserving `v[0]` and `[1,2,3][0]` as postfix indexing. `BracketSpan` helper eliminates duplicated span arithmetic. Row-count error message uses 1-based indexing correctly. |
| Test Quality | FAIL | Happy paths for all 8 task behaviors are covered. `transpose` error paths tested (`Transpose_NonMatrix_RaisesType`). Property test `Transpose_Twice_IsIdentity` present. Integration tests cover all observable outputs including ragged-row exit 3 and row-out-of-bounds exit 3. Golden corpus regenerated with 7 matrix examples. **Gap:** `shape` and `length` type-error paths are untested (see Finding #1). |

## Test Coverage
- Coverage: 94.2% (exceeds the 80% minimum)
- Missing coverage: `shape`/`length` error branches for non-collection arguments

## Summary

The implementation is well-structured and architecturally sound. All 8 task behaviors are implemented and tested at the evaluator and integration level; the golden corpus is correctly regenerated. The single gap is missing error-path unit tests for `shape` and `length` when applied to non-collection types — `transpose` has the analogous `Transpose_NonMatrix_RaisesType` tests, so the same pattern needs to be applied for consistency and completeness.
