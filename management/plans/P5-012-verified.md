# Verification Report: P5-012

**Task:** Raise a graceful error before deep argument-position recursion overflows the stack
**Verified by:** AI
**Date:** 2026-07-03
**Branch:** feature/P5-012-argument-recursion-guard
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet build` | PASS | 0 Warning(s), 0 Error(s) |
| `dotnet test` | PASS | 3658 tests total (176 + 431 + 2258 + 187 + 606), 0 failed |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 21/21 smoke checks pass |
| Coverage | 94.5% | Meets >= 80% threshold |
| `scripts/validate-tasks.py` | PASS | 105 file(s) valid |
| `scripts/reconcile-backlog.sh` | PASS | 105 task(s) consistent, 0 warnings |
| `scripts/gen-golden.py --check` | PASS | fresh — 326 golden examples |

Full `./scripts/ci-local.sh` run: `=== ci-local: PASS ===`.

## Observable Output

Ran the task's observable scenario directly (2000-level nested `f (f (f (...(0)...)))`):

```
$ SRC="$(python3 -c "print('let f x = x\n' + 'f ('*2000 + '0' + ')'*2000)")"
$ dotnet run --project src/Calc.Cli -- -e "$SRC"; echo "exit=$?"
Error[recursion-limit] at line 2, col 3001: recursion depth exceeded 1000 levels (spec §17 hard limit)
  f (f (f (f (f (f (...  [source line + caret, truncated]
  hint: the call chain is too deep to evaluate; check for unbounded or excessively nested calls
exit=3
```

Expected: a `CalcError` printed and exit code 3, not a process crash (`Stack overflow.`, exit 134).
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | Deeply nested argument-position expression (2000+ levels) raises `CalcError` for exceeding max recursion depth, not `StackOverflowException` | `Eval_DeepArgumentNesting_RaisesRecursionLimit_NotStackOverflow`, `Golden_DeepArgumentRecursion_RaisesRecursionLimit_NotCrash`, `Cli_DeepArgumentRecursion_ExitsRecursionLimit_NotStackOverflow` | PASS |
| 2 | Existing return-position recursion warning (700-deep chain) unchanged | `Eval_ReturnPositionChain_700Deep_WarnsAndReturns`, plus unmodified P5-011 tests (`Eval_DeepCallChain_Over500_EmitsStackWarningOnce`, `Eval_DeepChain_StillReturnsResult`) | PASS |
| 3 | Moderately nested expression under the limit: no warning/error, normal evaluation | `Eval_ModerateArgumentNesting_NoWarningNoError`, plus unmodified `Eval_ShallowCallChain_Under500_NoStackWarning` | PASS |
| 4 | Depth tracked BEFORE recursing into argument evaluation (root cause fix) | `Eval_ArgumentNesting_Over500Under1000_WarnsButNoError` (sharpest discriminator — fails pre-fix, passes post-fix) | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | targeted `dotnet test --filter` runs, all green (5 `RecursionLimitTests` in Core, 4 regression tests, 1 golden, 1 integration) | PASS |
| 2 | Observable output works as specified | manual run above: exit 3, `Error[recursion-limit]`, no crash | PASS |
| 3 | Test coverage >= 80% | ci-local.sh reports 94.5% | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` — 0 Warning(s), 0 Error(s) | PASS |
| 5 | Golden test added for the hard recursion-depth limit producing a CalcError, not a crash | `tests/Calc.Golden.Tests/RecursionLimitGoldenTests.cs` — `Golden_DeepArgumentRecursion_RaisesRecursionLimit_NotCrash`, passes | PASS |
| 6 | Integration test exercises the real binary and asserts exit code 3, not 134 | `tests/Calc.Integration.Tests/CliTests.cs` — `Cli_DeepArgumentRecursion_ExitsRecursionLimit_NotStackOverflow`, passes | PASS |
| 7 | Existing P5-011 recursion-warning tests continue to pass unmodified | Diff confirms `EvaluatorTests.cs` untouched; targeted re-run of all 4 P5-011 tests green | PASS |

## Code Review

Existing `management/reviews/P5-012-review.md` verdict: **PASS**, no findings.

Spot-check performed (Branch A):
1. Error site — `src/Calc.Core/Evaluation/Evaluator.cs` `ApplyUserFunction`: the hard-limit throw raises `new CalcError(ErrorKind.RecursionLimit, calleeSpan, "...", hint: "...")` — confirmed a real `CalcError` (not a bare exception) with the correct `ErrorKind`, a real `SourceSpan`, and a non-null `Hint`.
2. Public symbol — `ErrorKind.RecursionLimit` in `src/Calc.Core/Errors/ErrorKind.cs`: has a full `///` XML doc comment describing the spec §17 limit, rendering token, and CLI exit-code mapping, consistent with every other enum member.
3. Test — `Eval_ArgumentNesting_Over500Under1000_WarnsButNoError`: reviewed and confirmed it exercises the actual root-cause fix (depth tracked before argument evaluation) rather than merely asserting "no exception" — it asserts the P5-011 warning now fires for a shape that was previously silently untracked.

Spot-check clean; Branch A review trusted.

| Check | Status |
|-------|--------|
| Error handling (`CalcError` + `ErrorKind` + `Hint`) | PASS |
| No bare exceptions / no swallowed errors | PASS |
| Value types immutable | PASS (no new mutable state; existing `_callDepth` field unchanged in kind) |
| `Calc.Core` has no I/O dependency | PASS (change confined to `Calc.Core`) |
| Naming conventions, no stuttering, XML docs | PASS |
| `decimal` used, not `double` | PASS (no numeric-type changes in this diff) |
| Table tests / golden test / integration test present | PASS |

## Commits

| Hash | Message |
|------|---------|
| 197b775 | docs(plan): add implementation plan for P5-012 |
| 079c53a | chore(task): mark P5-012 as planned |
| 99a2811 | chore(task): mark P5-012 as in_progress |
| 0905991 | test(errors): add failing test for ErrorKind.RecursionLimit |
| 427710f | feat(errors): add ErrorKind.RecursionLimit |
| 0b0c200 | test(eval): add failing tests for argument-position recursion guard |
| 043cd5b | feat(eval): track recursion depth before argument evaluation |
| 77c4689 | test(eval): golden test for the hard recursion-depth limit rendering |
| f6ad9ec | test(cli): integration test for recursion-limit exit code |
| e696c26 | docs(changelog): record P5-012 recursion-limit fix |
| 3cc2303 | chore(task): mark P5-012 as review |
| 50c6e6a | docs(review): add passing review for P5-012 |

All commits reference `Refs: P5-012`. TDD RED→GREEN pattern visible (`test(errors)` before `feat(errors)`; `test(eval)` before `feat(eval)`).

## Files Changed

| File | Action | Lines +/- |
|------|--------|-----------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modified | +9/-0 |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified | +85/-31 |
| `tests/Calc.Core.Tests/RecursionLimitTests.cs` | created | +83 |
| `tests/Calc.Golden.Tests/RecursionLimitGoldenTests.cs` | created | +39 |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | +20 |
| `CHANGELOG.md` | modified | +1 |
| `management/plans/P5-012-plan.md` | created | +635 |
| `management/reviews/P5-012-review.md` | created | +30 |
| `management/tasks/P5-012.yaml` | modified | +4/-2 |
| `management/backlog.yaml` | modified | +4/-2 |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
