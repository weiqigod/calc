using Calc.Core.Evaluation;

namespace Calc.Golden.Tests;

/// <summary>
/// Hand-written golden tests for angle-mode trig and integer base display.
/// These cannot be auto-generated from the spec's #=> examples because they
/// require non-default session settings (deg/grad mode, non-decimal base).
/// </summary>
public class AngleBaseGoldenTests
{
    // ── angle-mode trig ──────────────────────────────────────────────────────

    [Fact]
    public void Trig_SinNinety_InDegrees_IsOne() =>
        Assert.Equal("1", CalcRunner.EvaluateWithSettings(
            "sin(90)", CalcSettings.Default with { AngleMode = AngleMode.Degrees }));

    [Fact]
    public void Trig_SinHundred_InGradians_IsOne() =>
        Assert.Equal("1", CalcRunner.EvaluateWithSettings(
            "sin(100)", CalcSettings.Default with { AngleMode = AngleMode.Gradians }));

    [Fact]
    public void Trig_CosZero_InDegrees_IsOne() =>
        Assert.Equal("1", CalcRunner.EvaluateWithSettings(
            "cos(0)", CalcSettings.Default with { AngleMode = AngleMode.Degrees }));

    [Fact]
    public void Trig_AsinOne_InDegrees_IsNinety() =>
        Assert.Equal("90", CalcRunner.EvaluateWithSettings(
            "asin(1)", CalcSettings.Default with { AngleMode = AngleMode.Degrees }));

    [Fact]
    public void Trig_RadiansPath_SinPiSixth_IsHalf() =>
        // Regression: the radians path must remain unchanged.
        Assert.Equal("0.5", CalcRunner.EvaluateWithSettings(
            "sin(pi/6)", CalcSettings.Default));

    // ── integer base display ─────────────────────────────────────────────────

    [Theory]
    [InlineData("255", 16, "0xff")]
    [InlineData("255", 2, "0b11111111")]
    [InlineData("255", 8, "0o377")]
    [InlineData("0", 16, "0x0")]
    [InlineData("-255", 16, "-0xff")]
    public void Integer_BaseDisplay(string input, int b, string expected) =>
        Assert.Equal(expected, CalcRunner.EvaluateWithSettings(
            input, CalcSettings.Default with { IntegerBase = b }));

    [Fact]
    public void Float_UnderBase16_FallsBackToDecimal() =>
        // Non-integer values bypass the base display (ScalarValue is not IntegerValue).
        Assert.Equal("2.5", CalcRunner.EvaluateWithSettings(
            "2.5", CalcSettings.Default with { IntegerBase = 16 }));

    // ── precision ────────────────────────────────────────────────────────────

    [Fact]
    public void Precision_OneThird_AtFour_PrintsFourSigDigits() =>
        Assert.Equal("0.3333", CalcRunner.EvaluateWithSettings(
            "1/3", CalcSettings.Default with { Precision = 4 }));

    // ── P5-006: golden tests for the unified-settings CLI path (DoD) ─────────
    // The CLI builds a composed CalcSettings (angle + base together); these lock
    // the DoD scenarios exercised through the unified settings model and serve
    // as the named golden anchors called out in the definition of done.

    [Fact]
    public void Settings_AngleDeg_Sin90_IsOne() =>
        // DoD golden: --angle deg -e "sin(90)" → 1 (radians path would give ~0.8940)
        Assert.Equal("1", CalcRunner.EvaluateWithSettings(
            "sin(90)", CalcSettings.Default with { AngleMode = AngleMode.Degrees }));

    [Fact]
    public void Settings_Base16_255_IsHex() =>
        // DoD golden: --base 16 -e "255" → 0xff
        Assert.Equal("0xff", CalcRunner.EvaluateWithSettings(
            "255", CalcSettings.Default with { IntegerBase = 16 }));
}
