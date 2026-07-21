using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

/// <summary>P3-026: built-in names in higher-order callable positions.</summary>
public sealed class HigherOrderBuiltinCallableTests
{
    [Theory]
    [InlineData("map sqrt [1,4,9]", "[1, 2, 3]")]
    [InlineData("sortBy abs [-3,1,-2]", "[1, -2, -3]")]
    [InlineData("reduce max 0 [1,5,3]", "5")]
    [InlineData("zipWith hypot [3,5] [4,12]", "[5, 13]")]
    [InlineData("filter any [[true,false],[false,false]]", "[[true, false]]")]
    [InlineData("map abs ([-1,2] m)", "[1, 2] m")]
    public void Evaluate_BuiltinName_IsAcceptedAsHigherOrderCallable(
        string source, string expected)
    {
        var result = new Session().Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Fact]
    public void Evaluate_Float64BuiltinCallable_UsesActiveNumericEngine()
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with
        {
            UseFloat64 = true,
            Precision = 17,
        });

        var result = session.Evaluate("map sqrt [1e300]");

        Assert.Null(result.Error);
        Assert.Equal("[1e150]", result.Output);
    }

    [Theory]
    [InlineData("map hypot [1,2]")]
    [InlineData("reduce sqrt 0 [1,2]")]
    public void Evaluate_BuiltinCallableWithWrongArity_IsArityError(string source)
    {
        var result = new Session().Evaluate(source);

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Arity, result.Error.Kind);
        Assert.Contains("requires", result.Error.Message);
    }

    [Fact]
    public void Evaluate_UserFunctionShadowingBuiltin_Wins()
    {
        var result = new Session().Evaluate(
            "let sqrt x = x + 10\nmap sqrt [1,2]");

        Assert.Null(result.Error);
        Assert.Equal("[11, 12]", result.Output);
    }

    [Fact]
    public void Evaluate_NonFunctionShadowingBuiltin_DoesNotFallBackToBuiltin()
    {
        var result = new Session().Evaluate(
            "let sqrt = 5\nmap sqrt [1,4]");

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Type, result.Error.Kind);
    }
}
