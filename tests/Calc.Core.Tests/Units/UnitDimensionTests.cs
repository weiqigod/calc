using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests.Units;

public class UnitDimensionTests
{
    // Helpers for common unit dimension construction
    private static UnitDimension Length1(string name) =>
        new(Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: 1m, Offset: 0m, DisplayName: name);

    private static UnitDimension Time1(string name) =>
        new(Length: 0, Mass: 0, Time: 1, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: 1m, Offset: 0m, DisplayName: name);

    [Fact]
    public void Default_CalcValue_IsDimensionless() =>
        Assert.Null(new IntegerValue(5).Unit);

    [Fact]
    public void WithUnit_AttachesDimension()
    {
        var m = Length1("m");
        var v = new IntegerValue(5) { Unit = m };
        Assert.Equal("m", v.Unit!.Value.DisplayName);
        Assert.Equal(1, v.Unit!.Value.Length);
    }

    [Fact]
    public void Combine_Division_SubtractsExponents()
    {
        var m = Length1("m");
        var s = Time1("s");
        var acc = m.Combine(s.Pow(2), sign: -1);  // m / s^2
        Assert.Equal(1, acc.Length);
        Assert.Equal(-2, acc.Time);
    }

    [Fact]
    public void Combine_Multiplication_AddsExponents()
    {
        var m = Length1("m");
        var s = Time1("s");
        var combined = m.Combine(s, sign: 1);  // m * s
        Assert.Equal(1, combined.Length);
        Assert.Equal(1, combined.Time);
    }

    [Fact]
    public void Pow_RaisesToExponent()
    {
        var s = Time1("s");
        var s2 = s.Pow(2);
        Assert.Equal(0, s2.Length);
        Assert.Equal(2, s2.Time);
    }

    [Fact]
    public void Pow_NegativeExponent_NegatesComponents()
    {
        var m = Length1("m");
        var minusM = m.Pow(-1);
        Assert.Equal(-1, minusM.Length);
    }

    [Fact]
    public void UnitDimension_RecordEquality_ByValue()
    {
        var a = Length1("m");
        var b = Length1("m");
        Assert.Equal(a, b);
    }

    [Fact]
    public void UnitDimension_DisplayName_Preserved()
    {
        var u = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, "km");
        Assert.Equal("km", u.DisplayName);
    }

    [Fact]
    public void Pow_NegativeExponent_InvertsScale()
    {
        // km has Scale=1000; km^-1 should have Scale=0.001 (i.e. 1/1000)
        var km = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, Scale: 1000m, Offset: 0m, DisplayName: "km");
        var kmInv = km.Pow(-1);
        Assert.Equal(-1, kmInv.Length);
        Assert.Equal(0.001m, kmInv.Scale);
    }

    [Fact]
    public void Pow_NegativeExponent2_InvertsScaleSquared()
    {
        // h has Scale=3600; h^-2 should have Scale=1/3600^2 ≈ 7.716e-8
        var h = new UnitDimension(0, 0, 1, 0, 0, 0, 0, 0, 0, Scale: 3600m, Offset: 0m, DisplayName: "h");
        var hInv2 = h.Pow(-2);
        Assert.Equal(-2, hInv2.Time);
        Assert.Equal(1m / (3600m * 3600m), hInv2.Scale);
    }

    [Fact]
    public void Pow_ZeroExponent_GivesDimensionlessScaleOne()
    {
        var km = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, Scale: 1000m, Offset: 0m, DisplayName: "km");
        var pow0 = km.Pow(0);
        Assert.Equal(0, pow0.Length);
        Assert.Equal(1m, pow0.Scale);
    }

    [Fact]
    public void Pow_PositiveExponent_MultipliesScale()
    {
        // km^2 should have Scale=1000^2=1000000
        var km = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, Scale: 1000m, Offset: 0m, DisplayName: "km");
        var km2 = km.Pow(2);
        Assert.Equal(2, km2.Length);
        Assert.Equal(1_000_000m, km2.Scale);
    }
}
