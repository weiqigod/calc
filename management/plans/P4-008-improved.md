# Improvement Report: P4-008

**Task:** JSON output completeness: unit-bearing matrices/complex and high-precision repr
**Date:** 2026-06-18
**Review:** management/reviews/P4-008-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `IsLossyThroughDouble` throws `OverflowException` for near-`Decimal.MaxValue` float values, causing `--format json` to exit 3 while text mode exits 0 | Wrapped `(decimal)double.Parse(...)` in `try/catch (OverflowException)`, returning `true` (lossy) on overflow. If the double form can't fit back into decimal, the value is definitively not preserved. | ✓ tests pass |
| 2 | Medium | No unit test for the near-`Decimal.MaxValue` overflow path in `IsLossyThroughDouble` | Added `ReprOf_NearDecimalMaxValueFloat_ReturnsExactDecimalStringNotOverflow` fact in `JsonValueFormatterTests.cs`. Written RED first (threw `OverflowException`), turned GREEN after fix #1. | ✓ tests pass |
| 3 | Medium | No integration test covering the `--format json` crash for near-max float expressions | Added `Cli_JsonFormat_NearDecimalMaxValueFloat_DoesNotCrashExit0` in `CliTests.cs`. Written RED first (exited 3), turned GREEN after fix #1. | ✓ tests pass |
| 4 | Low | `IsLossyThroughDouble(s.Value)` called twice per high-precision value (once in `ReprOf`, once in `MachineValue`) | Added `MachineValue(CalcValue, int, string?)` 3-arg overload that trusts the already-computed `repr`. The envelope (`JsonOutputFormatter`) now passes `repr` from the `ReprOf` call directly into `MachineValue`, eliminating the duplicate predicate evaluation on the lossy path. | ✓ tests pass |
| 5 | Low | `IsLossyThroughDouble` had no XML doc comment and did not note the `OverflowException` risk | Added `///` XML summary documenting the predicate semantics and the overflow-as-lossy contract. | ✓ tests pass |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS |
| `dotnet test` | PASS |
| `dotnet format --verify-no-changes` | PASS |
| Coverage (Calc.Core) | 96.5% |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 39b3a89 | fix(json): guard IsLossyThroughDouble against OverflowException near Decimal.MaxValue | #1, #2, #3, #4, #5 |

## Summary
5/5 findings resolved. 0 deferred.
