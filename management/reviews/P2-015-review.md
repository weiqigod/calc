# Code Review: P2-015

**Task:** Preserve unit and unit-mismatch checking when a NaN operand appears in binary arithmetic
**Reviewer:** AI
**Date:** 2026-07-05
**Branch:** feature/P2-015-nan-unit-preservation

## Verdict: FAIL

## Findings

| # | Severity | Category | File | Line | Finding | Recommendation |
|---|----------|----------|------|------|---------|---------------|
| 1 | Critical | Correctness | `src/Calc.Core/Evaluation/Evaluator.cs` | 1935-1938 | `CombineNaNUnit`'s `Pow` arm short-circuits to `null` whenever the **exponent** operand is a `NaNValue`, without checking whether that NaN exponent carries a unit. This silently suppresses the "exponent must be dimensionless" `UnitMismatch` check that the non-NaN Pow path (`Evaluator.cs:1798-1813`, via `UnitArithmetic.CombinePower`) always raises for a unit-bearing exponent. Confirmed live and reachable with no parens needed: `calc -e "5 ^ NaN kg"` and `calc -e "5 ^ NaN m"` both print `NaN` with exit code 0, while the non-NaN control `calc -e "5 ^ 2 m"` correctly raises `Error[unit-mismatch] ... the exponent must be dimensionless` with exit code 3. This is exactly the class of bug P2-015 exists to fix — a NaN operand silently swallowing a genuine incompatible-unit error — and it directly contradicts the new code comment at `Evaluator.cs:1736` ("a genuine incompatible-unit combination still raises UnitMismatch"). The plan's own Risk/Edge-Cases section (plan lines 590-594) discusses the `right is NaNValue` guard only in terms of avoiding the `ToDecimalOperand(NaN)` crash, never considering that the NaN exponent itself might carry a unit — this is precisely a "NaN/unit combination the plan didn't consider." `CombinePower` performs its unit-nullity check (`exponentUnit is not null → throw`) *before* it ever inspects the exponent's magnitude (`UnitArithmetic.cs:184-192`), so the check does not require extracting a decimal value from the NaN operand — it is fully hoistable ahead of the "exponent is NaN" branch. | Check `right.Unit is not null` and raise the same `ErrorKind.UnitMismatch` ("the exponent must be dimensionless...") *before* falling back to the `right is NaNValue ? null : ...` short-circuit, e.g. restructure the `Pow` arm so the unit-nullity check runs unconditionally first (mirroring `CombinePower`'s own internal ordering), and only the magnitude/integer-exponent check is skipped when the exponent is NaN. Add regression tests: `5 ^ NaN m` (and the reverse-styled `NaN ^ (2 m)`) → `UnitMismatch`; and cover the currently-untested-but-correct `(NaN m) ^ 2` → `NaN m^2` / `(NaN m) ^ 2.5` → `UnitMismatch` cases from the plan's Risk section, none of which have any test today (`grep -n "Pow\|\\^" tests/Calc.Core.Tests/EvaluatorTests.cs \| grep -i nan` only matches the two pre-existing dimensionless cases `NaN ^ 2` / `2 ^ NaN`). |

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | FAIL | See Finding #1 — a genuine `UnitMismatch` is silently suppressed for `<x> ^ (NaN <unit>)`, i.e. an expected failure mode is not raised. All other error paths (additive mismatch, temperature rules, division/modulo-by-zero) are correctly raised as `CalcError` with the right `ErrorKind`, reusing existing helpers rather than duplicating logic. |
| Input Validation | PASS | NaN/unit/dimensionless combinations for `+`, `-`, `*`, `/` are handled correctly and verified empirically against non-NaN control expressions (`20 degC + 5`, `20 degC * 5`, `5 m + 5`, etc.) — the NaN paths mirror the non-NaN paths in every case checked except the Pow exponent case above. |
| Naming | PASS | `CombineNaNUnit` / `AdditiveNaNUnit` / `MultiplicativeNaNUnit` follow existing naming conventions; no stuttering; private helpers appropriately commented (not XML-doc'd, correctly so since they are private). |
| Code Organization | PASS | All new code lives in `Calc.Core`, calls only existing `Units` helpers; no I/O boundary violation; `ci-local.sh` reports 0 warnings, `dotnet format --verify-no-changes` clean. |
| Correctness | FAIL | See Finding #1. Everything else checked (additive both-null/both-non-null/incompatible, multiplicative with absolute-temperature rejection, division, vector/matrix element parity at Sites 2/3, unary negation) matches the non-NaN paths exactly, verified both by reading `UnitArithmetic.cs`/`TemperatureRules.cs` and by running the built binary against non-NaN control expressions. |
| Test Quality | FAIL | Tests for behaviors #1-#4 (Add/Sub/Mul, compatible/incompatible units, JSON) are thorough, table-driven, and include integration + golden coverage. However, the `^` operator — despite having dedicated logic in `CombineNaNUnit`'s `Pow` arm and being explicitly discussed in the plan's Risk section — has **zero** test coverage for any NaN+unit combination (base-carries-unit, exponent-carries-unit, or both), leaving the bug in Finding #1 completely undetected by the test suite. |

## Test Coverage
- Coverage: 94.7% (line, project-wide via `ci-local.sh`), well above the 80% minimum.
- Missing coverage: no test exercises `Pow` with a NaN operand that carries a unit, in either position (base or exponent) — the exact gap that let Finding #1 through.

## Summary

The additive, multiplicative, and division NaN/unit paths are correct, well-reasoned, and verified consistent with their non-NaN counterparts (including the trickier absolute-temperature rules) by direct empirical comparison against the built binary. Sites 2/3 (`ApplyScalarBinary`/`ApplyElementBinary`) are a correctly-reasoned no-op parity change, confirmed via `NormalizeVectorUnits`. However, the `Pow` arm of `CombineNaNUnit` silently drops the "exponent must be dimensionless" unit-mismatch check whenever the exponent operand is `NaN <unit>` (e.g. `5 ^ NaN kg` → `NaN`, exit 0, instead of the expected `UnitMismatch`, exit 3) — a real, reachable, silent-wrong-answer bug in the exact category this task exists to close, and one left completely untested. This must be fixed before the task can pass review.
