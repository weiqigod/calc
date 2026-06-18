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
    public void Run_OversizedLiteral_PrintsScientificNotation()
    {
        // P1-016: spec §10 `auto` switches to scientific for magnitudes > 12.
        // 99999999999999999999999999 ≈ 1e26 (magnitude 26) → scientific "1e26".
        Assert.Equal(
            "1e26",
            Interpreter.Run("99999999999999999999999999"));
    }

    [Theory]
    [InlineData("1 + 1; 2 + 2; 3 + 3", "2\n4\n6")]
    [InlineData("2+2;", "4")]              // trailing separator tolerated
    [InlineData(";;2+2;;", "4")]           // redundant separators
    [InlineData("2+2\n3+3", "4\n6")]       // newline separator
    [InlineData("5 # comment", "5")]       // trailing comment stripped
    public void Run_MultiStatement_JoinsResultsWithNewlines(string source, string expected)
    {
        Assert.Equal(expected, Interpreter.Run(source));
    }

    [Theory]
    [InlineData("# just a comment")]
    [InlineData("  # leading-space comment")]
    public void Run_CommentOnly_ReturnsEmptyString(string source)
    {
        Assert.Equal(string.Empty, Interpreter.Run(source));
    }

    [Theory]
    [InlineData("2 + 3; ans * 10", "5\n50")]
    [InlineData("2+2; 3+3; ans", "4\n6\n6")]
    public void Run_Ans_TracksLastBareResult(string source, string expected)
    {
        Assert.Equal(expected, Interpreter.Run(source));
    }

    [Fact]
    public void TryRun_AnsBeforeAnyExpression_CapturesUndefined()
    {
        var result = Interpreter.TryRun("ans");
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Undefined, result.Error.Kind);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public void TryRun_LetRebindingAns_CapturesReservedWord()
    {
        var result = Interpreter.TryRun("let ans = 5");
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.ReservedWord, result.Error.Kind);
        Assert.Equal(string.Empty, result.Output);
    }

    // P1-021: warning channel for built-in shadowing

    [Fact]
    public void TryRun_ShadowBuiltin_ReturnsWarningExitClean()
    {
        var result = Interpreter.TryRun("let sin x = x + 1; sin 2");
        Assert.Null(result.Error);
        Assert.Equal("3", result.Output);
        var warning = Assert.Single(result.SafeWarnings);
        Assert.Equal("shadow", warning.Kind);
        Assert.Contains("sin", warning.Message);
    }

    [Fact]
    public void TryRun_NoShadow_HasNoWarnings()
    {
        var result = Interpreter.TryRun("let f x = x + 1; f 2");
        Assert.Empty(result.SafeWarnings);
    }

    // --- P4-011: CancellationToken threading ---

    [Fact]
    public void TryRun_WithCanceledToken_ReturnsTimeoutError()
    {
        using var cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();
        var result = Interpreter.TryRun("[1..1000000]", cancellation: cts.Token);
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Timeout, result.Error!.Kind);
    }

    [Fact]
    public void TryRun_FastExpression_WithToken_Succeeds()
    {
        using var cts = new System.Threading.CancellationTokenSource();
        var result = Interpreter.TryRun("2 + 2", cancellation: cts.Token);
        Assert.Null(result.Error);
        Assert.Equal("4", result.Output);
    }
}
