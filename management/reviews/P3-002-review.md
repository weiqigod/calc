# Code Review: P3-002

**Task:** Vector elementwise arithmetic and scalar broadcasting
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-002-vector-arithmetic
**Iteration:** 2 (post-improve)

## Verdict: PASS

## Previous Findings — Verified Fixed

| # | Severity | Finding | Status |
|---|----------|---------|--------|
| 1 | Medium | No FsCheck property test for vector addition commutativity | FIXED — `VectorAddition_IsCommutative` `[Property]` test added at `EvaluatorTests.cs:1749`; runs 100 FsCheck cases, correctly truncates arrays to common length and compares `[a]+[b] == [b]+[a]` via `Interpreter.Run`. |
| 2 | Low | Missing integration test for `[1,2,3] + 5` (behavior 7) | FIXED — `[InlineData("[1,2,3] + 5", "[6, 7, 8]")]` added to `Cli_VectorArithmetic_PrintsResultExit0` at `CliTests.cs:1827`. |
| 3 | Low | Misleading comment at broadcast-cast site | FIXED — comment at `Evaluator.cs:1106–1109` now accurately states the cast is safe because the caller guarantees exactly one side is `VectorValue`, and that the other operand may be any non-vector `CalcValue` with non-numeric types raising an error inside `ApplyScalarBinary`. |

## New Findings

None.

**Note (pre-existing, out of scope for P3-002):** `[1,2,3] == [1,2,3]` reaches `EvaluateRelational` before the P3-002 vector guard and crashes with a bare `InvalidOperationException` (displayed as `Error[runtime] non-numeric value VectorValue`). This pre-dates P3-002 (present on the parent commit 680a1c8) and the P3-002 plan explicitly documents it as out of scope ("Relational `==`/`!=`/ordering on vectors is handled by the earlier `EvaluateRelational` dispatch and is out of this slice's scope"). This should be tracked in a future task.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures raise `CalcError` with correct `ErrorKind` and `SourceSpan`. `DivisionByZero`, `DimensionMismatch`, and `Type` errors are all modelled. The `_` branch in `ApplyScalarBinary` throws `InvalidOperationException` as a programmer-bug guard (correct — unreachable in practice given callers only pass `+ - * /`). |
| Input Validation | PASS | Empty vectors `[] + []` → `[]`, `[] + [1]` → `DimensionMismatch`, NaN propagation per element, boolean/string elements → `Type` error, division by zero → `DivisionByZero`. All edge cases covered and tested. |
| Naming | PASS | `DivideScalars`, `ApplyScalarBinary`, `EvaluateVectorBinary` follow PascalCase for private methods. Locals are camelCase. No stuttering. Private methods do not require `///` doc comments; all public members are unchanged. |
| Code Organization | PASS | All changes confined to `Calc.Core/Evaluation/Evaluator.cs`. No I/O, console, or filesystem dependencies introduced. Dependency flow unchanged. New helpers are `private`/`private static`. Broadcast-cast comment accurately describes the invariant. |
| Correctness | PASS | Elementwise `+ -` for equal-length vectors, scalar broadcast for `+ - * /`, float-promotion for `/`, operand order preserved for non-commutative ops (`-`, `/`), V⊕V `* /` raises `Type` error, out-of-scope operators (`^`, `%`) raise `Type` error. NaN dominance per element. 6 golden examples added and TSV regenerated. Help text updated. |
| Test Quality | PASS | All 8 task behaviors covered by unit tests. FsCheck property test for commutativity added (100 cases). Integration test covers all behaviors including `[1,2,3] + 5`. Golden corpus has 6 new rows. `Cli_VectorDimensionMismatch_Exit3` verifies exit code 3 and `Error[dimension-mismatch]` on stderr. |

## Test Coverage
- Coverage: 94.8% line (min 80%) — above threshold
- `EvaluateVectorBinary`: 100% line, 100% branch
- `DivideScalars`: 100% line, 100% branch
- `ApplyScalarBinary`: 84.6% line — only uncovered line is the `_ => throw new InvalidOperationException(...)` programmer-bug guard (unreachable by design; acceptable)

## Summary

All three findings from the first review have been correctly resolved. The FsCheck commutativity property test is logically sound (both arrays truncated to common length to avoid dimension-mismatch, integer elements to stay on the integer arithmetic path). The integration test for the bare-scalar broadcast path now exercises the real binary. The broadcast-cast comment accurately characterizes the safety invariant. No new issues were identified.
