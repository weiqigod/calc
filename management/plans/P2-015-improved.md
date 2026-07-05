# Improvement Report: P2-015

**Task:** Preserve unit and unit-mismatch checking when a NaN operand appears in binary arithmetic
**Date:** 2026-07-05
**Review:** management/reviews/P2-015-review.md

## Resolved Findings

| # | Severity | Finding | Fix Applied | Verified |
|---|----------|---------|------------|----------|
| 1 | Critical | `CombineNaNUnit`'s `Pow` arm (`Evaluator.cs` ~1935-1938) short-circuited to `null` whenever the exponent operand was a `NaNValue`, without checking whether that NaN exponent carried a unit — silently suppressing the "exponent must be dimensionless" `UnitMismatch` check that the non-NaN Pow path always raises. `5 ^ NaN kg` / `5 ^ NaN m` printed bare `NaN` at exit 0 instead of raising `UnitMismatch` at exit 3, unlike the non-NaN control `5 ^ 2 m`. | Extracted a `PowNaNUnit` helper that delegates unconditionally to `UnitArithmetic.CombinePower`, which checks the exponent's unit-nullity *before* ever reading its magnitude. A NaN exponent's magnitude can't be extracted (`ToDecimalOperand` throws for `NaNValue`), so a dummy `0m` stands in for it — inert when the exponent carries a unit (`CombinePower` throws before reading it), and it reproduces the pre-fix dimensionless-NaN-exponent behavior (`5 ^ NaN`, `NaN ^ 2`, `2 ^ NaN`, `(5 m) ^ NaN`) via `base^0` collapsing to dimensionless. Added regression tests: `Eval_NaNPowUnitBearingExponent_RaisesUnitMismatch` (`5 ^ NaN m`, `5 ^ NaN kg`, `NaN ^ (2 m)`), `Eval_NaNBasePow_IntegerExponent_PreservesUnitSquared` (`(NaN m) ^ 2` → `"NaN m^2"`), `Eval_NaNBasePow_FractionalExponent_RaisesUnitMismatch` (`(NaN m) ^ 2.5`), and `Eval_NaNPowDimensionless_StaysBareNaN` (`5 ^ NaN`, `NaN ^ 2`, `2 ^ NaN` regression lock). | ✓ tests pass; independently verified against the built binary (`5 ^ NaN m` / `5 ^ NaN kg` now exit 3 with the identical message `5 ^ 2 m` produces; `5 ^ NaN`, `5 ^ 2`, `NaN ^ 2`, `2 ^ NaN`, `(NaN m) ^ 2`, `(NaN m) ^ 2.5`, `(5 m) ^ NaN`, `NaN ^ (2 m)` all confirmed unaffected/correct) |

## Out of Scope (Deferred)

No findings deferred. All findings resolved.

(Note: `(5 m) ^ NaN` — a dimensionless NaN exponent on a unit-bearing base — continues to drop the base's unit and return a bare `NaN`, identical to its pre-fix behavior. This was explicitly called out as an existing quirk in the original plan's Risk section and is not part of Finding #1's scope, which is specifically about the exponent-carries-a-unit case; the review's recommended fix and test list do not request changing this case, and changing it would be unrelated scope creep with no task behavior requiring it.)

## Quality Gate

| Check | Result |
|-------|--------|
| `dotnet build` | PASS (0 warnings, 0 errors) |
| `dotnet test` | PASS (3,878 tests: 181 Repl + 460 Golden + 2,413 Core + 187 IO + 637 Integration; 0 failed) |
| `dotnet format --verify-no-changes` | PASS |
| `./smoke/run.sh` | PASS (22/22) |
| `python3 scripts/gen-golden.py --check` | fresh — 348 golden examples |
| `./scripts/ci-local.sh` (authoritative gate) | PASS |
| Coverage | 94.7% (line, project-wide; min 80%) |

## Fix Commits

| Commit | Message | Findings Resolved |
|--------|---------|-------------------|
| 5d5aeb7 | fix(eval): raise UnitMismatch for a unit-bearing NaN exponent in Pow | #1 |

## Summary
1/1 findings resolved. 0 deferred.
