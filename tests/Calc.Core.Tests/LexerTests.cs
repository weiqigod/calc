using Calc.Core.Errors;
using Calc.Core.Lexing;

namespace Calc.Core.Tests;

public class LexerTests
{
    [Fact]
    public void Tokenize_SingleInteger_ProducesIntegerThenEof()
    {
        var tokens = new Lexer("42").Tokenize();

        Assert.Equal(2, tokens.Count);
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal("42", tokens[0].Lexeme);
        Assert.Equal(1, tokens[0].Span.Column);
        Assert.Equal(2, tokens[0].Span.Length);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    [Theory]
    [InlineData("+", TokenKind.Plus)]
    [InlineData("-", TokenKind.Minus)]
    [InlineData("*", TokenKind.Star)]
    [InlineData("/", TokenKind.Slash)]
    [InlineData("(", TokenKind.LParen)]
    [InlineData(")", TokenKind.RParen)]
    public void Tokenize_Operator_ProducesExpectedKind(string src, TokenKind kind)
    {
        var tokens = new Lexer(src).Tokenize();

        Assert.Equal(kind, tokens[0].Kind);
        Assert.Equal(src, tokens[0].Lexeme);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    [Fact]
    public void Tokenize_Expression_SkipsWhitespaceAndTracksColumns()
    {
        var tokens = new Lexer("2 + 3").Tokenize();

        Assert.Equal(4, tokens.Count); // 2, +, 3, Eof
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(1, tokens[0].Span.Column);
        Assert.Equal(TokenKind.Plus, tokens[1].Kind);
        Assert.Equal(3, tokens[1].Span.Column);
        Assert.Equal(TokenKind.Integer, tokens[2].Kind);
        Assert.Equal(5, tokens[2].Span.Column);
    }

    [Fact]
    public void Tokenize_PreParsesIntegerValue()
    {
        var tokens = new Lexer("42").Tokenize();

        var value = Assert.IsType<long>(tokens[0].Value);
        Assert.Equal(42L, value);
    }

    [Fact]
    public void Tokenize_UnexpectedChar_ThrowsCalcErrorParse()
    {
        var error = Assert.Throws<CalcError>(() => new Lexer("2 @ 3").Tokenize());

        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Equal(3, error.Span.Column); // the '@'
    }
}
