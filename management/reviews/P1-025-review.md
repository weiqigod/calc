# Code Review: P1-025

**Task:** REPL :type and :info inspection commands
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-025-repl-type-info-commands

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.Core.Tests/SessionTests.cs` | 264–273 | `TypeOf_DoesNotMutateSession_BindingsUnchanged` test does not exercise the binding-shaped-input path it claims to cover. The comment says "y must never be bound (binding-shaped arg)" but the actual call is `TypeOf("x + 1")` — not a binding. `y` is trivially undefined because it was never referenced at all. The test does not prove that `:type let y = 99` leaves `y` unbound. | Replace the body with: (1) call `s.TypeOf("let y = 99")` to exercise the binding-only path, then assert `y` is undefined; (2) additionally assert `ans` is not modified by calling `TypeOf("5 + 3")` then checking `Evaluate("ans")` returns `ErrorKind.Undefined`. |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/SessionTests.cs` | 275–283 | `TypeOf_DoesNotMutateSession_UndoStackUnchanged` only checks the undo stack but not `ans`. A complete non-mutation assertion must also verify that evaluating a value expression via `TypeOf` does not set `ans`. | Add: `s.Evaluate("10"); s.TypeOf("5 + 3"); Assert.Equal("10", s.Evaluate("ans").Output);` — or integrate into finding #1's revised test. |
| 3 | Medium | Test Quality | `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | — | Empty-argument paths for `:type` (`:type` with no arg → `Error[usage]`) and `:info` (`:info` with no arg → `Error[usage]`) are implemented but have no test coverage. The plan documents these as behaviors ("empty argument → non-fatal usage message"). | Add `Dispatch_Type_NoArg_ReturnsUsageError` and `Dispatch_Info_NoArg_ReturnsUsageError` tests asserting `outcome.Error` contains `Error[usage]` and `outcome.Exit` is false. |
| 4 | Low | Naming | `src/Calc.Core/Evaluation/Session.cs` | 281 | `TypeResult.TypeName` (the string property on the result record) shares its name with the `TypeName` static class in `Calc.Core.Types`. In any scope that imports `Calc.Core.Types` and holds a `TypeResult`, the property name shadows the class name, which can confuse readers even though the compiler handles it correctly (the build and tests prove there is no ambiguity at present). | Rename the `TypeResult` property to `TypeNameString` or `Name` (e.g. `public sealed record TypeResult(string? Name, CalcError? Error)`) and update all callers. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with the right `ErrorKind`. Empty-arg and binding-only paths in `TypeOf` return a `CalcError` rather than throwing. `BuiltinFunctions.TryGetInfo` uses the null-forgiving `!` with a correct inline justification. |
| Input Validation | PASS | `TypeOf` guards whitespace-only input, binding-only fragments, and undefined names. `Info` guards empty arg. All produce non-fatal `CommandOutcome.Fail` or `TypeResult` with Error. |
| Naming | PASS* | All public symbols follow .NET conventions. Minor concern: `TypeResult.TypeName` property name shadows the `TypeName` static class (finding #4). |
| Code Organization | PASS | `Calc.Core` boundary respected — `TypeName`, `TypeResult`, and `BuiltinInfo` live in Core with zero I/O. REPL-layer `ReplCommands` only references Core types. Dependency flow is correct. |
| Correctness | PASS | Non-mutation guarantee in `Session.TypeOf` is correct: `_environment` and `_undo` are never written. The function-value short-circuit correctly detects bare identifiers resolving to `FunctionValue`. `TypeName.Of` covers all 7 current `CalcValue` variants with no `default` arm (future unhandled variant triggers `InvalidOperationException` at the catch-programmer-bug level, not a user error). |
| Test Quality | FAIL | Findings #1, #2, #3 above: the binding-shaped-input mutation test is vacuous, `ans`-non-mutation is untested, and empty-argument paths for `:type`/`:info` have no tests. |

## Test Coverage
- Coverage: 94.4% (exceeds 80% minimum)
- Missing coverage: the `TypeOf` whitespace-only early-return path (`string.IsNullOrWhiteSpace(expression)`) and the binding-only-fragment path (`values.Length == 0`) are not directly exercised by any unit test. The `ReplCommands.TypeOf` and `Info` empty-arg branches are untested.

## Summary

The implementation is architecturally sound: non-mutation is correctly implemented by discarding the evaluator's returned environment rather than committing it, all new public APIs are well-documented, the module boundary is respected, and all 7 task behaviors are covered at the integration level. The code ships all behaviors correctly. The three failing areas are test-quality issues: two mutation tests that don't fully verify what they claim (findings #1 and #2), and missing tests for the empty-argument sad paths (finding #3). These must be fixed before marking the task done per the all-or-nothing rule.
