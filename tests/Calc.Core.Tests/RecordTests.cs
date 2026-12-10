using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;

namespace Calc.Core.Tests;

public sealed class RecordTests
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
    public void Lexer_BracesColonDot_ProduceExpectedTokens()
    {
        var tokens = new Lexer("{ a: r.b }").Tokenize();
        Assert.Equal(TokenKind.LBrace, tokens[0].Kind);
        Assert.Equal(TokenKind.Identifier, tokens[1].Kind);
        Assert.Equal(TokenKind.Colon, tokens[2].Kind);
        Assert.Equal(TokenKind.Identifier, tokens[3].Kind);
        Assert.Equal(TokenKind.Dot, tokens[4].Kind);
        Assert.Equal(TokenKind.Identifier, tokens[5].Kind);
        Assert.Equal(TokenKind.RBrace, tokens[6].Kind);
        Assert.Equal(TokenKind.Eof, tokens[7].Kind);
    }

    [Fact]
    public void Lexer_MultilineRecord_SuppressesNewlineAndIndentation()
    {
        var source = "let r = {\n    a: 1,\n    b: 2\n}\nr.a";
        var res = Eval(source);
        Assert.Null(res.Error);
        Assert.Equal("1", res.Output);
    }

    [Fact]
    public void InputCompleteness_UnclosedBraceOrTrailingDot_ContinuesExpression()
    {
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("{ a: 1"));
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("r."));
    }

    [Fact]
    public void Parser_FieldAccess_BindsTighterThanApplication()
    {
        var program = new Parser(new Lexer("sin r.x").Tokenize()).ParseProgram();
        var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
        Assert.Equal("sin", Assert.IsType<Identifier>(app.Callee).Name);
        var fa = Assert.IsType<FieldAccess>(app.Argument);
        Assert.Equal("r", Assert.IsType<Identifier>(fa.Target).Name);
        Assert.Equal("x", fa.FieldName);
    }

    [Fact]
    public void Parser_FieldAccess_MultiArgCallsParseEachFieldAsArgument()
    {
        var program = new Parser(new Lexer("f res.a res.b").Tokenize()).ParseProgram();
        var outer = Assert.IsType<FunctionApplication>(program.Statements[0]);
        var inner = Assert.IsType<FunctionApplication>(outer.Callee);
        Assert.Equal("a", Assert.IsType<FieldAccess>(inner.Argument).FieldName);
        Assert.Equal("b", Assert.IsType<FieldAccess>(outer.Argument).FieldName);
    }

    [Fact]
    public void Parser_DuplicateRecordKey_RaisesParseError()
    {
        var res = Eval("{ a: 1, a: 2 }");
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.Parse, res.Error.Kind);
    }

    [Fact]
    public void Parser_BareDot_RaisesParseError()
    {
        var res = Eval(".");
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.Parse, res.Error.Kind);
    }

    [Theory]
    [InlineData("{}", "{}")]
    [InlineData("{ a: 1, b: 2 }", "{ a: 1, b: 2 }")]
    [InlineData("{ a: 1, b: 2, }", "{ a: 1, b: 2 }")]
    [InlineData("{ m: 10 kg, s: 2 s, c: 3, h: 4, g: 5 }.m", "10 kg")]
    [InlineData("let r = { a: 1, b: 2 }; r.a + r.b", "3")]
    [InlineData("let r = { inner: { x: 42 } }; r.inner.x", "42")]
    [InlineData("let r = { q: [1, 2; 3, 4] }; r.q[0, 1]", "2")]
    [InlineData("let v = [{ x: 10 }, { x: 20 }]; v[1].x", "20")]
    [InlineData("let mk a b = { sum: a + b, prod: a * b }; (mk 3 4).prod", "12")]
    [InlineData("let r = { x: 9 }; sqrt r.x", "3")]
    [InlineData("let r = { a: 3, b: 4 }; hypot r.a r.b", "5")]
    [InlineData("keys { a: 1, b: 2, c: 3 }", "[a, b, c]")]
    [InlineData("keys {}", "[]")]
    [InlineData("let f r = r.a + r.b; f({ a: 10, b: 20 })", "30")]
    [InlineData("map (_.x) [{ x: 1 }, { x: 2 }, { x: 3 }]", "[1, 2, 3]")]
    [InlineData("{ a: 1, b: 2 } == { a: 1, b: 2 }", "true")]
    [InlineData("{ a: 1, b: 2 } == { b: 2, a: 1 }", "true")]
    [InlineData("{ a: 1 m } == { a: 100 cm }", "true")]
    [InlineData("{ a: 1 } != { a: 2 }", "true")]
    [InlineData("{ a: 1 } == { a: 1, b: 2 }", "false")]
    [InlineData("{ a: 1 } |> keys", "[a]")]
    public void Evaluate_RecordsAndFieldAccess_ProduceExpectedOutput(string source, string expected)
    {
        var res = Eval(source);
        Assert.Null(res.Error);
        Assert.Equal(expected, res.Output);
    }

    [Fact]
    public void TypeOf_Record_ReturnsRecord()
    {
        var session = new Session();
        var typeRes = session.TypeOf("{ a: 1, b: 2 }");
        Assert.Null(typeRes.Error);
        Assert.Equal("record", typeRes.Name);
    }

    [Fact]
    public void JsonValueFormatter_Record_SerializesAsJsonObject()
    {
        var json = JsonOutputFormatter.Format(Interpreter.TryRunJson("{ a: 1, b: 2 }"));
        Assert.Contains("\"value\":{\"a\":1,\"b\":2}", json);

        var withUnit = JsonOutputFormatter.Format(Interpreter.TryRunJson("{ d: 5 m, label: \"ok\" }"));
        Assert.Contains("\"value\":{\"d\":5,\"label\":\"ok\"}", withUnit);
    }

    [Fact]
    public void Evaluate_MissingField_RaisesUndefinedWithDidYouMean()
    {
        var res = Eval("let r = { alpha: 1, beta: 2 }; r.alpa");
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.Undefined, res.Error.Kind);
        Assert.Equal("alpha", res.Error.Suggestion);
        Assert.Contains("did you mean 'alpha'?", res.Error.Message);
    }

    [Theory]
    [InlineData("let x = 5; x.a")]
    [InlineData("\"hi\".a")]
    [InlineData("[1, 2].a")]
    [InlineData("{ a: 1 } m")]
    [InlineData("{ a: 1 } + { a: 2 }")]
    [InlineData("-{ a: 1 }")]
    [InlineData("!{ a: 1 }")]
    [InlineData("{ a: 1 } < { a: 2 }")]
    [InlineData("{ a: 1 } == 1")]
    [InlineData("keys 5")]
    public void Evaluate_InvalidRecordOperations_RaiseTypeError(string source)
    {
        var res = Eval(source);
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.Type, res.Error.Kind);
    }
}
