# Verification Report: P2-001

**Task:** Unit foundation: dimension model, registry, and unit attachment parsing
**Verified by:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-001-unit-foundation
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 1280 tests (839 Core + 226 Integration + 136 Golden + 70 Repl + 9 IO), 0 failures |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | Smoke clean (21/21 scenarios) |
| Coverage | 94.8% | Meets >= 80% threshold |

## Observable Output

```
$ dotnet run --project src/Calc.Cli -- -e "5 m"
5 m

$ dotnet run --project src/Calc.Cli -- -e "9.8 m/s^2"
9.8 m/s^2

$ dotnet run --project src/Calc.Cli -- -e "30 km/h"
30 km/h

$ dotnet run --project src/Calc.Cli -- -e "5 zorp"
Error[unknown-unit] at col 3: unknown unit 'zorp'
(exit code: 3)
```

Expected: `5 m`, `9.8 m/s^2`, `30 km/h`, `Error[unknown-unit]` exit 3
Result: MATCH

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `5 m` carries UnitAttachment node, evaluates to `5 m` | `Parse_NumberWithUnit_ProducesUnitAttachment` / `Evaluate_UnitAttachment_ReturnsValueWithUnit` | PASS |
| 2 | `9.8 m/s^2` compound unit parses as `{Length:1, Time:-2}` | `UnitDimension` / evaluator tests | PASS |
| 3 | `30 km/h` with `/` parses and displays `30 km/h` | Unit/evaluator tests | PASS |
| 4 | `2 m^2` attaches at bp 24; `(5 m)^2` distinct from `5 m^2` | `Parse_UnitAttachment_BindingPower` tests | PASS |
| 5 | `5 zorp` → `CalcError(ErrorKind.UnknownUnit)` at col 3 | `UnknownUnit` tests (core + integration) | PASS |
| 6 | Dimensionless `5` has null Unit, displays `5` | Dimensionless evaluator tests | PASS |
| 7 | `5 m` lexed as separate tokens (number-unit boundary) | `Parse_NumberWithUnit_ProducesUnitAttachment` (value is `NumberLiteral`) | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | 1280 tests, 0 failures | PASS |
| 2 | Observable output works as specified | All 4 observables confirmed | PASS |
| 3 | Test coverage >= 80% | 94.8% | PASS |
| 4 | No build warnings or analyzer errors | `Build succeeded. 0 Warning(s)` | PASS |
| 5 | Help text mentions unit attachment syntax | Integration test confirmed | PASS |
| 6 | Golden test added for `5 m`, `9.8 m/s^2`, `30 km/h` | golden-examples.tsv updated (136 total) | PASS |
| 7 | Integration test exercises real binary (unit + unknown-unit + exit 3) | `Calc.Integration.Tests/CliTests.cs` | PASS |

## Code Review

| Check | Status |
|-------|--------|
| Error handling | PASS — `CalcError(ErrorKind.UnknownUnit, ...)` at correct column with did-you-mean suggestion; `ErrorKind.Parse` for malformed expressions and out-of-range exponents |
| Input validation | PASS — range guard `if (e < 1 || e > 20)` prevents silent `long → int` truncation; lookahead guard prevents greedy `*`/`/` consumption |
| Naming conventions | PASS — `PascalCase` types, `_camelCase` fields, no stuttering, XML doc comments on all public symbols |
| Code organization | PASS — `Calc.Core` has zero I/O/console deps; dependency flow one-way; `UnitExpr` has explicit guard arm in Evaluate switch |
| Correctness | PASS — `UnitDimension.Pow` scale correct for negative exponents; `ParseUnitExpr` lookahead guard; all observables produce exact expected output |
| Test quality | PASS — Parser/evaluator/formatter/integration tests; property tests (`UnitDimensionPropertyTests`); golden tests for 3 spec examples; exit-3 integration test |

Branch A: Review PASS trusted (verdict from second review cycle, after 5 findings resolved). Spot-check clean.

## Commits

| Hash | Message |
|------|---------|
| dd61611 | docs(review): add passing review for P2-001 |
| 0a24f57 | docs(review): update improvement report for P2-001 iteration 2 |
| 2fa3a7a | fix(parser): guard unit exponents against silent long→int truncation |
| 4e4a186 | docs(review): add review with findings for P2-001 (iteration 2) |
| b705677 | docs(review): add improvement report for P2-001 |
| 5c8afd2 | fix(evaluator): add explicit UnitExpr guard arm; add FsCheck property tests |
| 21ad007 | fix(parser): add lookahead guard in ParseUnitExpr to stop greedy *// consumption |
| 8542856 | fix(units): correct Scale computation in UnitDimension.Pow for negative exponents |
| b853987 | docs(review): add review with findings for P2-001 |
| bc77a81 | chore(task): mark P2-001 as review |
| bed764c | feat(cli): unit help text, golden examples, integration tests, CHANGELOG (P2-001) |
| 0a77323 | feat(output): append unit DisplayName suffix in ValueFormatter.Format |
| 00ad72f | feat(eval): EvaluateUnitAttachment attaches dimension to value via BuildUnitDimension |
| e83e4a9 | feat(parser): postfix unit attachment with UnitExpr/UnitAtom parser and UnknownUnit errors |
| af00d9f | feat(units): UnitRegistry with m/km/s/h seed, resolve, compatibility, and conversion |
| 1ddb0ff | feat(units): UnitDimension value type and Unit property on CalcValue |
| 031df08 | chore(task): mark P2-001 as in_progress |

## Files Changed

| File | Action |
|------|--------|
| `src/Calc.Core/Units/UnitDimension.cs` | added |
| `src/Calc.Core/Units/UnitRegistry.cs` | added |
| `src/Calc.Core/Ast/UnitAttachment.cs` | added |
| `src/Calc.Core/Ast/UnitExpr.cs` | added |
| `src/Calc.Core/Ast/UnitFactor.cs` | added |
| `src/Calc.Core/Types/CalcValue.cs` | modified — `Unit` property added |
| `src/Calc.Core/Errors/ErrorKind.cs` | modified — `UnknownUnit` added |
| `src/Calc.Core/Parsing/BindingPower.cs` | modified — `UnitAttachment = 24` added |
| `src/Calc.Core/Parsing/Parser.cs` | modified — `ParseUnitExpr`, `ParseUnitAtom`, `TryAttachUnit` added |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modified — `EvaluateUnitAttachment` added |
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modified — unit suffix rendering added |
| `src/Calc.Cli/Program.cs` | modified — help text updated |
| `tests/Calc.Core.Tests/Units/UnitDimensionTests.cs` | added |
| `tests/Calc.Core.Tests/Units/UnitDimensionPropertyTests.cs` | added |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | added |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified — unit attachment tests added |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modified — unit evaluation tests added |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modified — unit suffix tests added |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified — 3 new golden entries |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified — unit integration tests added |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge. All 7 behaviors verified, all 7 DoD items met, 94.8% coverage, 1280 tests green, all 4 observables match exactly.
