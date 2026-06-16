using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Units;
using Xunit;

namespace Calc.Core.Tests.Units;

/// <summary>
/// Tests for <see cref="TemperatureRules"/>: spec §6 temperature arithmetic rules
/// for absolute (degC/degF) and difference (deltaC/deltaF/K) units under +, -, *.
/// </summary>
public sealed class TemperatureRulesTests
{
    private static readonly UnitRegistry Registry = new();
    private static readonly SourceSpan TestSpan = new(1, 1, 1);

    private static UnitDimension GetUnit(string name) => Registry.Resolve(name)!.Value;

    // ─── IsAbsolute discriminator ────────────────────────────────────────────

    [Theory]
    [InlineData("degC", true)]
    [InlineData("degF", true)]
    [InlineData("deltaC", false)]
    [InlineData("deltaF", false)]
    [InlineData("K", false)]
    [InlineData("m", false)]
    public void IsAbsolute_ClassifiesUnit(string name, bool expected)
    {
        var unit = GetUnit(name);
        Assert.Equal(expected, TemperatureRules.IsAbsolute(unit));
    }

    [Fact]
    public void IsAbsolute_NullUnit_ReturnsFalse()
    {
        Assert.False(TemperatureRules.IsAbsolute(null));
    }

    // ─── ApplyAdditive: absolute - absolute → difference unit ────────────────

    [Fact]
    public void ApplyAdditive_DegCMinusDegC_YieldsDeltaC()
    {
        var degC = GetUnit("degC");
        var result = TemperatureRules.ApplyAdditive(degC, degC, isAdd: false, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("deltaC", result!.Value.Unit!.Value.DisplayName);
        Assert.Equal(0m, result.Value.Unit!.Value.Offset);
    }

    [Fact]
    public void ApplyAdditive_DegFMinusDegF_YieldsDeltaF()
    {
        var degF = GetUnit("degF");
        var result = TemperatureRules.ApplyAdditive(degF, degF, isAdd: false, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("deltaF", result!.Value.Unit!.Value.DisplayName);
        Assert.Equal(0m, result.Value.Unit!.Value.Offset);
    }

    // ─── ApplyAdditive: absolute + difference → absolute ────────────────────

    [Fact]
    public void ApplyAdditive_DegCPlusDeltaC_YieldsDegC()
    {
        var degC = GetUnit("degC");
        var deltaC = GetUnit("deltaC");
        var result = TemperatureRules.ApplyAdditive(degC, deltaC, isAdd: true, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degC", result!.Value.Unit!.Value.DisplayName);
        Assert.NotEqual(0m, result.Value.Unit!.Value.Offset); // absolute
    }

    [Fact]
    public void ApplyAdditive_DegCMinusDeltaC_YieldsDegC()
    {
        var degC = GetUnit("degC");
        var deltaC = GetUnit("deltaC");
        var result = TemperatureRules.ApplyAdditive(degC, deltaC, isAdd: false, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degC", result!.Value.Unit!.Value.DisplayName);
    }

    // Commutative: difference + absolute → absolute
    [Fact]
    public void ApplyAdditive_DeltaCPlusDegC_YieldsDegC()
    {
        var degC = GetUnit("degC");
        var deltaC = GetUnit("deltaC");
        var result = TemperatureRules.ApplyAdditive(deltaC, degC, isAdd: true, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degC", result!.Value.Unit!.Value.DisplayName);
    }

    // ─── ApplyAdditive: absolute + absolute → reject ─────────────────────────

    [Fact]
    public void ApplyAdditive_DegCPlusDegC_ThrowsUnitMismatch()
    {
        var degC = GetUnit("degC");
        var ex = Assert.Throws<CalcError>(() =>
            TemperatureRules.ApplyAdditive(degC, degC, isAdd: true, TestSpan, Registry));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("cannot add two absolute temperatures", ex.Message);
    }

    [Fact]
    public void ApplyAdditive_DegCPlusDegF_ThrowsUnitMismatch()
    {
        var degC = GetUnit("degC");
        var degF = GetUnit("degF");
        var ex = Assert.Throws<CalcError>(() =>
            TemperatureRules.ApplyAdditive(degC, degF, isAdd: true, TestSpan, Registry));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("cannot add two absolute temperatures", ex.Message);
    }

    // ─── ApplyAdditive: non-temperature fall-through ─────────────────────────

    [Fact]
    public void ApplyAdditive_MeterPlusMeter_ReturnsNull()
    {
        var m = GetUnit("m");
        var result = TemperatureRules.ApplyAdditive(m, m, isAdd: true, TestSpan, Registry);
        Assert.Null(result);
    }

    [Fact]
    public void ApplyAdditive_DeltaCPlusDeltaC_ReturnsNull()
    {
        var deltaC = GetUnit("deltaC");
        var result = TemperatureRules.ApplyAdditive(deltaC, deltaC, isAdd: true, TestSpan, Registry);
        Assert.Null(result);
    }

    [Fact]
    public void ApplyAdditive_KelvinPlusKelvin_ReturnsNull()
    {
        var K = GetUnit("K");
        var result = TemperatureRules.ApplyAdditive(K, K, isAdd: true, TestSpan, Registry);
        Assert.Null(result);
    }

    [Fact]
    public void ApplyAdditive_NullUnits_ReturnsNull()
    {
        var result = TemperatureRules.ApplyAdditive(null, null, isAdd: true, TestSpan, Registry);
        Assert.Null(result);
    }

    // ─── RejectIfScalingAbsolute ──────────────────────────────────────────────

    [Fact]
    public void RejectIfScalingAbsolute_DegCTimesScalar_Throws()
    {
        var degC = GetUnit("degC");
        var ex = Assert.Throws<CalcError>(() =>
            TemperatureRules.RejectIfScalingAbsolute(degC, null, TestSpan));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("scaling an absolute temperature is meaningless", ex.Message);
    }

    [Fact]
    public void RejectIfScalingAbsolute_ScalarTimesDegC_Throws()
    {
        var degC = GetUnit("degC");
        var ex = Assert.Throws<CalcError>(() =>
            TemperatureRules.RejectIfScalingAbsolute(null, degC, TestSpan));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("scaling an absolute temperature is meaningless", ex.Message);
    }

    [Fact]
    public void RejectIfScalingAbsolute_DegFTimesScalar_Throws()
    {
        var degF = GetUnit("degF");
        Assert.Throws<CalcError>(() =>
            TemperatureRules.RejectIfScalingAbsolute(degF, null, TestSpan));
    }

    [Fact]
    public void RejectIfScalingAbsolute_DeltaCTimesScalar_ReturnsFalse()
    {
        var deltaC = GetUnit("deltaC");
        var result = TemperatureRules.RejectIfScalingAbsolute(deltaC, null, TestSpan);
        Assert.False(result);
    }

    [Fact]
    public void RejectIfScalingAbsolute_KelvinTimesScalar_ReturnsFalse()
    {
        var K = GetUnit("K");
        var result = TemperatureRules.RejectIfScalingAbsolute(K, null, TestSpan);
        Assert.False(result);
    }

    [Fact]
    public void RejectIfScalingAbsolute_MeterTimesSecond_ReturnsFalse()
    {
        var m = GetUnit("m");
        var s = GetUnit("s");
        var result = TemperatureRules.RejectIfScalingAbsolute(m, s, TestSpan);
        Assert.False(result);
    }

    [Fact]
    public void RejectIfScalingAbsolute_BothNull_ReturnsFalse()
    {
        var result = TemperatureRules.RejectIfScalingAbsolute(null, null, TestSpan);
        Assert.False(result);
    }
}
