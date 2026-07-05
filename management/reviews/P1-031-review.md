# Code Review: P1-031

**Task:** Fix REPL multiline body continuation corrupting input when a call follows without a blank line
**Reviewer:** AI
**Date:** 2026-07-05
**Branch:** feature/P1-031-repl-multiline-continuation-fix

## Verdict: PASS

## Findings

None.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | No new error paths introduced. Existing `CalcError`/`ErrorFormatter` usage untouched. Fix removes a spurious `Error[unknown-unit]` misclassification by preserving structural newlines rather than adding new error-handling code. |
| Input Validation | PASS | Edge cases (EOF mid-body, blank-line submit, single-line let, pure expression continuation, spec-shaped multi-`let` body) are all covered by tests and traced by hand in the plan; verified independently against the classifier (`InputCompleteness.Classify`). |
| Naming | PASS | New local `sawBody` (camelCase), consistent with existing `hadExpressionContinuation`. No public API added; no stuttering. |
| Code Organization | PASS | Change confined to a private method (`ReadUnit`) and a private helper (`NormaliseIfNeeded`) in `src/Calc.Repl/ReplEngine.cs`. `Calc.Core` untouched (zero-I/O boundary preserved); dependency flow `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core` unaffected. |
| Correctness | PASS | Traced the fix by hand against all 4 required behaviors plus the regression guard (pure `2 +\n3` still flattens). Verified via `dotnet test` (all 3844 tests green) and by manually reproducing the observable pre-fix (`Error[unknown-unit]`, confirmed on `main` via a throwaway worktree) and post-fix (`7`). The one documented "known accepted limitation" (body + trailing operator continuation in the same buffer) was manually probed: pre-fix produces `Error[unknown-unit]`, post-fix produces `Error[parse]` — still broken both ways, confirmed not a regression, consistent with the plan's stated (if imprecisely worded) conclusion. Not one of the task's required behaviors; correctly left unfixed. |
| Test Quality | PASS | All 4 required behaviors + 1 regression guard covered at `ReplEngineTests` (unit) level; a pinning test added at `InputCompleteness` (classifier) level; the task's DoD-mandated end-to-end integration test added at `CliTests` (real binary) level; a smoke-test line added for the exact observable. Assertions are specific enough given the file's established convention (`Assert.Contains`/`Assert.Equal` on exit code + result substring), matching pre-existing test style in the same file. |

## Test Coverage
- Overall line coverage: 94.6% (min 80%)
- New code path (`sawBody` / `hadExpressionContinuation && !sawBody` at both return sites) is exercised by 8 new tests across 3 test projects (`ReplEngineTests` x5, `InputCompletenessTests` x1, `CliTests` x2) plus 1 new smoke-test line.
- No missing coverage identified for the change itself.

## Spec / Task Compliance
- Behavior 1 (no blank line) — `Run_MultilineBodyThenCallNoBlankLine_EvaluatesCallResult`, `Cli_Repl_MultilineBodyThenCallNoBlankLine_Prints7_Exit0`. Matches task observable verbatim.
- Behavior 2 (blank-line workaround unaffected) — `Run_MultilineBodyThenCallWithBlankLine_StillWorks`. Confirmed by trace that this path never reaches the changed code (`ContinueBody` blank-line branch returns before `NormaliseIfNeeded`).
- Behavior 3 (spec §9 example verbatim) — deviated: parameter `load` renamed to `appliedLoad` because `load` is a reserved keyword (added by unrelated, earlier task P1-021 for the CSV/JSON `load` statement; confirmed present in `src/Calc.Core/Parsing/ReservedWords.cs` line 21). This is a pre-existing defect in the spec's own example text, correctly identified as out of scope for this task's `scope:` field (confined to `ReplEngine.cs`), and documented in the plan's "Deviations" section. Per pipeline instructions, not treated as a review finding.
- Behavior 4 (single-line let + call unaffected) — `Run_SingleLineLetThenCallNoBlankLine_BothEvaluateCorrectly`.
- DoD "REPL integration test scripts the exact spec §9 multi-line example end to end" — satisfied structurally (header + 2 local lets + return expression, EOF-terminated, matching indentation depth) via `Cli_Repl_SpecSection9BeamStressExample_NoError_Exit0`; lexically uses the renamed parameter for the reason above.

## Summary
A small, well-targeted fix: a single sticky `sawBody` boolean added to `ReplEngine.ReadUnit`, dominating the pre-existing `hadExpressionContinuation` flag at both return sites (`hadExpressionContinuation && !sawBody`). The root-cause trace in the plan checks out against the actual classifier behavior and against manual reproduction on `main` vs. this branch. The fix is minimal, confined to `Calc.Repl`, does not touch `Calc.Core`, and is backed by tests at three levels (unit, classifier-pinning, real-binary integration) plus a smoke-test line, all green. `./scripts/ci-local.sh` passes end to end (build 0 warnings, 3837 tests + 632 integration tests all green, 94.6% coverage, format clean, smoke clean). No findings.
