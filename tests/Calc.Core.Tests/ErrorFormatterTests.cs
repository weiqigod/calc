using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Core.Tests;

public class ErrorFormatterTests
{
    [Theory]
    [InlineData(ErrorKind.Parse, "parse")]
    [InlineData(ErrorKind.DivisionByZero, "division-by-zero")]
    [InlineData(ErrorKind.UnitMismatch, "unit-mismatch")]
    public void KindToken_MapsToKebab(ErrorKind kind, string token)
    {
        Assert.Equal(token, ErrorFormatter.KindToken(kind));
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
}
