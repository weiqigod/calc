using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Lexing;
using Calc.Core.Parsing;

namespace Calc.Core.Tests;

public class ParserTests
{
    [Fact]
    public void Parse_Addition_LeftLeaning()
    {
        var bin = Assert.IsType<BinaryOp>(Parse("2 + 3"));

        Assert.Equal(BinaryOperator.Add, bin.Op);
        AssertInteger(2, bin.Left);
        AssertInteger(3, bin.Right);
    }

    [Fact]
    public void Parse_PrecedenceMulOverAdd()
    {
        // "2 + 3 * 4" => 2 Add (3 Mul 4)
        var bin = Assert.IsType<BinaryOp>(Parse("2 + 3 * 4"));

        Assert.Equal(BinaryOperator.Add, bin.Op);
        AssertInteger(2, bin.Left);

        var right = Assert.IsType<BinaryOp>(bin.Right);
        Assert.Equal(BinaryOperator.Mul, right.Op);
        AssertInteger(3, right.Left);
        AssertInteger(4, right.Right);
    }

    [Fact]
    public void Parse_Parens_OverridePrecedence()
    {
        // "(2 + 3) * 4" => (2 Add 3) Mul 4
        var bin = Assert.IsType<BinaryOp>(Parse("(2 + 3) * 4"));

        Assert.Equal(BinaryOperator.Mul, bin.Op);
        AssertInteger(4, bin.Right);

        var left = Assert.IsType<BinaryOp>(bin.Left);
        Assert.Equal(BinaryOperator.Add, left.Op);
        AssertInteger(2, left.Left);
        AssertInteger(3, left.Right);
    }

    [Fact]
    public void Parse_SubtractionLeftAssociative()
    {
        // "10 - 2 - 3" => (10 Sub 2) Sub 3
        var bin = Assert.IsType<BinaryOp>(Parse("10 - 2 - 3"));

        Assert.Equal(BinaryOperator.Sub, bin.Op);
        AssertInteger(3, bin.Right);

        var left = Assert.IsType<BinaryOp>(bin.Left);
        Assert.Equal(BinaryOperator.Sub, left.Op);
        AssertInteger(10, left.Left);
        AssertInteger(2, left.Right);
    }

    [Fact]
    public void Parse_DivisionLeftAssociative()
    {
        // "20 / 5 / 2" => (20 Div 5) Div 2
        var bin = Assert.IsType<BinaryOp>(Parse("20 / 5 / 2"));

        Assert.Equal(BinaryOperator.Div, bin.Op);
        AssertInteger(2, bin.Right);

        var left = Assert.IsType<BinaryOp>(bin.Left);
        Assert.Equal(BinaryOperator.Div, left.Op);
        AssertInteger(20, left.Left);
        AssertInteger(5, left.Right);
    }

    [Fact]
    public void Parse_BinaryOp_CapturesOperatorSpan()
    {
        // The operator span anchors operator-level errors (e.g. division by zero);
        // it must be the operator's column, not the start of the expression.
        var bin = Assert.IsType<BinaryOp>(Parse("5 / 0"));

        Assert.Equal(3, bin.OperatorSpan.Column); // the '/' at col 3
    }

    [Fact]
    public void Parse_UnterminatedExpression_ThrowsParse()
    {
        var error = Assert.Throws<CalcError>(() => Parse("2 +"));

        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Equal(4, error.Span.Column); // end-of-input, just past the '+'
    }

    [Fact]
    public void Parse_UnbalancedParen_ThrowsParse()
    {
        var error = Assert.Throws<CalcError>(() => Parse("(2 + 3"));

        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void Parse_TrailingTokens_ThrowsParse()
    {
        var error = Assert.Throws<CalcError>(() => Parse("2 3"));

        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    private static Expr Parse(string source)
    {
        var tokens = new Lexer(source).Tokenize();
        return new Parser(tokens).ParseProgram();
    }

    private static void AssertInteger(decimal expected, Expr expr)
    {
        var literal = Assert.IsType<NumberLiteral>(expr);
        Assert.True(literal.IsInteger);
        Assert.Equal(expected, literal.Value);
    }
}
