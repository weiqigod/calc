using Calc.Core.Units;

namespace Calc.Core.Tests.Units;

/// <summary>
/// Tests for <see cref="UnitCatalog"/>: parsing the embedded TSV resource and
/// verifying completeness against spec §6.
/// </summary>
public sealed class UnitCatalogTests
{
    [Theory]
    [InlineData("mile", "1609.344")]
    [InlineData("lb", "0.45359237")]
    [InlineData("kWh", "3600000")]
    [InlineData("psi", "6894.757293168361")]
    [InlineData("acre", "4046.8564224")]
    [InlineData("MB", "1048576")]
    public void Units_KnownEntry_HasExpectedScale(string name, string scaleStr)
    {
        var scale = decimal.Parse(scaleStr, System.Globalization.CultureInfo.InvariantCulture);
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
        Assert.Superset(new HashSet<string> { "N", "J", "W", "Pa", "V", "Ohm" }, names);
    }

    [Fact]
    public void Units_Count_AtLeast60()
    {
        // Sanity check: the full catalog must have a reasonable number of entries.
        Assert.True(UnitCatalog.Units.Count >= 60, $"catalog only has {UnitCatalog.Units.Count} entries");
    }

    [Fact]
    public void Units_MeterHasLengthDimension1()
    {
        var dim = UnitCatalog.Units["m"];
        Assert.Equal(1, dim.Length);
        Assert.Equal(0, dim.Mass);
        Assert.Equal(0, dim.Time);
        Assert.Equal(1m, dim.Scale);
    }

    [Fact]
    public void Units_KgHasMassDimension1()
    {
        var dim = UnitCatalog.Units["kg"];
        Assert.Equal(0, dim.Length);
        Assert.Equal(1, dim.Mass);
        Assert.Equal(0, dim.Time);
        Assert.Equal(1m, dim.Scale);
    }

    [Fact]
    public void Units_MphHasLengthPerTimeDimension()
    {
        var dim = UnitCatalog.Units["mph"];
        Assert.Equal(1, dim.Length);
        Assert.Equal(0, dim.Mass);
        Assert.Equal(-1, dim.Time);
        Assert.Equal(0.44704m, dim.Scale);
    }

    // P2-008: temperature offset catalog assertions.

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

    public static TheoryData<string> AllSpecUnitNames => new(
        // length, mass, time, temperature, volume, speed, force, energy, power,
        // pressure, area, data, electrical, angle — atomic names from spec §6.
        "mm", "cm", "m", "km", "inch", "ft", "yard", "mile",
        "mg", "g", "kg", "tonne", "oz", "lb", "ton",
        "ms", "s", "min", "h", "day", "week", "month", "year",
        "K", "degC", "degF", "deltaC", "deltaF",
        "mol",
        "mL", "L", "gal", "qt", "pt", "cup", "fl_oz",
        "mph", "knot",
        "N", "lbf", "kgf",
        "J", "kJ", "cal", "kcal", "Wh", "kWh",
        "W", "kW", "MW", "hp",
        "Pa", "kPa", "bar", "psi", "atm",
        "acre", "hectare",
        "B", "KB", "MB", "GB", "TB",
        "A", "V", "Ohm", "F", "H",
        "rad", "deg", "grad");

    // P2-012: Categories property groups units by the comment headers in units.tsv.
    [Fact]
    public void Categories_IncludeSpecGroups_WithMembers()
    {
        var cats = UnitCatalog.Categories.ToDictionary(c => c.Category, c => c.Members);
        Assert.Contains("length", cats.Keys);
        Assert.Contains("m", cats["length"]);
        Assert.Contains("electrical", cats.Keys);
        Assert.Contains("Ohm", cats["electrical"]);
        Assert.Contains("temperature", cats.Keys);
        Assert.Contains("K", cats["temperature"]);
    }

    [Fact]
    public void Categories_DropsEmptyAndProseOnlyComments() =>
        Assert.All(UnitCatalog.Categories, c => Assert.NotEmpty(c.Members));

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

    // ─── P2-016: mol (amount-of-substance base unit) ────────────────────────

    [Fact]
    public void Units_Mol_HasAmountDimension1()
    {
        var dim = UnitCatalog.Units["mol"];
        Assert.Equal(1, dim.Amount);
        Assert.Equal(0, dim.Mass);
        Assert.Equal(1m, dim.Scale);
        Assert.Equal(0m, dim.Offset);
        Assert.Equal("mol", dim.DisplayName);
    }

    [Fact]
    public void Base_ContainsMol() =>
        Assert.Contains("mol", UnitCatalog.Base.Select(b => b.Name));

    [Fact]
    public void Categories_IncludeAmount_WithMol()
    {
        var cats = UnitCatalog.Categories.ToDictionary(c => c.Category, c => c.Members);
        Assert.Contains("amount", cats.Keys);
        Assert.Contains("mol", cats["amount"]);
    }
}
