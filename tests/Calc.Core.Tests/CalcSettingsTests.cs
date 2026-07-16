using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

public class CalcSettingsTests
{
    [Fact]
    public void Default_IsRadiansPrecision12Base10()
    {
        var s = CalcSettings.Default;
        Assert.Equal(AngleMode.Radians, s.AngleMode);
        Assert.Equal(12, s.Precision);
        Assert.Equal(10, s.IntegerBase);
        Assert.True(s.UnitsEnabled);
        Assert.False(s.UseFloat64);
    }

    [Theory]
    [InlineData(AngleMode.Radians, "rad")]
    [InlineData(AngleMode.Degrees, "deg")]
    [InlineData(AngleMode.Gradians, "grad")]
    public void AngleLabel_MapsMode_Expected(AngleMode mode, string expected) =>
        Assert.Equal(expected, (CalcSettings.Default with { AngleMode = mode }).AngleLabel);

    [Fact]
    public void With_Precision_LeavesOtherFieldsUnchanged()
    {
        var s = CalcSettings.Default with { Precision = 4 };
        Assert.Equal(4, s.Precision);
        Assert.Equal(AngleMode.Radians, s.AngleMode);
        Assert.Equal(10, s.IntegerBase);
    }

    [Fact]
    public void Default_IsImmutable_WithCreatesNewRecord()
    {
        var original = CalcSettings.Default;
        var modified = original with { IntegerBase = 16 };
        Assert.Equal(10, original.IntegerBase);
        Assert.Equal(16, modified.IntegerBase);
    }

    // --- P5-009: Notation and HistorySize fields ---

    [Fact]
    public void Default_NotationIsAuto_HistorySize1000()
    {
        Assert.Equal(NotationMode.Auto, CalcSettings.Default.Notation);
        Assert.Equal(1000, CalcSettings.Default.HistorySize);
    }

    [Fact]
    public void With_Notation_LeavesOtherFieldsUnchanged()
    {
        var s = CalcSettings.Default with { Notation = NotationMode.Scientific };
        Assert.Equal(NotationMode.Scientific, s.Notation);
        Assert.Equal(12, s.Precision);
        Assert.Equal(AngleMode.Radians, s.AngleMode);
    }
}
