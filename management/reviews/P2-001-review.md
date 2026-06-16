# Code Review: P2-001

**Task:** Unit foundation: dimension model, registry, and unit attachment parsing
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-001-unit-foundation

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Medium | Correctness | `src/Calc.Core/Parsing/Parser.cs` | 586 | `(int)e` cast silently truncates a `long` unit exponent. For `e = 2147483648L` (2^31) the cast wraps to `int.MinValue`; the subsequent `sign * (int)e` feeds `int.MinValue` into `Math.Abs` which throws `OverflowException`, surfacing as `Error[runtime]` instead of `Error[parse]`. For `e = 4294967296L` (2^32) the cast wraps to 0, producing a dimensionless value that falsely displays with the unit suffix (e.g. `5 m^4294967296` outputs `5 m^4294967296` with exit 0 but the dimension vector is `{Length:0}`) — a silent wrong answer. | Add a range guard immediately after the `Advance()` for the exponent token: `if (e < 1 || e > 20) throw new CalcError(ErrorKind.Parse, expToken.Span, $"unit exponent must be between 1 and 20");` (20 is a conservative practical ceiling; SI physics uses at most 3–4). This converts both the runtime-exception path and the silent-wrap path into well-formed `Error[parse]` at the right span. Alternatively, guard with `checked { exponent = sign * (int)e; }` and catch `OverflowException` to convert it to a `CalcError`. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError(ErrorKind.UnknownUnit, ...)` raised at the correct column; did-you-mean suggestion via Levenshtein; no swallowed exceptions for the in-range cases; parse errors use `ErrorKind.Parse`. The unchecked cast (finding #1) can produce an `Error[runtime]` for out-of-range exponents — wrong kind. |
| Input Validation | FAIL | Large unit exponents (`5 m^2147483648`, `5 m^4294967296`) are not validated; one produces `Error[runtime]` (wrong error kind), the other silently produces wrong output with exit 0 (finding #1). |
| Naming | PASS | `PascalCase` for types and members, `_camelCase` for private fields; no stuttering; XML doc comments on all public types and members. |
| Code Organization | PASS | `Calc.Core` has zero I/O or console dependencies; `UnitRegistry`/`UnitDimension` are pure; dependency flow respected; explicit `UnitExpr` guard arm added to `Evaluate` switch. |
| Correctness | FAIL | Silent `long → int` wrap for large unit exponents causes wrong dimension computation or a runtime exception (finding #1). All other dimension algebra (`Combine`, `Pow`, compound unit assembly) is correct — prior finding #1 (Scale bug) is fully fixed and validated by new tests. |
| Test Quality | PASS | Property tests added (`UnitDimensionPropertyTests`); Scale tests added for negative and zero exponents; lookahead guard tests added for `5 m * 3`, `5 m / 2`, `9.8 m/s^2 * 2`; all 4 prior findings have regression tests. Missing: a test for large exponents that would catch finding #1. |

## Test Coverage
- Coverage: 94.8% (well above 80% minimum)
- Missing coverage: Large-exponent path in `ParseUnitAtom` (the `(int)e` cast for `e > int.MaxValue`).

## Summary

All four findings from the iteration-1 review are fully resolved: `UnitDimension.Pow` now correctly computes Scale for negative exponents; `ParseUnitExpr` uses a lookahead guard to prevent greedy consumption of arithmetic `*`/`/`; `UnitExpr` has an explicit evaluator guard arm; and FsCheck property tests cover the unit algebra laws. One new finding was uncovered in iteration 2: the `(int)e` cast for unit exponents in `ParseUnitAtom` silently truncates `long` values above `int.MaxValue`, producing either a misleading `Error[runtime]` (for 2^31) or a silent wrong answer with exit 0 (for 2^32). This is a medium-severity correctness issue that should be fixed before the task is marked done.
