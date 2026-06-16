# Code Review: P2-002

**Task:** Unit arithmetic: dimensional checking for + - * / ^
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-002-unit-arithmetic
**Iteration:** 2 (post-improve)

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Spec Compliance | `management/tasks/P2-002.yaml` | 19 | `behaviors[2]` description still reads `` `2 m/s` `` (no float suffix), while the `observable` at line 12 was correctly updated to `` `2.0 m/s` `` and the test assertions use `"2.0 m/s"`. The improvement report claimed Finding #3 was fully resolved, but the behaviors list was only partially updated — the description text at index 2 was missed. The actual binary correctly outputs `2.0 m/s` per spec §1539. | Update `behaviors[2]` to read: `"Given '10 m / 5 s', when evaluated, then dimension vectors subtract and the result is '2.0 m/s'."` |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.UnitMismatch`, correct `SourceSpan`, `Hint` present on all mismatch paths. Messages include `[L]`/`[T]` dimension summaries. No bare exceptions for expected failures. |
| Input Validation | PASS | `null / unit` DisplayName bug (previous finding #2) is now fixed — `DisplayName = UnitNaming.Divide("1", invertedName)` correctly set. `Eval_DimensionlessOverUnit_ProducesInverseDimension` verifies end-to-end. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields. No stuttering. XML doc comments on all public types and methods. |
| Code Organization | PASS | All new code in `Calc.Core/Units` and `Calc.Core/Evaluation`. No I/O or console dependencies in `Calc.Core`. Module boundary respected. Dependency flow is correct. |
| Correctness | PASS | Mul-path scale-fixup bug (previous finding #1) is fixed — `mulScaled = ScaleValue(mulResult, mulFixup)` applied before unit attachment, mirroring the working Div path. All arithmetic paths produce correct results. |
| Test Quality | PASS | `Multiplicative_InvertedKmTimesM_CancelsWithScaleFixup` covers mul cancellation with scale fixup. `Multiplicative_NullDividedByUnit_KeepsRightUnitNegated` now asserts `DisplayName == "1/m"`. `Eval_DimensionlessOverUnit_ProducesInverseDimension` covers end-to-end inverse-dimension path. DimensionCategory helpers now covered by five targeted tests. Two FsCheck property tests added: `Additive_SameDimension_AlwaysReturnsFactorOne` and `Multiplicative_UnitTimesNull_AlwaysReturnsSameUnit`. |

## Test Coverage
- Coverage: 94.6% line (passes the 80% gate)
- Total tests: 1363 (906 core, 144 golden, 234 integration, 70 REPL, 9 IO)
- All tests pass

## Summary

All 8 findings from the first review were addressed. Critical correctness bugs (Mul-path fixup discarded, null/unit DisplayName lost) are fixed and now covered by targeted tests. DimensionCategory branch coverage was improved and FsCheck property tests were added. One Low-severity residual inconsistency remains: the `behaviors` list item at index 2 describes the division result as `` `2 m/s` `` instead of `` `2.0 m/s` ``, while the observable and all tests already use the correct float-suffix form.
