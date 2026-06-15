# Improvement Report: P1-007

**Task:** Comparison and equality operators (== != < <= > >=)
**Date:** 2026-06-16
**Review:** management/reviews/P1-007-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | No test for boolean inequality (`true != false` → `true`). The `Ne` branch for two `BooleanValue`s in `EvaluateRelational` was never directly exercised. | Added `Eval_BooleanInequality_ComparesByValue` (true != false → true) and `Eval_BooleanInequalityFalse_ComparesByValue` (true != true → false) to `EvaluatorTests.cs`. | ✓ tests pass |
| 2 | Medium | No FsCheck property test for commutativity/reflexivity of `==`, required by CLAUDE.md's property-test discipline. | Created `tests/Calc.Core.Tests/RelationalIdentityTests.cs` with 5 `[Property]` tests: commutativity and reflexivity of `==`, commutativity of `!=`, `!=` as the negation of `==`, and anti-symmetry of `<`. Follows the exact pattern of `ArithmeticIdentityTests.cs`. | ✓ tests pass |
| 3 | Low | Stale enum-level XML doc: `BinaryOperator` summary said "binary **arithmetic** operators". | Changed to "The binary operators supported by the evaluator: arithmetic (`+ - * / ^ %`) and relational (`== != < <= > >=`)." | ✓ tests pass |
| 4 | Low | Stale class-level XML doc: `Evaluator` summary omitted the relational path producing `BooleanValue`. | Extended the summary to note that relational operators (`== != < <= > >=`) produce `BooleanValue`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (450 tests total: 300 core, 60 golden, 12 repl, 78 integration) |
| `dotnet format --verify-no-changes` | PASS |
| `./scripts/ci-local.sh` | PASS |
| Coverage | 96.0% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| d9588f2 | fix(core): update stale XML doc comments to include relational operators | #3, #4 |
| 8068339 | test(core): add boolean inequality test and relational property tests | #1, #2 |

## Summary
4/4 findings resolved. 0 deferred.
