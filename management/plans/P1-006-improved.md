# Improvement Report: P1-006

**Task:** if/then/else conditional expressions (with minimal true/false literals)
**Date:** 2026-06-15
**Review:** management/reviews/P1-006-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `true % 3` raised `Error[runtime]` instead of `Error[type]` because the non-zero modulo branch passed `left` directly to `Modulo()` which used bare `ToDecimal()` (throwing `InvalidOperationException`). | Added explicit `ToDecimalOperand(left, node.OperatorSpan)` and `ToDecimalOperand(right, node.OperatorSpan)` validation before the `Modulo()` dispatch in `EvaluateBinary`, mirroring the existing `Power` path. | ✓ tests pass |
| 2 | Low | `Eval_ArithmeticOnBoolean_ThrowsType` did not cover the modulo operator (`true % 3`). | Added `[InlineData("true % 3")]` to the theory in `EvaluatorTests.cs`. The test was written first (RED) before the fix was applied (GREEN). | ✓ tests pass |
| 3 | Low | `Cli_IfNonBooleanCondition_WritesStderrExit3` lacked a span assertion; other error integration tests assert `at col N`. | Added `Assert.Contains("at col", result.Stderr)` to `Cli_IfNonBooleanCondition_WritesStderrExit3` in `CliTests.cs`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (267 tests: 188 core + 35 golden + 44 integration) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 95.5% (line-rate) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| e7fbf50 | fix(evaluator): validate boolean left operand in non-zero modulo path | #1, #2, #3 |

## Summary
3/3 findings resolved. 0 deferred.
