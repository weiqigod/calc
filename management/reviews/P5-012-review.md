# Code Review: P5-012

**Task:** Raise a graceful error before deep argument-position recursion overflows the stack
**Reviewer:** AI
**Date:** 2026-07-03
**Branch:** feature/P5-012-argument-recursion-guard

## Verdict: PASS

## Findings

None.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | New failure raised as `CalcError` with `ErrorKind.RecursionLimit`, a real `SourceSpan` (`calleeSpan`), and a `Hint`. Message states WHERE the limit was hit and references spec §17. Confirmed (by tracing `WithCallSite`/try-catch nesting) that the hard-limit throw is deliberately raised outside the inner body `try/catch`, so it is never stamped with a spurious call frame — matches the existing "argument errors belong to the caller" invariant and the plan's stated design. |
| Input Validation | PASS | Deeply nested argument-position input (1500+ levels) now fails fast with a modelled error instead of crashing; moderate nesting (200), the 500–1000 warn band (700 argument-position and 700 return-position), and the existing P5-011 return-position tests (100/550/600) are all covered and pass. |
| Naming | PASS | `MaxRecursionDepth` const, `ErrorKind.RecursionLimit` — no stuttering, PascalCase/camelCase conventions followed. New `ErrorKind` member has an XML doc comment consistent with every other member in the enum. Test method names follow `Method_Scenario_Expected` / existing `Cli_`/`Golden_` prefixes used elsewhere in the suite. |
| Code Organization | PASS | Change confined to `Calc.Core` (`Evaluator.cs`, `ErrorKind.cs`); no I/O introduced. `ErrorFormatter.KindToken`'s existing auto-kebab-case scan requires no change and was verified to correctly render `RecursionLimit` → `recursion-limit`. `Program.cs`'s `ExitCodeFor` correctly routes the new kind through its `_ => 3` default (verified exit code 3 both via unit test and by running the real binary). The `RunWithLargeStack` test helper is duplicated (not shared via `Calc.TestSupport`) across `RecursionLimitTests.cs` and `RecursionLimitGoldenTests.cs`, but `Calc.TestSupport` is not referenced by either `Calc.Core.Tests` or `Calc.Golden.Tests` today (only `Calc.IO.Tests`/`Calc.Repl.Tests` do), so sharing it would require adding a new cross-project reference for a 13-line helper — the duplication is small, self-contained, and consistent with this repo's existing precedent (`PerformanceWarningGoldenTests.cs`). Not flagged as a finding. |
| Correctness | PASS | Traced the `_callDepth` increment/decrement balance across all paths, including the new early-throw: increment happens once per `ApplyUserFunction` frame before any additional work, the hard-limit check and throw sit inside the same `try` whose `finally` decrements, so the counter unwinds back to 0 even on the error path (confirmed by the existing `Eval_DepthCounterResetsAcrossEvaluations`-style reset points and by the passing `Eval_ArgumentNesting_Over500Under1000_WarnsButNoError`/`Eval_ModerateArgumentNesting_NoWarningNoError` tests, which would fail on a leaked counter). Off-by-one is correct: depth 1000 succeeds, 1001 fails, matching spec §17's "maximum recursion depth: 1,000 calls." P5-011's threshold, message wording, and `_stackWarned` latch are byte-for-byte unchanged (diff shows no edits to those lines' text). Verified end-to-end against the real built binary: 1500-level argument nesting now exits 3 with `Error[recursion-limit] ... hint: ...` instead of crashing; a trivial `f 5` call is unaffected. |
| Test Quality | PASS | All 4 task `behaviors` have a directly corresponding test in `RecursionLimitTests.cs` (argument-position hard limit + no-crash; the 500–1000 warn band, the sharpest discriminator per the plan; moderate-nesting no-op; return-position-chain regression baseline). A golden test locks the rendered `Error[recursion-limit]` text. A CLI integration test launches the real binary and asserts exit code 3 (not 134) and the absence of "Stack overflow" text. The existing P5-011 tests (`Eval_DeepCallChain_Over500_EmitsStackWarningOnce`, `Eval_ShallowCallChain_Under500_NoStackWarning`, `Eval_DeepChain_StillReturnsResult`, `Eval_DepthCounterResetsAcrossEvaluations`) are confirmed untouched in the diff and still pass. |

## Test Coverage
- Coverage: 94.5% (min 80%)
- Missing coverage: none introduced by this change. Two pre-existing, explicitly-scoped-out gaps are documented (not silently hidden) in the plan's Risks section: (1) the recursive-descent parser has its own independent stack limit (~3,000 levels) unrelated to this task's evaluator-side fix; (2) builtin-argument nesting (`sqrt(sqrt(...))`) and higher-order-function callback dispatch (`ApplyCallable`/`ApplyCallable2`, used by `map`/`reduce`/`filter`/`sortBy`) do not route through `ApplyUserFunction` and so do not touch `_callDepth` — verified by reading both methods, which inline their own body-evaluation logic rather than delegating. Both gaps are pre-existing (not introduced by this diff) and out of the task's stated `scope` (`ApplyUserFunction`/`_callDepth` only).

## Summary
The implementation matches the plan precisely: `_callDepth` now increments before argument evaluation (closing the argument-position gap that let the real .NET stack overflow uncatchably), and a new hard cap raises a modelled `CalcError(ErrorKind.RecursionLimit)` at the spec §17 limit of 1,000 calls. All behaviors from the task YAML are covered by targeted unit tests, a golden test, and a CLI integration test; the P5-011 advisory-warning behavior is verified unchanged both by diff inspection and by the existing test suite passing unmodified. Manual verification against the real binary confirms the observable contract (exit 3, `Error[recursion-limit]`, no crash) and that ordinary function calls are unaffected. `./scripts/ci-local.sh` is fully green (build, 3658 tests, 94.5% coverage, format, smoke).
