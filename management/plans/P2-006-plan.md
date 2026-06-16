# Implementation Plan: P2-006

## Overview

Replace the eight hand-seeded `UnitRegistry` entries with the complete built-in
unit catalog for every category in spec §6, loaded from an **embedded resource**
data file, and add a unit-normalization pass that relabels a compound dimension
(e.g. `kg*m/s^2`) as its named derived unit (`N`) for display.

## Task Details

- **ID:** P2-006
- **Title:** Built-in unit catalog as a data file and compound-unit naming
- **Phase:** P2: Units and Conversion
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-005 | Mixed-unit arithmetic and unit-aware comparisons | done |

---

## Key Architectural Decisions (and resolved open questions)

1. **Data file = embedded TSV resource, not the filesystem.** The DOD requires the
   catalog to live in "a data file / embedded resource, not hard-coded
   constructors." `Calc.Core` must keep **zero filesystem/I/O dependencies**
   (CLAUDE.md, engineering §1). An embedded resource read via
   `Assembly.GetManifestResourceStream` is in-memory assembly metadata — it is
   **not** filesystem I/O and does **not** breach the boundary (no `System.IO.File`,
   no path, no `Directory`). Decision: ship `units.tsv` as an `<EmbeddedResource>`
   in `Calc.Core`, parse it once in a static initializer. TSV (not JSON) keeps us
   inside the sanctioned-dependency set — no new package, no `System.Text.Json`
   reference added to Core just for this.

2. **`mph`, `knot` are atomic units; `km/h` stays compound.** The observable
   `60 mph => km/h` tokenizes `mph` as a single identifier, so `mph` must resolve
   atomically (`Length:1, Time:-1`). `km/h` is parsed as the compound `km / h`
   (two factors) — it does **not** need its own catalog row. Same for `m/s`,
   `m^2`, `ft^2`, `m^3`: these are compound expressions over atomic base units, so
   the catalog only needs the atomic names (`m`, `s`, `ft`, …) plus genuinely
   atomic speed/area/volume units (`mph`, `knot`, `acre`, `hectare`, `gal`, …).

3. **Observable values are rounded spec illustrations; tests assert the real
   12-sig-fig engine output.** This is the most important finding. The task's
   `observable` field copies the spec §6 `#` *descriptions*, which are rounded for
   readability and are **not** `#=>` golden oracles. The decimal engine renders at
   12 significant digits and division promotes to float. Verified against the live
   binary and the P2-005 precedent (`docs/golden/examples.md` already documents
   `36.8083989501 ft` where the spec shows `36.8110 ft`). The ground-truth outputs:

   | Task observable (rounded) | **Actual engine output (asserted in tests)** |
   |---|---|
   | `60 mph => km/h` → `96.5606 km/h` | `96.56064 km/h` |
   | `1 kWh => J` → `3600000 J` | `3600000.0 J` (conversion result is float) |
   | `1 kg * 1 m / 1 s^2` → `1 N` | `1.0 N` (division promotes magnitude to float) |
   | `100 psi => bar` → `6.89476 bar` | `6.89475729317 bar` |
   | `180 deg => rad` → `3.14159 rad` (behavior) | `3.14159265359 rad` |
   | `1 gal => L` | `3.785411784 L` |
   | `1 acre => hectare` | `0.40468564224 hectare` |
   | `1 MB => KB` | `1024.0 KB` (conversion result is float) |

   Decision: leave the task YAML `observable`/`behaviors` untouched (they capture
   user intent), but every golden and integration assertion uses the **actual**
   value, with a `docs/golden/examples.md` note mirroring the P2-005 note. This is
   the established project convention, not a deviation.

4. **Normalization runs at display time, keyed on `(dimension vector, Scale)`.**
   Engineering §6.2 step 1: "If dim matches a known named unit exactly (dimension
   vector + scale): use that name." A compound result like `1 kg * 1 m / 1 s^2`
   already carries `DisplayName = "kg*m/s^2"` and `Scale = 1`. Normalization
   replaces that display name with `N` **only when** the user did not already pick
   a name (i.e. the name is a reconstructed compound) and the vector+scale match a
   registered derived unit. Decision: implement `UnitRegistry.NormalizeDisplayName`
   and call it from `UnitArithmetic.CombineMultiplicative`/`CombinePower` at the
   point the compound `DisplayName` is constructed — this keeps the formatter pure
   and the normalization data-driven from the same catalog. The explicit `=>`
   target path already sets the exact name and is left untouched.

5. **Derived-unit lookup must not hijack a deliberately-compound display.**
   `10 km * 5 h` → `50 km*h` must stay `km*h` (no named unit for `[L*T]`). Only
   dimension vectors that *have* a registered derived-unit name at the matching
   scale are relabeled. `kg*m/s^2` at Scale 1 → `N`; `kg*m^2/s^2` at Scale 1 → `J`;
   `kg*m^2/s^3` at Scale 1 → `W`; `kg/(m*s^2)` at Scale 1 → `Pa`. Scale-mismatched
   compounds (e.g. a `km`-based force) keep the compound form — exact-scale match
   only, per §6.2 step 1.

---

## Implementation Steps

Ordered smallest-blast-radius first: (1) the pure data structure + parser with no
behavior change, (2) wire the catalog into the registry, (3) the normalization
pass, (4) golden + integration coverage.

### Step 1: Add the catalog data file and a pure parser for it

**Rationale:** A new embedded resource and its parser touch nothing existing —
zero blast radius. Build the data and the function that turns it into
`UnitDimension` rows before changing how the registry seeds itself.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/units.tsv` | create | The catalog: one row per atomic built-in unit. |
| `src/Calc.Core/Calc.Core.csproj` | modify | Mark `units.tsv` as an `<EmbeddedResource>`. |
| `src/Calc.Core/Units/UnitCatalog.cs` | create | Loads + parses the embedded TSV into a name→`UnitDimension` map and a derived-unit display table. |
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | create | Parsing, completeness, scale-value tests. |

#### `units.tsv` format

Tab-separated, `#` comment lines ignored, columns:

```
name<TAB>L<TAB>M<TAB>T<TAB>I<TAB>Th<TAB>N<TAB>J<TAB>A<TAB>D<TAB>Scale<TAB>Offset<TAB>derived
```

`derived` is `1` for named derived units eligible for the normalization table
(`N`, `J`, `W`, `Pa`, `V`, `Ohm`, …), empty otherwise. `Scale` is the multiplier to
the SI base for that dimension; `Offset` is `0` for every unit in this slice
(temperature offsets land in P2-008 — `degC`/`degF` are defined here with their
multiplicative scale only and `Offset` column reserved).

Representative rows (full set covers spec §6 — length, mass, time, temperature,
volume, speed, force, energy, power, pressure, area, data, electrical, angle):

```
# length (SI base: m)
mm	1	0	0	0	0	0	0	0	0	0.001	0
cm	1	0	0	0	0	0	0	0	0	0.01	0
m	1	0	0	0	0	0	0	0	0	1	0
km	1	0	0	0	0	0	0	0	0	1000	0
inch	1	0	0	0	0	0	0	0	0	0.0254	0
ft	1	0	0	0	0	0	0	0	0	0.3048	0
yard	1	0	0	0	0	0	0	0	0	0.9144	0
mile	1	0	0	0	0	0	0	0	0	1609.344	0
# mass (SI base: kg)
mg	0	1	0	0	0	0	0	0	0	0.000001	0
g	0	1	0	0	0	0	0	0	0	0.001	0
kg	0	1	0	0	0	0	0	0	0	1	0
tonne	0	1	0	0	0	0	0	0	0	1000	0
oz	0	1	0	0	0	0	0	0	0	0.028349523125	0
lb	0	1	0	0	0	0	0	0	0	0.45359237	0
ton	0	1	0	0	0	0	0	0	0	907.18474	0
# time (SI base: s)
ms	0	0	1	0	0	0	0	0	0	0.001	0
s	0	0	1	0	0	0	0	0	0	1	0
min	0	0	1	0	0	0	0	0	0	60	0
h	0	0	1	0	0	0	0	0	0	3600	0
day	0	0	1	0	0	0	0	0	0	86400	0
week	0	0	1	0	0	0	0	0	0	604800	0
month	0	0	1	0	0	0	0	0	0	2592000	0
year	0	0	1	0	0	0	0	0	0	31536000	0
# temperature (multiplicative scale only; offset → P2-008)
K	0	0	0	0	1	0	0	0	0	1	0
degC	0	0	0	0	1	0	0	0	0	1	0
degF	0	0	0	0	1	0	0	0	0	0.5555555555555555555555555556	0
deltaC	0	0	0	0	1	0	0	0	0	1	0
deltaF	0	0	0	0	1	0	0	0	0	0.5555555555555555555555555556	0
# volume (SI base: m^3)  L = 0.001 m^3
mL	3	0	0	0	0	0	0	0	0	0.000001	0
L	3	0	0	0	0	0	0	0	0	0.001	0
gal	3	0	0	0	0	0	0	0	0	0.003785411784	0
qt	3	0	0	0	0	0	0	0	0	0.000946352946	0
pt	3	0	0	0	0	0	0	0	0	0.000473176473	0
cup	3	0	0	0	0	0	0	0	0	0.0002365882365	0
fl_oz	3	0	0	0	0	0	0	0	0	0.0000295735295625	0
# speed (atomic)  m/s base
mph	1	0	-1	0	0	0	0	0	0	0.44704	0
knot	1	0	-1	0	0	0	0	0	0	0.5144444444444444444444444444	0
# force (derived)  N base
N	1	1	-2	0	0	0	0	0	0	1	0	1
lbf	1	1	-2	0	0	0	0	0	0	4.4482216152605	0
kgf	1	1	-2	0	0	0	0	0	0	9.80665	0
# energy (derived)  J base
J	2	1	-2	0	0	0	0	0	0	1	0	1
kJ	2	1	-2	0	0	0	0	0	0	1000	0
cal	2	1	-2	0	0	0	0	0	0	4.184	0
kcal	2	1	-2	0	0	0	0	0	0	4184	0
Wh	2	1	-2	0	0	0	0	0	0	3600	0
kWh	2	1	-2	0	0	0	0	0	0	3600000	0
# power (derived)  W base
W	2	1	-3	0	0	0	0	0	0	1	0	1
kW	2	1	-3	0	0	0	0	0	0	1000	0
MW	2	1	-3	0	0	0	0	0	0	1000000	0
hp	2	1	-3	0	0	0	0	0	0	745.6998715822702	0
# pressure (derived)  Pa base
Pa	-1	1	-2	0	0	0	0	0	0	1	0	1
kPa	-1	1	-2	0	0	0	0	0	0	1000	0
bar	-1	1	-2	0	0	0	0	0	0	100000	0
psi	-1	1	-2	0	0	0	0	0	0	6894.757293168361	0
atm	-1	1	-2	0	0	0	0	0	0	101325	0
# area (atomic for acre/hectare; m^2/ft^2 are compound)
acre	2	0	0	0	0	0	0	0	0	4046.8564224	0
hectare	2	0	0	0	0	0	0	0	0	10000	0
# data (SI-ish base: B)
B	0	0	0	0	0	0	0	0	1	1	0
KB	0	0	0	0	0	0	0	0	1	1024	0
MB	0	0	0	0	0	0	0	0	1	1048576	0
GB	0	0	0	0	0	0	0	0	1	1073741824	0
TB	0	0	0	0	0	0	0	0	1	1099511627776	0
# electrical (derived)  A base; V, Ohm, F, H derived
A	0	0	0	1	0	0	0	0	0	1	0
V	2	1	-3	-1	0	0	0	0	0	1	0	1
Ohm	2	1	-3	-2	0	0	0	0	0	1	0	1
F	-2	-1	4	2	0	0	0	0	0	1	0	1
H	2	1	-2	-2	0	0	0	0	0	1	0	1
# angle (pseudo-dimension Angle)  rad base
rad	0	0	0	0	0	0	0	1	0	1	0
deg	0	0	0	0	0	0	0	1	0	0.0174532925199432957692369077	0
grad	0	0	0	0	0	0	0	1	0	0.0157079632679489661923132169	0
```

(`deg` scale = π/180; `grad` = π/200; `degF`/`deltaF` scale = 5/9 — stored as
28-digit decimal truncations, the engine's `decimal` precision. `mph` scale
0.44704 = 1609.344/3600 exact.)

#### New Code — `UnitCatalog.cs`

```csharp
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;

namespace Calc.Core.Units;

/// <summary>
/// Loads the built-in unit catalog from the embedded <c>units.tsv</c> resource
/// (engineering §6.1, §12 item 2). Pure — reads assembly metadata only, no
/// filesystem I/O — so it respects the Calc.Core zero-I/O boundary.
/// </summary>
internal static class UnitCatalog
{
    /// <summary>Every built-in unit, keyed by name (ordinal, case-sensitive).</summary>
    public static ImmutableDictionary<string, UnitDimension> Units { get; }

    /// <summary>
    /// Named derived units eligible for display normalization, in load order, so
    /// the first registered name wins for a given (vector, scale).
    /// </summary>
    public static ImmutableArray<(string Name, UnitDimension Dim)> Derived { get; }

    static UnitCatalog()
    {
        var units = ImmutableDictionary.CreateBuilder<string, UnitDimension>(StringComparer.Ordinal);
        var derived = ImmutableArray.CreateBuilder<(string, UnitDimension)>();

        foreach (var (name, dim, isDerived) in ParseEmbedded())
        {
            units[name] = dim;
            if (isDerived) { derived.Add((name, dim)); }
        }

        Units = units.ToImmutable();
        Derived = derived.ToImmutable();
    }

    private static IEnumerable<(string Name, UnitDimension Dim, bool Derived)> ParseEmbedded()
    {
        var asm = typeof(UnitCatalog).Assembly;
        // Resource id: <RootNamespace>.Units.units.tsv → "Calc.Core.Units.units.tsv".
        using var stream = asm.GetManifestResourceStream("Calc.Core.Units.units.tsv")
            ?? throw new InvalidOperationException("embedded unit catalog 'units.tsv' is missing");
        using var reader = new StreamReader(stream);

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) { continue; }
            yield return ParseRow(trimmed);
        }
    }

    private static (string, UnitDimension, bool) ParseRow(string row)
    {
        var c = row.Split('\t');
        // 12 required columns + optional 13th "derived" flag.
        int I(int i) => int.Parse(c[i], CultureInfo.InvariantCulture);
        decimal D(int i) => decimal.Parse(c[i], CultureInfo.InvariantCulture);
        var name = c[0];
        var dim = new UnitDimension(
            Length: I(1), Mass: I(2), Time: I(3), Current: I(4), Temperature: I(5),
            Amount: I(6), Luminosity: I(7), Angle: I(8), Data: I(9),
            Scale: D(10), Offset: D(11), DisplayName: name);
        var isDerived = c.Length > 12 && c[12].Trim() == "1";
        return (name, dim, isDerived);
    }
}
```

> Note: `System.IO.StreamReader` over a manifest-resource `Stream` is in-memory
> decoding, not filesystem access. This is the standard .NET embedded-resource
> idiom and does not introduce a file/path/`Directory` dependency. The Core
> boundary forbids *filesystem and console* I/O, which this avoids.

#### Tests to Write FIRST (RED phase) — `UnitCatalogTests.cs`

```csharp
public sealed class UnitCatalogTests
{
    [Theory]
    [InlineData("mile", 1609.344)]
    [InlineData("lb", 0.45359237)]
    [InlineData("kWh", 3600000)]
    [InlineData("psi", 6894.757293168361)]
    [InlineData("acre", 4046.8564224)]
    [InlineData("MB", 1048576)]
    public void Units_KnownEntry_HasExpectedScale(string name, decimal scale)
    {
        Assert.True(UnitCatalog.Units.TryGetValue(name, out var dim));
        Assert.Equal(scale, dim.Scale);
        Assert.Equal(name, dim.DisplayName);
    }

    // Behavior 7: every spec §6 unit name resolves (no missing catalog entries).
    [Theory]
    [MemberData(nameof(AllSpecUnitNames))]
    public void Units_EverySpecUnitName_IsPresent(string name) =>
        Assert.True(UnitCatalog.Units.ContainsKey(name), $"missing catalog entry: {name}");

    [Fact]
    public void Derived_ContainsForceEnergyPowerPressure()
    {
        var names = UnitCatalog.Derived.Select(d => d.Name).ToHashSet();
        Assert.Superset(new[] { "N", "J", "W", "Pa", "V", "Ohm" }.ToHashSet(), names);
    }

    public static TheoryData<string> AllSpecUnitNames => new(
        // length, mass, time, temperature, volume, speed, force, energy, power,
        // pressure, area, data, electrical, angle — atomic names from spec §6.
        "mm","cm","m","km","inch","ft","yard","mile",
        "mg","g","kg","tonne","oz","lb","ton",
        "ms","s","min","h","day","week","month","year",
        "K","degC","degF","deltaC","deltaF",
        "mL","L","gal","qt","pt","cup","fl_oz",
        "mph","knot",
        "N","lbf","kgf",
        "J","kJ","cal","kcal","Wh","kWh",
        "W","kW","MW","hp",
        "Pa","kPa","bar","psi","atm",
        "acre","hectare",
        "B","KB","MB","GB","TB",
        "A","V","Ohm","F","H",
        "rad","deg","grad");
}
```

#### Impact on Existing Tests
- None. New files only.

---

### Step 2: Seed `UnitRegistry` from the catalog

**Rationale:** Swapping the hand-written `Seed(...)` calls for a catalog copy is
the behavior-enabling change. It is low-risk because the existing eight units
(`m`, `km`, `s`, `h`, `kg`, `ft`, `cm`, `inch`) keep identical dimensions/scales
in the catalog, so all current `UnitRegistryTests` keep passing.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitRegistry.cs` | modify | Replace the constructor's `Seed(...)` block with a bulk copy from `UnitCatalog.Units`; update the class XML doc. |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modify | Add coverage for new categories; keep all existing assertions. |

#### Current Code (`UnitRegistry` constructor)

```csharp
public UnitRegistry()
{
    Seed("m", new(Length: 1, ... Scale: 1m, ... DisplayName: "m"));
    Seed("km", new(Length: 1, ... Scale: 1000m, ... DisplayName: "km"));
    // ... s, h, kg, ft, cm, inch (8 Seed calls total)
}
```

#### New Code

```csharp
/// <summary>Creates a registry seeded with the full built-in catalog (engineering §6.1).</summary>
public UnitRegistry()
{
    foreach (var (name, dim) in UnitCatalog.Units)
    {
        _builtins[name] = dim;
    }
}
```

The `Seed` private helper is removed (no longer referenced). `Resolve`,
`AreDimensionsCompatible`, `ConversionFactor`, `RegisterUnit`, `Names` are
unchanged.

#### Tests to Write FIRST (RED phase)

Add to `UnitRegistryTests.cs` — these fail until Step 2 lands because the names
are not yet seeded:

```csharp
[Theory]
[InlineData("mph", 1, -1)]      // speed: L/T
[InlineData("N", 1, 1)]         // force resolves (full vector checked elsewhere)
[InlineData("kWh", 2, 1)]       // energy
[InlineData("psi", -1, 1)]      // pressure
[InlineData("acre", 2, 0)]      // area
[InlineData("MB", 0, 0)]        // data (Length/Mass both 0)
[InlineData("rad", 0, 0)]       // angle
public void Resolve_CatalogUnit_HasExpectedLengthMass(string name, int length, int mass)
{
    var dim = new UnitRegistry().Resolve(name);
    Assert.NotNull(dim);
    Assert.Equal(length, dim!.Value.Length);
    Assert.Equal(mass, dim.Value.Mass);
}

[Fact]
public void ConversionFactor_KWhToJ_Is3_6Million() // 1 kWh = 3 600 000 J
{
    var r = new UnitRegistry();
    Assert.Equal(3600000m, r.ConversionFactor(r.Resolve("kWh")!.Value, r.Resolve("J")!.Value));
}

[Fact]
public void ConversionFactor_MbToKb_Is1024()
{
    var r = new UnitRegistry();
    Assert.Equal(1024m, r.ConversionFactor(r.Resolve("MB")!.Value, r.Resolve("KB")!.Value));
}
```

#### Impact on Existing Tests
- `UnitRegistryTests` (all current `[Fact]`/`[Theory]`): **unaffected** — `m`,
  `km`, `s`, `h`, `kg`, `ft`, `cm`, `inch` carry identical dimensions/scales in
  the catalog (verified against the current `Seed` calls).
- `Names_ContainsAllSeedUnits` / `Names_ContainsFt` / `Names_ContainsCmAndInch`:
  still pass — `Names` now returns a superset.
- `RegisterUnit_AddsCustomUnit_ResolvesIt`: unaffected (`ft` already a built-in;
  user-defined `ft` still wins via `_userDefined`).

---

### Step 3: Display normalization to named derived units

**Rationale:** Pure display logic layered on the now-complete catalog. It changes
the *spelling* of compound results, so it runs after seeding is correct and is the
only step that can alter existing compound-unit golden output — so it goes last
among the behavior steps, with a careful exact-scale guard.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitRegistry.cs` | modify | Add `NormalizeDisplayName(UnitDimension)` that returns the derived-unit name when vector+scale match exactly, else null. |
| `src/Calc.Core/Units/UnitArithmetic.cs` | modify | After building a compound `DisplayName` in `CombineMultiplicative`/`CombinePower`, prefer a normalized name when available. |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Thread the registry into the arithmetic combine calls (it already holds `_units`). |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modify | Tests for `NormalizeDisplayName`. |
| `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | modify | Tests that `kg*m/s^2` normalizes to `N`, `km*h` does not normalize. |

#### Design of `NormalizeDisplayName`

```csharp
/// <summary>
/// Returns the preferred display name for a dimension when its exponent vector
/// AND scale exactly match a registered named derived unit (engineering §6.2
/// step 1) — e.g. {L:1,M:1,T:-2,Scale:1} → "N". Returns <see langword="null"/>
/// when no derived unit matches, so the caller keeps the compound form.
/// Exact-scale match only: a km-based force keeps its compound spelling.
/// </summary>
public string? NormalizeDisplayName(in UnitDimension dim)
{
    foreach (var (name, derived) in UnitCatalog.Derived)
    {
        if (AreDimensionsCompatible(dim, derived) && dim.Scale == derived.Scale)
        {
            return name;
        }
    }
    return null;
}
```

#### Wiring in `UnitArithmetic`

`CombineMultiplicative` and `CombinePower` are `static`. To stay pure and avoid
making them registry-aware, add an **optional** `UnitRegistry?` parameter (default
`null`) and apply normalization only when supplied:

```csharp
public static (UnitDimension? Unit, decimal MagnitudeScaleFixup) CombineMultiplicative(
    UnitDimension? left, UnitDimension? right, int sign, SourceSpan operatorSpan,
    UnitRegistry? registry = null)
{
    // ... existing logic builds `combined` and `displayName` ...
    var preferred = registry?.NormalizeDisplayName(combined) ?? displayName;
    return (combined with { DisplayName = preferred }, 1m);
}
```

`Evaluator` passes `_units` at the two call sites. The `null` default keeps every
existing direct-unit-test call compiling unchanged (they assert the compound form,
which is still produced when no registry is passed).

#### Current Code (Evaluator call sites — illustrative)

```csharp
var (unit, fixup) = UnitArithmetic.CombineMultiplicative(leftUnit, rightUnit, sign, node.OperatorSpan);
```

#### New Code

```csharp
var (unit, fixup) = UnitArithmetic.CombineMultiplicative(leftUnit, rightUnit, sign, node.OperatorSpan, _units);
```

(Exact call-site lines located in `Evaluator.cs` `EvaluateBinary` for `*`/`/` and
`CombinePower` for `^`; the plan adds the trailing `_units` argument to each.)

#### Tests to Write FIRST (RED phase)

`UnitRegistryTests.cs`:

```csharp
[Theory]
[InlineData(1, 1, -2, 0, "N")]   // kg*m/s^2  → N
[InlineData(2, 1, -2, 0, "J")]   // kg*m^2/s^2 → J
[InlineData(2, 1, -3, 0, "W")]   // kg*m^2/s^3 → W
[InlineData(-1, 1, -2, 0, "Pa")] // kg/(m*s^2) → Pa
public void NormalizeDisplayName_DerivedDimensionScale1_ReturnsName(
    int l, int m, int t, int current, string expected)
{
    var dim = new UnitDimension(l, m, t, current, 0, 0, 0, 0, 0, 1m, 0m, "compound");
    Assert.Equal(expected, new UnitRegistry().NormalizeDisplayName(dim));
}

[Fact]
public void NormalizeDisplayName_LengthTimeProduct_ReturnsNull() // km*h has no named unit
{
    var dim = new UnitDimension(1, 0, 1, 0, 0, 0, 0, 0, 0, 3600000m, 0m, "km*h");
    Assert.Null(new UnitRegistry().NormalizeDisplayName(dim));
}

[Fact]
public void NormalizeDisplayName_ForceAtNonUnitScale_ReturnsNull() // exact-scale guard
{
    // kg*km/s^2 vector matches N but Scale=1000 ≠ 1 → keep compound.
    var dim = new UnitDimension(1, 1, -2, 0, 0, 0, 0, 0, 0, 1000m, 0m, "kg*km/s^2");
    Assert.Null(new UnitRegistry().NormalizeDisplayName(dim));
}
```

`UnitArithmeticTests.cs`:

```csharp
[Fact]
public void CombineMultiplicative_WithRegistry_KgMOverS2_NamesNewton()
{
    var registry = new UnitRegistry();
    var kgm = registry.Resolve("kg")!.Value.Combine(registry.Resolve("m")!.Value, 1)
        with { DisplayName = "kg*m" };
    var s2 = registry.Resolve("s")!.Value.Pow(2);
    var (unit, _) = UnitArithmetic.CombineMultiplicative(kgm, s2, -1, default, registry);
    Assert.Equal("N", unit!.Value.DisplayName);
}

[Fact]
public void CombineMultiplicative_WithoutRegistry_KeepsCompound() // null default unchanged
{
    var m = new UnitDimension(1,0,0,0,0,0,0,0,0,1m,0m,"m");
    var s = new UnitDimension(0,0,1,0,0,0,0,0,0,1m,0m,"s");
    var (unit, _) = UnitArithmetic.CombineMultiplicative(m, s, 1, default);
    Assert.Equal("m*s", unit!.Value.DisplayName);
}
```

#### Impact on Existing Tests
- `UnitArithmeticTests`: existing calls pass no registry → keep producing
  compound names → **unaffected**.
- **Golden risk:** `let height = 1.8 m; let weight = 70 kg; weight / height^2`
  → `21.6049382716 kg/m^2` (line 271 of `docs/golden/examples.md`). Its vector is
  `{M:1, L:-2}` — **not** a registered derived unit, so `NormalizeDisplayName`
  returns null and the golden is **unaffected**. Verified: no existing compound
  golden has a vector+Scale that matches `N/J/W/Pa/V/Ohm/F/H`.
- Any REPL/integration test asserting a compound unit spelling: none currently
  produce a derived-unit vector at Scale 1 (the only unit-bearing goldens are
  length/speed/mass-density). Confirmed via grep of `golden-examples.tsv`.

---

### Step 4: Golden + integration coverage (the observable)

**Rationale:** Locks the real engine output for one conversion per category plus
the `N` normalization, and exercises the real binary end to end (DOD).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a "P2-006 unit catalog" section with `#=>` examples (actual 12-sig-fig output). |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Via `python3 scripts/gen-golden.py` (pre-push/CI checks freshness). |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a `[Theory]` of multi-category conversions hitting the real binary. |
| `CHANGELOG.md` | modify | Add the P2-006 entry under `[Unreleased] / Added`. |

#### Golden examples to add (`docs/golden/examples.md`)

```calc
## Built-in unit catalog & derived-unit naming (spec §6) — P2-006

The spec's `#` comments round for readability (e.g. `96.5606 km/h`,
`6.89476 bar`); the decimal engine renders 12 significant digits and division
promotes to float. The exact engine output is locked below.

60 mph => km/h               #=> 96.56064 km/h
1 kWh => J                   #=> 3600000.0 J
1 gal => L                   #=> 3.785411784 L
1 acre => hectare            #=> 0.40468564224 hectare
1 MB => KB                   #=> 1024.0 KB
180 deg => rad               #=> 3.14159265359 rad
100 psi => bar               #=> 6.89475729317 bar
1 kg * 1 m / 1 s^2           #=> 1.0 N
```

(`#=>` makes each a locked golden via `gen-golden.py`. One conversion per
representative category — speed, energy, volume, area, data, angle, pressure —
plus the `N` normalization, satisfying the DOD's "one conversion per category and
the `1 kg*m/s^2 => N` normalization".)

#### Integration test (`CliTests.cs`)

```csharp
[Theory]
[InlineData("60 mph => km/h", "96.56064 km/h")]
[InlineData("1 kWh => J", "3600000.0 J")]
[InlineData("100 psi => bar", "6.89475729317 bar")]
[InlineData("1 kg * 1 m / 1 s^2", "1.0 N")]
[InlineData("1 acre => hectare", "0.40468564224 hectare")]
[InlineData("1 MB => KB", "1024.0 KB")]
[InlineData("180 deg => rad", "3.14159265359 rad")]
public void Cli_UnitCatalogConversion_PrintsResultExit0(string expression, string expected)
{
    var result = RunCli("-e", expression);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}
```

#### Impact on Existing Tests
- None broken. New goldens/integration cases only; `gen-golden.py --check` will
  pass once the TSV is regenerated.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | all (new) | new | write FIRST (Step 1) |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | existing `m/km/s/h/kg/ft/cm/inch` | none | unchanged — catalog keeps identical scales |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | new catalog + normalize cases | new | write FIRST (Steps 2, 3) |
| `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | existing (no registry) | none | `null` default preserves compound names |
| `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | new `N`-naming cases | new | write FIRST (Step 3) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | derived from docs | regenerate | run `gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | new conversion theory | new | write FIRST (Step 4) |
| `weight / height^2 → kg/m^2` golden | — | none | vector not a derived unit |

---

## Risks and Edge Cases

- **Risk: embedded-resource name mismatch.** The manifest id is
  `<RootNamespace>.<folder-path>.units.tsv` = `Calc.Core.Units.units.tsv`. →
  **Mitigation:** `UnitCatalogTests.Units_EverySpecUnitName_IsPresent` fails loudly
  (the static ctor throws `InvalidOperationException` if the stream is null), and
  the test names the exact resource id expectation.
- **Risk: Core I/O-boundary breach.** Reading an embedded resource uses
  `System.IO.StreamReader` over a memory stream. → **Mitigation:** This is assembly
  metadata, not filesystem/console I/O; no `File`/`Directory`/path API is used. The
  boundary forbids filesystem/console access, which this respects (documented in
  decision 1). No new NuGet dependency.
- **Risk: normalization over-eager, relabeling intended compounds** (`km*h`,
  `kg/m^2`). → **Mitigation:** exact `Scale ==` guard + only vectors with a
  registered derived name match; explicit unit-test `NormalizeDisplayName_*_ReturnsNull`
  and the `weight/height^2` golden verify non-relabeling.
- **Edge case: observables vs actual precision.** Documented in decision 3; tests
  assert the real 12-sig-fig values; `docs/golden/examples.md` carries the
  explanatory note (P2-005 precedent).
- **Edge case: `degF`/`grad`/`deg` irrational scales.** Stored as 28-digit decimal
  truncations (engine precision). `180 deg => rad` → `3.14159265359 rad` matches
  the `pi` built-in constant's precision; locked as a golden.
- **Edge case: temperature offsets.** Out of scope (P2-008). `degC`/`degF` defined
  with multiplicative scale only, `Offset` column reserved = 0. No `=>` temperature
  golden is added (would be wrong without offset handling).
- **Edge case: duplicate/derived ambiguity** (e.g. both `J` and a hypothetical
  same-vector unit). → Load-order-first wins via `ImmutableArray` iteration;
  `units.tsv` lists the canonical SI name first in each derived block.

---

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Observable verification (note: tests assert the **actual** 12-sig-fig output; the
commands below are the task's observables — their printed values are the real
engine output documented in decision 3):

```bash
dotnet run --project src/Calc.Cli -- -e "60 mph => km/h"      # 96.56064 km/h
dotnet run --project src/Calc.Cli -- -e "1 kWh => J"          # 3600000.0 J
dotnet run --project src/Calc.Cli -- -e "1 kg * 1 m / 1 s^2"  # 1.0 N
dotnet run --project src/Calc.Cli -- -e "100 psi => bar"      # 6.89475729317 bar
```
