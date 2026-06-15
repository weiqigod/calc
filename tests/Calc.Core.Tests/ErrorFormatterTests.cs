using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Core.Tests;

public class ErrorFormatterTests
{
    [Theory]
    [InlineData(ErrorKind.Parse, "parse")]
    [InlineData(ErrorKind.DivisionByZero, "division-by-zero")]
    [InlineData(ErrorKind.UnitMismatch, "unit-mismatch")]
    [InlineData(ErrorKind.Undefined, "undefined")]
    [InlineData(ErrorKind.ReservedWord, "reserved-word")]
    [InlineData(ErrorKind.Type, "type")]
    [InlineData(ErrorKind.Domain, "domain")]
    [InlineData(ErrorKind.Overflow, "overflow")]
    [InlineData(ErrorKind.Arity, "arity")]
    public void KindToken_MapsToKebab(ErrorKind kind, string token)
    {
        Assert.Equal(token, ErrorFormatter.KindToken(kind));
    }

    [Fact]
    public void KindToken_Undefined_RendersAsSingleWord()
    {
        Assert.Equal("undefined", ErrorFormatter.KindToken(ErrorKind.Undefined));
    }

    [Fact]
    public void Format_SingleLine_RendersErrorBracketKindAtCol()
    {
        var error = new CalcError(ErrorKind.Parse, new SourceSpan(1, 4, 0), "unexpected end of input");

        Assert.Equal("Error[parse] at col 4: unexpected end of input", ErrorFormatter.Format(error));
    }

    [Fact]
    public void Format_FileLine_IncludesLineNumber()
    {
        var error = new CalcError(ErrorKind.Parse, new SourceSpan(12, 8, 1), "unexpected token '+'");

        Assert.Equal("Error[parse] at line 12, col 8: unexpected token '+'", ErrorFormatter.Format(error));
    }

    [Fact]
    public void Format_WithHint_RendersHintOnSecondLine()
    {
        var error = new CalcError(
            ErrorKind.DivisionByZero,
            new SourceSpan(1, 3, 1),
            "division by zero",
            hint: "check that the divisor is non-zero");

        Assert.Equal(
            "Error[division-by-zero] at col 3: division by zero"
                + Environment.NewLine
                + "  hint: check that the divisor is non-zero",
            ErrorFormatter.Format(error));
    }
}
