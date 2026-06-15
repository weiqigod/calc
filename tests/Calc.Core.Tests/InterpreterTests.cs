using Calc.Core;
using Calc.Core.Errors;

namespace Calc.Core.Tests;

public class InterpreterTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Run_Empty_ReturnsEmptyString(string source)
    {
        Assert.Equal(string.Empty, Interpreter.Run(source));
    }

    [Theory]
    [InlineData("2 + 3 * 4", "14")]
    [InlineData("(2 + 3) * 4", "20")]
    [InlineData("10 - 2 - 3", "5")]
    [InlineData("5 / 2", "2.5")]
    [InlineData("20 / 5 / 2", "2.0")]
    public void Run_Expression_ProducesFormattedOutput(string source, string expected)
    {
        Assert.Equal(expected, Interpreter.Run(source));
    }

    [Fact]
    public void TryRun_Valid_ReturnsOutputAndNoError()
    {
        var result = Interpreter.TryRun("2 + 3");

        Assert.Null(result.Error);
        Assert.Equal("5", result.Output);
    }

    [Fact]
    public void TryRun_ParseError_CapturesErrorAndEmptyOutput()
    {
        var result = Interpreter.TryRun("2 +");

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Parse, result.Error.Kind);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public void TryRun_DivisionByZero_CapturesError()
    {
        var result = Interpreter.TryRun("5 / 0");

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.DivisionByZero, result.Error.Kind);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public void Run_OversizedLiteral_RoundTripsToSameDigits()
    {
        Assert.Equal(
            "99999999999999999999999999",
            Interpreter.Run("99999999999999999999999999"));
    }
}
