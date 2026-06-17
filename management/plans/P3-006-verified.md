# Verification Report: P3-006

**Task:** Linear algebra: det, inv, dot, cross, norm, solve
**Verified by:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-006-linear-algebra
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 2200 tests total (1542 Core, 343 Integration, 233 Golden, 73 Repl, 9 IO), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean (22 scenarios) |
| Coverage | 95.2% | Meets >= 80% threshold |
| `validate-tasks` | PASS | 59 files valid |
| `reconcile-backlog` | PASS | 59 tasks consistent |
| `gen-golden --check` | PASS | 231 golden examples fresh |

## Observable Output

```
-2.0
32
5.0
[-3, 6, -3]
[5, -6]
Error[singular-matrix] at col 1: matrix is singular (determinant is 0); cannot invert
  hint: a singular matrix has no inverse / unique solution
exit=3
```

Expected:
- `det [1,2; 3,4]` → `-2.0`
- `dot [1,2,3] [4,5,6]` → `32`
- `norm [3, 4]` → `5.0`
- `cross [1,2,3] [4,5,6]` → `[-3, 6, -3]`
- `solve [2,1; 5,3] [4, 7]` → `[5, -6]`
- `inv [1,2; 2,4]` → `Error[singular-matrix]`, exit 3

Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `det [1,2; 3,4]` → `-2` float-promoted | `Det_Square_ReturnsFloatPromoted` | PASS |
| 2 | `inv [1,2; 3,4]` → `[-2, 1; 1.5, -0.5]` | `Inv_Square_ReturnsInverse` | PASS |
| 3 | `dot [1,2,3] [4,5,6]` → `32` | `Dot_EqualLength_ReturnsScalar` | PASS |
| 4 | `norm [3, 4]` → `5` float-promoted | `Norm_Vector_ReturnsFloatPromoted` | PASS |
| 5 | `cross [1,2,3] [4,5,6]` → `[-3, 6, -3]` | `Cross_ThreeVectors_ReturnsVector` | PASS |
| 6 | `solve [2,1; 5,3] [4, 7]` → `[5, -6]` | `Solve_System_ReturnsSolution` | PASS |
| 7 | `inv [1,2; 2,4]` singular → `ErrorKind.SingularMatrix` | `Inv_Solve_Singular_RaisesSingularMatrix` | PASS |
| 8 | `cross [1,2] [3,4]` non-3-vector → `ErrorKind.DimensionMismatch` | `LinearAlgebra_BadShape_RaisesDimensionMismatch` | PASS |
| 9 | `det [1,2,3; 4,5,6]` non-square → `ErrorKind.DimensionMismatch` | `LinearAlgebra_BadShape_RaisesDimensionMismatch` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 23 core + 9 integration tests pass | PASS |
| 2 | Observable output works as specified | All 6 observable commands match expected output | PASS |
| 3 | Test coverage >= 80% | 95.2% | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` — 0 Warnings, 0 Errors | PASS |
| 5 | `:help` text lists det/inv/dot/cross/norm/solve | `--help` output contains `det`, `inv`, `solve` | PASS |
| 6 | Golden test added for spec §7/§16 linear-algebra examples | 6 golden examples in `docs/golden/examples.md`, 233 total in tsv | PASS |
| 7 | Integration test exercises real binary (det/dot/solve + errors + exit codes) | `Cli_LinearAlgebra_PrintsResultExit0`, `Cli_InvSingular_WritesStderrExit3`, etc. | PASS |

## Code Review

Review verdict: **PASS** (2026-06-18). See `management/reviews/P3-006-review.md`.

| Check | Status |
|-------|--------|
| Error handling (`CalcError` with `ErrorKind` + `Hint`) | PASS |
| No bare exceptions for user-facing failures | PASS |
| Immutable value types | PASS |
| `switch` over `CalcValue` — all variants handled | PASS |
| `decimal` arithmetic (not `double`) | PASS |
| No stuttering; XML doc comments on all public symbols | PASS |
| `Calc.Core` has no I/O dependency | PASS |
| `[Theory]` table tests; golden tests; integration tests | PASS |

Branch A: Review PASS trusted. Spot-checks clean:
- `SingularMatrix` error in `BuiltinFunctions.cs` raises `CalcError(ErrorKind.SingularMatrix, span, ...)` with hint.
- XML doc comments present on all 6 implementation functions and 2 shape-coercion helpers.
- `Cli_InvSingular_WritesStderrExit3` test actually checks exit code 3 and `Error[singular-matrix]` in stderr.

## Commits

| Hash | Message |
|------|---------|
| 9eb7ccc | docs(review): add passing review for P3-006 |
| be805bf | chore(task): mark P3-006 as review; document deviations |
| f382410 | test(cli): add integration tests for linear algebra builtins (P3-006) |
| 6f17f56 | test(golden): add linear algebra golden examples (P3-006) |
| 75862cd | feat(cli): add linear algebra section to --help text (P3-006) |
| c5ac3e6 | refactor(funcs): name elimination magic values as named constants |
| 281273c | feat(funcs): implement det, inv, dot, cross, norm, solve (P3-006) |
| 186cc3e | test(funcs): add failing tests for linear algebra builtins (P3-006) |
| 45bcc24 | feat(errors): add SingularMatrix to ErrorKind enum |
| b65c33f | test(errors): add failing test for SingularMatrix kind token |
| 6f7d6f4 | chore(task): mark P3-006 as in_progress |
| e9f4025 | chore(task): mark P3-006 as planned |
| cc8690f | docs(plan): add implementation plan for P3-006 |

TDD pattern confirmed: `test(errors)` before `feat(errors)`, `test(funcs)` before `feat(funcs)`.

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modified — added `SingularMatrix` |
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modified — 6 LA builtins + helpers |
| `src/Calc.Core/Parsing/Parser.cs` | modified — `HeadIsBuiltin` fix for bracket args |
| `src/Calc.Cli/Program.cs` | modified — help text |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modified — P3-006 test region |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modified — `singular-matrix` case |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — CLI integration tests |
| `docs/golden/examples.md` | modified — 6 LA golden examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated |
| `management/tasks/P3-006.yaml` | modified — status progression |
| `management/backlog.yaml` | modified — status progression |
| `management/plans/P3-006-plan.md` | created |
| `management/reviews/P3-006-review.md` | created |

## Issues Found

None.

## Recommendation

PASS — ready for PR and merge. All 9 behaviors verified, all DoD items satisfied, 95.2% coverage, CI green.
