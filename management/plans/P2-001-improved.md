# Improvement Report: P2-001

**Task:** Unit foundation: dimension model, registry, and unit attachment parsing
**Date:** 2026-06-16
**Review:** management/reviews/P2-001-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | High | `UnitDimension.Pow` computed wrong Scale for negative exponents on non-unit-scale units (loop started `scale=Scale` and ran `|exp|-1` times, yielding `Scale^(2-|exp|)` instead of `Scale^exp`) | Fixed loop to start at `scale=1` and run `|exp|` times, correctly multiplying for positive and dividing for negative exponents. Added 4 tests asserting Scale on `km^-1`, `h^-2`, `km^0`, and `km^2`. | ✓ tests pass |
| 2 | Medium | `ParseUnitExpr` greedily consumed `*`/`/` tokens, making `5 m * 3` and `5 m / 2` fail with `expected a unit name` | Added lookahead guard: `*`/`/` is only consumed as a unit separator when the immediately following token is an `Identifier`. Added `NextTokenKind()` helper and 3 parser tests (`5 m * 3`, `5 m / 2`, `9.8 m/s^2 * 2`). | ✓ tests pass |
| 3 | Low | `UnitExpr` (an internal AST node) had no explicit arm in the `Evaluate` switch; it fell through to the generic `unhandled node` catch-all | Added explicit `UnitExpr => throw new InvalidOperationException(...)` arm mirroring the `LetBinding`/`Program` guard pattern. No behaviour change for valid programs. | ✓ tests pass |
| 4 | Low | No property tests for `UnitDimension` algebra despite CLAUDE.md requiring property tests for unit algebra; tests would have caught finding #1 | Created `UnitDimensionPropertyTests.cs` with `[Property]` tests: `Pow(0)` is dimensionless with Scale=1; `Pow(n)` Scale law; `Pow(-n)` inverse scale law; `Combine` exponent-addition identity. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings) |
| `dotnet test` | PASS (832 Core + 226 Integration + 136 Golden + 70 Repl + 9 IO) |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core) | 96.5% (well above 80% minimum) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 8542856 | fix(units): correct Scale computation in UnitDimension.Pow for negative exponents | #1 |
| 21ad007 | fix(parser): add lookahead guard in ParseUnitExpr to stop greedy *// consumption | #2 |
| 5c8afd2 | fix(evaluator): add explicit UnitExpr guard arm; add FsCheck property tests | #3, #4 |

## Summary
4/4 findings resolved. 0 deferred.
