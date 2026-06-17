# Code Review: P3-007

**Task:** Matrix multiply (*) and elementwise operators (.* ./ .^ .+ .-)
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-007-matrix-multiply-elementwise-operators

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness / Error Handling | `src/Calc.Core/Evaluation/Evaluator.cs` | ~1157–1168 | Dotted operators applied to two scalar values (no vector or matrix operand) bypass the matrix/vector dispatch and fall through to `IntegerArithmetic`, which throws `InvalidOperationException($"non-integer operator {op} in integer path")`. This leaks a programmer-bug exception to the user as `Error[runtime]`. Example: `2 .* 3` → `Error[runtime] non-integer operator DotMul in integer path`. Same for `.^ .+ .- ./` on scalars. | Add a guard in `EvaluateBinary` — immediately after the vector branch — that catches the dotted operators on non-collection operands and raises `CalcError` with `ErrorKind.Type` and a helpful hint ("dotted operators require a vector or matrix operand; use `.*` on a collection or plain `*` for scalar multiplication"). Alternatively, route dotted scalar-scalar through `ApplyElementBinary` which handles them correctly. |
| 2 | Medium | Documentation | `src/Calc.Core/Lexing/TokenKind.cs` | 3–15 | The class-level XML doc comment lists "the six arithmetic operators (`+ - * / ^ %`)" but does not mention the five new elementwise operators (`.*`, `./`, `.^`, `.+`, `.-`) added in this task. The summary is now misleading. | Update the XML doc summary to include the five dotted elementwise operators. |
| 3 | Medium | Documentation | `src/Calc.Core/Ast/BinaryOperator.cs` | 3–6 | The class-level XML doc comment lists "arithmetic (`+ - * / ^ %`), relational, and logical" operators but does not mention the new elementwise operators (`DotMul`, `DotDiv`, `DotPow`, `DotAdd`, `DotSub`). | Update the XML doc summary to include the five elementwise operators. |
| 4 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | No test covers dotted operators applied to two scalar operands (the bug in finding #1). The gap means the `InvalidOperationException` regression has zero test coverage, so it could silently reappear. | Add a test asserting that `2 .* 3` (and at least one other scalar dotted op) raises `CalcError` with `ErrorKind.Type`, not an unhandled exception. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | Dotted operators on scalar-scalar operands leak `InvalidOperationException` to the user (`Error[runtime]`) instead of raising a proper `CalcError` with `ErrorKind.Type`. All other error paths (DimensionMismatch, DivisionByZero, Type on unsupported matrix ops) use `CalcError` correctly. |
| Input Validation | PASS | Null safety is not an issue (non-nullable types). Empty vector/matrix, NaN propagation, div-by-zero, and shape mismatches are all handled correctly. |
| Naming | PASS | All new public symbols follow .NET conventions. No stuttering. Per-member XML doc comments present on all new enum members. |
| Code Organization | PASS | `Calc.Core` is I/O-free. Dependency flow is respected. Helper methods (`EvaluateMatrixBinary`, `MatrixMultiply`, `BroadcastMatrixScalar`, `EvaluateElementwise`, `BroadcastVectorScalar`, `ApplyElementBinary`, `PowerElement`, `ToPlainOp`) have clear single responsibilities. |
| Correctness | FAIL | Matrix multiply, elementwise ops on collections, scalar broadcast, dimension-mismatch errors, NaN propagation, and division-by-zero per-element are all correct. The only correctness failure is dotted operators on two scalars (finding #1). |
| Test Quality | FAIL | Lexer regression tests, parser precedence/associativity tests, evaluator happy-path and error-path tests, FsCheck property test, golden examples, and integration tests are all present and appropriate. The gap is missing coverage for the scalar-scalar dotted-op bug (finding #4). |

## Test Coverage
- Coverage: 95.0% (well above the 80% minimum)
- Missing coverage: scalar-scalar dotted operator case (e.g., `2 .* 3`, `2 .^ 3`)

## Summary
The implementation is structurally sound: lexer, parser, AST, matmul, elementwise ops on collections, scalar broadcast, shape-error handling, NaN propagation, and division-by-zero all work correctly and are tested. However, there is a critical gap: when a dotted operator (`.* ./ .^ .+ .-`) is applied to two scalars (neither operand is a vector or matrix), the operator falls through the matrix/vector dispatch guards and reaches `IntegerArithmetic`, which throws an `InvalidOperationException` that leaks to the user as `Error[runtime] non-integer operator DotMul in integer path`. This is a clear violation of the error-handling standard ("Expected failures MUST raise `CalcError`") and must be fixed before the task can be marked done. The class-level XML doc comments on `TokenKind` and `BinaryOperator` also need updating to reflect the new members.
