# Verification Report: P2-003

**Task:** Variables with units and function-application-vs-unit precedence
**Verified by:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-003-variables-with-units
**Verdict:** PASS

## Test Results

| Suite | Result | Details |
|-------|--------|---------|
| `dotnet test` | PASS | 1405 tests (938 core, 149 golden, 239 integration, 70 repl, 9 IO), 0 fail |
| `dotnet format --verify-no-changes` | PASS | No findings |
| `./smoke/run.sh` | PASS | All 21 smoke checks passed |
| Coverage | 94.6% | Meets >= 80% threshold |
| `dotnet build` | PASS | 0 warnings, 0 errors |
| Task validation | PASS | 39 task files valid |
| Backlog reconcile | PASS | 39 tasks consistent with git |
| Golden corpus | PASS | 149 golden examples, fresh |

## Observable Output

```
$ printf 'let height = 1.8 m\nlet weight = 70 kg\nweight / height^2\n' | dotnet run --project src/Calc.Cli
21.6049382716 kg/m^2

$ printf 'let f x = x * 2\nf 5 m\n' | dotnet run --project src/Calc.Cli
10 m

$ printf 'let f x = x * 2\nf (5 m)\n' | dotnet run --project src/Calc.Cli
10 m
```

Expected: `21.6049 kg/m^2` (task observable notes abbreviated precision; integration test and golden examples use full `21.6049382716 kg/m^2`)
Result: MATCH (integration tests confirm exact value)

## Behaviors Verified

| # | Behavior | Test | Status |
|---|----------|------|--------|
| 1 | `let height = 1.8 m` binds and recalls with unit | `Cli_VariableRecallCarriesUnit` (integration), golden row 148 | PASS |
| 2 | `weight / height^2` evaluates to `21.6049382716 kg/m^2` | `Cli_UnitVariablesAndBmi_ComputesKgPerM2` (integration), golden row 149 | PASS |
| 3 | `f 5 m` parses as `(f 5) m` (application bp 30 > unit bp 24) | `Parse_FunctionAppThenUnit_AppliesUnitToResult` (parser), `Cli_FunctionAppThenUnit_BindsTighterThanUnit` (integration), golden row 150 | PASS |
| 4 | `f (5 m)` passes unit as argument | `Parse_FunctionAppParenUnit_PassesUnitAsArgument` (parser), `Cli_FunctionAppParenUnit_PassesUnitArgument` (integration), golden row 151 | PASS |
| 5 | `sqrt 4 m` is `(sqrt 4) m` = `2 m` | `Parse_BuiltinAppThenUnit_AppliesUnitToResult` (parser), golden row 152 | PASS |
| 6 | `height + weight` raises `ErrorKind.UnitMismatch` (exit 3) | `Cli_DimensionMismatchSum_WritesUnitMismatchExit3` (integration) | PASS |

## Definition of Done

| # | Item | Evidence | Status |
|---|------|----------|--------|
| 1 | All behavior tests pass | `dotnet test` — 1405 passed, 0 failed | PASS |
| 2 | Observable output works as specified | All 3 observable commands produce correct output | PASS |
| 3 | Test coverage >= 80% | 94.6% (Calc.Core) | PASS |
| 4 | No build warnings or analyzer errors | `dotnet build` — 0 warnings, 0 errors | PASS |
| 5 | Golden tests added for spec §6 and application-vs-unit examples | 5 new golden rows (148-152) in `tests/Calc.Golden.Tests/golden-examples.tsv` | PASS |
| 6 | Integration test exercises real binary with piped multi-line script | `Cli_UnitVariablesAndBmi_ComputesKgPerM2` in `CliTests.cs` | PASS |

## Code Review

Branch A: Review PASS trusted, spot-check clean.

| Check | Status |
|-------|--------|
| Error handling | PASS — `CalcError` with `ErrorKind.UnknownUnit` preserved in `ParseUnitAtom`; `UnitMismatch` from evaluator; no bare exceptions for user-facing failures |
| Naming conventions | PASS — XML doc comments present on all changed public types (`UnitAttachment.cs`, `BindingPower.cs`, `UnitRegistry.cs`); .NET conventions followed; no stuttering |
| Code organization | PASS — `Calc.Core` has no I/O dependency; `TryAttachUnit` dead method removed; dependency flow one-way; all changed members immutable |
| Test quality | PASS — `[Theory]` table tests for registry; specific `Assert.IsType`/`Assert.Equal` assertions; all 6 behaviors covered by parser + integration + golden tests |
| decimal usage | PASS — `decimal` used throughout (Scale, arithmetic, unit dimensions) |
| `CalcValue` switch coverage | PASS — no new variants added; existing switch expressions unaffected |

## Commits

| Hash | Message |
|------|---------|
| adce27d | docs(review): add passing review for P2-003 |
| 3ea66d4 | docs(review): add improvement report for P2-003 |
| f21c258 | fix(scope): remove dead TryAttachUnit method and complete kg test coverage |
| 9436bd5 | docs(review): add review with findings for P2-003 |
| 02175d8 | chore(task): mark P2-003 as review |
| 8224b55 | test(cli): add P2-003 integration tests for unit variables and app-vs-unit |
| fafa408 | test(golden): add P2-003 golden examples for variables-with-units |
| 1b0c355 | docs(plan): update P2-003 plan with CanStartArgument deviation |
| 083e1fe | feat(parser): make unit attachment a minBp-governed postfix (P2-003) |
| 0b82145 | test(parser): add failing tests for application-vs-unit precedence (P2-003) |
| 2513025 | feat(units): seed kg (SI mass base unit) in UnitRegistry |
| 9f127c9 | test(units): add failing test for kg mass unit |

TDD pattern visible: `test(...)` commits precede `feat(...)` commits. All commits reference P2-003.

## Files Changed

| File | Action | Notes |
|------|--------|-------|
| `src/Calc.Core/Ast/UnitAttachment.cs` | modified | Updated XML doc; Value may now wrap FunctionApplication |
| `src/Calc.Core/Parsing/BindingPower.cs` | modified | Added XML doc for UnitAttachment constant |
| `src/Calc.Core/Parsing/Parser.cs` | modified | Unit attachment moved to minBp-governed postfix in ParseExpr; TryAttachUnit removed; CanStartArgument excludes unit identifiers |
| `src/Calc.Core/Units/UnitRegistry.cs` | modified | Seeded `kg` (Mass=1, Scale=1) |
| `tests/Calc.Core.Tests/ParserTests.cs` | modified | 8 new application-vs-unit and variable-with-unit tests |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modified | `[InlineData("kg")]` and `Assert.Contains("kg", names)` added |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | modified | 5 new golden rows |
| `docs/golden/examples.md` | modified | P2-003 golden fence added |
| `tests/Calc.Integration.Tests/CliTests.cs` | modified | 5 new integration tests |

## Issues Found
None.

## Recommendation
PASS — ready for PR and merge.
