# Code Review: P5-007

**Task:** --complex on|off and --strict mode: domain errors, dimensionless trig, comparison strictness, underflow warning
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-007-complex-strict-modes

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 410–413 | `atan2` dispatched in the `strict` path but the `strict` flag is NOT forwarded to `Atan2(args[0], args[1], calleeSpan, angle)`. The plan lists `atan2` as a trig function that should receive the strict unit check, but neither y nor x are validated in strict mode. `atan2(5 m, 3 s)` in strict mode silently strips units. | Pass `strict` into `Atan2`; add a `strict` parameter to `Atan2` and call `RequireAngleOrDimensionless` on both `y` and `x` arguments when strict. |
| 2 | Medium | Documentation | `src/Calc.Core/Functions/BuiltinFunctions.cs` | 138 | `Info["sqrt"]` description still says "Promotes a negative real argument to complex." This is no longer universally true — in `--complex off` or `--strict` mode it raises `Error[domain]` instead. The `:info sqrt` REPL output is now misleading. | Update to "Square root. In the default mode, promotes a negative real to complex; in strict or --complex off mode, a negative argument raises Error[domain]." |
| 3 | Low | Test Quality | `tests/Calc.Core.Tests/EvaluatorTests.cs` | 2476–2502 | Underflow warning tests only cover `Mul`. `WarnIfUnderflow` is also wired at `Div` and `Pow` branch points, but no test verifies strict underflow warning for division (`1e-28 / 1e28`) or power (`1e-14 ^ 2`) operations. | Add `Divide_StrictUnderflowToZero_EmitsWarning` and `Power_StrictUnderflowToZero_EmitsWarning` tests to lock all three code paths. |
| 4 | Low | Test Quality | `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | 334–342 | `CommandNames_ContainsAllDispatchedCommands` does not assert `:complex` or `:strict` in its list, even though both are now dispatched commands and are in `CommandNames`. The DoD-mandated separate test `CommandNames_ContainsComplexAndStrict` picks this up, but the original exhaustive-list test should also be updated for completeness and to catch future regressions. | Add `":complex"` and `":strict"` to the list in `CommandNames_ContainsAllDispatchedCommands`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError` with `ErrorKind.Domain` (sqrt), `ErrorKind.UnitMismatch` (trig/log strict), all with spans and hints. No bare exceptions. Did-you-mean not applicable here. |
| Input Validation | PASS | `null` args are prevented by type system (non-nullable params). Empty/blank handled by Session. `sqrt(-1)`, `sin(5 m)`, `5 m < 3 s` all handled per task behaviors. |
| Naming | PASS | `_complex`, `_strict`, `WithComplexStrict`, `WarnIfUnderflow`, `IsPureAngle`, `RequireAngleOrDimensionless`, `RequireDimensionless`, `IsZeroMagnitude` all follow conventions. XML docs on all public members. |
| Code Organization | PASS | `Calc.Core` has no I/O. Underflow warning emitted through `_warnings` builder; stderr writing stays in `Program.cs`. Dependency flow respected. Immutability maintained (`readonly` fields, `With*` copy constructors). |
| Correctness | FAIL | `atan2` strict unit check is missing (Finding #1). All other correctness checks pass: decimal used throughout, `WarnIfUnderflow` guards correctly exclude one-zero-operand cases, comparison incompatible-unit error pre-exists and is correctly commented. |
| Test Quality | FAIL | Missing underflow tests for Div/Pow (Finding #3). `CommandNames_ContainsAllDispatchedCommands` not updated (Finding #4). `atan2` strict unit check has no test at all (corollary of Finding #1). |

## Test Coverage
- Coverage: 94.3% (well above 80% minimum)
- Missing coverage: `atan2` strict-mode unit validation path (dead because the feature isn't implemented — see Finding #1); Div and Pow underflow warning paths are implemented but untested.

## Summary

The core implementation is solid: complex-promotion gating in `sqrt`, strict trig/exp/log unit checks, comparison branch-point documentation, underflow warnings, CLI `--strict` flag, REPL `:complex`/`:strict` commands, Session threading, and golden/integration tests all look correct and well-structured. The two medium findings are both real gaps: `atan2` in strict mode silently drops the unit-validation check that the plan specified (the `strict` flag reaches the dispatch arm but is not forwarded into `Atan2`), and the `:info sqrt` description is now inaccurate. The low findings are test completeness gaps that should be closed before shipping.
