# Code Review: P3-002

**Task:** Vector elementwise arithmetic and scalar broadcasting
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-002-vector-arithmetic

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | No FsCheck property test for vector addition commutativity. Vector `+` and elementwise `-` (sign-flip) are identities where commutativity holds (`[a]+[b] == [b]+[a]`). CLAUDE.md review step 8 requires: "Where an identity holds (commutativity, round-trip conversion), is there a property test (FsCheck)?" P3-001 added a property test for vector indexing; P3-002 is inconsistent in omitting one. | Add an `[Property]` test using `FsCheck.NonEmptyArray<int>` (two arrays of the same length) asserting that `[a,b,...] + [d,e,...]` equals `[d,e,...] + [a,b,...]`. |
| 2 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | — | Missing integration test for behavior 7 (task YAML): `[1,2,3] + 5` (vector + bare scalar). This case is covered by a unit test but the DoD states "Integration test exercises the real binary" and the bare-scalar broadcast path is distinct from V+V. All other 7 behaviors have integration coverage; this one does not. | Add `[InlineData("[1,2,3] + 5", "[6, 7, 8]")]` to `Cli_VectorArithmetic_PrintsResultExit0`. |
| 3 | Low | Code Organization | `src/Calc.Core/Evaluation/Evaluator.cs` | 1106–1107 | Comment "The cast is provably safe: the surrounding `||` in the caller guarantees one side is VectorValue" is technically accurate in that one side is always a VectorValue, but does not acknowledge that the non-vector side could be a `MatrixValue`, `ComplexValue`, `NaNValue`, etc. This creates an expectation mismatch when reading the code: the `scalar` variable is really "the non-vector operand", not necessarily a scalar type. | Revise comment to: "The cast is safe: the caller's guard guarantees exactly one side is `VectorValue`. The other operand may be any non-vector `CalcValue`; non-numeric types (`MatrixValue`, `ComplexValue`) will raise an error inside `ApplyScalarBinary` via `ToDecimalOperand`." |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with correct `ErrorKind` and `SourceSpan`. `DivisionByZero`, `DimensionMismatch`, and `Type` errors are all modelled. The `_` branch in `ApplyScalarBinary` throws `InvalidOperationException` as a programmer-bug guard (correct — unreachable in practice given callers only pass `+ - * /`). |
| Input Validation | PASS | Empty vectors `[] + []` → `[]`, `[] + [1]` → `DimensionMismatch`, NaN propagation per element, boolean/string elements → `Type` error, division by zero → `DivisionByZero`. All edge cases covered. |
| Naming | PASS | `DivideScalars`, `ApplyScalarBinary`, `EvaluateVectorBinary` follow PascalCase for private methods. Locals are camelCase. No stuttering. Private methods do not require `///` doc comments; all public members are unchanged. |
| Code Organization | PASS | All changes confined to `Calc.Core/Evaluation/Evaluator.cs`. No I/O, console, or filesystem dependencies introduced. Dependency flow unchanged. New helpers are `private`/`private static`. No unused fields or members. |
| Correctness | PASS | Elementwise `+ -` for equal-length vectors, scalar broadcast for `+ - * /`, float-promotion for `/` (all elements `IsFloat:true`), operand order preserved for non-commutative ops (`-`, `/`), V⊕V `* /` raises `Type` error as documented in plan, out-of-scope operators (`^`, `%`) raise `Type` error. Integer overflow funnels through `IntegerOrDecimalArithmetic` → `IntegerArithmetic` with the existing overflow guard. NaN dominance per element. Golden tests added (6 examples). |
| Test Quality | FAIL | Commutativity property test missing (Medium). Integration test for `[1,2,3] + 5` missing (Low). All 8 task behaviors are covered by unit tests; the gap is integration-level and property-level coverage only. |

## Test Coverage
- Coverage: 94.8% line, 87.1% branch (overall project; above 80% minimum)
- `EvaluateVectorBinary`: 100% line, 100% branch
- `DivideScalars`: 100% line, 100% branch
- `ApplyScalarBinary`: 84.6% line — uncovered lines are the `_ => throw new InvalidOperationException(...)` programmer-bug guard (unreachable by design)
- Missing coverage: FsCheck property test for commutativity; integration coverage for bare-scalar broadcast

## Summary

The implementation is correct, well-structured, and handles all edge cases from the task behaviors. Error handling is consistent and modelled. The two gaps are test-quality issues: no FsCheck property test for the commutativity identity that `+` satisfies on vectors (required by CLAUDE.md review step 8), and one behavior (vector + bare scalar) covered only at the unit level with no integration test. The inaccurate comment in the broadcast path (`provably safe`) is a misleading description that should be improved to acknowledge the actual constraint.
