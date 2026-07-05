# Code Review: P2-015

**Task:** Preserve unit and unit-mismatch checking when a NaN operand appears in binary arithmetic
**Reviewer:** AI
**Date:** 2026-07-05
**Branch:** feature/P2-015-nan-unit-preservation
**Iteration:** 2 (post-improvement re-review)

## Verdict: PASS

## Findings

None.

## Verification of Iteration-1 Fix (Finding #1, Critical)

Iteration 1 flagged that `CombineNaNUnit`'s `Pow` arm short-circuited to `null` whenever the
exponent operand was a `NaNValue`, without checking whether that NaN exponent carried a unit —
silently suppressing the "exponent must be dimensionless" `UnitMismatch` check for `5 ^ NaN kg` /
`5 ^ NaN m`. Commit `5d5aeb7` fixed this by extracting a `PowNaNUnit` helper
(`src/Calc.Core/Evaluation/Evaluator.cs:1983-1988`) that delegates unconditionally to
`UnitArithmetic.CombinePower`, passing a dummy `0m` for the exponent's magnitude only when the
exponent is `NaN` (since `ToDecimalOperand` throws a programmer-bug exception for `NaNValue`).

Re-verified by reading `UnitArithmetic.CombinePower` (`src/Calc.Core/Units/UnitArithmetic.cs:178-222`):
the exponent-unit-nullity check (`if (exponentUnit is not null) throw ...`) runs unconditionally
**before** `exponentValue` is ever read, so the dummy `0m` is provably inert whenever the exponent
carries a unit — the fix cannot accidentally suppress the check it was built to restore. Traced
all four NaN/Pow combinations by hand against the implementation and confirmed each matches the
non-NaN control:
- `5 ^ NaN m`, `5 ^ NaN kg`, `NaN ^ (2 m)` → `UnitMismatch` (unit-bearing exponent, regardless of
  which side is NaN) — locked by `Eval_NaNPowUnitBearingExponent_RaisesUnitMismatch`.
- `(NaN m) ^ 2` → `NaN m^2` (unit-bearing base, concrete integer exponent) — locked by
  `Eval_NaNBasePow_IntegerExponent_PreservesUnitSquared`.
- `(NaN m) ^ 2.5` → `UnitMismatch` (unit-bearing base, non-integer exponent) — locked by
  `Eval_NaNBasePow_FractionalExponent_RaisesUnitMismatch`.
- `5 ^ NaN`, `NaN ^ 2`, `2 ^ NaN` (all dimensionless) → unaffected, still bare `NaN` — locked by
  `Eval_NaNPowDimensionless_StaysBareNaN` (regression guard against the fix itself).

Independently re-ran the built binary for the four combinations above plus the two non-NaN
controls (`5 ^ 2 m`, `(5 m) ^ 2.5`) and confirmed identical exit codes/messages. Also hand-traced
the previously-untested combination where **both** operands are NaN with the exponent carrying a
unit (`NaN m ^ NaN kg`) — `PowNaNUnit` still raises `UnitMismatch` because `CombinePower` sees
`exponentUnit = kg` and throws before the dummy `0m` is read. This confirms the fix is a genuine
structural correction (always delegating to the same `CombinePower` entry point the non-NaN path
uses), not a narrow patch for the two reported repro cases.

**One pre-existing, documented, out-of-scope quirk remains and is correctly left unchanged:**
`(5 m) ^ NaN` (unit-bearing base, *dimensionless* NaN exponent) still drops the base's unit and
returns a bare `NaN` — identical to its behavior before this entire task, on `main`. This is
because an unknown (NaN) exponent makes the resulting dimension fundamentally undeterminable in a
system that requires integer exponents for unit powers; there is no principled unit to assign.
It is not required by any of the task's four behaviors, not part of the spec's `NaN m + 5 m`
example, and is explicitly called out in both the plan's Risk section and the improvement report
as an acknowledged, unaffected pre-existing behavior. Confirmed via `git diff` and by hand-tracing
`PowNaNUnit`/`CombinePower` that this exact code path is unreached by the fix (it only changes
behavior when `exponentUnit is not null`). Not a finding.

## Fresh Full-Pass Audit (per pipeline instruction — not limited to re-checking Finding #1)

**Checked for an analogous gap in the `Div` and `Mul` arms**, since both are structured as
"delegate to `UnitArithmetic` with the NaN operand's unit," the same shape that hid the Pow bug.
Read `UnitArithmetic.CombineMultiplicative` in full
(`src/Calc.Core/Units/UnitArithmetic.cs:91-163`) and `TemperatureRules.RejectIfScalingAbsolute`
(`TemperatureRules.cs:138-157`): **neither ever reads a runtime magnitude from either operand** —
both operate exclusively on `UnitDimension?` (the unit's static dimension-vector/scale/offset),
never on the operand's numeric value. This is the structural reason Pow was uniquely vulnerable:
`CombinePower` is the only one of the three that needs an actual `decimal` exponent value (to
check "is the exponent an integer?"), which is precisely the value that cannot be extracted from a
NaN operand. Div (`CombineNaNUnit`'s inline `sign: -1` arm) and Mul (`MultiplicativeNaNUnit`) pass
only `.Unit` through, so there is no equivalent "value I can't extract" hazard for either — the
class of bug from Finding #1 cannot recur there. Verified this isn't merely theoretical by running
the built binary for the case that most resembles the Pow hazard — an absolute-temperature operand
combined with NaN under `*`/`/`/`+` — and confirming behavior matches the non-NaN control exactly
(`20 degC * 5` and `NaN degC * 5` both raise `UnitMismatch` for scaling an absolute temperature;
`20 degC + 5 deltaC` and `NaN degC + 5 deltaC` both succeed as `... degC`).

**Checked Sites 2/3 (`ApplyScalarBinary`/`ApplyElementBinary`) for the same class of gap.**
`ApplyScalarBinary` only dispatches Add/Sub/Mul/Div — no Pow arm exists there, so there is no
NaN/Pow-unit interaction to check. `ApplyElementBinary` *does* dispatch `Pow`/`DotPow` (to
`PowerElement`), but its NaN short-circuit (`Evaluator.cs:2429-2432`) never calls
`UnitArithmetic.CombinePower` at all, for any operator — by design. Traced this up to the
container level (`CombineVectorElementwise`, `Evaluator.cs:2340-2380`) and confirmed the explicit,
pre-existing comment there: `.^ -> unchanged, unit-less (unit-bearing base under .^ is out of
scope here)`. The container never computes a unit for `.^` regardless of whether any element is
NaN, so there is no unit-mismatch check for elementwise power to suppress in the first place —
this is an existing, documented limitation (tracked separately, referenced as P3-019 in code
comments), not a gap introduced or masked by P2-015.

**Checked `AdditiveNaNUnit`'s one-side-null shortcut for silent error suppression beyond the
task's four intended behaviors.** `AdditiveNaNUnit` returns `left ?? right` immediately when
either side is null, skipping `TemperatureRules.ApplyAdditive` entirely in that case — unlike the
non-NaN path, which always calls `ApplyAdditive` first regardless of nullity. Traced whether this
could suppress an error the "fully mirrored" ordering would raise: `ApplyAdditive` **never throws**
when exactly one side is null (confirmed by reading all four branches of
`TemperatureRules.cs:56-124`); it only throws when both sides are non-null. So the shortcut and
the "call `ApplyAdditive` unconditionally" ordering are provably equivalent for one-null inputs —
no suppressed error, and this exactly implements the plan's documented design decision that
`NaN + 5 m` / `5 m + NaN` must succeed even though the analogous non-NaN `10 + 5 m` correctly
throws `UnitMismatch` (spec's blanket "NaN + x → NaN" intentionally overrides the generic
dimensionless-mismatch rule for NaN operands only).

**Found and traced a pre-existing, out-of-scope bug while stress-testing the additive path**
(not a P2-015 finding — confirmed identical on `main` via a throwaway worktree, unrelated to this
diff): `20 degC + 5 s` incorrectly succeeds as `25 degC` (exit 0) instead of raising
`UnitMismatch` — `TemperatureRules.ApplyAdditive` checks only `IsAbsolute(left/right)`, not full
dimensional compatibility, so pairing an absolute temperature with a dimensionally-unrelated unit
(seconds) is wrongly accepted. `NaN degC + 5 s` reproduces the identical (buggy) answer
(`NaN degC`), which is the **correct outcome for this task** — P2-015's job is to mirror the
non-NaN path's unit logic for NaN operands, not to fix unrelated pre-existing bugs in
`TemperatureRules` (a file untouched by this diff). Not filed as a P2-015 finding; worth a
separate backlog entry if the team wants `TemperatureRules.ApplyAdditive` to check full
dimensional compatibility between the "difference" operand and the absolute unit's underlying
dimension, but that is orthogonal to NaN handling and pre-dates this task.

**Golden corpus diff sanity-checked programmatically**: despite a large line-count diff in
`tests/Calc.Golden.Tests/golden-examples.tsv` (414 lines), a script comparing removed vs. added
rows by input key confirmed **zero** existing input/expected pairs changed value — the diff is
entirely line-number-reference churn from four new rows being inserted mid-file (which shifts the
`docs/golden/examples.md:N` line references of every later existing entry) plus the four new rows
themselves. No regression risk.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All arithmetic paths raise `CalcError`/`ErrorKind.UnitMismatch` at the correct points; no bare exceptions for expected failures; Finding #1 (the one gap) is fixed and verified. |
| Input Validation | PASS | All NaN × unit × operator combinations (Add/Sub/Mul/Div/Pow/Mod, base-NaN/exponent-NaN/both-NaN, unit/dimensionless) traced and behave correctly or match documented pre-existing behavior. |
| Naming | PASS | `CombineNaNUnit`/`AdditiveNaNUnit`/`MultiplicativeNaNUnit`/`PowNaNUnit` are PascalCase, non-stuttering, consistently named; private helpers use regular comments (correct — no XML docs required for non-public members). |
| Code Organization | PASS | All new code confined to `Calc.Core/Evaluation/Evaluator.cs`, calls only existing `Units` helpers; no I/O boundary violation; 0 build warnings; `dotnet format --verify-no-changes` clean. |
| Correctness | PASS | Pow fix verified correct and complete by direct code reading (not just re-running the reported repro) plus hand-traced combinations beyond the reported cases; Div/Mul confirmed structurally immune to the same bug class; Sites 2/3 confirmed correct no-ops by design. |
| Test Quality | PASS | Table-driven `[Theory]` tests for the fixed behavior plus dedicated regression locks for the previously-uncovered correct cases (`(NaN m) ^ 2`, `(NaN m) ^ 2.5`) and the unaffected dimensionless cases; golden + integration coverage present for text/JSON/error paths. |

## Test Coverage
- Coverage: 94.7% (line, project-wide via `ci-local.sh`), well above the 80% minimum.
- All four task behaviors have dedicated tests (unit, golden, and integration level).
- Iteration-1 Pow gap now has explicit unit-test coverage (`Eval_NaNPowUnitBearingExponent_RaisesUnitMismatch`, `Eval_NaNBasePow_IntegerExponent_PreservesUnitSquared`, `Eval_NaNBasePow_FractionalExponent_RaisesUnitMismatch`, `Eval_NaNPowDimensionless_StaysBareNaN`).
- No missing coverage identified for anything in scope of this task.

## Summary

The iteration-1 Critical finding (the Pow arm silently suppressing the exponent-must-be-dimensionless
check for a unit-bearing NaN exponent) is fixed correctly and completely — `PowNaNUnit` delegates
unconditionally to the same `UnitArithmetic.CombinePower` entry point the non-NaN path uses, so the
fix is structural rather than a narrow patch, and holds for all four base/exponent NaN combinations
including ones not in the original repro. A fresh full-pass audit (not limited to re-checking Finding
#1) found no analogous gap in Div or Mul — both are structurally immune to this bug class because
`CombineMultiplicative`/`RejectIfScalingAbsolute` never need a runtime magnitude, unlike
`CombinePower`. Sites 2/3 parity, the additive one-null shortcut, and the golden corpus diff were
each independently re-verified. One pre-existing, dimensionally-unrelated bug in
`TemperatureRules.ApplyAdditive` (`20 degC + 5 s` wrongly succeeds) was discovered and confirmed
identical on `main`, unrelated to this diff, and correctly out of scope for P2-015.

## Build/Test Gate

- `./scripts/ci-local.sh`: PASS (build 0 warnings/0 errors, 3,878 tests passed, coverage 94.7%, format clean, smoke 22/22, golden corpus fresh).
