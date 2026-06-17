# Code Review: P3-007

**Task:** Matrix multiply (*) and elementwise operators (.* ./ .^ .+ .-)
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-007-matrix-multiply-elementwise-operators

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with the correct `ErrorKind`. Dotted operators on scalar-scalar operands now raise `CalcError(ErrorKind.Type)` (fix from iteration 1). Matrix×vector raises `DimensionMismatch`. Shape mismatches on elementwise ops raise `DimensionMismatch`. `./` division by zero raises `DivisionByZero`. No exceptions swallowed or leaked. The `InvalidOperationException` fallback in `ApplyElementBinary` and `DecimalArithmetic` is correctly reserved for programmer-bug states (operator types that can never reach those paths). |
| Input Validation | PASS | Non-nullable types throughout. Empty vector/matrix handled by generic loops (0 iterations → empty result). NaN per-element dominance guard in `ApplyElementBinary`. Boolean/string scalar guards surface `ErrorKind.Type` via `ToDecimalOperand`. ComplexValue scalar with a matrix/vector dotted op surfaces `ErrorKind.Type` via `IntegerOrDecimalArithmetic`. |
| Naming | PASS | All new public enum members follow PascalCase. New private helpers follow camelCase. No stuttering. XML doc comments on all public types (class-level summaries on `TokenKind` and `BinaryOperator` updated to include elementwise operators; individual enum members have doc comments). |
| Code Organization | PASS | `Calc.Core` is I/O-free. Dependency flow respected. The matrix binary dispatch is cleanly separated from the vector guard and the scalar path. Helper methods (`EvaluateMatrixBinary`, `MatrixMultiply`, `BroadcastMatrixScalar`, `EvaluateElementwise`, `BroadcastVectorScalar`, `ApplyElementBinary`, `PowerElement`, `ToPlainOp`) have clear single responsibilities. `ImmutableArray.CreateBuilder<T>` used consistently. |
| Correctness | PASS | Matrix multiply (naive O(n³)), scalar broadcast on matrices, elementwise ops on matching-shape collections, scalar broadcast on vectors, right-associativity of `.^`, `NaN` per-element propagation, integer precision preserved through `IntegerOrDecimalArithmetic`/`IntegerArithmetic`, division always yields `ScalarValue(IsFloat: true)` consistent with scalar `/`. `scalar / M` deliberately raises `Type` (documented design decision, not an omission). |
| Test Quality | PASS | Lexer: single-token theory for all 5 dotted tokens + 3 regression guards (float literal, range `..`, bracket sequence). Parser: right-assoc `.^`, precedence `.* > .+`, plain `* > .+`, plus a theory for all 5 operator→BinaryOperator mappings. Evaluator: matmul happy path (2×2, 2×2·2×3, identity, scalar broadcast both directions); matmul DimensionMismatch (matrix×vector, inner-dim mismatch); elementwise theory (9 cases: `.* .+ .- ./ .^` on matrices and vectors, NaN); elementwise DimensionMismatch (3 shapes); div-by-zero per-element; scalar-scalar dotted ops (6 cases → `ErrorKind.Type`); FsCheck commutativity property. Golden: 6 examples locked in `examples.md` / TSV. Integration: 4 observables exit-0, matrix×vector DimensionMismatch exit-3, elementwise shape-mismatch exit-3. All 8 task behaviors have test coverage. |

## Test Coverage
- Coverage: 95.1% (well above the 80% minimum)
- Missing coverage: none identified

## Summary
All four findings from iteration 1 are resolved: the critical scalar-scalar dotted-operator bug now raises `CalcError(ErrorKind.Type)` correctly, class-level XML docs on `TokenKind` and `BinaryOperator` have been updated, and a dedicated test theory covers all five scalar-scalar dotted-op cases. The implementation is correct, well-tested, and meets all project standards.
