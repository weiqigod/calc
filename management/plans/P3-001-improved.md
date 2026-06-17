# Improvement Report: P3-001

**Task:** Vector literals, indexing, display, and empty-vector semantics
**Date:** 2026-06-17
**Review:** management/reviews/P3-001-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | `withUnit` on `VectorValue` silently succeeded with wrong semantics — `withUnit m [1, 2, 3]` produced a unit-stamped vector instead of a Type error. Guard at `Evaluator.cs:233` was missing `VectorValue`. | Added `VectorValue` to the `BooleanValue or StringValue or ComplexValue or NaNValue` or-pattern. Updated adjacent comment. TDD: wrote `Eval_WithUnit_VectorValue_RaisesType` first (RED), then applied the one-token production change (GREEN). | ✓ tests pass |
| 2 | Medium | Missing FsCheck property test for vector indexing round-trip. Plan Step 9 explicitly required it; FsCheck is wired in the project but the test was not added. | Added `VectorIndex_RoundTrips_ToOriginalElement` `[Property]` in `EvaluatorTests.cs`. Uses `FsCheck.NonEmptyArray<int>` generator with modulo-normalized index to stay in bounds. Also added `using FsCheck.Xunit;` and `using System.Linq;` imports. | ✓ tests pass |
| 3 | Low | No test locking the application-then-indexing precedence decision: `f v[0]` should parse as `(f v)[0]` (architectural decision #9 in the plan), with no regression test. | Added `Parse_ApplicationThenIndex_IndexBindsToApplication` in `ParserTests.cs`, asserting the top-level node is `Indexing` whose `Collection` is `FunctionApplication`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (1364 Core + 199 Golden + 300 Integration + 73 Repl + 9 IO = 1945 total) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage | 94%+ (unchanged from pre-improve baseline; no lines removed, only tests added) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| e4edce0 | fix(evaluator): reject VectorValue in withUnit type guard | #1 |
| 83b8c59 | test(evaluator): add FsCheck round-trip property for vector indexing | #2 |
| d80e523 | test(parser): lock application-then-indexing precedence | #3 |

## Summary

3/3 findings resolved. 0 deferred.
