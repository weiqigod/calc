using System.Collections.Immutable;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

/// <summary>
/// Unit tests for <see cref="JsonValueFormatter"/>: value-to-JSON string mapping
/// (spec §10 JSON Output). Each test evaluates a calc expression and asserts the
/// compact JSON representation of the resulting value's magnitude (no outer unit key).
/// </summary>
public class JsonValueFormatterTests
{
    [Theory]
    [InlineData("[1, 2, 3]", "[1,2,3]")]
    [InlineData("[]", "[]")]
    [InlineData("[42]", "[42]")]
    [InlineData("[1,2; 3,4]", "[[1,2],[3,4]]")]
    [InlineData("[1.5, 2.5]", "[1.5,2.5]")]
    [InlineData("5 / 2", "2.5")]
    [InlineData("42", "42")]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    [InlineData("3+4i", "{\"re\":3,\"im\":4}")]
    [InlineData("[60, 85, 120] km/h", "[60,85,120]")]
    [InlineData("[1,2; 3,4] m", "[[1,2],[3,4]]")]
    // Step 1: regression guard — unit-bearing complex value shape is unaffected by unit (behavior 2)
    [InlineData("(3+4i) Ohm", "{\"re\":3,\"im\":4}")]
    public void FormatValue_MatchesSpec(string expr, string expectedJson)
        => Assert.Equal(expectedJson, JsonValueFormatter.FormatValue(EvaluateLast(expr)));

    [Theory]
    [InlineData("[60, 85, 120] km/h", "km/h")]
    [InlineData("[1,2; 3,4] m", "m")]
    [InlineData("[1, 2, 3]", null)]
    [InlineData("42", null)]
    [InlineData("5 m", "m")]
    // Step 1: regression guard — unit-bearing complex emits the unit as a sibling key (behavior 2)
    [InlineData("(3+4i) Ohm", "Ohm")]
    public void UnitOf_ReturnsSharedUnitOrNull(string expr, string? expected)
        => Assert.Equal(expected, JsonValueFormatter.UnitOf(EvaluateLast(expr)));

    [Fact]
    public void FormatValue_NaN_EmitsQuotedNaN()
        => Assert.Equal("\"NaN\"", JsonValueFormatter.FormatValue(new NaNValue()));

    // Step 1: regression guard — NaN element inside a vector serialises as quoted "NaN" (behavior 6)
    [Fact]
    public void FormatValue_NaNInVector_SerialisesQuotedNaN()
        => Assert.Equal("[\"NaN\",5]", JsonValueFormatter.FormatValue(
            new VectorValue(System.Collections.Immutable.ImmutableArray.Create<CalcValue>(new NaNValue(), new IntegerValue(5)))));

    [Fact]
    public void FormatValue_StringValue_EmitsJsonString()
        => Assert.Equal("\"hello world\"", JsonValueFormatter.FormatValue(new StringValue("hello world")));

    [Fact]
    public void FormatValue_StringWithSpecialChars_EscapesCorrectly()
        => Assert.Equal("\"say \\\"hi\\\"\"", JsonValueFormatter.FormatValue(new StringValue("say \"hi\"")));

    [Fact]
    public void FormatValue_FunctionValue_Throws()
    {
        var body = new Calc.Core.Ast.FunctionBody(
            ImmutableArray<Calc.Core.Ast.Expr>.Empty,
            new Calc.Core.Ast.Identifier("x"));
        var fv = new FunctionValue("f", ["x"], body, Evaluation.Environment.Empty);
        Assert.Throws<InvalidOperationException>(() => JsonValueFormatter.FormatValue(fv));
    }

    // Helper: evaluates a calc expression and returns the last result value.
    private static CalcValue EvaluateLast(string source)
    {
        var units = new UnitRegistry();
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens, units).ParseProgram();
        var values = new Evaluator(units).EvaluateProgram(program);
        return values[^1];
    }
}
