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

    // ─── Cross-scale operand coverage: all 4 orderings × same/cross scale ────
    //
    // The Evaluator contract is: numeric_result = left op (right * rightFactor), unit = addUnit.
    // "Absolute on left" paths scale the right operand correctly for both same and cross scale.
    // "Absolute on right" paths (difference ± absolute) are only well-defined when scales are
    // equal; cross-scale is rejected with UnitMismatch to avoid silently wrong results.

    // ── Ordering 1: absolute + difference (absolute on left, same scale) ─────
    [Fact]
    public void ApplyAdditive_AbsolutePlusDifference_SameScale_DegCPlusDeltaC_RightFactorOne()
    {
        var degC = GetUnit("degC");
        var deltaC = GetUnit("deltaC");
        var result = TemperatureRules.ApplyAdditive(degC, deltaC, isAdd: true, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degC", result!.Value.Unit!.Value.DisplayName);
        Assert.Equal(1m, result.Value.RightScaleFactor); // same scale → no rescaling
    }

    [Fact]
    public void ApplyAdditive_AbsolutePlusDifference_SameScale_DegFPlusDeltaF_RightFactorOne()
    {
        var degF = GetUnit("degF");
        var deltaF = GetUnit("deltaF");
        var result = TemperatureRules.ApplyAdditive(degF, deltaF, isAdd: true, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degF", result!.Value.Unit!.Value.DisplayName);
        Assert.Equal(1m, result.Value.RightScaleFactor); // same scale
    }

    // ── Ordering 2: absolute - difference (absolute on left, same scale) ─────
    [Fact]
    public void ApplyAdditive_AbsoluteMinusDifference_SameScale_DegCMinusDeltaC_RightFactorOne()
    {
        var degC = GetUnit("degC");
        var deltaC = GetUnit("deltaC");
        var result = TemperatureRules.ApplyAdditive(degC, deltaC, isAdd: false, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degC", result!.Value.Unit!.Value.DisplayName);
        Assert.Equal(1m, result.Value.RightScaleFactor);
    }

    [Fact]
    public void ApplyAdditive_AbsoluteMinusDifference_SameScale_DegFMinusDeltaF_RightFactorOne()
    {
        var degF = GetUnit("degF");
        var deltaF = GetUnit("deltaF");
        var result = TemperatureRules.ApplyAdditive(degF, deltaF, isAdd: false, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degF", result!.Value.Unit!.Value.DisplayName);
        Assert.Equal(1m, result.Value.RightScaleFactor);
    }

    // ── Ordering 1 cross-scale: absolute + difference (degC + deltaF, degF + deltaC) ─
    // The right (difference) is rescaled into the left (absolute) scale — this is well-defined.
    [Fact]
    public void ApplyAdditive_AbsolutePlusDifference_CrossScale_DegCPlusDeltaF_RescalesRight()
    {
        var degC = GetUnit("degC");
        var deltaF = GetUnit("deltaF"); // Scale = 5/9

        // rightFactor = deltaF.Scale / degC.Scale = (5/9) / 1 = 5/9
        // e.g. 20 degC + 9 deltaF → 20 + 9*(5/9) = 25 degC
        var result = TemperatureRules.ApplyAdditive(degC, deltaF, isAdd: true, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degC", result!.Value.Unit!.Value.DisplayName);
        // rightFactor converts deltaF magnitude to degC-equivalent
        Assert.True(result.Value.RightScaleFactor > 0m && result.Value.RightScaleFactor < 1m,
            $"Expected 0 < rightFactor < 1 (deltaF→degC scale), got {result.Value.RightScaleFactor}");
    }

    [Fact]
    public void ApplyAdditive_AbsolutePlusDifference_CrossScale_DegFPlusDeltaC_RescalesRight()
    {
        var degF = GetUnit("degF"); // Scale = 5/9
        var deltaC = GetUnit("deltaC"); // Scale = 1

        // rightFactor = deltaC.Scale / degF.Scale = 1 / (5/9) = 9/5
        // e.g. 32 degF + 5 deltaC → 32 + 5*(9/5) = 41 degF
        var result = TemperatureRules.ApplyAdditive(degF, deltaC, isAdd: true, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degF", result!.Value.Unit!.Value.DisplayName);
        Assert.True(result.Value.RightScaleFactor > 1m,
            $"Expected rightFactor > 1 (deltaC→degF scale), got {result.Value.RightScaleFactor}");
    }

    // ── Ordering 2 cross-scale: absolute - difference (degC - deltaF, degF - deltaC) ─
    [Fact]
    public void ApplyAdditive_AbsoluteMinusDifference_CrossScale_DegCMinusDeltaF_RescalesRight()
    {
        var degC = GetUnit("degC");
        var deltaF = GetUnit("deltaF");

        var result = TemperatureRules.ApplyAdditive(degC, deltaF, isAdd: false, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degC", result!.Value.Unit!.Value.DisplayName);
        Assert.True(result.Value.RightScaleFactor > 0m && result.Value.RightScaleFactor < 1m,
            $"Expected 0 < rightFactor < 1 (deltaF→degC scale), got {result.Value.RightScaleFactor}");
    }

    [Fact]
    public void ApplyAdditive_AbsoluteMinusDifference_CrossScale_DegFMinusDeltaC_RescalesRight()
    {
        var degF = GetUnit("degF");
        var deltaC = GetUnit("deltaC");

        var result = TemperatureRules.ApplyAdditive(degF, deltaC, isAdd: false, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degF", result!.Value.Unit!.Value.DisplayName);
        Assert.True(result.Value.RightScaleFactor > 1m,
            $"Expected rightFactor > 1 (deltaC→degF scale), got {result.Value.RightScaleFactor}");
    }

    // ── Ordering 3: difference + absolute (absolute on right, same scale) ─────
    // Same-scale is well-defined (rightFactor = 1, magnitudes add directly).
    [Fact]
    public void ApplyAdditive_DifferencePlusAbsolute_SameScale_DeltaCPlusDegC_RightFactorOne()
    {
        var degC = GetUnit("degC");
        var deltaC = GetUnit("deltaC");
        var result = TemperatureRules.ApplyAdditive(deltaC, degC, isAdd: true, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degC", result!.Value.Unit!.Value.DisplayName);
        Assert.Equal(1m, result.Value.RightScaleFactor); // same scale
    }

    [Fact]
    public void ApplyAdditive_DifferencePlusAbsolute_SameScale_DeltaFPlusDegF_RightFactorOne()
    {
        var degF = GetUnit("degF");
        var deltaF = GetUnit("deltaF");
        var result = TemperatureRules.ApplyAdditive(deltaF, degF, isAdd: true, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degF", result!.Value.Unit!.Value.DisplayName);
        Assert.Equal(1m, result.Value.RightScaleFactor);
    }

    // ── Ordering 4: difference - absolute (absolute on right, same scale) ─────
    // e.g. 5 deltaC - 20 degC = -15 degC (same scale, well-defined)
    [Fact]
    public void ApplyAdditive_DifferenceMinusAbsolute_SameScale_DeltaCMinusDegC_YieldsDegC()
    {
        var degC = GetUnit("degC");
        var deltaC = GetUnit("deltaC");
        var result = TemperatureRules.ApplyAdditive(deltaC, degC, isAdd: false, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degC", result!.Value.Unit!.Value.DisplayName);
        Assert.Equal(1m, result.Value.RightScaleFactor); // same scale
    }

    [Fact]
    public void ApplyAdditive_DifferenceMinusAbsolute_SameScale_DeltaFMinusDegF_YieldsDegF()
    {
        var degF = GetUnit("degF");
        var deltaF = GetUnit("deltaF");
        var result = TemperatureRules.ApplyAdditive(deltaF, degF, isAdd: false, TestSpan, Registry);

        Assert.NotNull(result);
        Assert.Equal("degF", result!.Value.Unit!.Value.DisplayName);
        Assert.Equal(1m, result.Value.RightScaleFactor);
    }

    // ── Ordering 3 & 4 cross-scale: difference ± absolute where scales differ → UnitMismatch ──
    // Cross-scale "absolute on right" cannot be handled correctly by the Evaluator's
    // "scale the right operand" contract, so it is explicitly rejected.
    [Fact]
    public void ApplyAdditive_DifferencePlusAbsolute_CrossScale_DeltaFPlusDegC_ThrowsUnitMismatch()
    {
        var degC = GetUnit("degC");
        var deltaF = GetUnit("deltaF");
        var ex = Assert.Throws<CalcError>(() =>
            TemperatureRules.ApplyAdditive(deltaF, degC, isAdd: true, TestSpan, Registry));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("cannot mix temperature scales", ex.Message);
    }

    [Fact]
    public void ApplyAdditive_DifferencePlusAbsolute_CrossScale_DeltaCPlusDegF_ThrowsUnitMismatch()
    {
        var degF = GetUnit("degF");
        var deltaC = GetUnit("deltaC");
        var ex = Assert.Throws<CalcError>(() =>
            TemperatureRules.ApplyAdditive(deltaC, degF, isAdd: true, TestSpan, Registry));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("cannot mix temperature scales", ex.Message);
    }

    [Fact]
    public void ApplyAdditive_DifferenceMinusAbsolute_CrossScale_DeltaFMinusDegC_ThrowsUnitMismatch()
    {
        var degC = GetUnit("degC");
        var deltaF = GetUnit("deltaF");
        var ex = Assert.Throws<CalcError>(() =>
            TemperatureRules.ApplyAdditive(deltaF, degC, isAdd: false, TestSpan, Registry));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("cannot mix temperature scales", ex.Message);
    }

    [Fact]
    public void ApplyAdditive_DifferenceMinusAbsolute_CrossScale_DeltaCMinusDegF_ThrowsUnitMismatch()
    {
        var degF = GetUnit("degF");
        var deltaC = GetUnit("deltaC");
        var ex = Assert.Throws<CalcError>(() =>
            TemperatureRules.ApplyAdditive(deltaC, degF, isAdd: false, TestSpan, Registry));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("cannot mix temperature scales", ex.Message);
    }
}
