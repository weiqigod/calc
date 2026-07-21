using Calc.Core.Evaluation;

namespace Calc.Golden.Tests;

/// <summary>Golden outputs for the spec section 3 <c>--units</c> toggle.</summary>
public class UnitsFlagGoldenTests
{
    [Fact]
    public void UnitsOff_UnitAnnotatedArithmetic_IsDimensionless() =>
        Assert.Equal("8", CalcRunner.EvaluateWithSettings(
            "5 m + 3",
            CalcSettings.Default with { UnitsEnabled = false }));

    [Fact]
    public void UnitsOn_UnitArithmetic_RetainsUnit() =>
        Assert.Equal("8 m", CalcRunner.EvaluateWithSettings(
            "5 m + 3 m",
            CalcSettings.Default with { UnitsEnabled = true }));
}
