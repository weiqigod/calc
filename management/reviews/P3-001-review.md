# Code Review: P3-001

**Task:** Vector literals, indexing, display, and empty-vector semantics
**Reviewer:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-001-vectors

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness | `src/Calc.Core/Evaluation/Evaluator.cs` | 233 | `withUnit` on `VectorValue` silently succeeds with wrong semantics. The existing type guard (`BooleanValue or StringValue or ComplexValue or NaNValue`) was not updated to include `VectorValue`. Result: `withUnit m [1, 2, 3]` prints `[1, 2, 3] m` (unit attached at the vector level) when the scope says "units on vectors" is deferred and spec §1667 requires per-element distribution (`[1 m, 2 m, 3 m]`). The code comment on line ~216 even says "vectors are deferred to P3" but the guard was never updated. | Add `VectorValue` to the `or` pattern on line 233: `if (value is BooleanValue or StringValue or ComplexValue or NaNValue or VectorValue)`. Add a test `Evaluate_WithUnit_OnVector_RaisesType` and a `Cli_WithUnitOnVector_Exit3` integration test. |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | — | Missing FsCheck property test for vector indexing round-trip. The plan (Step 9) explicitly said: "Add a property test if the suite has FsCheck wiring: for a literal `[a, b, c]` of integers, `[a,b,c][i]` round-trips to the i-th element for valid `i`." FsCheck is wired (`ArithmeticIdentityTests.cs`, `LogicalIdentityTests.cs`) so this condition is satisfied, but the test was not added. | Add a `[Property]` test in `EvaluatorTests.cs` (or a new `VectorIndexingTests.cs`) using FsCheck to verify round-trip: for any `NonEmptyArray<long>` of values and a valid index `i`, `Evaluate($"[{join(vals)}][{i}]")` returns `vals[i]`. |
| 3 | Low | Test Quality | `tests/Calc.Core.Tests/ParserTests.cs` | — | No test verifying the application-indexing precedence when both a function call and postfix indexing appear: `f v[0]` should parse as `(f v)[0]`, not `f (v[0])`. This is the documented architectural decision (plan decision #9) but has no test locking the behavior. | Add `Parse_ApplicationThenIndex_IndexBindsToApplication` asserting that `Parse("f v[0]")` produces an `Indexing` whose `Collection` is a `FunctionApplication`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with correct `ErrorKind` and `Hint` for all error paths. `IndexOutOfBounds` and `Type` errors have clear context messages. The `withUnit` guard miss is classified under Correctness rather than Error Handling since the failure mode is silent acceptance, not a missing `CalcError`. |
| Input Validation | PASS | Empty vector, negative index, float index, very-large index, empty-vector indexing, non-vector indexing all handled correctly. |
| Naming | PASS | All types, members, and locals follow .NET conventions. XML doc comments on all public types and members. No stuttering. |
| Code Organization | PASS | `Calc.Core` has no I/O dependencies. New types in correct namespaces. `ImmutableArray<T>` used throughout. All new records are `sealed`. |
| Correctness | FAIL | `withUnit` accepts `VectorValue` and produces wrong output. All other behaviors (indexing semantics, bounds checking, type checking) are correct per spec. |
| Test Quality | FAIL | Missing FsCheck round-trip property test (plan requirement). Missing application-vs-indexing precedence test. All specified behaviors from the task YAML are covered by at least one test. Golden corpus and integration tests are complete. |

## Test Coverage
- Coverage: 94.2% (well above 80% minimum)
- Missing coverage: `withUnit` rejection of `VectorValue` (no test exists, behavior is wrong)

## Summary

The core implementation of P3-001 is solid: lexer tokens, AST nodes, parser productions, evaluator dispatch, and value formatter are all correct and well-tested. All 8 task-YAML behaviors pass, the golden corpus is fresh, and the integration test suite covers the real binary end-to-end including error exit codes.

Two issues require fixing before this slice ships: the `withUnit` type guard was not updated to reject `VectorValue` (producing wrong output per scope and spec), and the plan's explicit FsCheck round-trip test requirement was skipped. The Low finding (application-vs-indexing precedence test) is a coverage gap for a documented architectural decision.
