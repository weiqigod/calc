# Code Review: P2-003

**Task:** Variables with units and function-application-vs-unit precedence
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-003-variables-with-units

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Code Organization | `src/Calc.Core/Parsing/Parser.cs` | 530 | `TryAttachUnit` is a private method that is never called. The plan stated "TryAttachUnit is deleted" but it was left in the source. Coverage reports confirm 0% line rate for this method in integration runs. This violates CLAUDE.md: "No unused usings, fields, or members." | Delete the `TryAttachUnit` method (lines 530–539). |
| 2 | Low | Test Quality | `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | 7–13 / 100–108 | Two test gaps for `kg`: (a) `Resolve_KnownUnit_ReturnsDimension` `[Theory]` does not include `"kg"` as an `[InlineData]` case; (b) `Names_ContainsAllSeedUnits` does not assert `Assert.Contains("kg", names)`. The dedicated `Resolve_Kilogram_ReturnsMassDimension` fact covers the dimension specifics, but the general known-unit path and the `Names` property are untested for `kg`. | Add `[InlineData("kg")]` to `Resolve_KnownUnit_ReturnsDimension`; add `Assert.Contains("kg", names)` in `Names_ContainsAllSeedUnits`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All expected failures use `CalcError` with correct `ErrorKind`. Unknown-unit path preserved inside `ParseUnitAtom` (raises `ErrorKind.UnknownUnit`). Did-you-mean via `StringDistance.ClosestMatch`. No bare exceptions for user-facing failures. |
| Input Validation | PASS | `CanStartArgument` correctly excludes known-unit identifiers. `ParseExpr` postfix fires only when `UnitAttachment(24) >= minBp`. Empty expressions, dimensionless numbers, arithmetic operators after units all handled. |
| Naming | PASS | All new symbols follow .NET conventions. XML doc comments present on all changed public types and members. |
| Code Organization | FAIL | Dead private method `TryAttachUnit` remains in `Parser.cs` (finding #1). All other module-boundary and immutability requirements met. |
| Correctness | PASS | `f 5 m` parses as `(f 5) m`; `f (5 m)` passes the unit as argument; `sqrt 4 m` = `2 m`; `height + weight` raises `UnitMismatch`; `kg` dimension is Mass=1, Scale=1. `decimal` used throughout. No `switch` gaps over `CalcValue`. |
| Test Quality | FAIL | Finding #2: `kg` not included in the `[Theory]` known-unit test or the `Names` membership test. All six behaviors have at least one test; golden corpus freshness verified (149 examples). All new parser tests are specific (`Assert.IsType`, `Assert.Equal` on concrete values). |

## Test Coverage
- Coverage: 94.3% (min 80%) — PASS
- Missing coverage: `TryAttachUnit` (dead code, 0% line rate in integration run); removing it eliminates the gap.

## Summary

The core implementation is correct: unit attachment is properly realised as a `minBp`-governed postfix in `ParseExpr`, `CanStartArgument` correctly blocks unit identifiers from being consumed as function arguments, `kg` is seeded and its dimension is tested, and all six task behaviors are verified by parser + integration + golden tests. Two issues need fixing: the dead `TryAttachUnit` method left in `Parser.cs` (the plan said to delete it but it was retained), and two missing `kg` assertions in the registry test (the `[Theory]` InlineData list and the `Names` set test).
