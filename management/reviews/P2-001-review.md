# Code Review: P2-001

**Task:** Unit foundation: dimension model, registry, and unit attachment parsing
**Reviewer:** AI
**Date:** 2026-06-16
**Branch:** feature/P2-001-unit-foundation

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | `CalcError(ErrorKind.UnknownUnit, ...)` raised at the correct column with did-you-mean suggestion (Levenshtein via `StringDistance.ClosestMatch`). `ErrorKind.Parse` raised for malformed unit expressions and out-of-range exponents. `InvalidOperationException` used correctly for programmer-bug guards (`UnitExpr` evaluated directly, `FunctionValue` in formatter). No swallowed exceptions. |
| Input Validation | PASS | Range guard `if (e < 1 \|\| e > 20)` in `ParseUnitAtom` prevents silent `long → int` truncation for large exponents. All boundary cases (`^0`, `^21`, `^2147483648`, `^4294967296`) raise `Error[parse]`. Empty expressions, dimensionless numbers, and arithmetic operators following a unit all handled correctly via the `TryAttachUnit` guard and `NextTokenKind()` lookahead. |
| Naming | PASS | `PascalCase` types/members, `_camelCase` private fields; no redundant qualifiers; XML doc comments on all public types and members; `IEnumerable<string> Names` correctly named. |
| Code Organization | PASS | `Calc.Core` has zero I/O or console dependencies; `UnitRegistry`/`UnitDimension` are pure; dependency flow respected (`Calc.Core → nothing`). `UnitExpr` has an explicit guard arm in `Evaluate` switch. `Evaluator._units` and `Parser._units` are both default-seeded, consistent. |
| Correctness | PASS | `UnitDimension.Pow` correctly computes scale for negative exponents (loop starts at `1m`, runs `|exp|` iterations, multiplies for positive / divides for negative). `Combine` correctly adds/subtracts exponent vectors and multiplies/divides scales. `BuildUnitDimension` correctly folds factors. `ParseUnitExpr` lookahead guard prevents greedy consumption of arithmetic `*`/`/`. `(5 m)^2` parses as `BinaryOp(Pow, UnitAttachment(5,m), 2)` — unit arithmetic deferred to P2-002 as designed. All four task observables produce correct output with exit 0; `5 zorp` raises `Error[unknown-unit]` with exit 3. |
| Test Quality | PASS | Parser tests cover all 7 task behaviors plus edge cases (dimensionless, lookahead guard, out-of-range exponents). Evaluator tests cover all three observable expressions plus dimensionless. Formatter tests cover unit suffix, compound unit, and no-unit unchanged. Integration tests exercise the real binary for all observables plus unknown-unit error and help text. Golden tests lock `5 m`, `9.8 m/s^2`, `30 km/h` to the corpus. Property tests (`UnitDimensionPropertyTests`) cover `Pow(0)` identity, positive exponent scale law, negative exponent inverse scale law, and `Combine` exponent-addition identity. Behavior 7 (number-unit boundary) verified implicitly by `Parse_NumberWithUnit_ProducesUnitAttachment` confirming `UnitAttachment.Value` is a `NumberLiteral`. |

## Test Coverage
- Coverage: 94.8% (well above 80% minimum)
- Missing coverage: none identified in changed files

## Summary

All five findings from the two prior review iterations are fully resolved. The implementation is correct: `UnitDimension.Pow` handles negative-exponent scale inversion, `ParseUnitExpr` uses a lookahead guard to prevent greedy arithmetic operator consumption, the evaluator has an explicit `UnitExpr` guard arm, FsCheck property tests cover the unit algebra laws, and large unit exponents are range-guarded to prevent silent `long → int` truncation. The task delivers all four observables (`5 m`, `9.8 m/s^2`, `30 km/h`, `5 zorp` → exit 3), meets all DoD items, and CI passes with 1280 tests and 94.8% coverage.
