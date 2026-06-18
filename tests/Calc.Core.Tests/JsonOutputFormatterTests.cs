using System.Collections.Immutable;
using Calc.Core;
using Calc.Core.Errors;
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
    // Step 1: regression guard — unit-bearing complex emits value + sibling unit key (behavior 2)
    [InlineData("(3+4i) Ohm",
        "{\"results\":[{\"expr\":\"(3+4i) Ohm\",\"value\":{\"re\":3,\"im\":4},\"unit\":\"Ohm\"}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}")]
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

    // ── Step 4: high-precision dual-emission tests (RED until Step 5) ────────

    [Fact]
    public void Format_HighPrecisionScalar_EmitsReprBeforeValue()
    {
        var json = JsonOutputFormatter.Format(Interpreter.TryRunJson("1.234567890123456789"));
        // spec §10: lossless "repr" precedes the machine "value"
        Assert.Contains("\"repr\":\"1.234567890123456789\",\"value\":1.2345678901234567", json);
    }

    [Fact]
    public void Format_RepresentableScalar_EmitsNoRepr()
    {
        var json = JsonOutputFormatter.Format(Interpreter.TryRunJson("5 / 2"));
        Assert.DoesNotContain("\"repr\"", json);
        Assert.Contains("\"value\":2.5", json);
    }

    // ── Step 1: multi-error SafeErrors tests (RED first) ────────────────────

    [Fact]
    public void Format_MultipleErrors_EmitsEveryErrorObject()
    {
        var err1 = new CalcError(ErrorKind.Undefined, default, "undefined name 'a'");
        var err2 = new CalcError(ErrorKind.DivisionByZero, default, "division by zero");
        var result = new JsonRunResult(
            ImmutableArray<JsonResultItem>.Empty, null, 12, "rad",
            default, ImmutableArray.Create(err1, err2));
        var json = JsonOutputFormatter.Format(result);
        Assert.Contains("\"kind\":\"undefined\"", json);
        Assert.Contains("\"kind\":\"division-by-zero\"", json);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(json, "\"kind\":").Count);
    }

    [Fact]
    public void Format_SingleErrorField_StillEmitsOneObject()
    {
        var err = new CalcError(ErrorKind.Undefined, default, "undefined name 'x'");
        var result = new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, err, 12, "rad");
        var json = JsonOutputFormatter.Format(result);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"kind\":"));
    }

    [Fact]
    public void Format_NoErrors_StaysByteIdentical()
    {
        var result = new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, null, 12, "rad");
        var json = JsonOutputFormatter.Format(result);
        Assert.EndsWith("\"angle\":\"rad\",\"errors\":[]}", json);
    }
}
