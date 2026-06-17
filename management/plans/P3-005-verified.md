# Verification Report: P3-005

**Task:** Matrix literals, indexing, transpose, and display
**Verified by:** AI
**Date:** 2026-06-17
**Branch:** feature/P3-005-matrix-literals
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 2001 tests, 0 failures |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean |
| Coverage | 94.5% | Exceeds >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4]"
[1, 2; 3, 4]

$ dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4][0,1]"
2

$ dotnet run --project src/Calc.Cli -- -e "transpose [1,2; 3,4]"
[1, 3; 2, 4]

$ dotnet run --project src/Calc.Cli -- -e "shape [1,2; 3,4]"
[2, 2]

$ dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4,5]"
Error[dimension-mismatch] at col 1: matrix rows must all have the same length; row 1 has 2 but row 2 has 3
  hint: every row in a matrix literal must contain the same number of elements
exit=3
```

Expected: all 5 observables match their specifications
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | Given `[1,2; 3,4]`, when evaluated, then a 2×2 MatrixValue is produced and displays as `[1, 2; 3, 4]`. | `Evaluate_MatrixLiteral_Displays`, `Cli_MatrixOps_PrintsResultExit0` | PASS |
| 2 | Given `[1,2; 3,4][0,1]`, when evaluated, then 2-D indexing yields `2`. | `Evaluate_MatrixIndex_ReturnsElement`, `Cli_MatrixOps_PrintsResultExit0` | PASS |
| 3 | Given `[1,2; 3,4][1,0]`, when evaluated, then it yields `3`. | `Evaluate_MatrixIndex_ReturnsElement` | PASS |
| 4 | Given `transpose [1,2; 3,4]`, when evaluated, then rows and columns swap yielding `[1, 3; 2, 4]`. | `Transpose_Matrix_SwapsRowsAndCols`, `Cli_MatrixOps_PrintsResultExit0` | PASS |
| 5 | Given `shape [1,2; 3,4]`, then `[2, 2]` is returned; given `shape [1,2,3]`, then `[3]` is returned. | `Shape_Collection_ReturnsDimensionVector`, `Cli_MatrixOps_PrintsResultExit0` | PASS |
| 6 | Given `[1,2; 3,4,5]` (ragged rows), when evaluated, then a CalcError with ErrorKind.DimensionMismatch is raised. | `Evaluate_RaggedRows_RaisesDimensionMismatch`, `Cli_RaggedRows_Exit3` | PASS |
| 7 | Given `[1,2; 3,4][2,0]` (row out of range), when evaluated, then a CalcError with ErrorKind.IndexOutOfBounds is raised. | `Evaluate_MatrixIndexOutOfBounds_RaisesIndexOutOfBounds`, `Cli_MatrixRowOutOfBounds_Exit3` | PASS |
| 8 | Given `length [1,2; 3,4]`, when evaluated, then it returns `4` (total element count). | `Length_Collection_ReturnsElementCount` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test` — 2001 tests, 0 failures | PASS |
| 2 | Observable output works as specified | All 5 observable commands match exactly | PASS |
| 3 | Test coverage >= 80% | 94.5% coverage | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` — 0 warnings, 0 errors | PASS |
| 5 | Golden test added for spec §7 matrix examples | 7 golden examples in `docs/golden/examples.md`; corpus regenerated (206 examples) | PASS |
| 6 | Integration test exercises the real binary | `Cli_MatrixOps_PrintsResultExit0`, `Cli_RaggedRows_Exit3`, `Cli_MatrixRowOutOfBounds_Exit3` | PASS |
| 7 | Type-name output recognises the matrix type | `TypeName.Of(MatrixValue)` returns `"matrix"` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS — All user-facing failures use `CalcError` with correct `ErrorKind`, `SourceSpan`, message, and `hint`. `DimensionMismatch` for ragged rows; `IndexOutOfBounds` for out-of-range indices; `Type` for rank mismatches and non-collection arguments. |
| Naming conventions | PASS — `PascalCase` for types/members, `camelCase` for locals, XML doc comments on all public symbols. |
| Code organization | PASS — `Calc.Core` has no I/O dependencies; `MatrixValue`, `MatrixLiteral`, updated `Indexing` are in correct namespaces. |
| Test quality | PASS — All 8 behaviors covered; property test `Transpose_Twice_IsIdentity` present; golden corpus regenerated; integration tests cover real binary. |
| Value immutability | PASS — `MatrixValue` uses `ImmutableArray<CalcValue>` flat row-major storage with `init`-only properties. |
| `decimal` usage | PASS — No `double` usage in non-float64 paths. |

Branch A: Review PASS trusted, spot-check clean. Spot-checked: (1) `Transpose`/`Shape`/`Length` all throw `CalcError` with `ErrorKind.Type` for non-collection args; (2) `MatrixValue` has XML doc comments; (3) `Evaluate_MatrixIndex_ReturnsElement` tests 3 concrete cases correctly.

## Commits

| Hash | Message |
|------|---------|
| 60a1e61 | docs(review): add passing review for P3-005 |
| f3b18c0 | docs(review): add improvement report for P3-005 |
| ba6a164 | fix(builtins): add missing error-path tests for shape and length |
| 442df02 | docs(review): add review with findings for P3-005 |
| c76039f | chore(task): mark P3-005 as review |
| 4582ee3 | feat(cli): golden examples, integration tests, and help text for matrices (P3-005) |
| 5357be6 | feat(funcs): add transpose, shape, length builtins (P3-005) |
| 16699bd | feat(eval): 2-D matrix indexing M[i,j] and CanStartArgument LBracket fix (P3-005) |
| 44c713d | feat(eval): evaluate MatrixLiteral AST node with ragged-row check (P3-005) |
| e09c7e1 | feat(parser): add MatrixLiteral AST node and semicolon row-separator parsing (P3-005) |
| b5c95ea | feat(output): add MatrixValue rendering in ValueFormatter (P3-005) |
| 093c1c5 | feat(types): add MatrixValue type and TypeName.Of arm (P3-005) |
| 3ce9d7b | feat(errors): add ErrorKind.DimensionMismatch for P3-005 |

## Files Changed

| File | Action | Notes |
|------|--------|-------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modified | Added `DimensionMismatch` enum member |
| `src/Calc.Core/Types/MatrixValue.cs` | created | Flat row-major matrix record |
| `src/Calc.Core/Types/TypeName.cs` | modified | Added `MatrixValue => "matrix"` arm |
| `src/Calc.Core/Ast/MatrixLiteral.cs` | created | AST node for matrix literals |
| `src/Calc.Core/Ast/Indexing.cs` | modified | Added optional `SecondIndex` for 2-D indexing |
| `src/Calc.Core/Parsing/Parser.cs` | modified | Row-separator logic; 2-D index parsing; `CanStartArgument` LBracket fix |
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modified | Matrix rendering `[a, b; c, d]` |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified | `EvalMatrix` + updated `EvalIndexing` with `RequireIndex` |
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modified | `transpose`, `shape`, `length` helpers and registry entries |
| `docs/golden/examples.md` | modified | 7 matrix golden examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated | 206 golden examples |
| `tests/Calc.Core.Tests/MatrixValueTests.cs` | created | Unit tests for `MatrixValue` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified | Matrix literal and 2-D index parse tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified | Matrix eval, index, bound, and rank tests |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modified | transpose/shape/length tests + property test |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | Matrix CLI integration tests |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
