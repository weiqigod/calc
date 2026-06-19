using Calc.Core.Evaluation;

namespace Calc.Golden.Tests;

/// <summary>Golden tests for config.toml-derived settings affecting evaluation output (P5-009).</summary>
public class ConfigGoldenTests
{
    [Fact]
    public void Config_DegPrecision6_Sin90_IsOne() =>
        Assert.Equal("1",
            CalcRunner.EvaluateWithSettings("sin(90)",
                CalcSettings.Default with { AngleMode = AngleMode.Degrees, Precision = 6 }));

    [Fact]
    public void Config_Precision4_OneThird_Is0p3333() =>
        Assert.Equal("0.3333",
            CalcRunner.EvaluateWithSettings("1/3",
                CalcSettings.Default with { Precision = 4 }));

    [Fact]
    public void Config_Scientific_MapsToOutput() =>
        Assert.Equal("1.23456e4",
            CalcRunner.EvaluateWithSettings("12345.6",
                CalcSettings.Default with { Notation = NotationMode.Scientific, Precision = 6 }));

    [Fact]
    public void Config_Engineering_MapsToOutput() =>
        Assert.Equal("12.3456e3",
            CalcRunner.EvaluateWithSettings("12345.6",
                CalcSettings.Default with { Notation = NotationMode.Engineering, Precision = 6 }));

    [Fact]
    public void Config_Auto_DefaultNotation_IsAuto() =>
        Assert.Equal("12345.6",
            CalcRunner.EvaluateWithSettings("12345.6",
                CalcSettings.Default with { Notation = NotationMode.Auto, Precision = 6 }));
}
