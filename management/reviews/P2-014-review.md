# Code Review: P2-014

**Task:** Allow general expressions as the coefficient in custom unit definitions
**Reviewer:** AI
**Date:** 2026-07-05
**Branch:** feature/P2-014-general-expr-unit-coefficient

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | High | Correctness | `src/Calc.Core/Evaluation/Evaluator.cs` | 848-858 | `CoerceUnitCoefficient` rejects a unit-bearing `ScalarValue` (`ScalarValue { Unit: null } s` vs. the fall-through `ScalarValue => throw ... "must be dimensionless"`) but does **not** apply the same guard to `IntegerValue` (`IntegerValue i => i.Value`, no `Unit: null` check). A coefficient that evaluates to a unit-bearing whole-number value silently has its unit dropped and its magnitude accepted instead of raising `ErrorKind.Type`, contradicting the method's own doc comment ("A unit-bearing value (e.g. a stray `withUnit`... sub-expression)... is rejected"). Reproduced: `unit z2 = (withUnit rad 5) m` registers successfully (exit 0) while the equivalent non-whole-number `unit z = (withUnit rad 5.5) m` correctly raises `Error[type] ... a unit coefficient must be dimensionless` (exit 3). The asymmetry is triggerable because the lexer canonicalizes any whole-valued decimal literal (e.g. `5.0`, `5`) to `TokenKind.Integer`/`IntegerValue` (pre-existing, unrelated behavior), so `withUnit rad <whole-number>` inside a coefficient evaluates to a unit-bearing `IntegerValue` rather than a unit-bearing `ScalarValue`. The codebase's own established idiom for this exact check is a type-agnostic `value.Unit is { }` guard (used in `EvaluateWithUnit` line 607 and elsewhere), which would have caught both cases uniformly. | Change the `IntegerValue` arm to `IntegerValue { Unit: null } i => i.Value`, with a matching `IntegerValue => throw` arm (or, more simply, guard on `value.Unit is not null` once up front before the type-specific switch, mirroring `EvaluateWithUnit`'s existing idiom). Add a regression test (e.g. `Evaluate_IntegerUnitBearingCoefficient_RaisesType` for `unit z2 = (withUnit rad 5) m`) alongside the existing `Evaluate_ComplexCoefficient_RaisesType` test. |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | See finding #1: an expected failure (unit-bearing coefficient) is silently accepted instead of raising `CalcError(ErrorKind.Type, ...)` for the `IntegerValue` case. All other error paths in the diff (division-by-zero, overflow, complex, NaN, non-numeric) correctly raise `CalcError` with `ErrorKind` and a `Hint`. |
| Input Validation | FAIL | Same root cause: the `IntegerValue` branch of `CoerceUnitCoefficient` does not validate that the folded coefficient is dimensionless, unlike the `ScalarValue` branch. |
| Naming | PASS | New members (`ParseCoefficientExpr`, `_inUnitCoefficient`, `CoerceUnitCoefficient`) follow `PascalCase`/`_camelCase` conventions; no stuttering; private members are commented (XML docs not required for private members, consistent with existing file conventions). |
| Code Organization | PASS | Module boundaries respected (`Calc.Core` only); `Parser.cs` still has no dependency on `Evaluation`; `ReadNumericCoefficient` was cleanly deleted with its sole call site in the same commit, no dead code or unused-member warnings. |
| Correctness | FAIL | See finding #1. All four required behaviors (spec §6 `(2*pi/60) rad/s`, bare-literal regression, unparenthesized expression, div-by-zero) are correctly implemented and verified against the real binary; the gap is in an edge case outside the four required behaviors but within the same new function. |
| Test Quality | PASS (with gap) | All four required behaviors have parser-level, evaluator-level, and (for the observable + error case) CLI integration tests; the div-by-zero/complex-coefficient edge cases are also covered. Golden corpus regenerated and fresh. No test exercises a unit-bearing `IntegerValue` coefficient, which is why finding #1 was not caught in `/execute`. |

## Test Coverage
- Coverage: 94.6% line coverage (project-wide, `./scripts/ci-local.sh` gate; min 80%).
- Missing coverage: no test for a unit-bearing coefficient that folds to `IntegerValue` (see finding #1); this is the exact gap that let the bug through.

## Summary
The core feature is implemented cleanly and matches the plan precisely: the parser now recognizes a `(`/number-led coefficient, defers folding to `Evaluator.RegisterUserUnit`, and all four required behaviors (spec §6 example, bare-literal regression, unparenthesized expression, erroring coefficient) pass against the real binary with matching parser/evaluator/CLI tests and a fresh golden corpus. However, static+dynamic verification of the new `CoerceUnitCoefficient` helper surfaced a real correctness bug: it silently accepts a unit-bearing coefficient when the folded value happens to be an `IntegerValue` (e.g. via a nested `withUnit`), while correctly rejecting the equivalent `ScalarValue` case — an inconsistency with the codebase's own established `value.Unit is { }` guard idiom. This is not one of the four required behaviors, but it is a genuine, reproducible silent-wrong-result bug in code introduced by this diff, so per the All-or-Nothing rule the review fails pending a fix (widen the `IntegerValue` arm's guard and add a regression test).
