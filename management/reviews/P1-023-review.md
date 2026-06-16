# Code Review: P1-023

**Task:** REPL multiline continuation for incomplete input
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-023-repl-multiline-continuation

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Naming / Standards | `src/Calc.Repl/ReplEngine.cs` | 61 | `forEval!` null-forgiving operator used without a one-line justification comment. CLAUDE.md explicitly requires: "do not silence with `!` (null-forgiving) without a one-line justification." The invariant (when `raw != null && raw.Length > 0`, `forEval` is guaranteed non-null) is not documented at the call site. | Add a brief inline comment, e.g. `// forEval is non-null whenever raw is non-null and non-empty (see ReadUnit contract)` |
| 2 | Medium | Test Quality | `tests/Calc.Repl.Tests/ReplEngineTests.cs` | 125 | `Run_IfWithoutElse_ContinuesThenEvaluates` asserts `Assert.Contains("1", output)`. The REPL prompt itself (`calc(rad, p=12)>`) contains the character `"1"`, so this assertion is trivially true even if the evaluator never printed a result. The test could pass when the behavior is broken. | Strengthen the assertion — e.g. `Assert.Contains("\n1\n", output)` (checks a result line, not just any occurrence of "1") or strip prompt prefixes before asserting. |
| 3 | Low | Task Management | `management/tasks/P1-023.yaml` | 4 | `status: backlog` in the task YAML, while `management/backlog.yaml` correctly shows `status: review`. These should stay in sync. | Update `management/tasks/P1-023.yaml` to `status: review` (or `in_progress`). |
| 4 | Low | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | 626–631 | `Cli_Help_DocumentsMultilineContinuation` only asserts `Contains("....>")`. The DoD item "REPL help text documents continuation and cancel behavior" is not fully verified — the test does not confirm the word "cancel" appears in help output (even though it is present in the actual help text). | Add `Assert.Contains("cancel", result.Stdout)` to the test. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `InputCompleteness.Classify` correctly catches `CalcError` from the lexer and returns `Complete` (submit + let evaluator report). No bare exceptions for expected failures. Module boundary (`Calc.Core` zero-I/O) preserved. |
| Input Validation | PASS | Empty buffer handled explicitly (returns `Complete`). `null` from `ReadLine()` handled (EOF path). Blank line at main prompt returns empty (ignored). Blank mid-continuation dispatches on `lastVerdict`. `depth > 0` guards against extra-close-paren infinite loops. |
| Naming | PASS (with caveat) | `PascalCase` types/members, `camelCase` locals/params, no private fields added. `ContinuationPrompt`, `ReadUnit`, `NormaliseIfNeeded` are well-named. One null-forgiving `!` lacks a justification comment (Finding #1). |
| Code Organization | PASS | `Calc.Core` (`InputCompleteness`, `Completeness`) has zero I/O. `Calc.Repl` does all reading. Dependency flow respected. `ReadUnit` is a focused private method. No unused usings or members. |
| Correctness | PASS | `decimal`-based evaluation path unchanged. `ContinueBody` blank-line submit vs. `ContinueExpression` blank-line cancel distinction is correctly implemented. Bracket depth tracks only positive depths to avoid perpetual continuation on `2 ) 3`. Newlines normalized to spaces only for expression continuations (not body continuations). EOF mid-continuation submits the partial buffer. Backslash stripping correctly bypasses the completeness check. |
| Test Quality | FAIL | Two medium/low issues: (1) one assertion is trivially satisfiable via prompt text (Finding #2); (2) behaviors 3 (if-without-else), 4 (trailing operator), 5 (backslash continuation), and 6 (blank-line cancel) have unit-level coverage but no integration-level verification against the real binary. The help text integration test does not verify the "cancel" documentation word (Finding #4). |

## Test Coverage
- Coverage: 94.2% overall (Calc.Core: 94.2% line, 88.4% branch)
- `InputCompleteness`: 86.4% line, 85% branch (above 80% threshold)
- All 899 tests pass (596 unit, 171 integration, 113 golden, 19 REPL)
- Missing coverage: behaviors 3–6 have no integration-test counterpart in `CliTests.cs`; the help test does not assert `cancel` keyword

## Summary

The implementation is architecturally sound: `InputCompleteness` is a pure, I/O-free classifier in `Calc.Core`; `ReplEngine.ReadUnit` correctly accumulates lines and dispatches blank-line semantics by `Completeness` verdict; module boundaries are respected. The main issues are a missing null-forgiving justification comment (a hard-rule from CLAUDE.md), a weak test assertion that is trivially satisfied by the prompt string, and two minor low-severity test/management gaps. These must be addressed before `/verify`.
