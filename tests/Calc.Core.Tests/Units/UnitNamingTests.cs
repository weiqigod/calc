using Calc.Core.Units;
using Xunit;

namespace Calc.Core.Tests.Units;

/// <summary>
/// Tests for <see cref="UnitNaming"/>: compound display-name reconstruction and
/// dimension-bracket summary helpers.
/// </summary>
public sealed class UnitNamingTests
{
    // --- Multiply ---

    [Theory]
    [InlineData("m", "s", "m*s")]
    [InlineData("km", "h", "km*h")]
    [InlineData("kg", "m", "kg*m")]
    public void Multiply_JoinsWithStar(string left, string right, string expected) =>
        Assert.Equal(expected, UnitNaming.Multiply(left, right));

    // --- Divide ---

    [Theory]
    [InlineData("m", "s", "m/s")]
    [InlineData("km", "h", "km/h")]
    [InlineData("kg", "m", "kg/m")]
    public void Divide_JoinsWithSlash(string left, string right, string expected) =>
        Assert.Equal(expected, UnitNaming.Divide(left, right));

    // --- Power ---

    [Theory]
    [InlineData("m", 2, "m^2")]
    [InlineData("m", 3, "m^3")]
    [InlineData("kg", 2, "kg^2")]
    public void Power_AppendsCaret_WhenExponentAboveOne(string baseName, int exponent, string expected) =>
        Assert.Equal(expected, UnitNaming.Power(baseName, exponent));

    [Fact]
    public void Power_Exponent1_ReturnsBaseName() =>
        Assert.Equal("m", UnitNaming.Power("m", 1));

    [Theory]
    [InlineData("m", -1, "m^-1")]
    [InlineData("m", -2, "m^-2")]
    [InlineData("kg", -3, "kg^-3")]
    public void Power_NegativeExponent_UsesAsciiMinus(string baseName, int exponent, string expected) =>
        Assert.Equal(expected, UnitNaming.Power(baseName, exponent));

    [Theory]
    [InlineData("m/s", 2, "m^2/s^2")]
    [InlineData("kg*m/s", -1, "s/(kg*m)")]
    [InlineData("kg/(m*s^2)", 2, "kg^2/(m^2*s^4)")]
    public void Power_CompoundBase_DistributesExponentUnambiguously(
        string baseName, int exponent, string expected) =>
        Assert.Equal(expected, UnitNaming.Power(baseName, exponent));

    // --- DimensionSummary ---

    [Fact]
    public void DimensionSummary_LengthOnly_IsBracketL()
    {
        var dim = new UnitDimension(
            Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: 1m, Offset: 0m, DisplayName: "m");
        Assert.Equal("[L]", UnitNaming.DimensionSummary(dim));
    }

    [Fact]
    public void DimensionSummary_TimeOnly_IsBracketT()
    {
        var dim = new UnitDimension(
            Length: 0, Mass: 0, Time: 1, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: 1m, Offset: 0m, DisplayName: "s");
        Assert.Equal("[T]", UnitNaming.DimensionSummary(dim));
    }

    [Fact]
    public void DimensionSummary_Acceleration_IsBracketLOverT2()
    {
        // m/s^2: Length=1, Time=-2
        var dim = new UnitDimension(
            Length: 1, Mass: 0, Time: -2, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: 1m, Offset: 0m, DisplayName: "m/s^2");
        Assert.Equal("[L/T^2]", UnitNaming.DimensionSummary(dim));
    }

    [Fact]
    public void DimensionSummary_Dimensionless_IsBracketOne()
    {
        var dim = new UnitDimension(
            Length: 0, Mass: 0, Time: 0, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: 1m, Offset: 0m, DisplayName: null);
        Assert.Equal("[1]", UnitNaming.DimensionSummary(dim));
    }

    [Fact]
    public void DimensionSummary_Mass_IsBracketM()
    {
        var dim = new UnitDimension(
            Length: 0, Mass: 1, Time: 0, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: 1m, Offset: 0m, DisplayName: "kg");
        Assert.Equal("[M]", UnitNaming.DimensionSummary(dim));
    }

    [Fact]
    public void DimensionSummary_MultipleNumerator_JoinsWithStar()
    {
        // m*s: Length=1, Time=1
        var dim = new UnitDimension(
            Length: 1, Mass: 0, Time: 1, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: 1m, Offset: 0m, DisplayName: null);
        Assert.Equal("[L*T]", UnitNaming.DimensionSummary(dim));
    }

    [Fact]
    public void DimensionSummary_LengthPerTime_IsBracketLOverT()
    {
        // m/s: Length=1, Time=-1
        var dim = new UnitDimension(
            Length: 1, Mass: 0, Time: -1, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: 1m, Offset: 0m, DisplayName: "m/s");
        Assert.Equal("[L/T]", UnitNaming.DimensionSummary(dim));
    }

    // P2-004: CategoryName — human-readable category for single-base and compound dimensions.
    [Theory]
    [InlineData(1, 0, 0, 0, 0, 0, 0, "length")]
    [InlineData(0, 1, 0, 0, 0, 0, 0, "mass")]
    [InlineData(0, 0, 1, 0, 0, 0, 0, "time")]
    [InlineData(0, 0, 0, 1, 0, 0, 0, "electric current")]
    [InlineData(0, 0, 0, 0, 1, 0, 0, "temperature")]
    [InlineData(0, 0, 0, 0, 0, 1, 0, "amount")]
    [InlineData(0, 0, 0, 0, 0, 0, 1, "luminosity")]
    public void CategoryName_SingleBase_ReturnsName(
        int length, int mass, int time, int current, int temperature, int amount, int luminosity,
        string expected)
    {
        var dim = new UnitDimension(length, mass, time, current, temperature, amount, luminosity,
            Angle: 0, Data: 0, Scale: 1m, Offset: 0m, DisplayName: null);
        Assert.Equal(expected, UnitNaming.CategoryName(dim));
    }

    [Fact]
    public void CategoryName_CompoundDimension_ReturnsBracketSummary()
    {
        // m/s: Length=1, Time=-1 — compound, not a single-base category
        var dim = new UnitDimension(
            Length: 1, Mass: 0, Time: -1, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: 1m, Offset: 0m, DisplayName: "m/s");
        // CategoryName returns the bracket summary for compound/uncategorised
        Assert.Equal("[L/T]", UnitNaming.CategoryName(dim));
    }

    [Fact]
    public void CategoryName_Dimensionless_ReturnsBracketOne()
    {
        var dim = new UnitDimension(
            Length: 0, Mass: 0, Time: 0, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: 1m, Offset: 0m, DisplayName: null);
        Assert.Equal("[1]", UnitNaming.CategoryName(dim));
    }
}
