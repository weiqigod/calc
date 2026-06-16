# Implementation Plan: P2-008

## Overview
Add the three offset-aware temperature-conversion built-ins (`toK`, `toCelsius`,
`toFahrenheit`) and block the multiplicative `=>` operator on any value whose unit
carries a non-zero offset (absolute temperature), steering the user to the
functions. Implemented as one cohesive temperature slice (engineering §5.5 step 3,
§5.6, §12 item 3).

## Task Details
- **ID:** P2-008
- **Title:** Temperature conversions (toK/toCelsius/toFahrenheit) and offset blocking in `=>`
- **Phase:** P2: Units and Conversion
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-006 | Built-in unit catalog data file + derived-unit naming | done |

## Key Architectural Decisions

1. **Offset model, not hardcoded formulas.** Per scope, the conversion uses the
   general "to-kelvin-then-to-target" offset model from the catalog, *not* the
   literal-constant formulas shown in engineering §5.6 pseudocode. Each absolute
   temperature unit `u` carries `Scale` and `Offset` such that
   `T_K = magnitude · Scale + Offset`. Inversely `magnitude = (T_K − Offset) / Scale`.
   - `K`:    Scale = 1, Offset = 0
   - `degC`: Scale = 1, Offset = `273.15`
   - `degF`: Scale = `5/9` (already in catalog), Offset = `459.67 · 5/9` (exact,
     **not** the truncated `255.3722` literal from the engineering pseudocode — the
     task scope mandates the exact value).
   This makes `toK`/`toCelsius`/`toFahrenheit` three thin wrappers over one shared
   `ConvertTemperature(source → targetUnit)` helper, and is what keeps `degF`
   round-trips exact (`toCelsius(68 degF)` → exactly `20`, `toFahrenheit(20 degC)` →
   exactly `68`).

2. **Catalog data carries the offsets (units.tsv).** The `degC` and `degF` rows get
   their real offsets in the Offset column. `K`, `deltaC`, `deltaF` keep Offset = 0.
   This is the single source of truth; `BuiltinFunctions` resolves the offsets by
   asking a fresh `UnitRegistry` for the named units rather than re-hardcoding them.

3. **Offset must survive unit *attachment*.** Discovered during exploration:
   `EvaluateUnitAttachment` → `BuildUnitDimension` calls `UnitDimension.Pow(1)`,
   which **zeroes `Offset`** (see `UnitDimension.Pow`/`Combine`, both hardcode
   `Offset: 0m`). So today a `20 degC` value loses its offset before it ever reaches
   `=>` or a temperature function. Fix: in `BuildUnitDimension`, when the unit
   expression is a single atomic factor with exponent `+1` (the only shape `degC`,
   `degF`, `K` ever take), preserve the resolved base unit's `Offset`. Compound or
   powered units (`m/s^2`, `degC^2`) keep `Offset = 0`, which is correct — an offset
   is meaningless on a compound dimension. This is the minimal, surgical change and
   touches no compound-unit path.

4. **Temperature-function results re-tighten to integers when whole** (like `lerp`),
   so `toCelsius(68 degF)` prints `20 degC` and `toFahrenheit(20 degC)` prints
   `68 degF` — bare, no `.0`. This deliberately differs from the `=>` operator, which
   keeps `IsFloat: true` and prints `1000.0 m`. The spec §6 temperature examples show
   bare integers (`20 degC`, `68 degF`, `25 degC`), so the functions use a
   `FromTemperatureResult` helper: whole → `IntegerValue`, otherwise
   `ScalarValue(IsFloat: true)`. Non-whole results (`26.85`, `80.33`, `293.15`) print
   with their decimals intact.

5. **`BuiltinFunctions` stays Calc.Core-pure and instantiates its own
   `UnitRegistry`** (the same pattern `Evaluator` uses — `private readonly
   UnitRegistry _units = new()`), so the offset constants live only in the catalog,
   not duplicated in code. No new I/O dependency.

6. **Offset-blocking uses `source.Offset != 0m`** in `EvaluateUnitConversion`,
   inserted as engineering §5.5 *step 3* — after the non-numeric type guards and
   after the "source carries a unit" check, but **before** the dimension-compatibility
   check. `ErrorKind.UnitMismatch`, message names the absolute scale, hint points to
   the three functions. Because `deltaC`/`deltaF` carry Offset = 0, their `=>` paths
   (a P2-009 concern) remain unaffected.

## Implementation Steps

Ordered smallest-blast-radius first: catalog data → offset preservation in
attachment → the three functions → the `=>` block → help/docs/golden/integration.

### Step 1: Put real offsets on degC/degF in the catalog
**Rationale:** Pure data change, no code depends on the offset being non-zero yet
(today nothing reads `Offset`). Lands the single source of truth the rest builds on.
Smallest possible blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/units.tsv` | modify | Set `degC` Offset = `273.15`, `degF` Offset = exact `459.67·5/9`. `K`/`deltaC`/`deltaF` stay `0`. Update the temperature comment block. |
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | modify | Add assertions that `degC.Offset == 273.15m`, `degF.Offset` equals the exact 28-digit value, and `K`/`deltaC`/`deltaF` Offset == 0. |

#### Current Code (units.tsv, lines 36–43)
```
# temperature (multiplicative scale only; offset handling → P2-008)
# K is SI base. degC and deltaC have same scale as K (offset applied in P2-008).
# degF and deltaF: Scale = 5/9 exactly (28-digit decimal truncation).
K	0	0	0	0	1	0	0	0	0	1	0
degC	0	0	0	0	1	0	0	0	0	1	0
degF	0	0	0	0	1	0	0	0	0	0.5555555555555555555555555556	0
deltaC	0	0	0	0	1	0	0	0	0	1	0
deltaF	0	0	0	0	1	0	0	0	0	0.5555555555555555555555555556	0
```

#### New Code (units.tsv)
```
# temperature. K is SI base. degC/degF are ABSOLUTE (offset) scales; their Offset
# is the kelvin value at the scale's zero point: T_K = magnitude*Scale + Offset.
#   degC: Offset = 273.15
#   degF: Offset = 459.67 * 5/9 (exact 28-digit decimal). Scale = 5/9.
# deltaC/deltaF are DIFFERENCE units (Offset = 0) and remain => convertible (P2-009).
K	0	0	0	0	1	0	0	0	0	1	0
degC	0	0	0	0	1	0	0	0	0	1	273.15
degF	0	0	0	0	1	0	0	0	0	0.5555555555555555555555555556	255.3722222222222222222222222222
deltaC	0	0	0	0	1	0	0	0	0	1	0
deltaF	0	0	0	0	1	0	0	0	0	0.5555555555555555555555555556	0
```
> The `degF` offset literal is `459.67 * 5/9` carried to decimal's full precision
> (`255.3722222222222222222222222222`). The implementation MUST verify this value at
> test time by computing `459.67m * 5m / 9m` and comparing to the catalog, so a typo
> in the literal is caught rather than silently accepted. (The catalog stores a
> literal because units.tsv has no expression syntax; the test is the guard.)

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Catalog_DegC_HasKelvinOffset()
{
    var registry = new UnitRegistry();
    var degC = registry.Resolve("degC")!.Value;
    Assert.Equal(273.15m, degC.Offset);
}

[Fact]
public void Catalog_DegF_OffsetIsExact459_67TimesFiveNinths()
{
    var registry = new UnitRegistry();
    var degF = registry.Resolve("degF")!.Value;
    Assert.Equal(459.67m * 5m / 9m, degF.Offset);   // exact, not a truncated literal
}

[Theory]
[InlineData("K")]
[InlineData("deltaC")]
[InlineData("deltaF")]
public void Catalog_NonOffsetTemperatureUnits_HaveZeroOffset(string name)
{
    var registry = new UnitRegistry();
    Assert.Equal(0m, registry.Resolve(name)!.Value.Offset);
}
```

#### Impact on Existing Tests
- `UnitCatalogTests` and `UnitRegistryTests` — scan for any assertion that asserts
  `degC.Offset == 0` or iterates all units asserting Offset == 0. If present, update
  to exempt `degC`/`degF`. (Exploration found the catalog comment says "Offset = 0
  for all units in this slice" — verify no test encodes that as a blanket assertion.)
- `=>` and arithmetic tests for `degC`/`degF`: today `degC` arithmetic ignores
  Offset (BuildUnitDimension zeroes it). After Step 2 the Offset is preserved on the
  attached value. Existing P2-002/P2-005 tests use only length/mass/time/etc., not
  temperature, so they are unaffected. Confirm no existing test does `20 degC + …`
  or `degC =>` (those land here / in P2-009).

### Step 2: Preserve Offset through atomic unit attachment
**Rationale:** Without this the offset never reaches the evaluator, so both the
functions (Step 3) and the `=>` block (Step 4) would be dead. Comes right after the
data so the value model is correct before any consumer reads it. Narrow change to one
method.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | In `BuildUnitDimension`, preserve the base unit's `Offset` for a single-factor, exponent-`+1` unit expression. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Assert that evaluating `20 degC` yields a value whose `Unit.Offset == 273.15m`, and that a compound/powered unit keeps Offset 0. |

#### Current Code (Evaluator.cs `BuildUnitDimension`, lines 268–292)
```csharp
private UnitDimension BuildUnitDimension(UnitExpr unitExpr)
{
    UnitDimension? acc = null;
    foreach (var factor in unitExpr.Factors)
    {
        var base_ = _units.Resolve(factor.Name)!.Value;
        var raised = base_.Pow(Math.Abs(factor.Exponent));
        var sign = factor.Exponent < 0 ? -1 : 1;

        if (acc is null)
        {
            acc = sign > 0
                ? raised
                : new UnitDimension(0, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, null).Combine(raised, -1);
        }
        else
        {
            acc = acc.Value.Combine(raised, sign);
        }
    }

    return acc!.Value with { DisplayName = unitExpr.DisplayName };
}
```

#### New Code (Evaluator.cs)
```csharp
private UnitDimension BuildUnitDimension(UnitExpr unitExpr)
{
    // Special case the only shape an offset (absolute temperature) unit ever takes:
    // a single atomic factor with exponent +1 (degC, degF, K). Pow/Combine zero the
    // Offset, so for any other shape the offset is correctly dropped (an offset on a
    // compound or powered dimension is meaningless). Preserving it here is what lets
    // '20 degC' carry its 273.15 offset into '=>' blocking and the temperature funcs.
    if (unitExpr.Factors is [{ Exponent: 1 } only])
    {
        var resolved = _units.Resolve(only.Name)!.Value;
        return resolved with { DisplayName = unitExpr.DisplayName };
    }

    UnitDimension? acc = null;
    foreach (var factor in unitExpr.Factors)
    {
        var base_ = _units.Resolve(factor.Name)!.Value;
        var raised = base_.Pow(Math.Abs(factor.Exponent));
        var sign = factor.Exponent < 0 ? -1 : 1;

        if (acc is null)
        {
            acc = sign > 0
                ? raised
                : new UnitDimension(0, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, null).Combine(raised, -1);
        }
        else
        {
            acc = acc.Value.Combine(raised, sign);
        }
    }

    return acc!.Value with { DisplayName = unitExpr.DisplayName };
}
```
> Note: the single-factor branch returns the resolved unit's full record (Scale +
> Offset + dimension vector) with the source's DisplayName — identical to the old
> behaviour for non-offset units (their Offset is already 0), so it is a no-op for
> `m`, `kg`, `s`, etc. and only changes degC/degF.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Evaluate_DegCValue_CarriesKelvinOffset()
{
    var value = EvaluateSingle("20 degC");           // existing test harness helper
    Assert.Equal(273.15m, value.Unit!.Value.Offset);
}

[Fact]
public void Evaluate_MeterValue_HasZeroOffset()
{
    var value = EvaluateSingle("5 m");
    Assert.Equal(0m, value.Unit!.Value.Offset);
}

[Fact]
public void Evaluate_PoweredUnit_DropsOffset()
{
    // (degC)^2 is nonsensical but must not carry an offset on a compound dimension.
    var value = EvaluateSingle("4 degC^2");
    Assert.Equal(0m, value.Unit!.Value.Offset);
}
```
> If `EvaluatorTests` has no single-value helper that exposes `Unit`, add a tiny
> private helper that runs through `Interpreter`/`Evaluator` and returns the lone
> `CalcValue`. Mirror an existing P2-001/P2-003 test that inspects `.Unit`.

#### Impact on Existing Tests
- None expected: for every non-offset unit the resolved record already has Offset 0,
  so output is byte-identical. Run the full `Calc.Core.Tests` suite to confirm the
  P2-001..P2-006 unit tests stay green.

### Step 3: Add toK / toCelsius / toFahrenheit to BuiltinFunctions
**Rationale:** The functions are the headline capability. They depend on the value
carrying its offset (Steps 1–2) but not on the `=>` block, so they can land and be
tested independently.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Register the three unary builtins; add the shared `ConvertTemperature` helper, the three wrappers, `FromTemperatureResult`, and `Info` entries. |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Table-driven conversion tests + non-temperature/dimensionless error tests + `:info` metadata test. |

#### New Code (BuiltinFunctions.cs)
Table registrations (in `Table`):
```csharp
// P2-008: offset-aware temperature conversions (spec §6, engineering §5.6).
["toK"] = Unary("toK", ToKelvin),
["toCelsius"] = Unary("toCelsius", ToCelsius),
["toFahrenheit"] = Unary("toFahrenheit", ToFahrenheit),
```
Info registrations (in `Info`):
```csharp
["toK"] = new("1", "Convert an absolute temperature (degC, degF, or K) to kelvin."),
["toCelsius"] = new("1", "Convert an absolute temperature (K, degF, or degC) to degrees Celsius."),
["toFahrenheit"] = new("1", "Convert an absolute temperature (K, degC, or degF) to degrees Fahrenheit."),
```
Implementation (new region near the other multi-arg builtins):
```csharp
// -------------------------------------------------------------------------
// P2-008: temperature conversions — offset-aware (spec §6, engineering §5.6).
// Each absolute scale u satisfies  T_K = magnitude*u.Scale + u.Offset.
// We convert the source magnitude to kelvin via its own scale+offset, then to
// the requested target scale+offset. The required offsets live in the unit
// catalog (units.tsv); this type owns a private registry to read them, so the
// constants are defined in exactly one place. Calc.Core stays I/O-free.
// -------------------------------------------------------------------------

private static readonly Units.UnitRegistry Units = new();

private static CalcValue ToKelvin(CalcValue arg, SourceSpan span) =>
    ConvertTemperature(arg, "K", "toK", span);

private static CalcValue ToCelsius(CalcValue arg, SourceSpan span) =>
    ConvertTemperature(arg, "degC", "toCelsius", span);

private static CalcValue ToFahrenheit(CalcValue arg, SourceSpan span) =>
    ConvertTemperature(arg, "degF", "toFahrenheit", span);

// Convert a temperature-bearing argument to <targetName>. The argument must carry
// a temperature dimension whose unit is one of the absolute scales (K, degC, degF);
// anything else (no unit, a non-temperature unit, a non-number) is UnitMismatch/Type.
private static CalcValue ConvertTemperature(
    CalcValue arg, string targetName, string fnName, SourceSpan span)
{
    var magnitude = ToTemperatureMagnitude(arg, fnName, span);
    var source = arg.Unit!.Value;          // non-null: ToTemperatureMagnitude guaranteed it
    var target = Units.Resolve(targetName)!.Value;

    // Source magnitude → kelvin → target magnitude.
    var kelvin = magnitude * source.Scale + source.Offset;
    var result = (kelvin - target.Offset) / target.Scale;

    return FromTemperatureResult(result) with { Unit = target with { DisplayName = targetName } };
}

// Validate the argument is an absolute temperature value and return its magnitude.
// No unit, a non-temperature unit, or an offset-free temperature unit (deltaC/deltaF)
// → UnitMismatch (you can't anchor a difference to an absolute scale). A non-number
// (boolean/string/complex/NaN) → Type, via ToDecimal.
private static decimal ToTemperatureMagnitude(CalcValue arg, string fnName, SourceSpan span)
{
    if (arg.Unit is not { } unit || !IsAbsoluteTemperature(unit))
    {
        throw new CalcError(
            ErrorKind.UnitMismatch, span,
            $"'{fnName}' expects an absolute temperature (degC, degF, or K)",
            hint: "attach a temperature unit, e.g. toK(20 degC)");
    }

    return ToDecimal(arg, span);          // raises Type for a non-number magnitude
}

// True when the unit is a single-temperature-dimension ABSOLUTE scale, i.e. it has
// the temperature dimension and carries an offset OR is kelvin itself. deltaC/deltaF
// (Offset 0, Scale 1 or 5/9) are temperature DIFFERENCES, not absolute scales —
// excluded so toK(5 deltaC) is a clear error rather than a silent miscalculation.
private static bool IsAbsoluteTemperature(in Units.UnitDimension unit) =>
    IsPureTemperatureDimension(unit) &&
    (unit.Offset != 0m || IsKelvin(unit));

private static bool IsKelvin(in Units.UnitDimension unit) =>
    unit.Offset == 0m && unit.Scale == 1m;   // K: temperature, scale 1, no offset

private static bool IsPureTemperatureDimension(in Units.UnitDimension d) =>
    d.Temperature == 1 && d.Length == 0 && d.Mass == 0 && d.Time == 0 &&
    d.Current == 0 && d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

// A temperature result re-tightens to an exact IntegerValue when whole (so
// toFahrenheit(20 degC) prints '68 degF', not '68.0 degF'); otherwise a float
// scalar keeping its decimals (293.15, 26.85, 80.33). Mirrors lerp's FromDecimal.
private static CalcValue FromTemperatureResult(decimal result) =>
    result == Math.Truncate(result) && result >= long.MinValue && result <= long.MaxValue
        ? new IntegerValue((long)result)
        : new ScalarValue(result, IsFloat: true);
```
> **`deltaC`/`deltaF` decision (documented for the reviewer):** the task scope says
> delta-unit handling is P2-009, and the spec is silent on `toK(5 deltaC)`. Treating a
> delta unit as a UnitMismatch in the temperature functions is the safe, honest choice
> — it never silently produces a wrong absolute temperature, and it does not pre-empt
> P2-009 (which adds the delta `=>` paths and arithmetic, not delta-into-function
> coercion). `IsAbsoluteTemperature` enforces this.

> **Naming collision note:** the new `private static readonly Units.UnitRegistry
> Units` field shadows the `Calc.Core.Units` namespace inside this class. To avoid
> ambiguity, reference the type and helpers via the fully-qualified `Units.UnitRegistry`
> / `Units.UnitDimension` in signatures as written, OR (cleaner) name the field
> `_units` — but `BuiltinFunctions` is a static class, so a static field reads as
> `Registry`. **Decision:** name the field `Registry` (static, PascalCase per .NET
> conventions for non-private-instance fields) and keep `Units.UnitDimension` for the
> namespace-qualified type. Final field: `private static readonly UnitRegistry Registry = new();`
> with `using Calc.Core.Units;` added to the file's usings.

#### Tests to Write FIRST (RED phase)
```csharp
// The six spec §6 conversions (engineering §5.6), asserted on formatted output.
[Theory]
[InlineData("toK", "20 degC", "293.15 K")]
[InlineData("toK", "68 degF", "293.15 K")]
[InlineData("toCelsius", "300 K", "26.85 degC")]
[InlineData("toCelsius", "68 degF", "20 degC")]
[InlineData("toFahrenheit", "300 K", "80.33 degF")]
[InlineData("toFahrenheit", "20 degC", "68 degF")]
public void TemperatureFunction_Converts_ProducesSpecOutput(string fn, string arg, string expected)
{
    // Evaluate the full source so unit attachment runs (offset must be present).
    Assert.Equal(expected, Interpreter.Run($"{fn}({arg})"));
}

[Theory]
[InlineData("toK")]
[InlineData("toCelsius")]
[InlineData("toFahrenheit")]
public void TemperatureFunction_Identity_ReturnsSameMagnitude(string fn)
{
    // toK(300 K) → 300 K, etc. (engineering §5.6 identity arm).
    var self = fn == "toK" ? "300 K" : fn == "toCelsius" ? "26.85 degC" : "80.33 degF";
    var unit = self.Split(' ')[1];
    Assert.Equal(self, Interpreter.Run($"{fn}({self.Split(' ')[0]} {unit})"));
}

[Fact]
public void TemperatureFunction_OnNonTemperatureUnit_RaisesUnitMismatch()
{
    var error = Assert.Throws<CalcError>(() => Interpreter.RunOrThrow("toK(5 m)")); // see harness note
    Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
}

[Fact]
public void TemperatureFunction_OnDimensionless_RaisesUnitMismatch()
{
    var error = Assert.Throws<CalcError>(() => /* evaluate "toK(5)" */ );
    Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
}

[Fact]
public void TemperatureFunction_OnDeltaUnit_RaisesUnitMismatch()
{
    var error = Assert.Throws<CalcError>(() => /* evaluate "toK(5 deltaC)" */ );
    Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
}

[Theory]
[InlineData("toK", "1")]
[InlineData("toCelsius", "1")]
[InlineData("toFahrenheit", "1")]
public void TemperatureFunction_HasInfoMetadata(string name, string expectedArity)
{
    Assert.True(BuiltinFunctions.TryGetInfo(name, out var info));
    Assert.Equal(expectedArity, info.Arity);
}
```
> **Harness note:** `BuiltinFunctionsTests` currently calls `BuiltinFunctions.Apply`
> directly with pre-built values. To test the offset path the argument must carry a
> unit, so either (a) construct `new ScalarValue(20m){ Unit = degCdim }` via a
> `UnitRegistry` lookup and call `Apply1`, or (b) drive through `Interpreter.Run`.
> Prefer (b) for the conversion goldens (it exercises attachment + offset end to end);
> use (a) for the error-kind assertions where catching the `CalcError` is cleaner.
> If a direct-throw assertion is awkward through `Interpreter.Run` (which formats
> errors to a string), assert on the formatted string containing `Error[unit-mismatch]`
> instead — mirror the existing `Apply_*_RaisesDomain`/error tests' style in this file.

#### Impact on Existing Tests
- `BuiltinFunctions.Names` count and the REPL `:info` round-trip: any test asserting
  the exact builtin count or enumerating `Names` must add the three new names. Search
  `BuiltinFunctionsTests` / `ReplCommandsTests` for a `Names.Count()`/length assertion.
- No existing builtin behaviour changes.

### Step 4: Block `=>` on offset (absolute temperature) units
**Rationale:** Independent of Step 3; needs Step 2's preserved offset to fire. Placed
after the functions exist so the error hint can name working alternatives.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Insert the offset guard in `EvaluateUnitConversion` as §5.5 step 3 (after the unit-presence check, before compatibility). |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Assert `20 degC => degF` raises `UnitMismatch` with the steering hint; assert a non-offset temperature `=>` (`1 deltaC => K`, deferred to P2-009 — only assert it is *not* offset-blocked, i.e. does not hit this guard) still reaches compatibility. |

#### Current Code (Evaluator.cs `EvaluateUnitConversion`, lines 240–262)
```csharp
        var target = BuildUnitDimension(node.TargetUnit);

        if (value.Unit is not { } source)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                node.TargetUnit.Span,
                $"cannot convert dimensionless [1] to {UnitNaming.CategoryName(target)}",
                hint: "the left side of '=>' must carry a unit to convert");
        }

        if (!_units.AreDimensionsCompatible(source, target))
        {
```

#### New Code (Evaluator.cs)
```csharp
        var target = BuildUnitDimension(node.TargetUnit);

        if (value.Unit is not { } source)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                node.TargetUnit.Span,
                $"cannot convert dimensionless [1] to {UnitNaming.CategoryName(target)}",
                hint: "the left side of '=>' must carry a unit to convert");
        }

        // Engineering §5.5 step 3: '=>' is purely multiplicative and cannot apply an
        // additive offset, so a value on an ABSOLUTE temperature scale (degC/degF,
        // Offset != 0) cannot be converted with '=>'. Steer the user to the dedicated
        // offset-aware functions. deltaC/deltaF (Offset 0) are unaffected and keep
        // their '=>' path (P2-009).
        if (source.Offset != 0m)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                node.TargetUnit.Span,
                $"cannot use '=>' on an absolute temperature ({source.DisplayName})",
                hint: "use toK, toCelsius, or toFahrenheit for offset temperature conversions");
        }

        if (!_units.AreDimensionsCompatible(source, target))
        {
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Convert_AbsoluteTemperature_IsOffsetBlocked()
{
    var error = /* evaluate "20 degC => degF" and capture the CalcError */;
    Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    Assert.Contains("toK", error.Hint);   // steering hint mentions the functions
}

[Fact]
public void Convert_KelvinToKelvin_IsNotOffsetBlocked()
{
    // K has Offset 0, so '=>' is allowed (identity scale). Result: 300 K.
    Assert.Equal("300 K", Interpreter.Run("300 K => K"));
}
```
> `degF` as the target is fine — only the SOURCE offset blocks. `300 K => degC` would
> still be blocked? No: the source `K` has Offset 0, so it passes step 3 and then
> fails compatibility? They share the temperature dimension, so it passes
> compatibility and does a *scale-only* conversion that ignores the target offset —
> producing a numerically wrong degC. **Decision:** Out of scope here. The task
> observable and behaviors only require blocking when the *source* carries an offset
> (`20 degC => degF`). `K => degC`/`K => degF` mis-conversion via `=>` is a pre-existing
> sharp edge the spec steers around by telling users to use the functions; P2-009 owns
> the broader temperature `=>`/arithmetic rules. Do **not** expand the guard beyond the
> source-offset check the task specifies — note this in the plan so review does not
> flag it as a gap.

#### Impact on Existing Tests
- No existing `=>` test uses an offset unit (all use length/mass/etc. with Offset 0),
  so the new guard never fires for them. Confirm the P2-004/P2-005 conversion suites
  stay green.

### Step 5: Help text, REPL, CHANGELOG, golden corpus, integration test
**Rationale:** Completeness contract — the slice is not done until the binary
advertises the feature, the docs lock the examples, and the real binary is exercised.
Last because it depends on the behaviour from Steps 1–4 being in place.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add a Temperature line to the help text listing the three functions and the offset-block rule. |
| `src/Calc.Repl/ReplCommands.cs` | modify | (Optional) The `:help` text is command-focused; add a one-line note that temperature uses `toK`/`toCelsius`/`toFahrenheit` only if it fits the existing style. The DoD "REPL text lists the functions" is satisfied by `:info toK` working (Step 3) + the CLI help; confirm with the reviewer. **Decision:** satisfy the DoD via CLI `--help` (Step 5) + `:info` metadata (Step 3); do not bloat `:help` (it lists *commands*, not functions). |
| `docs/golden/examples.md` | modify | Add a `P2-008` section (a `` ```calc `` fence) with the six conversions as `#=>` lines. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` so the six new examples flow into the corpus. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add: the four observable commands (3 conversions + the offset-block error exit 3) and a help-advertises-temperature assertion. |
| `CHANGELOG.md` | modify | Add a P2-008 entry under Unreleased, mirroring the P2-004..P2-006 style. |

#### New Code (Program.cs help, after the Unit conversion paragraph ~line 146)
```
    Temperature: Celsius and Fahrenheit are offset scales, so '=>' cannot convert
    them (20 degC => degF is an error, exit 3). Use the functions toK, toCelsius,
    and toFahrenheit instead (e.g. `calc -e "toK(20 degC)"` prints 293.15 K).
```

#### New Code (docs/golden/examples.md, new section before "Not yet evaluable")
```markdown
## Temperature conversions (spec §6) — P2-008

```calc
toK(20 degC)         #=> 293.15 K
toK(68 degF)         #=> 293.15 K
toCelsius(300 K)     #=> 26.85 degC
toCelsius(68 degF)   #=> 20 degC
toFahrenheit(300 K)  #=> 80.33 degF
toFahrenheit(20 degC) #=> 68 degF
```
```
> The offset-block error is asserted in the integration test, not the golden corpus
> (the corpus locks happy-path stdout; error exit codes belong to CliTests).

#### Tests to Write FIRST (RED phase) — CliTests.cs
```csharp
// P2-008: temperature conversions and offset blocking.
[Theory]
[InlineData("toK(20 degC)", "293.15 K")]
[InlineData("toCelsius(300 K)", "26.85 degC")]
[InlineData("toFahrenheit(20 degC)", "68 degF")]
public void Cli_TemperatureConversion_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_AbsoluteTemperatureConversion_IsBlockedExit3()
{
    var result = RunCli("-e", "20 degC => degF");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unit-mismatch]", result.Stderr);
    Assert.Contains("toK", result.Stderr);          // steering hint
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_Help_AdvertisesTemperatureFunctions()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("toK", result.Stdout);
    Assert.Contains("toCelsius", result.Stdout);
    Assert.Contains("toFahrenheit", result.Stdout);
}
```

#### Impact on Existing Tests
- `gen-golden.py --check` runs in pre-push/CI; the corpus MUST be regenerated after
  editing `examples.md` or the check fails. Run `python3 scripts/gen-golden.py` and
  commit the updated `golden-examples.tsv`.
- A help-text snapshot/length test, if any, must be updated. Search `CliTests` for an
  exact-help-string assertion (exploration found only `Contains` assertions, which are
  additive-safe).

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | offset assertions | add | new degC/degF offset tests; update any blanket "Offset == 0" assertion |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | (scan) | possible | update if it asserts all units have Offset 0 |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | offset preservation + `=>` block | add | new offset/attach/convert tests |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | conversions + errors + info + Names count | add | new temperature tests; bump any builtin-count assertion by 3 |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `:info`/Names | possible | update if it asserts an exact builtin set/count |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated) | regenerate | run gen-golden.py |
| `tests/Calc.Integration.Tests/CliTests.cs` | temperature CLI | add | 3 conversions + offset-block + help |

## Risks and Edge Cases
- **Risk: offset silently zeroed by `Pow`/`Combine`.** Confirmed during exploration —
  this is *the* load-bearing fix (Step 2). → **Mitigation:** single-factor special
  case in `BuildUnitDimension` + a direct `Unit.Offset` assertion test so a regression
  is caught at the value level, not just the formatted output.
- **Edge case: whole-number result formatting (`20 degC`, `68 degF`).** `=>` keeps
  `.0`; the functions must not. → **Handling:** `FromTemperatureResult` re-tightens to
  `IntegerValue` when whole (Decision 4); golden + integration tests lock the bare form.
- **Edge case: exact `degF` offset.** A truncated literal would drift `toCelsius(68
  degF)` off `20`. → **Handling:** catalog stores the full 28-digit literal; a unit
  test asserts it equals computed `459.67m * 5m / 9m`.
- **Edge case: `deltaC`/`deltaF` into a temperature function.** Spec-silent, P2-009
  territory. → **Handling:** `IsAbsoluteTemperature` excludes Offset-0 non-kelvin
  temperature units → clean `UnitMismatch`, never a wrong number.
- **Edge case: `K => degC`/`K => degF` numeric correctness.** `=>` from kelvin does a
  scale-only conversion and ignores the target offset, producing a wrong magnitude. →
  **Handling:** out of scope (task blocks only *source*-offset). Documented in Step 4
  so review treats it as deferred (P2-009), not a defect.
- **Risk: `BuiltinFunctions` Calc.Core boundary.** Adding a `UnitRegistry` field is
  pure (catalog is an embedded resource, no filesystem I/O — same pattern as
  `Evaluator`). → **Mitigation:** reuse `UnitRegistry`/`UnitCatalog`; add no I/O usings.
- **Risk: golden corpus drift.** → **Mitigation:** regenerate and commit
  `golden-examples.tsv`; `ci-local.sh` runs `gen-golden.py --check`.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "toK(20 degC)"          # 293.15 K
dotnet run --project src/Calc.Cli -- -e "toCelsius(300 K)"      # 26.85 degC
dotnet run --project src/Calc.Cli -- -e "toFahrenheit(20 degC)" # 68 degF
dotnet run --project src/Calc.Cli -- -e "20 degC => degF"; echo "exit=$?"  # Error[unit-mismatch] ...; exit=3
```
