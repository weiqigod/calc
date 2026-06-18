using Calc.Core;
using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

/// <summary>
/// Unit tests for <see cref="JsonOutputFormatter"/> via <see cref="Interpreter.TryRunJson"/>.
/// Locks the spec §10 JSON envelope structure (results/precision/angle/errors arrays).
/// </summary>
public class JsonOutputFormatterTests
{
    [Theory]
    [InlineData("[1, 2, 3]",
        "{\"results\":[{\"expr\":\"[1, 2, 3]\",\"value\":[1,2,3]}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
    [InlineData("[60, 85, 120] km/h",
        "{\"results\":[{\"expr\":\"[60, 85, 120] km/h\",\"value\":[60,85,120],\"unit\":\"km/h\"}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
    [InlineData("[1,2; 3,4]",
        "{\"results\":[{\"expr\":\"[1,2; 3,4]\",\"value\":[[1,2],[3,4]]}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
    [InlineData("[1,2; 3,4] m",
        "{\"results\":[{\"expr\":\"[1,2; 3,4] m\",\"value\":[[1,2],[3,4]],\"unit\":\"m\"}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
    [InlineData("[]",
        "{\"results\":[{\"expr\":\"[]\",\"value\":[]}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
    public void Format_EnvelopeMatchesSpec(string source, string expected)
        => Assert.Equal(expected, JsonOutputFormatter.Format(Interpreter.TryRunJson(source)));

    [Fact]
    public void Format_Error_PopulatesErrorsArray()
    {
        var json = JsonOutputFormatter.Format(Interpreter.TryRunJson("1 +"));
        Assert.Contains("\"errors\":[{", json);
        Assert.Contains("\"results\":[]", json);
    }

    [Fact]
    public void Format_LetSilentByDefault_EmittedWithShowExpr()
    {
        Assert.DoesNotContain("\"name\"", JsonOutputFormatter.Format(Interpreter.TryRunJson("let x = 5")));
        var shown = JsonOutputFormatter.Format(Interpreter.TryRunJson("let x = 5", showExpr: true));
        Assert.Contains("\"name\":\"x\"", shown);
    }

    [Fact]
    public void Format_MultipleStatements_EmitsResultPerBareExpr()
    {
        var json = JsonOutputFormatter.Format(Interpreter.TryRunJson("1 + 1; 2 + 2"));
        Assert.Contains("\"value\":2", json);
        Assert.Contains("\"value\":4", json);
    }

    [Fact]
    public void Format_EmptySource_EmitsEmptyResults()
    {
        var json = JsonOutputFormatter.Format(Interpreter.TryRunJson(""));
        Assert.Contains("\"results\":[]", json);
        Assert.Contains("\"errors\":[]", json);
    }

    [Theory]
    [InlineData("(3+4i) Ohm", "(3+4i) Ohm")]
    [InlineData("(5) m", "(5) m")]
    [InlineData("(2 + 3)", "(2 + 3)")]
    public void Format_ParenthesizedExpr_RoundTripsCorrectly(string source, string expectedExpr)
    {
        // SourceSlice must recover the leading '(' that the parser's grouped-expression
        // node drops (ParseAtom returns the inner node, so its Span starts after '(').
        var json = JsonOutputFormatter.Format(Interpreter.TryRunJson(source));
        Assert.Contains($"\"expr\":\"{expectedExpr}\"", json);
    }

    [Fact]
    public void Format_ShowExpr_FunctionDef_SkipsBinding()
    {
        // A function definition under --show-expr must not crash with
        // InvalidOperationException from JsonValueFormatter's FunctionValue guard.
        // The binding is skipped (FunctionValue is not JSON-serialisable per spec §10),
        // so results is empty and errors is empty — exit is clean.
        var result = Interpreter.TryRunJson("let f x = x + 1", showExpr: true);
        var json = JsonOutputFormatter.Format(result);
        Assert.Null(result.Error);
        Assert.Contains("\"results\":[]", json);
        Assert.Contains("\"errors\":[]", json);
    }

    [Fact]
    public void Format_ShowExpr_FunctionDefThenCall_EmitsOnlyCallResult()
    {
        // Function binding is skipped, bare call result is still emitted.
        var json = JsonOutputFormatter.Format(Interpreter.TryRunJson("let f x = x + 1; f 4", showExpr: true));
        Assert.Contains("\"value\":5", json);
        Assert.DoesNotContain("\"name\":\"f\"", json);
    }
}
