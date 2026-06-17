# Code Review: P3-005

**Task:** Matrix literals, indexing, transpose, and display
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-005-matrix-literals-indexing-transpose-display

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with correct `ErrorKind`, `SourceSpan`, message, and `hint`. `DimensionMismatch` for ragged rows; `IndexOutOfBounds` for out-of-range row/col; `Type` for rank mismatches and non-collection `shape`/`length`/`transpose` arguments. No bare exceptions for user-facing failures. |
| Input Validation | PASS | Empty `[]` is always a vector (never a matrix). Ragged rows raise `DimensionMismatch`. Negative and out-of-range row/col indices raise `IndexOutOfBounds`. Non-integer indices raise `Type` via `RequireIndex`. 2-D indexing on a vector and 1-D indexing on a matrix both raise `Type`. `shape "hello"` and `length "hello"` correctly raise `Type`. |
| Naming | PASS | `PascalCase` for types and members; `camelCase` for locals; `_camelCase` for private fields. No stuttering. XML doc comments on all public types and members. |
| Code Organization | PASS | `Calc.Core` has no I/O or console dependencies. `MatrixValue`, `MatrixLiteral`, and the updated `Indexing` AST node are in their correct namespaces. Dependency flow is respected throughout. |
| Correctness | PASS | Flat row-major storage is correct; `At(r, c)` computes `r*Cols + c`. Transpose loops cols-then-rows, producing the correct transposed shape. Shape returns `[n]` for vectors and `[rows, cols]` for matrices. Length returns `Rows * Cols` for matrices. `CanStartArgument` for `LBracket` is correctly gated on known builtin identifiers only (not `FunctionApplication`), preserving `v[0]` and `[1,2,3][0]` as postfix indexing. `BracketSpan` helper eliminates duplicated span arithmetic. |
| Test Quality | PASS | All 8 task behaviors are covered by evaluator, parser, and integration tests. The previous finding (missing `shape`/`length` error-path tests) is fixed: `Shape_NonCollection_RaisesType` and `Length_NonCollection_RaisesType` `[Theory]` tests are present with scalar and bool cases. `Transpose_NonMatrix_RaisesType` was already present. Property test `Transpose_Twice_IsIdentity` is present. Golden corpus regenerated with 7 matrix examples. Integration tests cover all observable outputs including ragged-row exit 3 and row-out-of-bounds exit 3. |

## Test Coverage
- Coverage: 94.5% (exceeds the 80% minimum)
- Missing coverage: none identified

## Summary

The implementation is complete and correct. The sole finding from the previous review iteration — missing error-path unit tests for `shape` and `length` when applied to non-collection types — has been properly resolved. All 8 task behaviors produce the specified output, the golden corpus is consistent with the spec examples, and the CI gate passes cleanly.
