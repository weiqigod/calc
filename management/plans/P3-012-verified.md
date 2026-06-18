# Verification Report: P3-012

**Task:** Collection ops: length, first, last, reverse, take, drop
**Verified by:** AI
**Date:** 2026-06-18
**Branch:** feature/P3-012-collection-ops
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 2,517 tests (1768 Core + 388 Integration + 279 Golden + 73 Repl + 9 IO), 0 failures |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | 21 smoke checks clean |
| Coverage | 95.1% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "length [1, 2, 3]"
3

$ dotnet run --project src/Calc.Cli -- -e "first [1, 2, 3]"
1

$ dotnet run --project src/Calc.Cli -- -e "last [1, 2, 3]"
3

$ dotnet run --project src/Calc.Cli -- -e "reverse [1, 2, 3]"
[3, 2, 1]

$ dotnet run --project src/Calc.Cli -- -e "take 3 [1, 2, 3, 4, 5]"
[1, 2, 3]

$ dotnet run --project src/Calc.Cli -- -e "drop 2 [1, 2, 3, 4, 5]"
[3, 4, 5]
```

Expected: exact values as listed above
Result: MATCH

## Behaviors Verified

| # | Behavior | Test(s) | Status |
|---|----------|---------|--------|
| 1 | `length [1,2,3]` → `3`; `length []` → `0` | `CollectionOps_Length_*` (14 tests) | PASS |
| 2 | `first [1,2,3]` → `1`; `last [1,2,3]` → `3` | `FirstLast_*` (6 tests) | PASS |
| 3 | `first []` / `last []` → `CalcError(EmptyCollection)` | `FirstLast_Empty_*`, `Cli_FirstEmpty_*`, `Cli_LastEmpty_*` | PASS |
| 4 | `reverse [1,2,3]` → `[3,2,1]` | `CollectionOps_Reverse_*` | PASS |
| 5 | `take 3 [1..5]` → `[1,2,3]`; `take 10 [1,2,3]` → `[1,2,3]` | `CollectionOps_Take_*` | PASS |
| 6 | `drop 2 [1..5]` → `[3,4,5]`; `drop 10 [1,2,3]` → `[]` | `CollectionOps_Drop_*` | PASS |
| 7 | `take (-1) [1,2,3]` → `CalcError(Domain)` | `CollectionOps_TakeNegativeCount_RaisesCalcError` | PASS |
| 8 | `take (length v - 1) v` for `v=[1,2,3]` → `[1,2]` | integration test `Cli_Take_InitIdiom_*` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test`: 2,517 pass, 0 fail | PASS |
| 2 | Observable output works as specified | All 6 observable commands match expected output | PASS |
| 3 | Test coverage >= 80% | 95.1% line coverage | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build`: 0 warnings, 0 errors | PASS |
| 5 | `:help` text lists length/first/last/reverse/take/drop | Verified in `ReplCommandsTests` | PASS |
| 6 | Golden test added for spec §7 collection-operation examples | 9 golden entries in golden-examples.tsv | PASS |
| 7 | Integration test exercises real binary (take/drop + empty-collection error) | 12 P3-012 integration tests in CliTests.cs | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling (CalcError + correct ErrorKind) | PASS |
| Naming conventions (PascalCase/camelCase, no stuttering) | PASS |
| XML doc comments on all public symbols | PASS |
| Code organization (Calc.Core no I/O, one-way dependency) | PASS |
| Immutable value types | PASS |
| Decimal (not double) | PASS |
| Test quality (Theory, golden, integration) | PASS |

Branch A: Review PASS trusted (verdict: PASS in management/reviews/P3-012-review.md), spot-check clean.
- `first`/`last` on empty: raises `CalcError(ErrorKind.EmptyCollection, span, ...)` — verified.
- `First`, `Last`, `Reverse`, `Take`, `Drop` all have XML doc `///` comments — verified.
- `CollectionOps_Length_CountsNaN` test correctly checks NaN inclusion in length — verified.

## Commits

| Hash | Message |
|------|---------|
| fae3e55 | docs(review): add passing review for P3-012 |
| 21d4f76 | docs(review): add improvement report for P3-012 |
| 61ca707 | fix(collection-ops): fix take/drop hint, add unit-preservation and last-empty tests |
| 26c9398 | docs(review): add review with findings for P3-012 |
| 7d8272a | chore(task): mark P3-012 as review |
| 5e6b043 | test(cli): add P3-012 integration tests for collection ops |
| 4a26d79 | test(golden): add P3-012 collection ops golden examples |
| 9722876 | feat(repl): add collection ops to :help and --help text (P3-012) |
| 542ffe8 | feat(funcs): implement first/last/reverse/take/drop collection ops (P3-012) |
| cce1929 | test(funcs): add failing tests for P3-012 collection ops |
| 202a8c9 | chore(task): mark P3-012 as in_progress |
| c171d51 | chore(task): mark P3-012 as planned |
| 8a36662 | docs(plan): add implementation plan for P3-012 |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modified — added `Length`, `First`, `Last`, `Reverse`, `Take`, `Drop`, `VectorSlice`, `ToCount` |
| `src/Calc.Repl/ReplCommands.cs` | modified — added collection ops to `:help` |
| `src/Calc.Cli/Program.cs` | modified — added collection ops to `--help` |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modified — 14 CollectionOps + 6 FirstLast + 3 TakeDropReverse tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — 12 integration tests |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified — 9 golden entries |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modified — :help tests |
| `docs/golden/examples.md` | modified — golden corpus updated |
| `management/tasks/P3-012.yaml` | modified |
| `management/backlog.yaml` | modified |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
