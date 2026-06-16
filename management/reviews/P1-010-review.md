# Code Review: P1-010

**Task:** Trig + inverse trig, exp/log/ln/log10, round(x[,n])
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P1-010-trig-exp-log-round
**Iteration:** 2 (post-improve)

## Verdict: PASS

## Findings

No findings. All 5 findings from iteration-1 review have been resolved and verified.

### Iteration-1 Resolution Confirmation

| # | Severity | Finding | Resolution | Verified |
|---|----------|---------|------------|---------|
| 1 | Medium | `tan(pi/4)` → `"1"` (integer), spec requires `"1.0"` | `FromRoot` now uses a two-stage check: double exact-integer OR decimal scale=0. `tan(pi/4)` decimal has scale=1 → stays `ScalarValue(1.0m, IsFloat:true)` → `"1.0"` | ✓ binary confirms `1.0` |
| 2 | Medium | `log10 -1` domain error message said `"log is defined only..."` | `Log10(arg, span, name)` now uses `name` in the message; table entries pass `"log"` and `"log10"` respectively | ✓ binary confirms `"log10 is defined only for positive arguments"` |
| 3 | Medium | No tests for `log10` domain violations | Added `[InlineData("log10 -1")]`, `[InlineData("log10 0")]` to `Run_DomainViolation_RaisesDomain`; added `Run_Log10OfNegative_ErrorMessageContainsLog10` fact | ✓ tests pass |
| 4 | Low | No tests for invalid `round` places (negative, non-integer, >28) | Added `Run_RoundInvalidPlaces_RaisesDomain` theory with 3 inline cases | ✓ tests pass |
| 5 | Low | `round(x, 0)` → `"3.0"` vs `round(x)` → `"3"` inconsistency | 2-arg `Round` path now returns `IntegerValue` when `places == 0` and result fits in `long` | ✓ `round 3.7 0` == `round 3.7` == `"4"` |

### Pipeline-Prompt Checks (all five must hold simultaneously)

| Expression | Expected | Actual |
|------------|----------|--------|
| `tan (pi/4)` | `1.0` | `1.0` ✓ |
| `log 1000` | `3` | `3` ✓ |
| `ln (exp 3)` | `3` | `3` ✓ |
| `sqrt 49` | `7` | `7` ✓ |
| `sin (pi/6)` | `0.5` | `0.5` ✓ |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All domain errors raise `CalcError` with `ErrorKind.Domain`, `SourceSpan`, and descriptive messages. `log10` domain error now correctly identifies itself by name. Arity errors use `CalcError(ErrorKind.Arity)`. `DomainOrType` raises `ErrorKind.Type` for non-numeric inputs. No swallowed exceptions. |
| Input Validation | PASS | Null inputs impossible (non-nullable types). `asin`/`acos` domain-guard before double call. `ln`/`log`/`log10` guard `x <= 0` before double call. `round` validates places (`[0, 28]`, whole number). `ToDecimal` in BuiltinFunctions rejects non-numeric types with `ErrorKind.Type`. |
| Naming | PASS | PascalCase types/members, camelCase locals/params. XML doc comments on all public types and members (`BuiltinFunctions`, `Names`, `IsBuiltin`, `Apply`) and on the relevant private trig/log methods. No stuttering or redundant qualifiers. |
| Code Organization | PASS | All changes confined to `Calc.Core` with zero I/O, console, or filesystem dependencies. `FromRoot`/`FromDouble` are pure computation helpers. Dependency flow maintained: `Calc.Core` is a leaf. |
| Correctness | PASS | The `FromRoot` two-stage check is empirically correct (verified at the `Decimal.GetBits` level): `tan(pi/4)` decimal scale=1 → float; `log(1000)` and `ln(exp(3))` decimal scale=0 → integer. All 7 task YAML behaviors verified against the real binary. `round` uses `MidpointRounding.ToEven` (banker's rounding) throughout. |
| Test Quality | PASS | Unit tests cover happy path, domain errors (`log`, `log10`, `ln`, `asin`, `acos`), invalid `round` places, arity errors (0 and 2+ args), and overflow. Property tests cover: Pythagorean identity, `ln(exp(x))` round-trip, `log10(10^n)` round-trip, `round(x, 0)` ≡ `round(x)`. Integration tests cover all 7 behaviors plus domain errors from the real binary. 77 golden tests from the pre-existing corpus pass. |

## Test Coverage

- Coverage: 96.2% (min 80% gate: PASS)
- Total tests: 660 (437 Core, 134 Integration, 77 Golden, 12 Repl)
- Missing coverage: none identified

## Summary

All 5 iteration-1 findings have been resolved cleanly. The `FromRoot` decimal-scale discriminator is the correct mechanism for distinguishing `tan(pi/4)` (scale=1, fractional storage → float `"1.0"`) from `log(1000)` (scale=0, integer storage → integer `"3"`) — this is verified at the `Decimal.GetBits` level and confirmed by direct binary invocations. The `log10` domain error message now correctly identifies the function by name. All task YAML behaviors are verified against the real binary. The implementation is clean, correct, and well-tested. No new findings.
