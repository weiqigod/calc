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
}
