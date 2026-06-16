# Code Review: P2-003

**Task:** Variables with units and function-application-vs-unit precedence
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-003-variables-with-units

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with correct `ErrorKind`. Unknown-unit path preserved inside `ParseUnitAtom` (raises `ErrorKind.UnknownUnit` with did-you-mean via `StringDistance.ClosestMatch`). No bare exceptions for user-facing failures. `CanStartArgument` correctly excludes known-unit identifiers so `f m` never silently drops the unit. |
| Input Validation | PASS | `ParseExpr` postfix fires only when `UnitAttachment(24) >= minBp`. Empty expressions, dimensionless numbers, arithmetic operators after units all handled correctly. Unknown units produce `ErrorKind.UnknownUnit` at the correct column. |
| Naming | PASS | All new and changed symbols follow .NET conventions. XML doc comments present on all changed public types and members (`UnitAttachment.cs`, `BindingPower.cs`, `UnitRegistry.cs`). No stuttering qualifiers. |
| Code Organization | PASS | `TryAttachUnit` dead method removed (fix commit f21c258). `Calc.Core` has no I/O dependency. Dependency flow respected. All changed members immutable. No unused usings or members in source code. (Old coverage XML artifacts in `tests/*/TestResults/` reference `TryAttachUnit` but are stale build artifacts, not source.) |
| Correctness | PASS | `f 5 m` parses as `(f 5) m` — verified by parser test and integration test. `f (5 m)` passes the unit as argument — verified. `sqrt 4 m` = `2 m` — verified. `height + weight` raises `ErrorKind.UnitMismatch` exit 3 — verified. `kg` dimension is Mass=1, Scale=1 — verified. `decimal` used throughout. No `switch` gaps over `CalcValue`. `CanStartArgument` excludes unit identifiers (the P2-003 DEVIATION noted in plan) — correct implementation. |
| Test Quality | PASS | All six task behaviors have test coverage. `kg` included in `[Theory] Resolve_KnownUnit_ReturnsDimension` and `Names_ContainsAllSeedUnits` (fix commit f21c258). Parser tests are specific (`Assert.IsType`, `Assert.Equal` on concrete values). All regression guards present. 5 golden examples locked in TSV. 5 integration tests covering all three observables plus dimension-mismatch and variable-recall behaviors. |

## Test Coverage
- Coverage: 94.6% (min 80%) — PASS
- All changed files covered. No dead code in source.

## Behavior Coverage (task YAML)

| # | Behavior | Covered By |
|---|----------|-----------|
| 1 | `let height = 1.8 m` binds and recalls with unit | `Cli_VariableRecallCarriesUnit` (integration), golden row 148 |
| 2 | `weight / height^2` evaluates to `21.6049382716 kg/m^2` | `Cli_UnitVariablesAndBmi_ComputesKgPerM2` (integration), golden row 149 |
| 3 | `f 5 m` parses as `(f 5) m` (application bp 30 > unit bp 24) | `Parse_FunctionAppThenUnit_AppliesUnitToResult` (parser), `Cli_FunctionAppThenUnit_BindsTighterThanUnit` (integration), golden row 150 |
| 4 | `f (5 m)` passes unit as argument | `Parse_FunctionAppParenUnit_PassesUnitAsArgument` (parser), `Cli_FunctionAppParenUnit_PassesUnitArgument` (integration), golden row 151 |
| 5 | `sqrt 4 m` is `(sqrt 4) m` = `2 m` | `Parse_BuiltinAppThenUnit_AppliesUnitToResult` (parser), golden row 152 |
| 6 | `height + weight` raises `ErrorKind.UnitMismatch` | `Cli_DimensionMismatchSum_WritesUnitMismatchExit3` (integration, exit code 3) |

## Summary

The previous two findings (dead `TryAttachUnit` method and missing `kg` assertions in the registry tests) were both fixed in commit f21c258. The implementation is correct and complete: unit attachment is properly realised as a `minBp`-governed postfix in `ParseExpr`, `CanStartArgument` correctly blocks unit identifiers from being consumed as function arguments, `kg` is seeded and thoroughly tested, and all six task behaviors are verified by parser, integration, and golden tests. CI is green at 94.6% coverage.
