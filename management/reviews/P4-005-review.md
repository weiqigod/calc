# Code Review: P4-005

**Task:** CLI -f for .csv/.tsv/.json data files + shared-scope multi-file batch
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-005-cli-data-file-batch

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Low | Task Management | `management/tasks/P4-005.yaml` | 3 | `status: in_progress` but `management/backlog.yaml` shows `status: review` for P4-005. The improvement commit `7bfadb9` set the task YAML from `backlog` to `in_progress` (commit message: "update task status backlog → in_progress"), but the prior `2972922` commit had already advanced `backlog.yaml` to `review`. The task YAML is now one state behind and inconsistent with `backlog.yaml`. | Set `status: review` in `management/tasks/P4-005.yaml` to match `backlog.yaml` and the current workflow position. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` used correctly throughout. `FileNotFound` special-cased (no-colon form) intentionally to match spec observable; documented with an inline comment. IO error kinds map to exit 4 via central `ExitCodeFor`. No swallowed errors. |
| Input Validation | PASS | Null/empty guards in `Session.EvaluateJson`, `RunSessionText`, `TrailingSource`. `ScriptLoader` validates extension and file existence before reading. |
| Naming | PASS | PascalCase types/members, camelCase locals, `_camelCase` private fields. No stutter. XML doc on all new public members (`EvaluateJson`). |
| Code Organization | PASS | `Calc.Core` has zero I/O dependencies; data-file I/O stays in `Calc.IO`/`Calc.Cli`. Dependency flow one-way. `CombineForJson` side-effect fixed in prior iteration. |
| Correctness | PASS | Session model correct: bindings commit only on success; JSON mode accumulates `.calc` texts and evaluates once for single-envelope; data files merge bindings before the trailing expression; fail-fast ordering maintained. `EvaluateProgramItems` env-seeded overload used correctly in `EvaluateJson`. |
| Test Quality | PASS | All 6 behaviors from YAML covered by integration tests. Both observables exercised via the real binary. Golden tests cover spec §14 multi-file shared-scope contract. `EvaluateJson` unit tests cover bare expression, prior bindings, parse error capture, empty input, let binding silent/visible, function skipped. Regression tests confirm -e-only path is byte-identical after the session-model migration. |

## Test Coverage
- Coverage: 94.5% (min 80%) ✓
- Missing coverage: The `IOException` defensive arm at `Program.cs` line 185 (catches permissions errors, not file-not-found) is not covered; acceptable as a defensive-programming guard.

## Summary

The implementation is correct and complete: the stateful Session-based batch model, `Session.EvaluateJson`, central `ExitCodeFor`, JSON single-envelope path, help and CHANGELOG updates all match the plan and spec. The `CombineForJson` side-effect and file-not-found message format issues from iterations 1–2 are confirmed resolved. One remaining Low-severity finding: `management/tasks/P4-005.yaml` shows `status: in_progress` while `management/backlog.yaml` correctly shows `status: review` — the improvement commit inadvertently advanced the task YAML to `in_progress` rather than `review`. Under the all-or-nothing rule this is a FAIL; the fix is a one-line change to the task YAML.
