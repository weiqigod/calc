using Calc.Core.Evaluation;

namespace Calc.Golden.Tests;

public class Float64GoldenTests
{
    [Fact]
    public void SpecFloat64Example_UsesCharacteristicBinaryRepresentation() =>
        Assert.Equal(
            "0.30000000000000004",
            CalcRunner.EvaluateWithSettings(
                "0.1 + 0.2",
                CalcSettings.Default with { UseFloat64 = true }));

    [Fact]
    public void SpecFloat64Example_DefaultEngineStaysExactDecimal() =>
        Assert.Equal("0.3", CalcRunner.Evaluate("0.1 + 0.2"));
}
