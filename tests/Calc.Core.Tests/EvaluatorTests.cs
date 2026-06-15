using System.Globalization;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;

namespace Calc.Core.Tests;

public class EvaluatorTests
{
    [Theory]
    [InlineData("2 + 3", 5L)]
    [InlineData("2 + 3 * 4", 14L)]
    [InlineData("(2 + 3) * 4", 20L)]
    [InlineData("10 - 2 - 3", 5L)]
    public void Eval_IntegerArithmetic_ReturnsIntegerValue(string src, long expected)
    {
        var value = Assert.IsType<IntegerValue>(Evaluate(src));

        Assert.Equal(expected, value.Value);
    }

    [Theory]
    [InlineData("5 / 2", "2.5")]
    [InlineData("20 / 5 / 2", "2")]
    public void Eval_Division_ReturnsScalarValue(string src, string expectedDecimal)
    {
        var value = Assert.IsType<ScalarValue>(Evaluate(src));

        Assert.Equal(decimal.Parse(expectedDecimal, CultureInfo.InvariantCulture), value.Value);
    }

    [Fact]
    public void Eval_IntegerOverflow_PromotesToScalar()
    {
        var value = Assert.IsType<ScalarValue>(Evaluate($"{long.MaxValue} + 1"));

        Assert.Equal((decimal)long.MaxValue + 1m, value.Value);
    }

    [Theory]
    [InlineData("5 / 0")]
    [InlineData("0 / 0")]
    [InlineData("5 / (3 - 3)")]
    public void Eval_DivisionByZero_ThrowsCalcError(string src)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(src));

        Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
    }

    [Fact]
    public void Eval_DivisionByZero_AnchorsAtOperatorWithHint()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("5 / 0"));

        Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
        Assert.Equal(3, error.Span.Column); // the '/' operator, per spec (col 3, not col 1)
        Assert.Equal("check that the divisor is non-zero", error.Hint);
    }

    [Fact]
    public void Eval_OversizedLiteral_ReturnsScalarValue()
    {
        // Too big for long, fits decimal: a typed big number behaves like a
        // computed one (which already promotes to a scalar on overflow).
        var value = Assert.IsType<ScalarValue>(Evaluate("99999999999999999999999999"));

        Assert.Equal(99999999999999999999999999m, value.Value);
    }

    private static CalcValue Evaluate(string source)
    {
        var tokens = new Lexer(source).Tokenize();
        Expr ast = new Parser(tokens).ParseProgram();
        return new Evaluator().Evaluate(ast);
    }
}
