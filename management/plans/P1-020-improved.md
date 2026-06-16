# Improvement Report: P1-020

**Task:** Multi-line function bodies with local bindings and conditionals
**Date:** 2026-06-16
**Review:** management/reviews/P1-020-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | `Peek(int offset)` dead code in `Parser.cs` (0% coverage, superseded by `NextNonNewlineIsIndent`) | Deleted the `Peek(int offset)` private method entirely | ✓ tests pass |
| 2 | Medium | `EvaluateStatement` duplicated inline `ans` guards instead of calling the shared `GuardName` helper (DRY violation, plan intent not completed) | Replaced both inline guard blocks with `GuardName(def.Name, def.Span)` and `GuardName(binding.Name, binding.Span)` | ✓ tests pass |
| 3 | Low | No test for top-level `FunctionDefinition` named `ans` (lines 67–72 of `EvaluateStatement` uncovered) | Added `EvaluateProgram_FunctionDefNamedAns_ThrowsReservedWord` | ✓ tests pass |
| 4 | Low | No test for nested `FunctionDefinition` named `ans` in a body (FunctionDefinition arm of `EvaluateBodyStatement` not tested via `GuardName`) | Added `EvaluateProgram_NestedFunctionDefAns_ThrowsReservedWord` | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (535 passed, 0 failed) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 95.4% (Calc.Core line-rate) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 5ec2e51 | fix(core): resolve P1-020 review findings | #1, #2, #3, #4 |

## Summary

4/4 findings resolved. 0 deferred.
