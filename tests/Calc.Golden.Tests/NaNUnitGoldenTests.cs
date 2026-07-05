using Calc.Core.Errors;

namespace Calc.Golden.Tests;

/// <summary>
/// Locks the P2-015 NaN-with-unit behaviors that the `#=>` value-only golden generator
/// cannot capture: the incompatible-unit error, and the `--format json` unit key.
/// </summary>
public class NaNUnitGoldenTests
{
    [Fact]
    public void Golden_NaNIncompatibleUnits_RaisesUnitMismatch()
    {
        var err = Assert.Throws<CalcError>(() => CalcRunner.Evaluate("NaN m + 5 s"));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
    }

    [Fact]
    public void Golden_NaNUnit_JsonIncludesUnitKey()
    {
        var json = CalcRunner.EvaluateJson("NaN m + 5 m");
        Assert.Contains("\"unit\":\"m\"", json);
    }
}
