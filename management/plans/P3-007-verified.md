# Verification Report: P3-007

**Task:** Matrix multiply (*) and elementwise operators (.* ./ .^ .+ .-)
**Verified by:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-007-matrix-multiply-elementwise-operators
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 2255 tests (1585 core, 239 golden, 349 integration, 73 repl, 9 IO), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean (21 scenarios) |
| Coverage | 95.1% | Meets >= 80% threshold |
| Task validation | PASS | 59 files valid |
| Backlog reconciliation | PASS | 59 tasks consistent with git |
| Golden corpus | PASS | 237 golden examples, fresh |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4] * [5,6; 7,8]"
[19, 22; 43, 50]

$ dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4] .* [5,6; 7,8]"
[5, 12; 21, 32]

$ dotnet run --project src/Calc.Cli -- -e "[1,2,3] .^ 2"
[1, 4, 9]

$ dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4] * [5,6,7; 8,9,10]"
[21, 24, 27; 47, 54, 61]

$ dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4] * [1,2,3]"
Error[dimension-mismatch] at col 12: '*' is matrix multiply; a matrix and a vector have incompatible shapes
  hint: use '.*' for elementwise, or reshape the vector into a matrix
(exit code: 3)
```

Expected: all 5 observables match the task YAML specification exactly.
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `[1,2; 3,4] * [5,6; 7,8]` yields `[19, 22; 43, 50]` | `Evaluate_MatrixMul_ReturnsExpected` | PASS |
| 2 | 2×2 * 2×3 product returns 2×3 result `[21, 24, 27; 47, 54, 61]` | `Evaluate_MatrixMul_ReturnsExpected` | PASS |
| 3 | `[1,2; 3,4] .* [5,6; 7,8]` yields `[5, 12; 21, 32]` | `Evaluate_Elementwise_ReturnsExpected` | PASS |
| 4 | `[1,2,3] .^ 2` yields `[1, 4, 9]` | `Evaluate_Elementwise_ReturnsExpected` | PASS |
| 5 | `[1,2; 3,4] .+ [10,20; 30,40]` yields `[11, 22; 33, 44]` | `Evaluate_Elementwise_ReturnsExpected` | PASS |
| 6 | `[1,2; 3,4] * [1,2,3]` raises `CalcError(DimensionMismatch)` | `Evaluate_MatrixMulShapeMismatch_RaisesDimensionMismatch` | PASS |
| 7 | `[1,2; 3,4] .* [1,2,3; 4,5,6]` raises `CalcError(DimensionMismatch)` | `Evaluate_ElementwiseShapeMismatch_RaisesDimensionMismatch` | PASS |
| 8 | `[1,2,3] .* [4,5,6]` yields `[4, 10, 18]` (dotted ops on vectors) | `Evaluate_Elementwise_ReturnsExpected` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test`: 2255 tests, 0 fail | PASS |
| 2 | Observable output works as specified | All 5 observables matched exactly | PASS |
| 3 | Test coverage >= 80% | 95.1% coverage (Calc.Core.Tests) | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build`: 0 Warning(s), 0 Error(s) | PASS |
| 5 | Golden test added for spec §7/§16 matmul and elementwise examples | 6 examples in `docs/golden/examples.md`; 237 golden tests pass | PASS |
| 6 | Integration test exercises real binary (matmul + dotted op + dimension-mismatch + exit code) | 5 integration tests in `CliTests.cs`; exit-3 verified | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS — all user failures raise `CalcError` with correct `ErrorKind`; scalar-scalar dotted-op fixed to raise `Type` instead of leaking `InvalidOperationException` |
| No bare exceptions for user failures | PASS — `InvalidOperationException` reserved for programmer-bug impossible states |
| Value types immutable | PASS — `ImmutableArray.CreateBuilder<T>` throughout; sealed record types unchanged |
| `switch` handles every variant | PASS — `EvaluateElementwise` switch covers all collection/scalar combos with explicit default |
| `decimal` (not `double`) | PASS — arithmetic routes through `IntegerOrDecimalArithmetic`/`DivideScalars`/`Power` |
| Naming and XML docs | PASS — all new public members have XML doc comments; no stuttering |
| `Calc.Core` has no I/O dependency | PASS — no `System.IO` or `Console` usage in `Calc.Core` |
| `[Theory]` table tests; golden tests; integration tests | PASS — all present |

Branch A: "Review PASS trusted, spot-check clean." The review found 4 issues in iteration 1; all were fixed in iteration 2 which achieved PASS.

## Commits

| Hash | Message |
|------|---------|
| `c6a2d50` | docs(review): add passing review for P3-007 |
| `2a3bc96` | docs(review): add improvement report for P3-007 |
| `9fb9f62` | docs(ast): update XML doc summaries for elementwise operators |
| `155becb` | fix(evaluation): raise CalcError(Type) for dotted ops on scalar operands |
| `ce9140a` | docs(review): add review with findings for P3-007 |
| `2882bb3` | chore(task): mark P3-007 as review |
| `6849c1d` | test(cli): add P3-007 integration tests for matmul and elementwise ops |
| `2ddebfc` | test(golden): add P3-007 matrix matmul and elementwise operator examples |
| `0237bb9` | feat(eval): implement matrix matmul and elementwise .* ./ .^ .+ .- operators |
| `e91c6db` | test(eval): add failing tests for matrix matmul and elementwise operators |
| `52a63a9` | feat(parser): add dotted BinaryOperator members and wire into PeekInfix |
| `5f509c9` | test(parser): add failing tests for dotted operator precedence |
| `7f8db5e` | feat(lexer): add dotted elementwise operator tokens .* ./ .^ .+ .- |
| `f8a47ac` | test(lexer): add failing tests for dotted operator tokens |
| `3066fd5` | chore(task): mark P3-007 as in_progress |
| `31a356c` | chore(task): mark P3-007 as planned |
| `2426c67` | docs(plan): add implementation plan for P3-007 |

TDD pattern is visible: `test(...)` commits appear before corresponding `feat(...)` commits.

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modified — added `DotStar DotSlash DotCaret DotPlus DotMinus` |
| `src/Calc.Core/Lexing/Lexer.cs` | modified — added 5 arms to `TwoCharKind` |
| `src/Calc.Core/Ast/BinaryOperator.cs` | modified — added `DotMul DotDiv DotPow DotAdd DotSub` |
| `src/Calc.Core/Parsing/Parser.cs` | modified — added 5 dotted arms to `PeekInfix` |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified — matrix binary dispatch, matmul, elementwise, scalar broadcast |
| `tests/Calc.Core.Tests/LexerTests.cs` | modified — dotted token theory + regression guards |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified — dotted precedence/associativity tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified — matmul, elementwise, dimension-mismatch, NaN, div-by-zero, property tests |
| `docs/golden/examples.md` | modified — 6 golden examples for P3-007 |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated — additive |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — 5 CLI integration tests |

## Issues Found

None.

## Recommendation

PASS — ready for PR and merge.
