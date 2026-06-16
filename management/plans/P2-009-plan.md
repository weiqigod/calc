# Implementation Plan: P2-009

## Overview
Make `deltaC`/`deltaF` first-class offset-free temperature-difference units and implement
the temperature arithmetic rules (spec §6, lines 466–473) in the `+` / `-` / `*` evaluation
paths: absolute ± difference → absolute, absolute − absolute → difference, and rejection of
absolute + absolute and absolute × scalar with `ErrorKind.UnitMismatch`. Closes the
`temperature` capability.

## Task Details
- **ID:** P2-009
- **Title:** Temperature difference units (deltaC/deltaF) and temperature arithmetic rules
- **Phase:** P2: Units and Conversion
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-008 | toK/toCelsius/toFahrenheit offset-aware temperature conversions | done |

## Key Exploration Findings (drives the plan)

These were established by reading every touched file and empirically probing the current
binary (`dotnet run --project src/Calc.Cli -- -e "..."`):

1. **Delta conversion already works.** `deltaC`/`deltaF` are already present in
   `src/Calc.Core/Units/units.tsv` (rows 44–45) with `Offset = 0`. The existing P2-004
   multiplicative `=>` path therefore already converts them, and the P2-008 offset-guard
   (`if (source.Offset != 0m)` in `Evaluator.EvaluateUnitConversion`) correctly *does not*
   block them. Current actual outputs:
   - `5 deltaC => deltaF` → `9.0 deltaF`
   - `10 deltaF => deltaC` → `5.55555555556 deltaC`
   - `1 deltaC => K` → `1.0 K`
   These are **correct** per the engine's established formatting contract: `=>` results carry
   `IsFloat: true`, so whole numbers render with a trailing `.0` (cf. golden `1 kWh => J #=>
   3600000.0 J`, `7 / 1 #=> 7.0`). The spec's `9 deltaF` / `1 K` / `5.5556 deltaC` are
   *rounded-for-readability descriptions* using `#` (not `#=>`), exactly as P2-004/P2-008
   documented their own conversions. **Decision (open question resolved): lock the real engine
   output as the golden value, not the spec's prettified value.** No conversion-path code change
   is required for P2-009; the delta-conversion work is purely golden + integration coverage.

2. **The arithmetic rules are the real work.** Current actual outputs that are WRONG and must
   change:
   - `25 degC - 20 degC` → `5 degC` **must become** `5 deltaC` (absolute − absolute = difference).
   - `20 degC + 20 degC` → `40 degC` **must become** `Error[unit-mismatch]` exit 3
     ("cannot add two absolute temperatures").
   - `20 degC * 2` → `40 degC` **must become** `Error[unit-mismatch]` exit 3
     ("scaling an absolute temperature is meaningless").
   Current outputs that are already RIGHT and must be preserved:
   - `20 degC + 5 deltaC` → `25 degC` (absolute + difference = absolute). Works today because
     degC and deltaC share the temperature dimension vector AND `Scale = 1`, so the generic
     `CombineAdditive` returns the left unit (degC) with `rightFactor == 1` (no rescale). The
     new pre-check must let this pass through unchanged.
   - `5 deltaC * 2` → `10 deltaC` (scaling a difference is fine). The generic
     `CombineMultiplicative(deltaC, null)` already returns deltaC unchanged.

3. **Absolute vs difference discriminator.** `degC`/`degF` carry `Offset != 0`
   (273.15 / 255.372…). `deltaC`/`deltaF`/`K` carry `Offset == 0`. A "pure temperature"
   dimension is `Temperature == 1` with every other exponent 0 (the helper
   `IsPureTemperatureDimension` already exists privately in `BuiltinFunctions`). For the P2-009
   rules the operative discriminator is **`Offset != 0` on a pure-temperature unit ⇒ absolute**
   (`degC`/`degF`); everything else passing through `+`/`-`/`*` (including `deltaC`/`deltaF`,
   `K`, and all non-temperature units) is handled by the existing generic paths. `K` is
   intentionally *not* treated as "absolute" by these rules: spec §6 frames the rules around
   `degC`/`degF`, and `K` (Offset 0) algebraically behaves like a difference under `+`/`-`, so
   `K + K`, `K - K`, `K * 2` keep working through the generic path with no special-casing —
   this matches the spec, which gives no `K + K` rejection.

4. **Where the offset lives at runtime.** `Evaluator.BuildUnitDimension` preserves the catalog
   `Offset` for the single-atom `[{ Exponent: 1 } only]` shape (degC/degF/deltaC), so a
   `degC`-bearing value reaching `EvaluateBinary` has `Unit.Offset == 273.15`. Verified by the
   existing test `Evaluate_DegCValue_CarriesKelvinOffset`. The rules can therefore inspect
   `left.Unit` / `right.Unit` offsets directly in `EvaluateBinary`.

5. **degC → deltaC mapping for `absolute − absolute`.** The result of `25 degC - 20 degC`
   must carry the *difference* unit `deltaC` (resp. `degF` → `deltaF`). The difference unit
   shares the absolute unit's `Scale` and exponent vector but has `Offset = 0` and the delta
   `DisplayName`. We resolve it from the registry by name (`"delta" + suffix`) so the magnitude
   (already correct: `5`) is stamped with the canonical `deltaC` dimension. Resolving by name
   keeps a single source of truth (units.tsv) for the delta unit's metadata.

6. **Golden mechanism.** `scripts/gen-golden.py` scans ```` ```calc ```` fences for `#=>`
   lines in `calc-unified-spec.md` **and** `docs/golden/*.md`. The spec has **no** ```` ```calc ````
   fences; all golden examples live in `docs/golden/examples.md` (P2-008 added its temperature
   block at lines 316–325). P2-009 golden cases (success only — the corpus has no error-case
   support) go into a new ```` ```calc ```` block in `docs/golden/examples.md`, then
   `python3 scripts/gen-golden.py` regenerates `tests/Calc.Golden.Tests/golden-examples.tsv`
   (the pre-push / CI `--check` gate enforces freshness). Error cases are covered by
   integration + core unit tests instead.

## Architecture Decision

Introduce a small, pure helper **`TemperatureRules`** in `src/Calc.Core/Units/` (mirrors
`UnitArithmetic`: static class, zero I/O, stays inside the `Calc.Core` boundary). It owns the
spec §6 rule logic so `EvaluateBinary` stays a thin dispatcher and the rules are unit-testable
in isolation. The evaluator calls it *before* the generic `CombineAdditive` /
`CombineMultiplicative` for `+` `-` `*` and only when a pure-temperature **absolute** unit
(`Offset != 0`) is involved; otherwise the existing generic path runs unchanged (zero blast
radius for all non-temperature arithmetic).

`TemperatureRules` resolves the difference unit (degC→deltaC, degF→deltaF) via an injected
`UnitRegistry` (the evaluator already owns `_units`), by name, so units.tsv stays the single
source of truth.

## Implementation Steps

### Step 1: `TemperatureRules` helper + its unit tests (pure, smallest blast radius)
**Rationale:** Pure logic with no evaluator coupling; building and testing it first means the
evaluator wiring in Step 2 is a thin, low-risk call into an already-verified function. Nothing
depends on it yet, so it cannot break existing tests.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/TemperatureRules.cs` | create | Pure helper implementing spec §6 add/sub/mul rules |
| `tests/Calc.Core.Tests/Units/TemperatureRulesTests.cs` | create | `[Theory]`/`[Fact]` coverage of every rule + error |

#### New Code (`TemperatureRules.cs`)
```csharp
using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Core.Units;

/// <summary>
/// Temperature-specific arithmetic rules for absolute scales (degC, degF) under
/// <c>+ - *</c> (spec §6, lines 466–473). Absolute temperatures carry a non-zero
/// <see cref="UnitDimension.Offset"/>; difference units (deltaC, deltaF, K) carry
/// Offset 0 and are handled by the generic <see cref="UnitArithmetic"/> path.
/// Pure — no I/O. Lives in Calc.Core.
/// </summary>
public static class TemperatureRules
{
    /// <summary>
    /// True when the unit is a pure-temperature dimension (Temperature == 1, all other
    /// exponents 0) with a non-zero offset — i.e. an ABSOLUTE scale (degC / degF).
    /// deltaC / deltaF / K (Offset 0) are NOT absolute by this rule.
    /// </summary>
    public static bool IsAbsolute(UnitDimension? unit) =>
        unit is { } u && u.Offset != 0m && IsPureTemperature(u);

    /// <summary>
    /// Applies the additive temperature rule for <c>+</c> / <c>-</c> when at least one
    /// operand is an absolute temperature. Returns the result unit, or null to signal
    /// "not a temperature-rule case — fall through to the generic additive path".
    /// Raises <see cref="ErrorKind.UnitMismatch"/> for absolute + absolute.
    ///   absolute + difference → absolute (left unit kept)
    ///   absolute - difference → absolute
    ///   absolute - absolute   → difference (degC→deltaC, degF→deltaF)
    ///   absolute + absolute   → error "cannot add two absolute temperatures"
    /// </summary>
    public static UnitResolution? ApplyAdditive(
        UnitDimension? left, UnitDimension? right, bool isAdd,
        SourceSpan operatorSpan, UnitRegistry registry) { /* see logic below */ }

    /// <summary>
    /// Applies the multiplicative temperature rule for <c>*</c> when an absolute
    /// temperature is an operand. Scaling an absolute temperature by a dimensionless
    /// value is rejected; difference units are never absolute so they fall through.
    /// Returns null when the case is not a temperature-rule case.
    ///   absolute * dimensionless (or dimensionless * absolute) → error
    /// </summary>
    public static bool RejectIfScalingAbsolute(
        UnitDimension? left, UnitDimension? right, SourceSpan operatorSpan) { /* logic below */ }
}
```

Rule logic (additive), in `ApplyAdditive`:
- If neither `left` nor `right` is absolute → return `null` (fall through to generic path; this
  preserves `deltaC + deltaC`, `K + K`, and all non-temperature additions unchanged).
- absolute + absolute (`isAdd == true`, both absolute) → throw `CalcError(UnitMismatch,
  operatorSpan, "cannot add two absolute temperatures", hint: "subtract them for a difference, or add a deltaC/deltaF difference")`.
- absolute − absolute (`isAdd == false`, both absolute) → return the **difference** unit derived
  from the LEFT absolute unit (`ToDifferenceUnit(left, registry)`), with `RightScaleFactor`
  carrying the generic scale conversion (`right.Scale / left.Scale`, here 1 for degC−degC).
- absolute ± difference (exactly one absolute) → return the **absolute** unit (the absolute
  operand's dimension), `RightScaleFactor` = `right.Scale / left.Scale` so a delta in a
  different scale would still rescale (degC + deltaF would be allowed dimensionally and
  rescale; both Scale 1 here so factor 1).
  - Guard: when the absolute is on the RIGHT and addition is `difference + absolute`, the result
    unit is still the absolute one (commutative for `+`). For `difference - absolute`
    (e.g. `5 deltaC - 20 degC`) the spec does not enumerate this; treat result unit = the
    absolute (degC) and let the magnitude follow generic subtraction — documented as a
    secondary case, covered by a test asserting it does not crash and yields a degC result.

`ToDifferenceUnit(UnitDimension absolute, UnitRegistry registry)`: maps `"degC" → "deltaC"`,
`"degF" → "deltaF"` by `registry.Resolve("delta" + suffix)`, falling back to
`absolute with { Offset = 0m, DisplayName = ... }` if the name is unrecognised (defensive — the
only absolute units are degC/degF).

`UnitResolution` is a small return record: `(UnitDimension? Unit, decimal RightScaleFactor)` —
named to avoid a bare tuple in a public API; lives next to the helper.

Rule logic (multiplicative), in `RejectIfScalingAbsolute`:
- If exactly one operand is an absolute temperature and the other is dimensionless (null unit)
  → throw `CalcError(UnitMismatch, operatorSpan, "scaling an absolute temperature is meaningless",
  hint: "use a deltaC/deltaF difference, or convert to kelvin first")`. (Covers both
  `degC * 2` and `2 * degC`.)
- Otherwise return `false` (fall through: `deltaC * 2`, `degC * (1/m)` etc. handled generically;
  note `degC * degC` already drops the offset via `Combine`, so it is not an absolute product
  and is not rejected here — consistent with the existing `4 degC^2` test).

#### Tests to Write FIRST (RED phase) — `TemperatureRulesTests.cs`
```csharp
// IsAbsolute discriminator
[Theory]
[InlineData("degC", true)]
[InlineData("degF", true)]
[InlineData("deltaC", false)]
[InlineData("deltaF", false)]
[InlineData("K", false)]
[InlineData("m", false)]
public void IsAbsolute_ClassifiesUnit(string name, bool expected) { /* resolve via registry */ }

// absolute - absolute -> difference unit
[Fact] public void ApplyAdditive_DegCMinusDegC_YieldsDeltaC() { /* unit.DisplayName == "deltaC", Offset 0 */ }
[Fact] public void ApplyAdditive_DegFMinusDegF_YieldsDeltaF() { /* "deltaF" */ }

// absolute + difference -> absolute
[Fact] public void ApplyAdditive_DegCPlusDeltaC_YieldsDegC() { /* "degC", Offset 273.15 */ }

// absolute + absolute -> reject
[Fact] public void ApplyAdditive_DegCPlusDegC_ThrowsUnitMismatch() {
    var ex = Assert.Throws<CalcError>(...); Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
    Assert.Contains("cannot add two absolute temperatures", ex.Message);
}

// non-temperature fall-through
[Fact] public void ApplyAdditive_MeterPlusMeter_ReturnsNull() { /* null => generic path */ }
[Fact] public void ApplyAdditive_DeltaCPlusDeltaC_ReturnsNull() { /* both Offset 0 */ }

// scaling rejection
[Fact] public void RejectIfScalingAbsolute_DegCTimesScalar_Throws() {
    var ex = Assert.Throws<CalcError>(...); Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
    Assert.Contains("scaling an absolute temperature is meaningless", ex.Message);
}
[Fact] public void RejectIfScalingAbsolute_ScalarTimesDegC_Throws() { /* commutative */ }
[Fact] public void RejectIfScalingAbsolute_DeltaCTimesScalar_ReturnsFalse() { /* allowed */ }
```

#### Impact on Existing Tests
- None. New file, not yet referenced by the evaluator.

### Step 2: Wire `TemperatureRules` into `Evaluator.EvaluateBinary`
**Rationale:** This is the behaviour change. It comes after Step 1 so it calls an
already-verified helper. The wiring is additive — a guarded branch *before* each generic path
— so non-temperature arithmetic is untouched.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add temperature pre-checks in the Add/Sub and Mul branches |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add P2-009 arithmetic-rule tests |

#### Current Code (`EvaluateBinary`, additive branch — lines 785–796)
```csharp
        if (node.Op is BinaryOperator.Add or BinaryOperator.Sub)
        {
            var isAdd = node.Op == BinaryOperator.Add;
            var (addUnit, rightFactor) = Units.UnitArithmetic.CombineAdditive(
                left.Unit, right.Unit, isAdd, node.OperatorSpan);

            // When scales differ, pre-scale the right operand before the numeric add/sub.
            // Same-scale (rightFactor == 1) leaves the integer path untouched.
            var effectiveRight = rightFactor == 1m ? right : ScaleValue(right, rightFactor);
            var addResult = IntegerOrDecimalArithmetic(left, effectiveRight, node.Op, node.OperatorSpan);
            return addResult with { Unit = addUnit };
        }
```

#### New Code (additive branch)
```csharp
        if (node.Op is BinaryOperator.Add or BinaryOperator.Sub)
        {
            var isAdd = node.Op == BinaryOperator.Add;

            // Temperature rule (spec §6): absolute±difference→absolute, absolute−absolute→
            // difference, absolute+absolute→error. Returns null when no absolute temperature
            // is involved → fall through to the generic additive path (unchanged for all
            // non-temperature units, deltaC, and K).
            var tempAdd = Units.TemperatureRules.ApplyAdditive(
                left.Unit, right.Unit, isAdd, node.OperatorSpan, _units);

            var (addUnit, rightFactor) = tempAdd is { } t
                ? (t.Unit, t.RightScaleFactor)
                : Units.UnitArithmetic.CombineAdditive(left.Unit, right.Unit, isAdd, node.OperatorSpan);

            var effectiveRight = rightFactor == 1m ? right : ScaleValue(right, rightFactor);
            var addResult = IntegerOrDecimalArithmetic(left, effectiveRight, node.Op, node.OperatorSpan);
            return addResult with { Unit = addUnit };
        }
```

#### Current Code (`EvaluateBinary`, multiplicative branch — lines 799–810)
```csharp
        if (node.Op == BinaryOperator.Mul)
        {
            var (mulUnit, mulFixup) = Units.UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: +1, node.OperatorSpan, _units);
            ...
        }
```

#### New Code (multiplicative branch — prepend the reject check)
```csharp
        if (node.Op == BinaryOperator.Mul)
        {
            // Temperature rule (spec §6): scaling an absolute temperature by a
            // dimensionless value is meaningless → reject. Difference units and all
            // other products fall through unchanged.
            Units.TemperatureRules.RejectIfScalingAbsolute(left.Unit, right.Unit, node.OperatorSpan);

            var (mulUnit, mulFixup) = Units.UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: +1, node.OperatorSpan, _units);
            ...
        }
```

#### Tests to Write FIRST (RED phase) — `EvaluatorTests.cs`
```csharp
// P2-009: temperature arithmetic rules (spec §6)
[Fact] public void Eval_AbsolutePlusDifference_YieldsAbsolute() {
    var v = Evaluate("20 degC + 5 deltaC");
    Assert.Equal("25 degC", ValueFormatter.Format(v));
}
[Fact] public void Eval_AbsoluteMinusAbsolute_YieldsDifference() {
    var v = Evaluate("25 degC - 20 degC");
    Assert.Equal("5 deltaC", ValueFormatter.Format(v));
}
[Fact] public void Eval_DegFMinusDegF_YieldsDeltaF() {
    var v = Evaluate("100 degF - 32 degF");
    Assert.Equal("deltaF", v.Unit!.Value.DisplayName);
}
[Fact] public void Eval_AbsolutePlusAbsolute_ThrowsUnitMismatch() {
    var ex = Assert.Throws<CalcError>(() => Evaluate("20 degC + 20 degC"));
    Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
    Assert.Contains("absolute temperatures", ex.Message);
}
[Fact] public void Eval_ScalingAbsolute_ThrowsUnitMismatch() {
    var ex = Assert.Throws<CalcError>(() => Evaluate("20 degC * 2"));
    Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
    Assert.Contains("scaling an absolute temperature", ex.Message);
}
[Fact] public void Eval_ScalingAbsolute_Commutative_Throws() {
    Assert.Throws<CalcError>(() => Evaluate("2 * 20 degC"));
}
[Fact] public void Eval_ScalingDifference_IsAllowed() {
    var v = Evaluate("5 deltaC * 2");
    Assert.Equal("10 deltaC", ValueFormatter.Format(v));
}
// Regression: non-temperature and delta arithmetic untouched
[Fact] public void Eval_DeltaCPlusDeltaC_StillWorks() {
    var v = Evaluate("5 deltaC + 3 deltaC");
    Assert.Equal("8 deltaC", ValueFormatter.Format(v));
}
[Fact] public void Eval_KelvinPlusKelvin_StillWorks() {
    var v = Evaluate("5 K + 3 K");  // K has Offset 0 → generic path
    Assert.Equal("8 K", ValueFormatter.Format(v));
}
// Delta conversion (already works; locks behaviour at the evaluator level)
[Fact] public void Convert_DeltaCToDeltaF_Works() {
    Assert.Equal("9.0 deltaF", ValueFormatter.Format(Evaluate("5 deltaC => deltaF")));
}
[Fact] public void Convert_DeltaCToKelvin_Works() {
    Assert.Equal("1.0 K", ValueFormatter.Format(Evaluate("1 deltaC => K")));
}
```

#### Impact on Existing Tests
- `Evaluate_PoweredUnit_DropsOffset` (`4 degC^2`) — unaffected: `^` path is untouched; the
  Mul reject only fires for `absolute * dimensionless`, and `degC^2` never reaches the Mul
  branch.
- No existing EvaluatorTests assert on `degC + degC`, `degC * 2`, or `degC - degC` (verified by
  grep — the only degC tests assert offset preservation and `=>` blocking), so nothing breaks.

### Step 3: Golden examples for delta conversion + temperature arithmetic (success cases)
**Rationale:** Golden is the unfakeable oracle; adding the examples *after* the behaviour is
green keeps the corpus consistent with the build. Comes last because it depends on the exact
engine output produced by Steps 1–2.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a ```` ```calc ```` block of P2-009 delta-conversion + arithmetic examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |

#### New examples block (append after the P2-008 temperature block, ~line 325)
```text
## Temperature differences and arithmetic (spec §6) — P2-009

The spec's `#` comments round for readability; `=>` results render with IsFloat
formatting (trailing `.0` for whole numbers), matching the conversion contract.

```calc
5 deltaC => deltaF    #=> 9.0 deltaF
10 deltaF => deltaC   #=> 5.55555555556 deltaC
1 deltaC => K         #=> 1.0 K
20 degC + 5 deltaC    #=> 25 degC
25 degC - 20 degC     #=> 5 deltaC
5 deltaC * 2          #=> 10 deltaC
```
```
(Exact expected strings will be confirmed against the real binary during `/execute`; the values
above are the probed engine outputs. Error cases — `20 degC + 20 degC`, `20 degC * 2` — are
NOT golden-able and are covered by integration + core tests instead.)

#### Impact on Existing Tests
- The golden corpus grows by 6 cases; `gen-golden.py --check` must pass after regeneration
  (enforced pre-push / CI). No existing golden case changes.

### Step 4: Integration tests for the real binary (success + the two error cases)
**Rationale:** The completeness contract requires the sad path to ship with the happy path and
at least one integration test exercising the real binary. Error exit codes (3) can only be
asserted here, not in golden.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add P2-009 CLI tests (conversion, arithmetic, two errors) |

#### Tests to Write FIRST (RED phase)
```csharp
// ─── P2-009: temperature differences and arithmetic rules ───────────────
[Theory]
[InlineData("5 deltaC => deltaF", "9.0 deltaF")]
[InlineData("1 deltaC => K", "1.0 K")]
[InlineData("20 degC + 5 deltaC", "25 degC")]
[InlineData("25 degC - 20 degC", "5 deltaC")]
[InlineData("5 deltaC * 2", "10 deltaC")]
public void Cli_TemperatureArithmetic_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_AddTwoAbsoluteTemperatures_IsRejectedExit3()
{
    var result = RunCli("-e", "20 degC + 20 degC");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unit-mismatch]", result.Stderr);
    Assert.Contains("absolute temperatures", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_ScaleAbsoluteTemperature_IsRejectedExit3()
{
    var result = RunCli("-e", "20 degC * 2");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unit-mismatch]", result.Stderr);
    Assert.Contains("scaling an absolute temperature", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- None; new test methods only.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/Units/TemperatureRulesTests.cs` | (new suite) | new | create |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | P2-009 arithmetic + conversion | new | add |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | `SpecExample_ProducesDocumentedOutput` | grows by 6 | regenerate corpus |
| `tests/Calc.Integration.Tests/CliTests.cs` | P2-009 CLI suite | new | add |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_PoweredUnit_DropsOffset` | none | verify still green |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `toK(5 deltaC)` mismatch | none | verify still green |

## Risks and Edge Cases
- **Risk: changing `degC + degC` could regress generic additive arithmetic.** → **Mitigation:**
  `ApplyAdditive` returns `null` for every non-absolute case, so the generic path is byte-for-byte
  unchanged for all units except when an absolute (`Offset != 0`) temperature is an operand.
  Regression tests `Eval_DeltaCPlusDeltaC_StillWorks`, `Eval_KelvinPlusKelvin_StillWorks`, and the
  full existing unit-arithmetic suite guard this.
- **Edge case: `degC + degF` (two absolutes, different scales).** → **Handling:** rejected by the
  absolute+absolute rule (UnitMismatch) — correct, since adding two absolute temperatures is
  meaningless regardless of scale.
- **Edge case: `degC - degF` (absolute − absolute, different scales).** → **Handling:** yields a
  difference; `RightScaleFactor = right.Scale / left.Scale` rescales degF into degC's scale before
  the subtraction, result unit `deltaC`. Covered by a targeted test; magnitude verified against the
  real binary during `/execute`.
- **Edge case: `2 * 20 degC` (scalar on the left).** → **Handling:** `RejectIfScalingAbsolute`
  checks both operand sides, so the rejection is commutative. Test `Eval_ScalingAbsolute_Commutative_Throws`.
- **Edge case: `K` under `+`/`-`/`*`.** → **Handling:** `K` has `Offset 0` so `IsAbsolute` is
  false; it flows through the generic path unchanged (no spec rule rejects `K + K`). Documented and
  tested (`Eval_KelvinPlusKelvin_StillWorks`).
- **Edge case: NaN / boolean / string operand with a degC sibling.** → **Handling:** the existing
  type/NaN guards in `EvaluateBinary` run *before* the Add/Sub/Mul branches, so a non-numeric
  operand still raises `ErrorKind.Type` (or yields NaN) before any temperature rule fires. No change.
- **Risk: golden output drift (`.0` vs no `.0`).** → **Mitigation:** golden expected strings are
  the probed real-binary outputs (locked to the IsFloat conversion contract), not the spec's
  prettified `#` descriptions; `gen-golden.py --check` enforces freshness.
- **Risk: `Calc.Core` I/O boundary.** → **Mitigation:** `TemperatureRules` is a pure static class
  in `Calc.Core/Units`, reads no I/O; the difference-unit lookup uses the in-memory `UnitRegistry`
  (embedded resource, no filesystem). Boundary preserved.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "5 deltaC => deltaF"   # 9.0 deltaF  (spec rounds to "9 deltaF")
dotnet run --project src/Calc.Cli -- -e "20 degC + 5 deltaC"   # 25 degC
dotnet run --project src/Calc.Cli -- -e "25 degC - 20 degC"    # 5 deltaC
dotnet run --project src/Calc.Cli -- -e "20 degC + 20 degC"    # Error[unit-mismatch] …, exit 3
```
Note: the observable's `9 deltaF` is the spec's rounded-for-readability form; the engine prints
`9.0 deltaF` per the `=>` IsFloat formatting contract (cf. `1 kWh => J` → `3600000.0 J`). This is
consistent with how P2-004/P2-008 conversions are already documented and is the value locked in
golden + integration tests.
```
