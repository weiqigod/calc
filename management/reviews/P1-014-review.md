# Code Review: P1-014

**Task:** Complex number literals, complex arithmetic, and complex promotion
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-014-complex-numbers

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Error Handling | `src/Calc.Core/Evaluation/Evaluator.cs` | 760 | `ToComparable` is called for both `==`/`!=` and ordering operators. When a `ComplexValue` operand appears in `==` or `!=`, the user sees "complex numbers have no ordering" — which is factually wrong for an equality test (ordering and equality are distinct concepts). A user writing `(3+4i) == (3+4i)` gets a misleading error that references ordering. | Add a dedicated `ComplexValue` arm in the `Eq`/`Ne` branch of `EvaluateRelational` (before the `ToComparable` call) that raises `ErrorKind.Type` with message "complex number equality is not yet supported". Reserve the "no ordering" message for the ordering operators (`<`, `<=`, `>`, `>=`). |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | No property tests (FsCheck) for complex arithmetic identities. CLAUDE.md mandates: "arithmetic identities, unit algebra, … property tests". Complex addition and multiplication are commutative; these are the canonical identities to check. The existing `LogicalIdentityTests.cs` and `RelationalIdentityTests.cs` demonstrate the expected pattern. | Add `ComplexArithmeticIdentityTests.cs` with `[Property]` tests for commutativity of `+` and `*` on `ComplexValue`, analogous to the existing identity test files. |
| 3 | Low | Code Organization | `src/Calc.Core/Evaluation/Evaluator.cs` | 625–629 | `SnapToInteger` is duplicated from `BuiltinFunctions` with an inline epsilon literal `1e-10`. The comment acknowledges this ("Mirrors BuiltinFunctions.SnapToInteger — avoids a cross-type dependency") but both classes are in `Calc.Core`, so a shared `internal static class ComplexMath` or `MathHelpers` in `Calc.Core` would eliminate the duplication without breaching the module boundary. | Extract `SnapToInteger` (and optionally `ComplexPow` / `ComplexSqrt`) into a shared `internal static class ComplexMath` in `Calc.Core`. This removes the duplication and the comment explaining the workaround. |
| 4 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | No test for the error behaviour of `==`/`!=` on complex operands. The misleading error message in Finding 1 is currently untested, so it could drift silently. | Add a test `Eval_ComplexEquality_ThrowsTypeError` asserting `(3+4i) == (3+4i)` raises `ErrorKind.Type` with a message that does not reference ordering. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | Finding 1: misleading `==`/`!=` error message for complex operands says "no ordering" |
| Input Validation | PASS | All public paths guard nulls via non-nullable types; empty/zero handled cleanly |
| Naming | PASS | PascalCase types/members, camelCase locals, XML docs on all public symbols |
| Code Organization | FAIL | Finding 3: `SnapToInteger` duplicated across two classes in the same project |
| Correctness | PASS | All seven task behaviors verified correct; golden corpus and integration tests pass |
| Test Quality | FAIL | Findings 2 and 4: missing property tests for complex arithmetic identities; no test for `==` error path |

## Test Coverage
- Coverage: 94.0% (min 80%)
- Missing coverage areas: `ComplexValue` branch for `==`/`!=` in `EvaluateRelational`; property-based identity checks for complex arithmetic

## Summary

The implementation is functionally correct: all seven task behaviors pass, the golden corpus covers every spec example from §12, integration tests verify the real binary, and 94% line coverage exceeds the 80% floor. The main gaps are a misleading user-facing error message when `==` or `!=` is applied to complex operands (the message says "no ordering" where it should say "not yet supported for equality"), an absence of FsCheck property tests for complex arithmetic identities mandated by CLAUDE.md, and acknowledged-but-unnecessary duplication of `SnapToInteger` between two classes in the same project.
