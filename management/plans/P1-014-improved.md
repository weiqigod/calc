# Improvement Report: P1-014

**Task:** Complex number literals, complex arithmetic, and complex promotion
**Date:** 2026-06-16
**Review:** management/reviews/P1-014-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `==`/`!=` on `ComplexValue` fell through to `ToComparable`, raising a misleading "complex numbers have no ordering" error when ordering and equality are distinct concepts | Implemented complex equality: added a `ComplexValue` arm in `EvaluateRelational` (before the `ToComparable` call for `Eq`/`Ne`) that promotes both operands to `ComplexValue` and compares real and imaginary parts component-wise (`real==real && imag==imag`). Ordering operators (`<`, `<=`, `>`, `>=`) on complex still reach `ToComparable` and correctly raise the "no ordering" message. Added `ToComplexForEquality` helper. | ✓ tests pass |
| 2 | Medium | No FsCheck property tests for complex arithmetic identities (CLAUDE.md mandates property tests for arithmetic identities) | Added `ComplexArithmeticIdentityTests.cs` with `[Property]` tests for commutativity of `+` and `*` on `ComplexValue`, following the same pattern as `ArithmeticIdentityTests` and `LogicalIdentityTests` | ✓ tests pass |
| 3 | Low | `SnapToInteger` duplicated between `Evaluator` and `BuiltinFunctions` (both in `Calc.Core`), with a comment acknowledging the workaround | Extracted to `internal static class MathHelpers` in `Calc.Core.Evaluation` with full XML doc. Both classes now delegate to `MathHelpers.SnapToInteger`. Removed the "mirrors" comment that explained the workaround. | ✓ tests pass |
| 4 | Low | No test for the `==`/`!=` error path on complex (and no test for success cases) | Added five tests in `EvaluatorTests.cs`: `Eval_ComplexEquality_EqualValues_ReturnsTrue`, `Eval_ComplexEquality_DifferentImaginary_ReturnsFalse`, `Eval_ComplexInequality_EqualValues_ReturnsFalse`, `Eval_ComplexInequality_DifferentReal_ReturnsTrue`, and `Eval_ComplexLessThan_ThrowsTypeError_WithOrderingMessage` | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (838 total: 555 Core, 108 Golden, 163 Integration, 12 Repl) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94.0% (min 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `343ce6d` | fix(evaluator): implement complex == / != using component equality | #1, #4 |
| `addecfb` | refactor(core): extract SnapToInteger into shared MathHelpers | #3 |
| `c81eb3c` | test(core): add FsCheck property tests for complex arithmetic identities | #2 |

## Summary
4/4 findings resolved. 0 deferred.
