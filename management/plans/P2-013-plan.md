# Implementation Plan: P2-013

## Overview
Add a base-unit display lookup so a multiplicative unit combination whose leftover dimension reduces to a single SI base dimension (exponent exactly 1, base scale, no offset — e.g. `Length:1, Scale:1`) prints its plain base symbol (`m`) instead of the raw concatenated compound string (`m/s^2*s^2`), matching the spec's own Quick Start / §9 example (`h (2 s)` → `19.6133 m`).

## Task Details
- **ID:** P2-013
- **Title:** Normalize compound unit display to a base unit when no derived-unit name matches
- **Phase:** P2: Units and Conversion
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-002 | Unit arithmetic: dimensional checking for `+ - * / ^` | done |
| P2-006 | Built-in unit catalog and derived-unit display normalization | done |

## Key Findings from Code Exploration

- **Bug traced end-to-end and reproduced against the real binary.** For `let g = 9.80665 m/s^2; let h t = 0.5*g*t^2; h (2 s)`, the CLI today prints `19.6133 m/s^2*s^2` (confirmed by running `dotnet run --project src/Calc.Cli -- -e "..."`). The magnitude (`19.6133`) is already correct — only the unit *symbol string* is wrong.
- **Root cause is exactly where the task says.** `UnitArithmetic.CombineMultiplicative` (`src/Calc.Core/Units/UnitArithmetic.cs:89-157`) builds `compoundName` by string-concatenating operand spellings (lines 146-150: `UnitNaming.Multiply`/`Divide`), then does:
  ```csharp
  var displayName = registry?.NormalizeDisplayName(combined) ?? compoundName;   // line 154
  ```
  `UnitRegistry.NormalizeDisplayName` (`src/Calc.Core/Units/UnitRegistry.cs:166-177`) only scans `UnitCatalog.Derived` (named compound units — `N`, `J`, `W`, `Pa`, `V`, `Ohm`, `F`, `H` — every one of which has **two or more** nonzero dimension exponents). For `h (2 s)`, the leftover dimension is `Length:1, Scale:1` — it matches no `Derived` entry, so `NormalizeDisplayName` returns `null` and the raw `compoundName` (`"m/s^2*s^2"`) survives.
- **100% string-only fix — no magnitude/precision impact.** Magnitude is stored in whatever scale the display unit implies; `UnitDimension.Combine` (`src/Calc.Core/Units/UnitDimension.cs:32-44`) computes `Scale` correctly (`Scale * other.Scale` or `Scale / other.Scale`) but never rescales the caller's magnitude — only the explicit `=>` conversion operator does that (`Evaluator.cs` divides by `source.Scale/target.Scale`). For the observable, `combined.Scale == 1m`, which is exactly `m`'s catalog scale (`units.tsv` line `m 1 0 0 0 0 0 0 0 0 1 0`). Relabelling `DisplayName` from `"m/s^2*s^2"` to `"m"` changes nothing about the stored magnitude `19.6133` — it is already correct in metres. **Requiring `Scale == baseUnit.Scale` in the new lookup is what guarantees this safety**; without it (e.g. a `km`-scaled leftover), relabelling would silently misreport the magnitude.
- **Verified this scale guard against a concrete counter-example.** Running `let a = 2 km/s^2; a * 3 s^2` today prints `6 km/s^2*s^2` (`Length:1, Scale:1000`). A broader rule ("any single-exponent-1 dimension, any scale") would wrongly relabel this `"m"` while the stored magnitude (`6`) is still in km-units, i.e. would silently claim `6 m` instead of the correct `6000 m` — a real bug. The narrow rule (`Scale == 1`, i.e. exactly the catalog's base-unit scale) correctly keeps this case compound.
- **Catalog data confirmed directly from `src/Calc.Core/Units/units.tsv`.** The SI base entries (single dimension, exponent 1, `Scale:1`, `Offset:0`) present in the catalog are: `m` (Length), `kg` (Mass), `s` (Time), `A` (Current), `K` (Temperature), `rad` (Angle), `B` (Data). `deltaC` shares `K`'s exact vector (`Temperature:1, Scale:1, Offset:0`) — file order (temperature section lists `K` before `deltaC`) makes `K` the deterministic first match. **No `mol`/`cd` unit exists in the catalog** (Amount/Luminosity dimensions have no base symbol), so those dimensions simply fall through to compound (no crash — the lookup is a linear scan that returns `null` when nothing matches).
- **`UnitCatalog.Derived` and the new `Base` shape are mutually exclusive by construction** — every `Derived` entry has ≥2 nonzero exponents (confirmed by reading every `derived=1` row in `units.tsv`: `N`, `J`, `W`, `Pa`, `V`, `Ohm`, `F`, `H`), while the new base-unit rule only matches vectors with **exactly one** nonzero exponent equal to `1`. So lookup order (derived-first, then base, then compound) does not affect correctness — it only follows engineering §6.2's existing step ordering (named-unit match, then compound fallback) for readability.
- **All 4 real call sites of `CombineMultiplicative` already pass the registry** — no `Evaluator.cs` changes are needed. Confirmed by reading every call site: `Evaluator.cs:1733-1734` (division), `Evaluator.cs:1824-1825` (multiplication), and `Evaluator.cs:2529-2530` / `Evaluator.cs:2537-2538` (the complex-number `CombineComplexUnit` helper, added by P2-012, which reuses the exact same static method). All four already thread `_units` through, so wiring the new lookup into `CombineMultiplicative` benefits every call site automatically, including complex-with-unit multiplication/division.
- **The fix must live in a *new*, separate method — not inside `NormalizeDisplayName`.** `NormalizeDisplayName` has two other callers beyond `CombineMultiplicative`: `Evaluator.EvaluateWithUnit` (`Evaluator.cs:626`, the literal/`withUnit` unit-attachment path) and `UnitValueOps.AttachUnit` (`src/Calc.Core/Evaluation/UnitValueOps.cs:36`, the data-import binding-descriptor path). These apply to **user-authored** unit spellings (`5 m/s^2`, an imported JSON `"unit": "deltaC"` field). Extending `NormalizeDisplayName` itself to also match base units would risk relabeling e.g. an imported `deltaC` column — which shares `K`'s exact dimension vector — losing the user's original spelling for no reason. Keeping the new base-unit lookup **local to `CombineMultiplicative`** (an arithmetic-derived display name, never a literal spelling) avoids this regression entirely while still fixing the observable.
- **No existing test locks the buggy output.** Grepped all of `tests/` for `m/s^2*s^2`, `s^2*s`, and `m^2/m` — zero hits. The one test that *could* have locked it, `MultiFileWorkflowGoldenTests.Golden_Spec14_ParamsJsonThenExpr_DistanceWithUnit` (`tests/Calc.Golden.Tests/MultiFileWorkflowGoldenTests.cs:38-49`), evaluates `g * t^2` (same shape as the observable) and its own comment already anticipates the ambiguity: `Assert.Contains("61.2915625", r.Output)` plus a non-empty check only — **no exact-string assertion**, so it passes unchanged before and after this fix.
- **A second, currently-untested case will also improve as a side effect.** `6 m^2 / 2 m` today prints `3.0 m^2/m` (verified by running the CLI); under the new rule (`Length:1, Scale:1` after cancellation) it will become `3.0 m`. This is desirable and consistent with the task's intent, and — confirmed by grep — no test locks the old `m^2/m` spelling.
- **Golden-test mechanics confirmed via `scripts/gen-golden.py`.** Only ` ```calc ` fences containing a `<input>  #=> <expected>` line (single physical line; semicolon-chained multi-statement inputs are already used elsewhere, e.g. `docs/golden/examples.md:286`) are scanned, from `calc-unified-spec.md` and `docs/golden/*.md`. The narrative Quick Start walkthrough in `calc-unified-spec.md` (lines 70-80, 993-1004) uses **plain** ` ``` ` fences (not ` ```calc `), so it is not currently golden-scanned — the new locked example belongs in `docs/golden/examples.md`, following the existing `## <title> (spec §N) — <TASK-ID>` section convention (e.g. the `P2-006` section at line 315). The current corpus is fresh at 328 examples (`python3 scripts/gen-golden.py --check` passes).
- **Exact values for every planned test case were captured by running the real binary** (not hand-derived), so the plan's expected outputs are guaranteed accurate:
  - `let g = 9.80665 m/s^2; let h t = 0.5*g*t^2; h (2 s)` → currently `19.6133 m/s^2*s^2`, must become `19.6133 m`.
  - `let g = 9.80665 m/s^2; (g * 2.5 s) => km/h` → `88.25985 km/h` (unaffected: `Length:1, Time:-1` is a two-exponent leftover *before* the `=>` conversion runs, so it stays compound and converts as before — this value can be locked exactly, no `Contains`-style fuzz needed).
  - `5 N * 2 m` → `10 J` (unaffected regression case — derived-unit match, already exercised by unit tests but not yet a CLI/golden example).
  - `10 m * 5 s` → `50 m*s` (already locked at `docs/golden/examples.md:275` — confirms the genuinely-compound fallback is unaffected).
  - `6 m^2 / 2 m` → currently `3.0 m^2/m`, will become `3.0 m` (positive side effect, no existing lock).

## Implementation Steps

Ordered smallest-blast-radius first: pure catalog data, then a pure registry lookup, then the one-line wiring that changes end-to-end behaviour, then the golden/integration locks.

---

### Step 1: Add `UnitCatalog.Base` — the set of pure SI base units
**Rationale:** A self-contained, additive data property computed once in the existing static constructor. Zero behavioural change until something calls it — smallest possible blast radius, and it can be fully unit-tested in isolation before anything depends on it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitCatalog.cs` | modify | Add `Base` property + `IsBaseUnit` classifier, populated in the existing static ctor loop |
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | modify | Add `Base_*` assertions |

#### Current Code (`UnitCatalog.cs:18-25`, declarations)
```csharp
    /// <summary>
    /// Every built-in unit, keyed by name (ordinal, case-sensitive).
    /// </summary>
    public static ImmutableDictionary<string, UnitDimension> Units { get; }

    /// <summary>
    /// Named derived units eligible for display normalization (engineering §6.2
    /// step 1), in load order so the first registered name wins for a given
    /// (exponent-vector, scale) pair.
    /// </summary>
    public static ImmutableArray<(string Name, UnitDimension Dim)> Derived { get; }
```

`UnitCatalog.cs:36-124` (static ctor, the two relevant fragments):
```csharp
    static UnitCatalog()
    {
        var units = ImmutableDictionary.CreateBuilder<string, UnitDimension>(StringComparer.Ordinal);
        var derived = ImmutableArray.CreateBuilder<(string, UnitDimension)>();
        ...
            units[name!] = dim;
            if (isDerived) { derived.Add((name!, dim)); }
        }
        ...
        Units = units.ToImmutable();
        Derived = derived.ToImmutable();
        Categories = categoryBuilder.ToImmutable();
    }
```

#### New Code
Declarations (sibling to `Derived`, after line 25):
```csharp
    /// <summary>
    /// SI base units: catalog entries whose dimension vector has exactly one
    /// nonzero exponent, equal to 1, at base scale (1) with no offset — e.g.
    /// {Length:1} → "m", {Time:1} → "s". In load order, so the first entry wins
    /// when two names share an identical vector (K before deltaC). Backs P2-013's
    /// base-unit display normalization; complements <see cref="Derived"/>, whose
    /// entries always have two or more nonzero exponents (mutually exclusive shapes).
    /// </summary>
    public static ImmutableArray<(string Name, UnitDimension Dim)> Base { get; }
```

Static ctor (add a builder, populate it in the existing loop, assign it at the end):
```csharp
    static UnitCatalog()
    {
        var units = ImmutableDictionary.CreateBuilder<string, UnitDimension>(StringComparer.Ordinal);
        var derived = ImmutableArray.CreateBuilder<(string, UnitDimension)>();
        var baseUnits = ImmutableArray.CreateBuilder<(string, UnitDimension)>();
        ...
            units[name!] = dim;
            if (isDerived) { derived.Add((name!, dim)); }
            if (IsBaseUnit(dim)) { baseUnits.Add((name!, dim)); }
        }
        ...
        Units = units.ToImmutable();
        Derived = derived.ToImmutable();
        Base = baseUnits.ToImmutable();
        Categories = categoryBuilder.ToImmutable();
    }

    // A base unit: exactly one of the nine dimension exponents is nonzero, and it
    // equals 1 (not m^2, not 1/s) — at base scale (1) with no offset. Enumerated
    // explicitly (rather than counted) so every valid shape is visible at a glance
    // and nothing but these nine vectors can ever match.
    private static bool IsBaseUnit(in UnitDimension d)
    {
        if (d.Scale != 1m || d.Offset != 0m) { return false; }

        return (d.Length, d.Mass, d.Time, d.Current, d.Temperature, d.Amount, d.Luminosity, d.Angle, d.Data) switch
        {
            (1, 0, 0, 0, 0, 0, 0, 0, 0) => true,
            (0, 1, 0, 0, 0, 0, 0, 0, 0) => true,
            (0, 0, 1, 0, 0, 0, 0, 0, 0) => true,
            (0, 0, 0, 1, 0, 0, 0, 0, 0) => true,
            (0, 0, 0, 0, 1, 0, 0, 0, 0) => true,
            (0, 0, 0, 0, 0, 1, 0, 0, 0) => true,
            (0, 0, 0, 0, 0, 0, 1, 0, 0) => true,
            (0, 0, 0, 0, 0, 0, 0, 1, 0) => true,
            (0, 0, 0, 0, 0, 0, 0, 0, 1) => true,
            _ => false,
        };
    }
```

#### Tests to Write FIRST (RED phase)
Append to `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` (before the closing brace):
```csharp
    // ─── P2-013: Base (single-dimension, exponent-1, base-scale units) ──────

    [Fact]
    public void Base_ContainsSiBaseUnits()
    {
        var names = UnitCatalog.Base.Select(b => b.Name).ToHashSet();
        Assert.Superset(new HashSet<string> { "m", "kg", "s", "A", "K", "rad", "B" }, names);
    }

    [Fact]
    public void Base_ExcludesScaledOffsetAndHigherPowerUnits()
    {
        var names = UnitCatalog.Base.Select(b => b.Name).ToHashSet();
        Assert.DoesNotContain("km", names);     // scale 1000, not base scale
        Assert.DoesNotContain("degC", names);   // offset 273.15
        Assert.DoesNotContain("N", names);      // two nonzero exponents (derived, not base)
        Assert.DoesNotContain("mph", names);    // two nonzero exponents
    }

    [Fact]
    public void Base_KelvinPrecedesDeltaC_SameVectorFirstMatchWins()
    {
        // K and deltaC share {Temperature:1, Scale:1, Offset:0}; file order (K appears
        // first in the temperature section of units.tsv) makes K the canonical match.
        var index = UnitCatalog.Base.Select(b => b.Name).ToList();
        Assert.True(index.IndexOf("K") < index.IndexOf("deltaC"));
    }
```

#### Impact on Existing Tests
- No existing test needs editing — `Base` is a new, additive property; `Units`/`Derived`/`Categories` construction and the row-stream iteration are unchanged.

---

### Step 2: Add `UnitRegistry.NormalizeBaseUnitName`
**Rationale:** A second pure, isolated lookup — depends only on Step 1's data. Kept as a **separate method** from `NormalizeDisplayName` (not an extension of it) because `NormalizeDisplayName` has two other callers (`Evaluator.EvaluateWithUnit`, `UnitValueOps.AttachUnit`) that apply to user-authored unit spellings; folding base-unit matching into it would risk relabeling e.g. an imported `deltaC` reading to `K`. Testable with zero evaluator wiring.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitRegistry.cs` | modify | Add `NormalizeBaseUnitName(in UnitDimension)` after `NormalizeDisplayName` |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modify | Add `NormalizeBaseUnitName_*` cases |

#### Current Code (`UnitRegistry.cs:157-178`, end of file)
```csharp
    /// <summary>
    /// Returns the preferred display name for a compound dimension when its exponent
    /// vector AND scale exactly match a registered named derived unit (engineering §6.2
    /// step 1) — e.g. {L:1,M:1,T:-2,Scale:1} → "N". Returns <see langword="null"/>
    /// when no derived unit matches, so the caller keeps the compound form.
    /// Exact-scale match only: a km-based force (Scale 1000) keeps its compound spelling.
    /// </summary>
    /// <param name="dim">The dimension to look up.</param>
    /// <returns>The canonical derived-unit name, or <see langword="null"/> if none matches.</returns>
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
}
```

#### New Code
```csharp
    /// <summary>
    /// Returns the preferred display name for a compound dimension when its exponent
    /// vector AND scale exactly match a registered named derived unit (engineering §6.2
    /// step 1) — e.g. {L:1,M:1,T:-2,Scale:1} → "N". Returns <see langword="null"/>
    /// when no derived unit matches, so the caller keeps the compound form.
    /// Exact-scale match only: a km-based force (Scale 1000) keeps its compound spelling.
    /// </summary>
    /// <param name="dim">The dimension to look up.</param>
    /// <returns>The canonical derived-unit name, or <see langword="null"/> if none matches.</returns>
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

    /// <summary>
    /// Returns the SI base-unit symbol when <paramref name="dim"/> reduces to a single
    /// base dimension at exponent 1 with base scale and no offset (e.g. {Length:1,
    /// Scale:1} → "m", {Time:1, Scale:1} → "s", P2-013). Returns <see langword="null"/>
    /// otherwise — higher powers (m^2), compound dimensions (m/s), and non-base scales
    /// (km) keep their existing spelling. Complements <see cref="NormalizeDisplayName"/>;
    /// the two shapes never both match (every <see cref="UnitCatalog.Derived"/> entry has
    /// two or more nonzero exponents). Applied only to the arithmetic-derived display name
    /// built by <see cref="UnitArithmetic.CombineMultiplicative"/> — never to user-authored
    /// unit spellings, so an imported <c>deltaC</c> reading is never silently relabelled.
    /// </summary>
    /// <param name="dim">The dimension to look up.</param>
    /// <returns>The base-unit symbol, or <see langword="null"/> if none matches.</returns>
    public string? NormalizeBaseUnitName(in UnitDimension dim)
    {
        foreach (var (name, baseDim) in UnitCatalog.Base)
        {
            if (AreDimensionsCompatible(dim, baseDim)
                && dim.Scale == baseDim.Scale
                && dim.Offset == baseDim.Offset)
            {
                return name;
            }
        }

        return null;
    }
}
```

#### Tests to Write FIRST (RED phase)
Insert into `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs`, immediately after the existing `NormalizeDisplayName_MassPerLengthSquared_ReturnsNull` test (line 271), before the `// P2-010` comment:
```csharp
    // ─── P2-013: NormalizeBaseUnitName (single base dimension, exponent 1) ───

    [Theory]
    [InlineData(1, 0, 0, 0, 0, 0, 0, "m")]   // Length^1 @ scale 1 → m
    [InlineData(0, 0, 1, 0, 0, 0, 0, "s")]   // Time^1 @ scale 1 → s
    [InlineData(0, 1, 0, 0, 0, 0, 0, "kg")]  // Mass^1 @ scale 1 → kg
    [InlineData(0, 0, 0, 1, 0, 0, 0, "A")]   // Current^1 @ scale 1 → A
    [InlineData(0, 0, 0, 0, 1, 0, 0, "K")]   // Temperature^1 @ scale 1 → K (not deltaC)
    public void NormalizeBaseUnitName_SingleBaseDimensionScale1_ReturnsSymbol(
        int l, int m, int t, int current, int temp, int amount, int lum, string expected)
    {
        var dim = new UnitDimension(l, m, t, current, temp, amount, lum, 0, 0, 1m, 0m, "compound");
        Assert.Equal(expected, new UnitRegistry().NormalizeBaseUnitName(dim));
    }

    [Fact]
    public void NormalizeBaseUnitName_HigherPower_ReturnsNull() // m^2 → null, stays "m^2"
    {
        var dim = new UnitDimension(2, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, "m^2");
        Assert.Null(new UnitRegistry().NormalizeBaseUnitName(dim));
    }

    [Fact]
    public void NormalizeBaseUnitName_CompoundLengthTime_ReturnsNull() // m/s → null
    {
        var dim = new UnitDimension(1, 0, -1, 0, 0, 0, 0, 0, 0, 1m, 0m, "m/s");
        Assert.Null(new UnitRegistry().NormalizeBaseUnitName(dim));
    }

    [Fact]
    public void NormalizeBaseUnitName_NonBaseScale_ReturnsNull() // km-scaled leftover → null
    {
        var dim = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, 1000m, 0m, "km");
        Assert.Null(new UnitRegistry().NormalizeBaseUnitName(dim));
    }

    [Fact]
    public void NormalizeBaseUnitName_DerivedShape_ReturnsNull() // N-shaped vector → null
    {
        var dim = new UnitDimension(1, 1, -2, 0, 0, 0, 0, 0, 0, 1m, 0m, "kg*m/s^2");
        Assert.Null(new UnitRegistry().NormalizeBaseUnitName(dim));
    }

    [Fact]
    public void NormalizeBaseUnitName_NonZeroOffset_ReturnsNull() // guards against offset relabel
    {
        var dim = new UnitDimension(0, 0, 0, 0, 1, 0, 0, 0, 0, 1m, 5m, "K+5");
        Assert.Null(new UnitRegistry().NormalizeBaseUnitName(dim));
    }
```

#### Impact on Existing Tests
- No existing test needs editing — purely additive.

---

### Step 3: Wire the base-unit lookup into `CombineMultiplicative`
**Rationale:** The load-bearing change that makes the observable pass. Comes last because it depends on Steps 1-2 already being green, and it is the one edit that changes end-to-end evaluator output (so it is the riskiest, smallest-possible diff, isolated to a single line plus its doc comment).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitArithmetic.cs` | modify | Extend the `displayName` `??` chain in `CombineMultiplicative` |
| `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | modify | Add base-normalization + regression cases |

#### Current Code (`UnitArithmetic.cs:70-79` doc comment, and `145-157`)
```csharp
    /// <summary>
    /// Combines dimensions for multiplicative operators (<c>*</c> with sign +1,
    /// <c>/</c> with sign −1): adds/subtracts exponent vectors. Returns the combined
    /// dimension with a reconstructed compound <see cref="UnitDimension.DisplayName"/>,
    /// OR (null unit, scaleFixup) when every exponent cancels to zero — in which case
    /// the residual scale ratio is returned so the caller folds it into the magnitude.
    /// When <paramref name="registry"/> is supplied, the compound display name is
    /// replaced by the canonical derived-unit name when vector+scale match exactly
    /// (engineering §6.2 step 1) — e.g. kg*m/s^2 → "N".
    /// </summary>
```
```csharp
        // Reconstruct display name from operand spellings.
        var leftName = l.DisplayName ?? UnitNaming.DimensionSummary(l);
        var rightName = rv.DisplayName ?? UnitNaming.DimensionSummary(rv);
        var compoundName = sign > 0
            ? UnitNaming.Multiply(leftName, rightName)
            : UnitNaming.Divide(leftName, rightName);

        // Prefer a canonical derived-unit name when the registry provides one and the
        // vector+scale match exactly (engineering §6.2 step 1). Fall back to compound.
        var displayName = registry?.NormalizeDisplayName(combined) ?? compoundName;

        return (combined with { DisplayName = displayName }, 1m);
```

#### New Code
```csharp
    /// <summary>
    /// Combines dimensions for multiplicative operators (<c>*</c> with sign +1,
    /// <c>/</c> with sign −1): adds/subtracts exponent vectors. Returns the combined
    /// dimension with a reconstructed compound <see cref="UnitDimension.DisplayName"/>,
    /// OR (null unit, scaleFixup) when every exponent cancels to zero — in which case
    /// the residual scale ratio is returned so the caller folds it into the magnitude.
    /// When <paramref name="registry"/> is supplied, the display name is replaced by
    /// the canonical derived-unit name when vector+scale match exactly (engineering
    /// §6.2 step 1, e.g. kg*m/s^2 → "N"), else by the plain base-unit name when the
    /// leftover reduces to a single SI base dimension at base scale (P2-013, e.g.
    /// m/s^2 × s^2 → "m").
    /// </summary>
```
```csharp
        // Reconstruct display name from operand spellings.
        var leftName = l.DisplayName ?? UnitNaming.DimensionSummary(l);
        var rightName = rv.DisplayName ?? UnitNaming.DimensionSummary(rv);
        var compoundName = sign > 0
            ? UnitNaming.Multiply(leftName, rightName)
            : UnitNaming.Divide(leftName, rightName);

        // Prefer a canonical derived-unit name (engineering §6.2 step 1); else a plain
        // base-unit name when the leftover reduces to a single SI base dimension at
        // base scale (P2-013, e.g. Length^1 @ scale 1 → "m"); else fall back to the
        // compound spelling for genuinely-compound leftovers (engineering §6.2 step 2).
        var displayName = registry?.NormalizeDisplayName(combined)
            ?? registry?.NormalizeBaseUnitName(combined)
            ?? compoundName;

        return (combined with { DisplayName = displayName }, 1m);
```

With `registry == null` both `registry?.` calls short-circuit to `null`, so the existing registry-less tests (`UnitArithmeticTests.cs:24-131`) are unaffected.

#### Tests to Write FIRST (RED phase)
Append to `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs`, before the closing brace (after the existing `CombineMultiplicative_WithRegistry_KmTimesH_KeepsCompound` at line 501-509):
```csharp
    // ─── P2-013: base-unit normalization (leftover reduces to a single base unit) ──

    [Fact] // observable core: acceleration × time² → metre (was "m/s^2*s^2")
    public void CombineMultiplicative_WithRegistry_AccelTimesTimeSquared_NamesMetre()
    {
        var registry = new UnitRegistry();
        var accel = new UnitDimension(1, 0, -2, 0, 0, 0, 0, 0, 0, 1m, 0m, "m/s^2");
        var s2 = registry.Resolve("s")!.Value.Pow(2);   // s^2: Time=2, Scale=1

        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(accel, s2, +1, TestSpan, registry);

        Assert.NotNull(unit);
        Assert.Equal("m", unit!.Value.DisplayName);
        Assert.Equal(1, unit!.Value.Length);
        Assert.Equal(1m, fixup);
    }

    [Fact] // division to base: m^2 / m → m (positive side effect; no test locked "m^2/m")
    public void CombineMultiplicative_WithRegistry_LengthSquaredOverLength_NamesMetre()
    {
        var registry = new UnitRegistry();
        var m2 = Meter.Pow(2);
        var (unit, _) = UnitArithmetic.CombineMultiplicative(m2, Meter, -1, TestSpan, registry);
        Assert.Equal("m", unit!.Value.DisplayName);
        Assert.Equal(1, unit!.Value.Length);
    }

    [Fact] // regression: genuinely-compound leftover (two exponents) keeps compound naming
    public void CombineMultiplicative_WithRegistry_MetreTimesSecond_KeepsCompound()
    {
        var registry = new UnitRegistry();
        var (unit, _) = UnitArithmetic.CombineMultiplicative(Meter, Second, +1, TestSpan, registry);
        Assert.Equal("m*s", unit!.Value.DisplayName);
    }

    [Fact] // regression: km-scaled leftover must NOT be relabelled "m" (would misreport magnitude)
    public void CombineMultiplicative_WithRegistry_KmAccelTimesTimeSquared_KeepsCompound()
    {
        var registry = new UnitRegistry();
        var kmAccel = new UnitDimension(1, 0, -2, 0, 0, 0, 0, 0, 0, 1000m, 0m, "km/s^2");
        var s2 = registry.Resolve("s")!.Value.Pow(2);
        var (unit, _) = UnitArithmetic.CombineMultiplicative(kmAccel, s2, +1, TestSpan, registry);
        Assert.Equal("km/s^2*s^2", unit!.Value.DisplayName);
    }
```
(The existing `CombineMultiplicative_WithRegistry_KgMOverS2_NamesNewton` at line 480 already guards the derived-unit-still-wins case — no new duplicate test needed for it.)

#### Impact on Existing Tests
- `CombineMultiplicative_WithRegistry_KgMOverS2_NamesNewton` (line 480) — unaffected: `{L:1,M:1,T:-2}` has three nonzero exponents, never reaches the new base-unit branch (derived match wins first).
- `CombineMultiplicative_WithoutRegistry_KeepsCompound` (line 492) — unaffected: `registry` is omitted (defaults to `null`), so both `??` branches short-circuit.
- `CombineMultiplicative_WithRegistry_KmTimesH_KeepsCompound` (line 501) — unaffected: `{L:1,T:1}` has two nonzero exponents.
- All `Additive_*`/`Power_*`/`DimensionCategory_*` tests (lines 133-450) — untouched; they exercise `CombineAdditive`/`CombinePower`/private helpers, none of which changed.

---

### Step 4: Lock the fix with golden `#=>` examples
**Rationale:** Makes the spec's own Quick Start example (and the task's other three behaviors) an unfakeable, generated test — depends on Step 3 already being green end-to-end.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a new `## ... — P2-013` section (placed after the P2-012 section, before `## Vectors`) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` (never hand-edit — it is machine-generated) |

#### New Section (insert after `docs/golden/examples.md:408`, before `## Vectors (spec §7) — P3-001`)
```markdown
## Compound-unit display normalizes to a base unit (spec Quick Start, §9) — P2-013

`CombineMultiplicative` now checks the leftover dimension against the built-in SI
base units (m, kg, s, A, K, rad, B) before falling back to the raw compound
spelling — e.g. a `Length^1` leftover at base scale renders `"m"` instead of
`"m/s^2*s^2"`. Named derived units (N, J, W, …) and genuinely-compound leftovers
(two or more nonzero exponents, or a non-base scale like km) are unaffected.

```calc
let g = 9.80665 m/s^2; let h t = 0.5*g*t^2; h (2 s)   #=> 19.6133 m
let g = 9.80665 m/s^2; (g * 2.5 s) => km/h            #=> 88.25985 km/h
5 N * 2 m                                              #=> 10 J
6 m^2 / 2 m                                            #=> 3.0 m
```
```
Then regenerate the corpus:
```bash
python3 scripts/gen-golden.py
```

#### Impact on Existing Tests
- `docs/golden/examples.md:275` (`10 m * 5 s #=> 50 m*s`) — unaffected; already exercises the genuinely-compound fallback and is not touched by this step (confirms no regression, doesn't need re-adding).
- Golden corpus freshness gate (`gen-golden.py --check`, pre-push/CI) — satisfied by regenerating the TSV in this step.

---

### Step 5: Integration tests against the real binary
**Rationale:** Closes the completeness contract — exercises the actual CLI process (`stdout`/exit code), per DoD ("Integration test exercises the real binary"). Last, since it depends on everything above already passing.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a `[Theory]` covering all 4 task behaviors + a `DoesNotContain` regression guard |

#### Insertion point
After `Cli_ComplexUnitMismatch_ErrorsExit3` (`CliTests.cs:1580-1586`), before `Cli_Repl_UnitsCommand_ListsCategories_Exit0` (`CliTests.cs:1588`), following the same `[Theory]`/`RunCli` convention used throughout the file (e.g. `Cli_UnitAttachment_PrintsValueWithUnitExit0` at line 1266).

#### New Code
```csharp
    // P2-013: compound-unit display normalizes to a base unit when no derived-unit
    // name matches (spec Quick Start / §9: h (2 s) → 19.6133 m).

    [Theory]
    [InlineData(
        "let g = 9.80665 m/s^2; let h t = 0.5*g*t^2; h (2 s)",
        "19.6133 m")]
    [InlineData(
        "let g = 9.80665 m/s^2; (g * 2.5 s) => km/h",
        "88.25985 km/h")]
    [InlineData("5 N * 2 m", "10 J")]      // derived-unit match still wins (no regression)
    [InlineData("10 m * 5 s", "50 m*s")]   // genuinely-compound leftover unchanged
    [InlineData("6 m^2 / 2 m", "3.0 m")]   // division leftover also normalizes to base
    public void Cli_CompoundLeftoverDisplay_PrintsExpected_Exit0(string expr, string expected)
    {
        var result = RunCli("-e", expr);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected, result.Stdout.Trim());
    }

    [Fact]
    public void Cli_QuickStartObservable_DoesNotRegressToOldCompoundString()
    {
        // Locks the fix precisely: guards against the exact pre-fix buggy spelling.
        var result = RunCli("-e", "let g = 9.80665 m/s^2; let h t = 0.5*g*t^2; h (2 s)");
        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("m/s^2*s^2", result.Stdout);
    }
```

#### Impact on Existing Tests
- No existing `CliTests.cs` test needs editing — purely additive. The nearby P2-006/P2-012 unit-integration tests are unaffected (verified none assert on any of the five new expressions above).

---

### Step 6: CHANGELOG entry
**Rationale:** Records the user-visible fix, per the repo's established convention (every prior P-series slice ends with a `CHANGELOG.md` entry under `## [Unreleased]`).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `CHANGELOG.md` | modify | Add one bullet under `## [Unreleased] → ### Fixed` |

#### New Entry
```markdown
- **A multiplicative unit result that reduces to a plain SI base unit now displays as that base unit, instead of a raw compound string (P2-013).** `let g = 9.80665 m/s^2; let h t = 0.5*g*t^2; h (2 s)` — the spec's own Quick Start / §9 example — printed `19.6133 m/s^2*s^2` (the magnitude was always correct; only the unit spelling was wrong). `UnitArithmetic.CombineMultiplicative` built the display name by string-concatenating operand spellings and only checked the result against named derived units (`N`, `J`, `W`, …) via `NormalizeDisplayName`, never against the plain SI base units (`m`, `kg`, `s`, `A`, `K`, `rad`, `B`). A new `UnitCatalog.Base` (catalog entries with exactly one nonzero exponent, equal to 1, at base scale) and `UnitRegistry.NormalizeBaseUnitName` close the gap; `CombineMultiplicative` now tries derived-unit, then base-unit, then compound, in that order. Named derived units (`5 N * 2 m` → `10 J`) and genuinely-compound results (`10 m * 5 s` → `50 m*s`, and any non-base-scale leftover like `km/s^2`) are unaffected — the base-unit rule requires exact base scale, so a `km`-scaled leftover is never misreported. Pure `Calc.Core` change (`UnitCatalog.cs`, `UnitRegistry.cs`, `UnitArithmetic.cs`); no `Evaluator.cs` change needed, since all four call sites already pass the registry. Locked by a golden `#=>` example (the spec's own `h (2 s)` case) and a CLI integration test. (P2-013)
```

#### Impact on Existing Tests
- None — documentation only.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | (new `Base_*`) | none | additive tests for the new `Base` property |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | (new `NormalizeBaseUnitName_*`) | none | additive tests for the new lookup method |
| `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | `CombineMultiplicative_WithRegistry_KgMOverS2_NamesNewton` | none | derived-unit shape never reaches the new branch — regression guard as-is |
| `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | `CombineMultiplicative_WithoutRegistry_KeepsCompound` | none | `registry` is `null`, both new `??` branches short-circuit |
| `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | `CombineMultiplicative_WithRegistry_KmTimesH_KeepsCompound` | none | two-exponent leftover, unaffected |
| `tests/Calc.Core.Tests/Units/UnitArithmeticTests.cs` | (new `*_NamesMetre`/`*_KeepsCompound`) | none | additive tests for the wired lookup |
| `tests/Calc.Golden.Tests/MultiFileWorkflowGoldenTests.cs` | `Golden_Spec14_ParamsJsonThenExpr_DistanceWithUnit` | none | asserts `Contains("61.2915625")` only (comment already anticipates the `m`/`m/s^2*s^2` ambiguity); passes unchanged before and after |
| `tests/Calc.Golden.Tests/*` (all `#=>`-driven `SpecGoldenTests` cases) | existing 328 examples | none | none assert on any dimension leftover this fix touches (confirmed by grep for `m/s^2*s^2`, `m^2/m`) |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs`, `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | `h 2` cases using `testdata/physics.calc` | none | that fixture's `g`/`h` are dimensionless (`let g = 9.80665` with no unit suffix) — never enters the unit-combination path at all |
| `tests/Calc.Golden.Tests/JsonLoadGoldenTests.cs`, `tests/Calc.IO.Tests/JsonPipelineTests.cs`, `tests/Calc.IO.Tests/ImportedBindingTests.cs` | binding-descriptor tests for standalone `g`/`t` | none | single-value `AttachUnit` calls, never reach `CombineMultiplicative` |
| `tests/Calc.Integration.Tests/CliTests.cs` | (new `Cli_CompoundLeftoverDisplay_*`, `Cli_QuickStartObservable_*`) | add | new integration coverage per DoD |

## Risks and Edge Cases

- **Risk: a broader "any single-exponent-1 dimension, any scale" rule would silently misreport magnitude for scaled leftovers** (e.g. `km/s^2 * s^2`) → **Mitigation:** the lookup requires `dim.Scale == baseDim.Scale` (and `dim.Offset == baseDim.Offset`), and base-catalog entries are always `Scale:1, Offset:0`; a `1000`-scaled leftover therefore never matches and stays compound. Verified against a concrete before/after run (`2 km/s^2 * 3 s^2` stays `6 km/s^2*s^2`).
- **Risk: extending `NormalizeDisplayName` instead of adding a new method would leak into user-authored-spelling call sites** (`withUnit`, JSON-import `AttachUnit`), silently relabelling e.g. an imported `deltaC` column to `K` → **Mitigation:** `NormalizeBaseUnitName` is a distinct method, wired only into `CombineMultiplicative`; the other two callers of `NormalizeDisplayName` are untouched.
- **Edge case: `K`/`deltaC` vector ambiguity** (`Temperature:1, Scale:1, Offset:0` is shared by both) → **Handling:** resolved deterministically by catalog file order (`K` appears first in the temperature section of `units.tsv`); locked by `Base_KelvinPrecedesDeltaC_SameVectorFirstMatchWins`. Only reachable via a contrived temperature-only multiplicative result (e.g. `K^2/K`); no task behavior depends on it either way.
- **Edge case: `mol`/`cd` (Amount/Luminosity) have no base symbol in the catalog** → **Handling:** `UnitCatalog.Base` simply has no entry for those dimensions; the lookup is a linear scan returning `null` on no match — falls through to compound, no crash, no special-casing needed.
- **Edge case: NaN propagation** → **Handling:** unaffected — unit combination (`CombineMultiplicative`) operates purely on the `UnitDimension` channel, independent of the numeric magnitude/`NaNValue` channel; no code path in this fix touches magnitude.
- **Edge case: dimensionless / empty-collection results** → **Handling:** unaffected — `IsDimensionless(combined)` (line 138) short-circuits *before* the display-name block runs, so full-cancellation results (`10 m / 2 m` → `5.0`) never reach the new lookup.
- **Edge case: `m^2`, `m^3` (single dimension, exponent ≠ 1)** → **Handling:** deliberately excluded by the `switch` in `IsBaseUnit` (only vectors with exactly one exponent *equal to 1* match) — `(5 m)^2` stays `25 m^2` exactly as today; that path goes through `CombinePower`, not `CombineMultiplicative`, and is untouched by this task regardless.
- **Precision:** confirmed 100% string-only — `combined.Scale == 1` for the observable is exactly `m`'s catalog scale, so relabelling never rescales the already-correct stored magnitude; no `decimal` precision risk.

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
dotnet run --project src/Calc.Cli -- -e "let g = 9.80665 m/s^2; let h t = 0.5*g*t^2; h (2 s)"
# => 19.6133 m   (currently: 19.6133 m/s^2*s^2)
```
