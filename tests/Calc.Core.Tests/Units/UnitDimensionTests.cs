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
}
