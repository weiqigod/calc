# Verification Report: P4-008

**Task:** JSON output completeness: unit-bearing matrices/complex and high-precision repr
**Verified by:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-008-json-output-completeness
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 3106 tests (2046 core, 471 integration, 351 golden, 151 IO, 87 repl), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean (22 checks) |
| Coverage | 94.6% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4] m" --format json
{"results":[{"expr":"[1,2; 3,4] m","value":[[1,2],[3,4]],"unit":"m"}],"precision":12,"angle":"rad","errors":[]}

$ dotnet run --project src/Calc.Cli -- -e "1.234567890123456789" --format json
{"results":[{"expr":"1.234567890123456789","repr":"1.234567890123456789","value":1.2345678901234567}],"precision":12,"angle":"rad","errors":[]}
```

Expected (task YAML): result item with `"value":[[1,2],[3,4]]` and sibling `"unit":"m"` key.
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `[1,2; 3,4] m` with `--format json` emits `value:[[1,2],[3,4]]` with sibling `"unit":"m"` | `Cli_JsonFormat_UnitMatrix_EmitsValueAndUnit` | PASS |
| 2 | Complex carrying unit `(3+4i) Ohm` emits `value:{re:3,im:4}` with sibling `"unit":"Ohm"` | `Format_EnvelopeMatchesSpec` (InlineData) + `FormatValue_MatchesSpec` (InlineData) + `UnitOf_ReturnsSharedUnitOrNull` (InlineData) | PASS |
| 3 | Decimal >15 sig digits emits lossless `"repr"` string AND machine `"value"` number | `Cli_JsonFormat_HighPrecisionNumber_EmitsReprAndValue` + `Format_HighPrecisionScalar_EmitsReprBeforeValue` + `SpecHighPrecisionExample_EmitsReprAndMachineValue` | PASS |
| 4 | Number representable in <=15 sig digits emits only `"value"` (no `repr`) | `Format_RepresentableScalar_EmitsNoRepr` + `ReprOf_RepresentableValue_ReturnsNull` | PASS |
| 5 | Homogeneous-unit vector emits single `"unit"` key (regression guard) | `UnitOf_ReturnsSharedUnitOrNull` (existing InlineData) | PASS |
| 6 | NaN element in vector serialises as quoted string `"NaN"` (regression guard) | `FormatValue_NaNInVector_SerialisesQuotedNaN` | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test`: 3106 passed, 0 failed | PASS |
| 2 | Observable output works as specified | `[1,2;3,4] m --format json` returns `value:[[1,2],[3,4]],unit:m`; high-precision emits repr+value | PASS |
| 3 | Test coverage >= 80% | CI gate reports 94.6% | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` — 0 warnings, 0 errors | PASS |
| 5 | Golden test added for spec §10 high-precision repr example | `tests/Calc.Golden.Tests/JsonHighPrecisionGoldenTests.cs` — `SpecHighPrecisionExample_EmitsReprAndMachineValue` + `SpecHighPrecisionExample_FullEnvelope_MatchesBinaryOutput` | PASS |
| 6 | Integration test exercises the real binary | `Cli_JsonFormat_UnitMatrix_EmitsValueAndUnit` + `Cli_JsonFormat_HighPrecisionNumber_EmitsReprAndValue` in `CliTests.cs` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS |
| Naming conventions | PASS |
| XML doc comments | PASS |
| Code organization | PASS |
| Test quality | PASS |
| Calc.Core zero-I/O boundary | PASS |

Branch A: Review PASS trusted (verdict PASS in `management/reviews/P4-008-review.md`). Spot-check: `IsLossyThroughDouble` catches `OverflowException` (correct error handling); `ReprOf`/`MachineValue`/`UnitOf` all have XML doc comments; `FormatValue_NaNInVector_SerialisesQuotedNaN` tests exactly what it claims.

## Commits

| Hash | Message |
|------|---------|
| a009421 | docs(review): add passing review for P4-008 |
| 7140736 | docs(review): add improvement report for P4-008 |
| 39b3a89 | fix(json): guard IsLossyThroughDouble against OverflowException near Decimal.MaxValue |
| 31a5ed3 | docs(review): add review with findings for P4-008 |
| f41778c | chore(task): mark P4-008 as review |
| f91ce2d | test(cli): add integration tests for unit-matrix and high-precision JSON |
| ed5ad6f | test(output): add golden tests locking spec §10 high-precision repr example |
| 2c6bc52 | feat(output): wire repr+value dual emission into JSON envelope |
| 20c61f7 | test(output): add failing tests for envelope repr+value dual emission |
| b43af93 | feat(output): add ReprOf and MachineValue helpers for high-precision JSON repr |
| 5de3ee2 | test(output): add failing tests for ReprOf and MachineValue high-precision helpers |
| ec91077 | test(output): add regression guards for unit-bearing complex/matrix/NaN JSON serialisation |

TDD pattern confirmed: `test(...)` commits precede `feat(...)` commits. All commits follow conventional commit format with task-scoped scope.

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Evaluation/JsonValueFormatter.cs` | modified — added `ReprOf`, `MachineValue`, `IsLossyThroughDouble`, `DoubleRoundtrip`; OverflowException guard |
| `src/Calc.Core/Evaluation/JsonOutputFormatter.cs` | modified — wired repr+value dual emission |
| `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | modified — added InlineData rows + new facts for ReprOf/MachineValue/NaN |
| `tests/Calc.Core.Tests/JsonOutputFormatterTests.cs` | modified — added InlineData row for complex+unit; new facts for dual emission |
| `tests/Calc.Golden.Tests/JsonHighPrecisionGoldenTests.cs` | created — locks spec §10 high-precision example |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — added 2 integration tests for real binary |

## Issues Found

None.

## Recommendation

PASS — ready for PR and merge.
