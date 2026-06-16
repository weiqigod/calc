# Improvement Report: P1-025

**Task:** REPL :type and :info inspection commands
**Date:** 2026-06-16
**Review:** management/reviews/P1-025-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `TypeOf_DoesNotMutateSession_BindingsUnchanged` was vacuous — called `TypeOf("x + 1")` so `y` was trivially undefined; the binding-shaped-input path was never exercised | Renamed test to `TypeOf_DoesNotMutateSession_BindingShapedArgLeavesNameUnbound`; changed the call to `TypeOf("let y = 99")` then asserts `y` is undefined | ✓ tests pass |
| 2 | Medium | `TypeOf_DoesNotMutateSession_UndoStackUnchanged` did not check `ans` was left unchanged | Added `TypeOf_DoesNotMutateSession_AnsUnchanged`: evaluates `"10"` to set ans, calls `TypeOf("5 + 3")`, asserts `s.Evaluate("ans").Output == "10"` | ✓ tests pass |
| 3 | Medium | No tests for `:type` with no argument and `:info` with no argument (both implemented but untested) | Added `Dispatch_Type_NoArg_ReturnsUsageError` and `Dispatch_Info_NoArg_ReturnsUsageError` in `ReplCommandsTests.cs`, each asserting `Error[usage]` in `outcome.Error`, `outcome.Exit == false`, and `outcome.Output` empty | ✓ tests pass |
| 4 | Low | `TypeResult.TypeName` property name shadowed the `TypeName` static class in `Calc.Core.Types` in scopes importing both | Renamed the record parameter from `TypeName` to `Name` (`public sealed record TypeResult(string? Name, CalcError? Error)`); updated all callers: `ReplCommands.cs` and `SessionTests.cs` | ✓ tests pass, build clean |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (1211 tests, 0 failures) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Core.Tests) | 94.6% (exceeds 80% minimum) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| bfa6b81 | fix(types): rename TypeResult.TypeName → TypeResult.Name | #4 |
| 76f7b21 | test(session): fix vacuous non-mutation tests; add ans-unchanged test | #1, #2 |
| b45db43 | test(repl): add empty-arg coverage for :type and :info commands | #3 |

## Summary

4/4 findings resolved. 0 deferred.
