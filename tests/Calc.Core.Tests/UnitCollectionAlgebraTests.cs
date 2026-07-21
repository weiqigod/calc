using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

/// <summary>
/// P3-025 collection-unit conformance. Homogeneous collections store their unit on
/// the container, so every operation must combine that unit once and keep elements
/// dimensionless.
/// </summary>
public sealed class UnitCollectionAlgebraTests
{
    [Theory]
    [InlineData("[10 m] * 2 s", "[20] m*s")]
    [InlineData("[10 m] / 2 s", "[5.0] m/s")]
    [InlineData("2 s / [10 m]", "[0.2] s/m")]
    [InlineData("[1 km] / 1 m", "[1000.0]")]
    [InlineData("[2 m] .^ 2", "[4] m^2")]
    [InlineData("([1,2] m) .* ([3,4] s)", "[3, 8] m*s")]
    [InlineData("([1,2] m) ./ ([1,2] s)", "[1.0, 1.0] m/s")]
    public void Evaluate_VectorArithmetic_CombinesContainerUnits(
        string source, string expected)
    {
        var result = new Session().Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Theory]
    [InlineData(
        "([1,2;3,4] m) * ([1,0;0,1] s)",
        "[1, 2; 3, 4] m*s")]
    [InlineData("([1,2;3,4] m) * 2 s", "[2, 4; 6, 8] m*s")]
    [InlineData("([2,4;6,8] m) / 2 s", "[1.0, 2.0; 3.0, 4.0] m/s")]
    [InlineData(
        "([1,2;3,4] m) .+ ([100,200;300,400] cm)",
        "[2, 4; 6, 8] m")]
    [InlineData(
        "([1,2;3,4] m) .* ([1,2;3,4] s)",
        "[1, 4; 9, 16] m*s")]
    [InlineData("([2,3;4,5] m) .^ 2", "[4, 9; 16, 25] m^2")]
    public void Evaluate_MatrixArithmetic_CombinesContainerUnits(
        string source, string expected)
    {
        var result = new Session().Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Theory]
    [InlineData("norm ([3,4] m)", "5.0 m")]
    [InlineData("dot ([1,2] m) ([3,4] s)", "11 m*s")]
    [InlineData(
        "cross ([1,2,3] m) ([4,5,6] s)",
        "[-3, 6, -3] m*s")]
    [InlineData("det ([1,2;3,4] m)", "-2.0 m^2")]
    [InlineData("inv ([1,0;0,2] m)", "[1, 0; 0, 0.5] m^-1")]
    [InlineData(
        "solve ([1,0;0,2] m) ([1,2] s)",
        "[1, 1] s/m")]
    public void Evaluate_LinearAlgebra_UsesMathematicalResultUnits(
        string source, string expected)
    {
        var result = new Session().Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Evaluate_LinearAlgebraUnitLaws_AreEngineIndependent(bool useFloat64)
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { UseFloat64 = useFloat64 });

        var dot = session.Evaluate("dot ([1,2] m) ([3,4] s)");
        var determinant = session.Evaluate("det ([1,2;3,4] m)");
        var solve = session.Evaluate("solve ([1,0;0,2] m) ([1,2] s)");

        Assert.Equal("11 m*s", dot.Output);
        Assert.Equal("-2.0 m^2", determinant.Output);
        Assert.Equal("[1, 1] s/m", solve.Output);
    }

    [Theory]
    [InlineData("[2 m] .^ 0.5")]
    [InlineData("[2 m] .^ 2 s")]
    [InlineData("([2,3;4,5] m) .^ 0.5")]
    public void Evaluate_UnitCollectionPower_InvalidExponent_IsUnitMismatch(
        string source)
    {
        var result = new Session().Evaluate(source);

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.UnitMismatch, result.Error.Kind);
    }

    [Theory]
    [InlineData("transpose ([1,2;3,4] m)", "[1, 3; 2, 4] m")]
    [InlineData("flatten ([1,2;3,4] m)", "[1, 2, 3, 4] m")]
    [InlineData("([1,2;3,4] m)[1,0]", "3 m")]
    [InlineData("map (_ * 2) ([1,2;3,4] m)", "[2, 4; 6, 8] m")]
    [InlineData("zip ([1,2] m) ([3,4] m)", "[1, 3; 2, 4] m")]
    [InlineData(
        "zip ([1,2] m) ([3,4] s)",
        "[1 m, 3 s; 2 m, 4 s]")]
    [InlineData(
        "zipWith (x y -> x + y) ([1,2] m) ([100,200] cm)",
        "[2, 4] m")]
    [InlineData(
        "reduce (x y -> x + y) (0 m) ([1,2] m)",
        "3 m")]
    [InlineData(
        "[1 m,200 cm;3 m,400 cm]",
        "[1, 2; 3, 4] m")]
    public void Evaluate_StructuralCollectionOperations_DoNotDropUnits(
        string source, string expected)
    {
        var result = new Session().Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }
}
