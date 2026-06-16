# Improvement Report: P2-003

**Task:** Variables with units and function-application-vs-unit precedence
**Date:** 2026-06-16
**Review:** management/reviews/P2-003-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Medium | Dead private method `TryAttachUnit` (lines 530–539) left in `Parser.cs` after the unit-attachment postfix refactor moved its responsibility into `ParseExpr`. 0% line coverage. | Deleted the `TryAttachUnit` method from `src/Calc.Core/Parsing/Parser.cs`. | ✓ tests pass, build clean |
| 2 | Low | `Resolve_KnownUnit_ReturnsDimension` `[Theory]` missing `[InlineData("kg")]`; `Names_ContainsAllSeedUnits` missing `Assert.Contains("kg", names)`. | Added `[InlineData("kg")]` to the theory and `Assert.Contains("kg", names)` to `Names_ContainsAllSeedUnits` in `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs`. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS (1405 tests: 938 core, 239 integration, 149 golden, 70 repl, 9 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core) | 96.5% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| f21c258 | fix(scope): remove dead TryAttachUnit method and complete kg test coverage | #1, #2 |

## Summary
2/2 findings resolved. 0 deferred.
