using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;

namespace Calc.Core.Tests;

public sealed class PipelineTests
{
    private static SessionResult Eval(string source, bool float64 = false)
    {
        var session = new Session();
        if (float64)
        {
            session.ApplySettings(session.Settings with { UseFloat64 = true });
        }

        return session.Evaluate(source);
    }

    [Fact]
    public void Lexer_PipeForward_ProducesPipeForwardToken()
    {
        var tokens = new Lexer("x |> f").Tokenize();
        Assert.Equal(4, tokens.Count);
        Assert.Equal(TokenKind.Identifier, tokens[0].Kind);
        Assert.Equal(TokenKind.PipeForward, tokens[1].Kind);
        Assert.Equal("|>", tokens[1].Lexeme);
        Assert.Equal(TokenKind.Identifier, tokens[2].Kind);
        Assert.Equal(TokenKind.Eof, tokens[3].Kind);
    }

    [Fact]
    public void Lexer_PipeForward_DoesNotConflictWithPipePipe()
    {
        var tokens = new Lexer("a || b |> f").Tokenize();
        Assert.Equal(TokenKind.PipePipe, tokens[1].Kind);
        Assert.Equal(TokenKind.PipeForward, tokens[3].Kind);
    }

    [Fact]
    public void InputCompleteness_TrailingPipeForward_ContinuesExpression()
    {
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("xs |>"));
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("[1, 2, 3] |>\n"));
    }

    [Fact]
    public void Parser_Pipeline_IsLeftAssociative()
    {
        var tokens = new Lexer("a |> f |> g").Tokenize();
        var program = new Parser(tokens).ParseProgram();
        var outer = Assert.IsType<PipelineExpr>(program.Statements[0]);
        var inner = Assert.IsType<PipelineExpr>(outer.Left);
        Assert.Equal("a", Assert.IsType<Identifier>(inner.Left).Name);
        Assert.Equal("f", Assert.IsType<Identifier>(inner.Right).Name);
        Assert.Equal("g", Assert.IsType<Identifier>(outer.Right).Name);
    }

    [Fact]
    public void Parser_Pipeline_BindsTighterThanConversion()
    {
        var tokens = new Lexer("-1500 m |> abs => km").Tokenize();
        var program = new Parser(tokens).ParseProgram();
        var conv = Assert.IsType<UnitConversion>(program.Statements[0]);
        Assert.IsType<PipelineExpr>(conv.Value);
        Assert.Equal("km", conv.TargetUnit.DisplayName);
    }

    [Fact]
    public void Parser_Pipeline_BindsTighterThanConditionalBranches()
    {
        var tokens = new Lexer("if true then 9 |> sqrt else 16 |> sqrt").Tokenize();
        var program = new Parser(tokens).ParseProgram();
        var ifExpr = Assert.IsType<IfExpr>(program.Statements[0]);
        Assert.IsType<PipelineExpr>(ifExpr.Then);
        Assert.IsType<PipelineExpr>(ifExpr.Else);
    }

    [Theory]
    [InlineData("16 |> sqrt", "4")]
    [InlineData("1 + 2 |> (x -> x * 10)", "30")]
    [InlineData("5 |> (_ * 3)", "15")]
    [InlineData("[-2, -1, 0, 1, 2, 3] |> filter (_ > 0) |> map (_^2) |> mean", "4.66666666667")]
    [InlineData("[1, 2, 3, 4] |> reduce (a b -> a + b) 0", "10")]
    [InlineData("[10, 20, 30] |> zipWith (a b -> a + b) [1, 2, 3]", "[11, 22, 33]")]
    [InlineData("[3, 1, 2] |> sortBy (_ * -1)", "[3, 2, 1]")]
    [InlineData("[10, 20, 30, 40] |> take 2", "[10, 20]")]
    [InlineData("let sub a b = a - b; 3 |> sub 10", "7")]
    [InlineData("let inc x = x + 1; let dbl x = x * 2; 4 |> inc |> dbl", "10")]
    [InlineData("-1500 m |> abs => km", "1.5 km")]
    [InlineData("if true then 9 |> sqrt else 16 |> sqrt", "3")]
    [InlineData("if false then 9 |> sqrt else 16 |> sqrt", "4")]
    public void Evaluate_Pipeline_ProducesExpectedResult(string source, string expected)
    {
        var res = Eval(source);
        Assert.Null(res.Error);
        Assert.Equal(expected, res.Output);
    }

    [Theory]
    [InlineData("16 |> sqrt", "4")]
    [InlineData("[-2, -1, 0, 1, 2] |> filter (_ > 0) |> map (_^2) |> mean", "2.5")]
    [InlineData("-1500 m |> abs => km", "1.5 km")]
    public void Evaluate_Pipeline_Float64Mode_ProducesExpectedResult(string source, string expected)
    {
        var res = Eval(source, float64: true);
        Assert.Null(res.Error);
        Assert.Equal(expected, res.Output);
    }

    [Fact]
    public void Evaluate_Pipeline_IntoNonFunction_RaisesTypeError()
    {
        var res = Eval("5 |> 3");
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.Type, res.Error.Kind);
    }

    [Fact]
    public void Evaluate_Pipeline_ArityMismatch_RaisesArityError()
    {
        var res = Eval("let add a b = a + b; 5 |> add");
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.Arity, res.Error.Kind);
    }

    [Fact]
    public void Parse_Pipeline_MissingRightHandSide_RaisesParseError()
    {
        var res = Eval("5 |>");
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.Parse, res.Error.Kind);
    }
}
