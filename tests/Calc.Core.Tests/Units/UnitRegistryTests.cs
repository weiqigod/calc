using Calc.Core.Units;

namespace Calc.Core.Tests.Units;

public class UnitRegistryTests
{
    [Theory]
    [InlineData("m")]
    [InlineData("km")]
    [InlineData("s")]
    [InlineData("h")]
    [InlineData("kg")]
    public void Resolve_KnownUnit_ReturnsDimension(string name) =>
        Assert.NotNull(new UnitRegistry().Resolve(name));

    [Fact]
    public void Resolve_UnknownUnit_ReturnsNull() =>
        Assert.Null(new UnitRegistry().Resolve("zorp"));

    [Fact]
    public void Resolve_Meter_HasLengthDimension1()
    {
        var r = new UnitRegistry();
        var m = r.Resolve("m");
        Assert.NotNull(m);
        Assert.Equal(1, m!.Value.Length);
        Assert.Equal(0, m!.Value.Time);
        Assert.Equal("m", m!.Value.DisplayName);
    }

    [Fact]
    public void Resolve_Second_HasTimeDimension1()
    {
        var r = new UnitRegistry();
        var s = r.Resolve("s");
        Assert.NotNull(s);
        Assert.Equal(0, s!.Value.Length);
        Assert.Equal(1, s!.Value.Time);
        Assert.Equal("s", s!.Value.DisplayName);
    }

    [Fact]
    public void Resolve_Km_HasScale1000()
    {
        var r = new UnitRegistry();
        var km = r.Resolve("km");
        Assert.NotNull(km);
        Assert.Equal(1000m, km!.Value.Scale);
        Assert.Equal(1, km!.Value.Length);
    }

    [Fact]
    public void Resolve_Hour_HasScale3600()
    {
        var r = new UnitRegistry();
        var h = r.Resolve("h");
        Assert.NotNull(h);
        Assert.Equal(3600m, h!.Value.Scale);
        Assert.Equal(1, h!.Value.Time);
    }

    [Fact]
    public void AreDimensionsCompatible_MetersAndKilometers_True()
    {
        var r = new UnitRegistry();
        Assert.True(r.AreDimensionsCompatible(r.Resolve("m")!.Value, r.Resolve("km")!.Value));
    }

    [Fact]
    public void AreDimensionsCompatible_MetersAndSeconds_False()
    {
        var r = new UnitRegistry();
        Assert.False(r.AreDimensionsCompatible(r.Resolve("m")!.Value, r.Resolve("s")!.Value));
    }

    [Fact]
    public void ConversionFactor_KmToM_Is1000()
    {
        var r = new UnitRegistry();
        Assert.Equal(1000m, r.ConversionFactor(r.Resolve("km")!.Value, r.Resolve("m")!.Value));
    }

    [Fact]
    public void ConversionFactor_HToS_Is3600()
    {
        var r = new UnitRegistry();
        Assert.Equal(3600m, r.ConversionFactor(r.Resolve("h")!.Value, r.Resolve("s")!.Value));
    }

    [Fact]
    public void RegisterUnit_AddsCustomUnit_ResolvesIt()
    {
        var r = new UnitRegistry();
        var custom = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, "ft");
        r.RegisterUnit("ft", custom);
        Assert.NotNull(r.Resolve("ft"));
        Assert.Equal("ft", r.Resolve("ft")!.Value.DisplayName);
    }

    [Fact]
    public void Names_ContainsAllSeedUnits()
    {
        var r = new UnitRegistry();
        var names = r.Names.ToHashSet();
        Assert.Contains("m", names);
        Assert.Contains("km", names);
        Assert.Contains("s", names);
        Assert.Contains("h", names);
        Assert.Contains("kg", names);
    }

    [Fact]
    public void Resolve_Kilogram_ReturnsMassDimension()
    {
        var registry = new UnitRegistry();
        var kg = registry.Resolve("kg");
        Assert.NotNull(kg);
        Assert.Equal(1, kg!.Value.Mass);
        Assert.Equal(0, kg.Value.Length);
        Assert.Equal(1m, kg.Value.Scale);
        Assert.Equal("kg", kg.Value.DisplayName);
    }

    // P2-004: ft seeded as a length unit (1 ft = 0.3048 m exactly).
    [Fact]
    public void Resolve_Foot_IsLengthScale0_3048()
    {
        var ft = new UnitRegistry().Resolve("ft");
        Assert.NotNull(ft);
        Assert.Equal(1, ft!.Value.Length);
        Assert.Equal(0m, ft!.Value.Mass);
        Assert.Equal(0.3048m, ft!.Value.Scale);
        Assert.Equal("ft", ft!.Value.DisplayName);
    }

    [Fact]
    public void Names_ContainsFt()
    {
        var names = new UnitRegistry().Names.ToHashSet();
        Assert.Contains("ft", names);
    }

    // P2-005: cm and inch seeded for mixed-unit comparison + conversion observables.

    [Theory]
    [InlineData("cm", 0.01)]
    [InlineData("inch", 0.0254)]
    public void Resolve_SeededLengthUnit_HasExpectedScale(string name, decimal scale)
    {
        var dim = new UnitRegistry().Resolve(name);
        Assert.NotNull(dim);
        Assert.Equal(1, dim!.Value.Length);
        Assert.Equal(scale, dim!.Value.Scale);
        Assert.Equal(name, dim!.Value.DisplayName);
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

    [Fact]
    public void Names_ContainsCmAndInch()
    {
        var names = new UnitRegistry().Names.ToHashSet();
        Assert.Contains("cm", names);
        Assert.Contains("inch", names);
    }

    // ─── P2-006: catalog-seeded units ────────────────────────────────────────

    [Theory]
    [InlineData("mph", 1, 0, -1)]      // speed: L/T (Length=1, Mass=0, Time=-1)
    [InlineData("N", 1, 1, -2)]      // force: L*M/T^2
    [InlineData("kWh", 2, 1, -2)]      // energy: L^2*M/T^2
    [InlineData("psi", -1, 1, -2)]      // pressure: M/(L*T^2)
    [InlineData("acre", 2, 0, 0)]      // area (L^2, M=0, T=0)
    [InlineData("MB", 0, 0, 0)]      // data (Length/Mass/Time all 0)
    [InlineData("rad", 0, 0, 0)]      // angle (no conventional L/M/T)
    public void Resolve_CatalogUnit_HasExpectedLengthMassTime(string name, int length, int mass, int time)
    {
        var dim = new UnitRegistry().Resolve(name);
        Assert.NotNull(dim);
        Assert.Equal(length, dim!.Value.Length);
        Assert.Equal(mass, dim!.Value.Mass);
        Assert.Equal(time, dim!.Value.Time);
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

    [Theory]
    [MemberData(nameof(AllCatalogUnitNames))]
    public void Resolve_AllCatalogUnits_ArePresent(string name)
    {
        var dim = new UnitRegistry().Resolve(name);
        Assert.NotNull(dim);
        Assert.Equal(name, dim!.Value.DisplayName);
    }

    public static TheoryData<string> AllCatalogUnitNames => new(
        "mm", "cm", "m", "km", "inch", "ft", "yard", "mile",
        "mg", "g", "kg", "tonne", "oz", "lb", "ton",
        "ms", "s", "min", "h", "day", "week", "month", "year",
        "K", "degC", "degF", "deltaC", "deltaF",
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

    // ─── P2-006: display normalization (NormalizeDisplayName) ────────────────

    [Theory]
    [InlineData(1, 1, -2, 0, "N")]   // kg*m/s^2  → N
    [InlineData(2, 1, -2, 0, "J")]   // kg*m^2/s^2 → J
    [InlineData(2, 1, -3, 0, "W")]   // kg*m^2/s^3 → W
    [InlineData(-1, 1, -2, 0, "Pa")]  // kg/(m*s^2) → Pa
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

    [Fact]
    public void NormalizeDisplayName_MassPerLengthSquared_ReturnsNull() // kg/m^2 not a named unit
    {
        var dim = new UnitDimension(-2, 1, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, "kg/m^2");
        Assert.Null(new UnitRegistry().NormalizeDisplayName(dim));
    }

    // P2-010: IsBuiltin and IsUserDefined collision query helpers
    [Theory]
    [InlineData("m")]
    [InlineData("km")]
    [InlineData("s")]
    [InlineData("kg")]
    public void IsBuiltin_KnownUnit_ReturnsTrue(string name) =>
        Assert.True(new UnitRegistry().IsBuiltin(name));

    [Fact]
    public void IsBuiltin_UnknownName_ReturnsFalse() =>
        Assert.False(new UnitRegistry().IsBuiltin("zorp"));

    [Fact]
    public void IsBuiltin_UserDefinedName_ReturnsFalse()
    {
        var r = new UnitRegistry();
        var dim = new UnitDimension(0, 0, 1, 0, 0, 0, 0, 0, 0, 60m, 0m, "min2");
        r.RegisterUnit("min2", dim);
        Assert.False(r.IsBuiltin("min2"));
    }

    [Fact]
    public void IsUserDefined_AfterRegistration_ReturnsTrue()
    {
        var r = new UnitRegistry();
        var dim = new UnitDimension(0, 0, 1, 0, 0, 0, 0, 0, 0, 60m, 0m, "min2");
        r.RegisterUnit("min2", dim);
        Assert.True(r.IsUserDefined("min2"));
    }

    [Fact]
    public void IsUserDefined_UnregisteredName_ReturnsFalse() =>
        Assert.False(new UnitRegistry().IsUserDefined("min2"));
}
