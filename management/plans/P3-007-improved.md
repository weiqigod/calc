# Improvement Report: P3-007

**Task:** Matrix multiply (*) and elementwise operators (.* ./ .^ .+ .-)
**Date:** 2026-06-18
**Review:** management/reviews/P3-007-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | Dotted operators on scalar-scalar operands (e.g. `2 .* 3`) leaked `InvalidOperationException` from `IntegerArithmetic` to the user as `Error[runtime]` instead of raising `CalcError(ErrorKind.Type)`. | Added a guard in `EvaluateBinary` immediately after the vector guard block — before the string/NaN/complex guards — that intercepts any dotted operator (`DotMul DotDiv DotPow DotAdd DotSub`) when neither operand is a matrix or vector, and raises `CalcError(ErrorKind.Type)` with a helpful hint. | ✓ tests pass |
| 2 | Medium | `TokenKind.cs` class-level XML doc omitted the five new elementwise operators from its summary. | Updated the `<summary>` to mention "the five elementwise operators (`.*` `./` `.^` `.+` `.-`)" alongside the existing arithmetic operators. | ✓ build passes |
| 3 | Medium | `BinaryOperator.cs` class-level XML doc omitted the elementwise operators (`DotMul`/`DotDiv`/`DotPow`/`DotAdd`/`DotSub`) from its summary. | Updated the `<summary>` to add an "and elementwise (`.*` `./` `.^` `.+` `.-`)" clause with `<see cref>` references to each new member. | ✓ build passes |
| 4 | Medium | No test covered dotted operators on scalar-scalar operands (the bug in finding #1); the `InvalidOperationException` regression had zero coverage. | Added `Theory` test `Evaluate_ElementwiseOnScalars_RaisesType` covering all five dotted operators on integer scalars and one decimal-scalar case. Written as RED test first (confirmed failing with `InvalidOperationException`), then went GREEN after the guard was added. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (2255 total: 1585 core, 239 golden, 349 integration, 73 repl, 9 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core.Tests) | 95.1% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| `155becb` | fix(evaluation): raise CalcError(Type) for dotted ops on scalar operands | #1, #4 |
| `9fb9f62` | docs(ast): update XML doc summaries for elementwise operators | #2, #3 |

## Summary

4/4 findings resolved. 0 deferred.
