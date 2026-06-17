# Improvement Report: P3-002

**Task:** Vector elementwise arithmetic and scalar broadcasting
**Date:** 2026-06-17
**Review:** management/reviews/P3-002-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | No FsCheck property test for vector addition commutativity (inconsistent with P3-001 which added a property test for vector indexing) | Added `VectorAddition_IsCommutative` `[Property]` test in `EvaluatorTests.cs` using `FsCheck.NonEmptyArray<int>` for two arrays truncated to common length, comparing `[a] + [b] == [b] + [a]` via `Interpreter.Run` string comparison | ✓ tests pass (FsCheck ran 100 cases) |
| 2 | Low | Missing integration test for behavior 7: `[1,2,3] + 5` (vector + bare scalar); covered by unit test and golden TSV but not by the real-binary integration test | Added `[InlineData("[1,2,3] + 5", "[6, 7, 8]")]` to the existing `Cli_VectorArithmetic_PrintsResultExit0` theory in `CliTests.cs` | ✓ tests pass |
| 3 | Low | Comment at `Evaluator.cs` lines 1106–1107 said "provably safe / broadcast the scalar" but did not acknowledge the non-vector side may be any non-vector `CalcValue`, not necessarily a scalar type | Revised comment to accurately state: cast is safe because exactly one side is `VectorValue`; other operand may be any non-vector `CalcValue`; non-numeric types raise a type error inside `ApplyScalarBinary` | ✓ build clean, no behavior change |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2071 total: 1458 core, 317 integration, 214 golden, 73 repl, 9 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core) | 94.75% line, 87.09% branch |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 5e2075d | fix(evaluator): clarify broadcast cast comment in EvaluateVectorBinary | #3 |
| f7689ef | test(cli): add integration test for vector + bare scalar broadcast | #2 |
| 84cd629 | test(evaluator): add FsCheck property test for vector addition commutativity | #1 |

## Summary
3/3 findings resolved. 0 deferred.
