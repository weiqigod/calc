# Code Review: P4-008

**Task:** JSON output completeness: unit-bearing matrices/complex and high-precision repr
**Reviewer:** AI
**Date:** 2026-06-18
**Branch:** feature/P4-006-data-analysis-workflow

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness | `src/Calc.Core/Evaluation/JsonValueFormatter.cs` | 93–97 | `IsLossyThroughDouble` throws `OverflowException` for certain reachable `ScalarValue{IsFloat:true}` values near `Decimal.MaxValue`. The cast `(decimal)double.Parse(roundtrip, ...)` overflows when the double representation rounds up beyond the decimal range. Reproduced: `79228162514264337000000000000 / 1.0 --format json` → `Error[runtime] Value was either too large or too small for a Decimal.` (exit 3), while the same expression without `--format json` succeeds with exit 0. The root cause is that `double(Decimal.MaxValue - n)` for small n yields `"7.922816251426434E+28"` whose `decimal.Parse` then overflows. | Wrap the `(decimal)double.Parse(...)` cast in `IsLossyThroughDouble` with a `try/catch (OverflowException)`, returning `true` (lossy) when overflow occurs — if the double value can't even fit back into decimal, the round-trip is certainly lossy. |
| 2 | Medium | Test Quality | `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | — | No test covers the near-`Decimal.MaxValue` overflow scenario in `IsLossyThroughDouble`. The bug in finding #1 has no failing test to catch it. | Add a regression test: `Assert.Equal("79228162514264337000000000000", JsonValueFormatter.ReprOf(EvaluateLast("79228162514264337000000000000 / 1.0")))` (after the fix, this should return the repr string rather than throwing). |
| 3 | Medium | Test Quality | `tests/Calc.Integration.Tests/CliTests.cs` | — | No integration test covers the crash scenario: `--format json` on a near-`Decimal.MaxValue` float expression. Without this, the regression can silently reappear. | Add a test: `RunCli("-e", "79228162514264337000000000000 / 1.0", "--format", "json")` → `Assert.Equal(0, r.ExitCode)` and verify the result contains `"repr"`. |
| 4 | Low | Code Quality | `src/Calc.Core/Evaluation/JsonValueFormatter.cs` | 93–101 | `IsLossyThroughDouble(s.Value)` is computed twice per high-precision value: once inside `ReprOf` and once inside `MachineValue` (both called from the envelope's `if` branch). This is wasteful for the common non-lossy path as well. | Cache the `ReprOf` result and pass it to a `MachineValueForRepr(repr, value, precision)` overload, or refactor the envelope to call `IsLossyThroughDouble` once and branch on the result. (Minor — correctness is unaffected on the non-crash path.) |
| 5 | Low | Documentation | `src/Calc.Core/Evaluation/JsonValueFormatter.cs` | 93 | `IsLossyThroughDouble` has no XML doc comment (`///`), and it does not note the `OverflowException` risk in its (missing) doc. After the fix, the doc should note when overflow may arise and how the method handles it. | Add a `///` XML summary explaining the predicate semantics and that the `OverflowException` path is treated as `lossy = true`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | `IsLossyThroughDouble` lets `OverflowException` propagate uncaught, reaching the CLI safety net as an unmodelled runtime error. For expected domain edges (values whose double representation overflows decimal), a `CalcError` or at minimum a guarded `try/catch` is required. The same input should not give exit 0 in text mode and exit 3 in JSON mode. |
| Input Validation | PASS | All public entry points (`ReprOf`, `MachineValue`, `FormatValue`, `UnitOf`) are non-nullable by type and behave correctly for empty vectors, NaN, booleans, and strings. |
| Naming | PASS | `PascalCase` for public methods, `camelCase` for locals, `_camelCase` is not needed (no private fields). No stuttering qualifiers. |
| Code Organization | PASS | No I/O or filesystem imports in `Calc.Core`. Module boundary holds. Dependency flow is intact. `ReprOf` and `MachineValue` are correctly public for the test project to access. |
| Correctness | FAIL | The lossy-predicate logic is correct for the normal range; the bug is the unguarded near-maximum decimal boundary. All six behaviors from the task YAML are correctly implemented for reachable non-crashing inputs. The spec's last digit discrepancy (`…568` vs `…567`) is acknowledged and golden tests lock the real binary output. |
| Test Quality | FAIL | Two coverage gaps: (1) no test for the near-max decimal overflow path; (2) no integration test ensuring `--format json` does not exit 3 for valid near-max float expressions. All other behaviors from the task YAML have corresponding test coverage. |

## Test Coverage
- Coverage: 94.6% (well above the 80% minimum)
- Missing coverage: the near-`Decimal.MaxValue` scalar float path through `IsLossyThroughDouble`

## Summary

The implementation is structurally sound: the dual-emission (`repr` + `value`) feature is correctly implemented for the spec's example values, unit-bearing matrices and complex are properly regression-guarded, and all six task behaviors pass on reachable non-edge inputs. The single correctness defect is a missing `OverflowException` guard in `IsLossyThroughDouble`: decimal values whose IEEE-754 double representation rounds up beyond `Decimal.MaxValue` (e.g. the result of `79228162514264337000000000000 / 1.0`) cause a crash in `--format json` mode while succeeding silently in text mode. Fixing this requires a three-line `try/catch` change in `IsLossyThroughDouble`, accompanied by two new tests (unit + integration).
