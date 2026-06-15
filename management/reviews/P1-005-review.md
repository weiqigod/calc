# Code Review: P1-005

**Task:** ans holds the last bare-expression result
**Reviewer:** AI
**Date:** 2026-06-15
**Branch:** feature/P1-005-ans-last-result

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|----------------|
| 1 | Low | Task Management | `management/tasks/P1-005.yaml` | 3 | `status` field is still `backlog` while `management/backlog.yaml` correctly shows `review`. The two sources are out of sync; automated tools that query the task file directly will see the wrong lifecycle state. | Update `status: backlog` → `status: review` in `management/tasks/P1-005.yaml`. |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | 222–226 | `EvaluateProgram_LetRebindingAns_ThrowsReservedWord` asserts only `error.Kind == ReservedWord`. It does not verify `error.Hint` is set to the expected actionable suggestion (`'ans' holds the last result; choose a different name`). The analogous `Eval_DivisionByZero_AnchorsAtOperatorWithHint` test sets a precedent of asserting the hint, which should be followed for consistency. | Add `Assert.Equal("'ans' holds the last result; choose a different name", error.Hint);` to `EvaluateProgram_LetRebindingAns_ThrowsReservedWord`. |

Severity levels:
- **Critical**: Will cause bugs, wrong answers, or crashes
- **High**: Violates project standards, will cause problems
- **Medium**: Code quality issue, should fix
- **Low**: Style/convention, minor improvement

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.ReservedWord`, `SourceSpan`, and `Hint` thrown correctly. Guard fires before RHS evaluation — no partial state. `InvalidOperationException` used correctly for programmer-bug invariants. No swallowed exceptions. |
| Input Validation | PASS | `null` protected by nullable reference types. Empty program returns empty array. `ans` before any bare expression correctly raises `Undefined`. `let ans = …` correctly raises `ReservedWord`. |
| Naming | PASS | `AnsName` private const uses PascalCase (correct for .NET constants). All public members have `///` doc comments. `EvaluateStatement` is private (no `///` required). No stuttering or redundant qualifiers. |
| Code Organization | PASS | `Calc.Core` zero-I/O boundary maintained. Dependency flow respected. `AnsName` scoped private. Change is entirely local to `EvaluateStatement`. |
| Correctness | PASS | All five task behaviors verified manually and by tests. `decimal` used throughout. `ans` state is carried via the immutable `Environment` (correct immutability model). `let` RHS evaluated before guard fires for `let x = y` but guard fires before RHS for `let ans = …`. No off-by-one in sequential ans updates. |
| Test Quality | FAIL | Missing hint assertion on `EvaluateProgram_LetRebindingAns_ThrowsReservedWord` (finding #2). Otherwise test quality is good: all five behaviors covered at evaluator, interpreter, integration, and smoke layers; Theory/InlineData used appropriately; integration tests assert exit codes and stderr content; 95.3% coverage. |

## Test Coverage
- Coverage: 95.3% (min 80%)
- Missing coverage: The `Hint` property of the `ReservedWord` `CalcError` is not asserted by any unit test (only kind and exit code are checked).

## Summary
The implementation is correct, well-structured, and complete for all five task behaviors. All observables pass. The only issues are minor: the task YAML file's `status` field was not updated alongside `backlog.yaml`, and the reserved-word error's `Hint` property lacks a unit-test assertion that the precedent set by `Eval_DivisionByZero_AnchorsAtOperatorWithHint` calls for.
