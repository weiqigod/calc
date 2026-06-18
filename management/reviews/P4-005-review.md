# Code Review: P4-005

**Task:** CLI -f for .csv/.tsv/.json data files + shared-scope multi-file batch
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-005-cli-data-file-batch

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Code Organization | `src/Calc.Cli/Program.cs` | 303 | `CombineForJson` mutates its `StringBuilder` argument on the last branch: `accumulated.Append('\n').Append(trailing).ToString()` appends `'\n'` and `trailing` to the caller's `StringBuilder` as a side-effect, while every other branch in the same function treats `accumulated` as read-only. Although harmless at the single call site (the variable is discarded after the call), the function signature implies a pure operation and the inconsistency is misleading. | Replace line 303 with `accumulated.ToString() + '\n' + trailing` to eliminate the side-effect and make all branches consistent. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | CalcError used correctly throughout. FileNotFound special-cased (no-colon form) intentionally to match spec observable; documented with an inline comment. IO error kinds map to exit 4 via central `ExitCodeFor`. No swallowed errors. |
| Input Validation | PASS | Null/empty guards in `Session.EvaluateJson`, `RunSessionText`, `TrailingSource`. ScriptLoader validates extension and file existence before reading. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields. No stutter. XML doc on all new public members (`EvaluateJson`). |
| Code Organization | FAIL (one Low finding) | `Calc.Core` has zero I/O dependencies; data-file I/O stays in `Calc.IO`/`Calc.Cli`. Dependency flow one-way. One Low-severity `CombineForJson` side-effect identified. |
| Correctness | PASS | Session model correct: bindings commit only on success; JSON mode accumulates `.calc` texts and evaluates once for single-envelope; data files merge bindings before the trailing expression; fail-fast ordering maintained. `EvaluateProgramItems` env-seeded overload used correctly in `EvaluateJson`. |
| Test Quality | PASS | All 6 behaviors from YAML covered by integration tests. Both observables (JSON params + -e; file-not-found) exercised via the real binary. Golden tests cover spec §14 multi-file shared-scope contract. `EvaluateJson` unit tests cover bare expression, prior bindings, parse error capture, empty input, let binding silent/visible, function skipped. Regression tests confirm -e-only path is byte-identical after the session-model migration. |

## Test Coverage
- Coverage: 94.5% (min 80%) ✓
- Missing coverage: The `IOException` defensive arm at Program.cs line 185 (catches permissions errors, not file-not-found) is not covered; this is acceptable as a defensive-programming guard.

## Summary

The implementation is correct and well-structured: the stateful Session-based batch model, `EvaluateJson`, central `ExitCodeFor`, JSON single-envelope path, and help/CHANGELOG updates all match the plan and spec. One Low-severity finding: `CombineForJson` has an unintended side-effect on its `StringBuilder` parameter in the non-null trailing branch. The fix is a one-liner (`accumulated.ToString() + '\n' + trailing`). Under the all-or-nothing rule this is a FAIL; no other substantive issues were found.
