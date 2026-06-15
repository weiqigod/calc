# Code Review: P1-007

**Task:** Comparison and equality operators (== != < <= > >=)
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-007-comparison-equality-operators

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | No test for boolean inequality (`true != false` → `true`). The `Ne` branch for two `BooleanValue`s in `EvaluateRelational` is never directly exercised. `Eval_BooleanEquality_ComparesByValue` only exercises the `Eq` path; no corresponding `Eval_BooleanInequality_ComparesByValue` exists. | Add `[InlineData("true != false", true)]` (or a dedicated `[Fact]`) to the evaluator tests to verify the `Ne` boolean branch. |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/` | — | No property test for comparison operator identities. CLAUDE.md requires property tests "where an identity holds (commutativity, round-trip conversion)". `==` is commutative (`a == b ⟺ b == a`) and reflexive (`a == a` is always `true` for numeric values). The project already has FsCheck tests for arithmetic in `ArithmeticIdentityTests.cs`, but no analogous tests were added for relational operators. | Add a `[Property]` test (e.g. `Equality_IsCommutative(int a, int b)`) alongside the existing arithmetic identity tests. |
| 3 | Low | Naming / Docs | `src/Calc.Core/Ast/BinaryOperator.cs` | 3 | Enum-level XML doc summary says "The binary **arithmetic** operators supported in this slice." The enum now includes six relational operators, making the description factually incorrect. | Change to "The binary operators supported by the evaluator: arithmetic (`+ - * / ^ %`) and relational (`== != < <= > >=`)." (remove the stale "arithmetic" qualifier and drop "in this slice" which is no longer meaningful). |
| 4 | Low | Naming / Docs | `src/Calc.Core/Evaluation/Evaluator.cs` | 10–12 | Class-level XML doc summary says "integer operands stay integer-typed for `+ - *` (falling back to a decimal scalar on overflow); division always yields a `ScalarValue`." This is correct but omits the new relational path, which now produces `BooleanValue`. | Extend the summary to note that relational operators (`== != < <= > >=`) produce `BooleanValue`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with the correct `ErrorKind` (Type, Parse). Hints are present and describe WHERE/WHY. No swallowed exceptions. Impossible-state paths use `InvalidOperationException`. |
| Input Validation | PASS | Boolean-vs-number type errors are caught and raised as `CalcError(ErrorKind.Type)`. Comparison chaining produces the documented `Error[type]` at the operator span. No null-reference risks (nullable enabled, types are sealed records). |
| Naming | PASS (with Low findings) | All public symbols follow .NET conventions (`PascalCase` types/members). Individual XML doc comments on each enum member and new methods are present and correct. Two stale type/class-level doc comments are Low-severity findings. |
| Code Organization | PASS | `Calc.Core` has zero I/O dependencies. Dependency flow is respected. `EvaluateRelational` and `ToComparable` are `private static` helpers—correctly scoped. No unused members. Module boundaries intact. |
| Correctness | PASS | `decimal` used for comparison (not `double`). All six relational operators handled in a complete `switch` expression; unhandled arms are unreachable programmer-bug paths guarded by `InvalidOperationException`. Precedence (comparison > equality > conditional) is correctly encoded. Left-associativity is correctly enforced. Chaining type error matches spec §1474. `5 == 5.0` equality-by-value works correctly via `ToComparable`. |
| Test Quality | FAIL | Boolean inequality branch (`Ne` with two booleans) has no direct test. No FsCheck property test for commutativity/reflexivity of `==`, which CLAUDE.md mandates where identities hold. All six behaviors from the task YAML are otherwise covered (including the chaining type error at exit code 3). Golden corpus, integration, unit, and parser tests are all present. |

## Test Coverage
- Coverage: 96.0% (project overall, per `./scripts/ci-local.sh`)
- Missing coverage: The `Ne` branch for two `BooleanValue`s in `EvaluateRelational` (lines 430–434 of `Evaluator.cs`) is the only identified uncovered path introduced by this slice.

## Summary

The implementation is correct and complete: all six task behaviors are implemented and verified end-to-end from the lexer through the integration tests and golden corpus. Error handling and code organization meet project standards. Two test gaps need fixing before the task can be marked done: the boolean-inequality (`true != false`) evaluator path has no direct test, and the project's established FsCheck identity-test discipline is missing for the new comparison operators. Two low-severity stale XML doc comments should also be updated.
