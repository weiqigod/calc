# Implementation Plan: P2-005

## Overview
Make the relational ordering operators (`< <= > >=`) unit-aware — auto-converting
compatible operands to a common scale before comparing and raising
`ErrorKind.UnitMismatch` on incompatible dimensions — and seed `cm`/`inch` in the
unit registry so the spec §6 mixed-unit examples parse. Mixed-unit `+`/`-`
arithmetic (auto-convert to the left-hand unit) already works from P2-004's
`UnitArithmetic.CombineAdditive`; this slice locks it with goldens and adds the
missing comparison semantics.

## Task Details
- **ID:** P2-005
- **Title:** Mixed-unit arithmetic (auto-convert to left-hand unit) and unit comparisons
- **Phase:** P2: Units and Conversion
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-004 | `=>` conversion operator with dimension checking | done |

## Key Findings From Exploration

1. **Mixed-unit `+`/`-` already works.** `Evaluator.EvaluateBinary` (the
   `Add`/`Sub` branch, lines 757-768) already calls
   `UnitArithmetic.CombineAdditive`, which returns the LEFT unit and the scale
   factor to apply to the right operand. Verified at the binary:
   - `10 m + 4 ft` → `11.2192 m`
   - `4 ft + 10 m` → `36.8083989501 ft`
   - `25 m - 4 ft` → `23.7808 m`
   No change to the additive path is required. The work is **comparisons +
   registry seeding**.

2. **Comparisons are NOT unit-aware — this is the real bug.**
   `EvaluateRelational` → `ToComparable` (`Evaluator.cs` lines 1147-1148,
   1164-1184) coerces each operand to a bare `decimal` and *discards the unit
   entirely*. Consequences today:
   - `0.3 m < 0.5 m` → `true` only by luck (same scale, magnitudes compared raw).
   - `30 cm < 0.5 m` would compare `30 < 0.5` → `false` (WRONG; should be `true`)
     — but currently fails earlier because `cm` is unknown.
   - `5 m < 3 s` → `false` (WRONG; must raise `Error[unit-mismatch]`).

3. **`cm` and `inch` are not seeded.** `UnitRegistry` (lines 17-36) seeds only
   `m, km, s, h, kg, ft`. The parser validates unit names against this same
   registry (`Parser.cs` line 594), so `30 cm` / `=> inch` fail at parse time
   with `Error[unknown-unit]`.

4. **Spec §6 values are illustrative, not exact.** The spec prints
   `4 ft + 10 m # 36.8110 ft` and `(4 ft + 10 m) => inch # 441.732 inch`, but the
   exact decimal engine produces `36.8083989501 ft` and `441.700787402 inch` at
   12 significant digits. The golden corpus is generated from `#=>` lines in
   `docs/golden/*.md` (NOT the spec's single-`#` illustrative comments — see
   `scripts/gen-golden.py`, `MARKER = "#=>"`). P2-004 already established the
   precedent of locking *exact* evaluator output (`1.8 m => ft #=> 5.90551181102
   ft`). **Decision:** the goldens lock the exact evaluator output, not the spec's
   rounded illustration. This is documented in the Risks section.

5. **Module boundary is respected.** All changes live in `Calc.Core`
   (Evaluation + Units). No new I/O dependency. Errors are modelled as `CalcError`
   with `ErrorKind.UnitMismatch`. `UnitDimension` stays a `readonly record
   struct`; `UnitRegistry` seeding is additive.

## Design Decisions

- **Where the comparison conversion lives.** Add a small private helper in
  `Evaluator` — `ToComparableWithUnit(left, right, op, span)` — invoked from the
  ordering branch of `EvaluateRelational`. It (a) checks dimension compatibility
  via the existing `_units.AreDimensionsCompatible`, raising `UnitMismatch`
  otherwise, and (b) scales the right magnitude to the left's unit using
  `right.Scale / left.Scale` (the same convention `CombineAdditive` uses), then
  compares. Keeping the dimension+scale logic in the evaluator (next to the other
  relational logic) mirrors how `CombineAdditive` is *called* from the evaluator
  rather than duplicating registry access inside `UnitArithmetic`. The evaluator
  already owns a `UnitRegistry` instance (`_units`, line 31).
- **Dimensionless vs unit-bearing comparison.** If exactly one operand carries a
  unit and the other is dimensionless, that is a dimension mismatch →
  `UnitMismatch` (consistent with `CombineAdditive`'s "unit vs dimensionless"
  rule). Both-dimensionless keeps the existing bare-decimal path.
- **Equality (`==`/`!=`) is out of scope** for this slice's behaviors (the task
  names only ordering and the `30 cm < 0.5 m` case). The existing equality path is
  left unchanged to avoid scope creep; a follow-up can make unit-aware equality
  consistent. Documented as a known limitation.
- **Registry seeding.** Add `cm` (Length=1, Scale=0.01) and `inch`
  (Length=1, Scale=0.0254 — exactly 2.54 cm). Both are pure multiplicative length
  units, so they slot into the existing seed block with no new machinery. (The
  task notes the full imperial catalog defers to P2-006; we seed only what the
  observables need.)

## Implementation Steps

### Step 1: Seed `cm` and `inch` in the unit registry
**Rationale:** Smallest blast radius and a prerequisite for every other step —
without these names the parser rejects `30 cm` and `=> inch`, so no comparison or
golden test can even run. Purely additive to the seed block.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitRegistry.cs` | modify | Seed `cm` and `inch` length units |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modify | Resolve/compatibility/conversion-factor tests for `cm`/`inch` |

#### Current Code
```csharp
// ft: imperial foot (1 ft = 0.3048 m exactly), needed by the => conversion slice (P2-004).
// The full imperial length family (inch, yd, mile, …) lands with the catalog in P2-006.
Seed("ft", new(Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
    Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 0.3048m, Offset: 0m, DisplayName: "ft"));
```

#### New Code
```csharp
// ft: imperial foot (1 ft = 0.3048 m exactly), needed by the => conversion slice (P2-004).
Seed("ft", new(Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
    Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 0.3048m, Offset: 0m, DisplayName: "ft"));
// cm / inch: needed by P2-005's mixed-unit comparison + conversion observables
// (30 cm < 0.5 m; (4 ft + 10 m) => inch). 1 cm = 0.01 m; 1 inch = 0.0254 m (= 2.54 cm exactly).
// The full length family lands with the catalog in P2-006.
Seed("cm", new(Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
    Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 0.01m, Offset: 0m, DisplayName: "cm"));
Seed("inch", new(Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
    Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 0.0254m, Offset: 0m, DisplayName: "inch"));
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("cm", 0.01)]
[InlineData("inch", 0.0254)]
public void Resolve_SeededLengthUnit_HasExpectedScale(string name, decimal scale)
{
    var dim = Assert.NotNull(new UnitRegistry().Resolve(name));
    Assert.Equal(1, dim.Value.Length);
    Assert.Equal(scale, dim.Value.Scale);
    Assert.Equal(name, dim.Value.DisplayName);
}

[Fact]
public void AreDimensionsCompatible_CmAndMeter_True()
{
    var reg = new UnitRegistry();
    Assert.True(reg.AreDimensionsCompatible(reg.Resolve("cm")!.Value, reg.Resolve("m")!.Value));
}

[Fact]
public void ConversionFactor_CmToMeter_IsHundredth()
{
    var reg = new UnitRegistry();
    Assert.Equal(0.01m, reg.ConversionFactor(reg.Resolve("cm")!.Value, reg.Resolve("m")!.Value));
}
```

#### Impact on Existing Tests
- `UnitRegistryTests` may assert the exact set of seeded names via `Names`. If a
  "known names" test exists it must add `cm`/`inch` — check and update.
- No other existing tests reference `cm`/`inch`, so none break.

---

### Step 2: Make ordering comparisons unit-aware (auto-convert + dimension check)
**Rationale:** This is the behavioral core of the slice. It depends on Step 1
only for the *integration*/golden cases that use `cm`; the unit-vs-unit logic
itself is testable with already-seeded units (`m`, `km`, `ft`, `s`). Larger blast
radius than Step 1 (touches the hot relational path), so it comes second.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Unit-aware ordering branch in `EvaluateRelational` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Unit-comparison behavior + mismatch tests |

#### Current Code
```csharp
// Ordering operators are numbers-only. A boolean operand here is the
// chained-comparison type error (spec §1474): `(1 < 2) < 3` reaches this
// with a boolean left operand.
var a = ToComparable(left, operatorSpan);
var b = ToComparable(right, operatorSpan);
var result = op switch
{
    BinaryOperator.Lt => a < b,
    BinaryOperator.Le => a <= b,
    BinaryOperator.Gt => a > b,
    BinaryOperator.Ge => a >= b,
    _ => throw new InvalidOperationException($"non-relational operator {op}"),
};
return new BooleanValue(result);
```

#### New Code
`EvaluateRelational` is currently `static`. It must become an *instance* method
(drop `static`) so it can reach the evaluator's `_units` registry, and the call
site in `EvaluateBinary` (line 638) drops nothing (already `this.`-callable). The
ordering branch gains a unit reconciliation step:

```csharp
// Ordering operators are numbers-only by type, but are UNIT-AWARE: compatible
// units are auto-converted to a common scale before comparison (spec §1469),
// and incompatible dimensions raise UnitMismatch (spec §1470). A boolean operand
// here is still the chained-comparison type error (spec §1474).
var (a, b) = ReconcileForComparison(left, right, op, operatorSpan);
var result = op switch
{
    BinaryOperator.Lt => a < b,
    BinaryOperator.Le => a <= b,
    BinaryOperator.Gt => a > b,
    BinaryOperator.Ge => a >= b,
    _ => throw new InvalidOperationException($"non-relational operator {op}"),
};
return new BooleanValue(result);
```

New private helper (instance method, uses `_units`):

```csharp
// Reconcile two operands for an ordering comparison. Both magnitudes are coerced
// to decimal via ToComparable (which raises the type error for booleans/complex/
// strings, preserving the chained-comparison failure). Then the unit channel is
// reconciled:
//   - both dimensionless           → compare raw magnitudes.
//   - both unit-bearing, same dim  → scale the RIGHT magnitude to the LEFT's unit
//                                    (factor = right.Scale / left.Scale) and compare.
//   - both unit-bearing, diff dim  → UnitMismatch (spec §1470).
//   - exactly one unit-bearing     → UnitMismatch (dimensionless ≠ a dimension).
private (decimal Left, decimal Right) ReconcileForComparison(
    CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
{
    var a = ToComparable(left, operatorSpan);
    var b = ToComparable(right, operatorSpan);

    var lu = left.Unit;
    var ru = right.Unit;

    if (lu is null && ru is null)
    {
        return (a, b);
    }

    if (lu is null || ru is null)
    {
        var present = lu ?? ru!.Value;
        throw new CalcError(
            ErrorKind.UnitMismatch,
            operatorSpan,
            $"cannot compare {UnitNaming.CategoryName(present)} and dimensionless [1]",
            hint: "compare values of the same dimension");
    }

    var l = lu.Value;
    var r = ru.Value;
    if (!_units.AreDimensionsCompatible(l, r))
    {
        throw new CalcError(
            ErrorKind.UnitMismatch,
            operatorSpan,
            $"cannot compare {UnitNaming.CategoryName(l)} and {UnitNaming.CategoryName(r)}",
            hint: "compare values of the same dimension");
    }

    // Same dimension: convert the right magnitude into the left's scale before comparing.
    var scaledRight = l.Scale == r.Scale ? b : b * (r.Scale / l.Scale);
    return (a, scaledRight);
}
```

Notes:
- Method `EvaluateRelational` loses `static`; equality branches are unchanged.
  Verified there is exactly one call site (`EvaluateBinary` line 638) which is
  already an instance context.
- The NaN dominance guard (lines 1088-1091) runs *before* the ordering branch and
  is unchanged, so `NaN < 1 m` still returns `false` (no unit logic reached).

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("30 cm < 0.5 m", true)]    // 0.30 m < 0.5 m  (spec §1469)
[InlineData("0.5 m < 30 cm", false)]
[InlineData("100 cm > 0.5 m", true)]   // 1.0 m > 0.5 m
[InlineData("1 m <= 100 cm", true)]    // exactly equal after convert
[InlineData("1 km > 999 m", true)]
[InlineData("4 ft < 2 m", true)]       // 1.2192 m < 2 m
[InlineData("5 m < 5 m", false)]
public void Eval_UnitComparison_AutoConverts(string src, bool expected)
{
    var value = Assert.IsType<BooleanValue>(Evaluate(src));
    Assert.Equal(expected, value.Value);
}

[Theory]
[InlineData("5 m < 3 s")]        // length vs time
[InlineData("5 m > 3 kg")]       // length vs mass
[InlineData("5 m < 3")]          // unit vs dimensionless
[InlineData("3 < 5 m")]          // dimensionless vs unit
public void Eval_IncompatibleComparison_RaisesUnitMismatch(string src)
{
    var error = Assert.Throws<CalcError>(() => Evaluate(src));
    Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
}

[Fact]
public void Eval_NaNVsUnit_StaysFalse()
{
    // NaN dominance runs before unit logic; ordering against NaN is false.
    var value = Assert.IsType<BooleanValue>(Evaluate("NaN < 5 m"));
    Assert.False(value.Value);
}
```

#### Impact on Existing Tests
- `Eval_Relational_ReturnsBoolean` (`EvaluatorTests.cs` line 426-434, plain numeric
  cases like `3 < 5`) — unaffected: both operands are dimensionless, hits the
  `lu is null && ru is null` fast path.
- `Eval_ChainedComparison_RaisesTypeError` (line ~475, `1 < 2 < 3`) — unaffected:
  `ToComparable` still raises the boolean type error first, before any unit
  reconciliation (booleans have no `.Unit`, but the type error fires inside
  `ToComparable`).
- NaN ordering tests (P1-015) — unaffected (guard runs earlier).
- Making `EvaluateRelational` non-static: confirm no test calls it directly via
  reflection (it is private — none do).

---

### Step 3: Lock behavior with golden + integration tests
**Rationale:** Comes last because it exercises the *built binary* end-to-end and
depends on Steps 1-2 being green. Golden corpus regeneration is the unfakeable
oracle the CI guard checks.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `## Mixed-unit arithmetic & comparisons (spec §6, §12) — P2-005` `calc` fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | CLI mixed-unit add + comparison + mismatch cases |
| `CHANGELOG.md` | modify | Add P2-005 entry under `[Unreleased] → Added` |

#### Golden examples to add (`docs/golden/examples.md`)
Values are the EXACT evaluator output (verified by running the built binary), NOT
the spec's rounded illustrations — see Risk 1.

```calc
10 m + 4 ft                  #=> 11.2192 m
4 ft + 10 m                  #=> 36.8083989501 ft
(4 ft + 10 m) => inch        #=> 441.700787402 inch
25 m - 4 ft                  #=> 23.7808 m
30 cm < 0.5 m                #=> true
```

After editing, run `python3 scripts/gen-golden.py` to regenerate the `.tsv`
(CI runs `--check`; a stale corpus fails the gate). The `SpecGoldenTests` theory
picks these up automatically with no test-code change.

#### Integration tests to add (`CliTests.cs`)
```csharp
// P2-005: mixed-unit arithmetic + unit comparisons
[Theory]
[InlineData("10 m + 4 ft", "11.2192 m")]
[InlineData("4 ft + 10 m", "36.8083989501 ft")]
[InlineData("25 m - 4 ft", "23.7808 m")]
[InlineData("(4 ft + 10 m) => inch", "441.700787402 inch")]
public void Cli_MixedUnitArithmetic_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Theory]
[InlineData("30 cm < 0.5 m", "true")]
[InlineData("100 cm > 0.5 m", "true")]
public void Cli_UnitComparison_PrintsBooleanExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_IncompatibleComparison_WritesStderrExit3()
{
    var result = RunCli("-e", "5 m < 3 s");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unit-mismatch]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- None break. Additive cases are new theory rows; the golden theory is data-driven.
- `gen-golden.py --check` would FAIL if the `.tsv` is not regenerated after editing
  `examples.md` — Step 3 must run the generator and commit the regenerated `.tsv`.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | seeded-names / Names test (if present) | maybe breaks | add `cm`,`inch` to expected set |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_Relational_ReturnsBoolean` | none | dimensionless fast path |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_ChainedComparison_RaisesTypeError` | none | type error still fires first |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | NaN-ordering tests (P1-015) | none | NaN guard runs earlier |
| `tests/Calc.Golden.Tests/SpecGoldenTests.cs` | data-driven theory | additive | regenerate `.tsv` |
| `tests/Calc.Integration.Tests/CliTests.cs` | new P2-005 cases | additive | new methods only |

## Risks and Edge Cases
- **Risk 1 — spec §6 values are illustrative, not exact.** Spec prints `36.8110`
  / `441.732`; the decimal engine yields `36.8083989501` / `441.700787402`.
  → **Mitigation:** Lock the exact evaluator output in the golden corpus (the
  precedent set by P2-004's `=>` goldens). The single-`#` spec comments are never
  scanned into the corpus, so there is no conflict with the gen-golden oracle. The
  CHANGELOG entry will note the exact values.
- **Edge case — unit vs dimensionless comparison** (`5 m < 3`): treated as
  `UnitMismatch`, consistent with `CombineAdditive`. → Covered by a RED test.
- **Edge case — NaN vs unit** (`NaN < 5 m`): the NaN dominance guard at the top of
  `EvaluateRelational` returns `false`/`true` (for `!=`) before any unit logic.
  → Covered by `Eval_NaNVsUnit_StaysFalse`.
- **Edge case — string/boolean vs unit ordering** (`"a" < 5 m`): `ToComparable`
  raises the string/boolean type error before unit reconciliation, preserving
  existing type-error semantics. → Existing behavior, no regression.
- **Edge case — same-dimension different-scale equality via `<=`/`>=`**
  (`1 m <= 100 cm`): after scaling, magnitudes are exactly equal (`1 == 1`), so
  `<=` and `>=` are `true`. Exact decimal (0.01 scale) avoids float rounding.
  → Covered by a RED test.
- **Known limitation (documented, out of scope):** `==`/`!=` on differing-scale
  units is left on the existing bare-magnitude path (the task behaviors cover only
  ordering). Unit-aware equality is a deliberate follow-up; noted in CHANGELOG.
- **Risk — making `EvaluateRelational` non-static.** Only one private call site;
  no reflection callers. Low risk; build will catch any miss.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Observable verification (exact commands from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "10 m + 4 ft"            # 11.2192 m
dotnet run --project src/Calc.Cli -- -e "4 ft + 10 m"            # 36.8083989501 ft (spec illustrates 36.8110)
dotnet run --project src/Calc.Cli -- -e "(4 ft + 10 m) => inch"  # 441.700787402 inch (spec illustrates 441.732)
dotnet run --project src/Calc.Cli -- -e "30 cm < 0.5 m"          # true
dotnet run --project src/Calc.Cli -- -e "5 m < 3 s"              # Error[unit-mismatch] (exit 3)
```
