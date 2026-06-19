using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

/// <summary>
/// Unit tests for <see cref="Session.EvaluateContinue"/> and
/// <see cref="Session.EvaluateJsonContinue"/>: continue-on-error batch evaluation.
/// </summary>
public class SessionContinueTests
{
    [Fact] // observable shape: results before+after the error survive
    public void EvaluateContinue_StatementBeforeAndAfterError_CollectsBothOutputsAndError()
    {
        var r = new Session().EvaluateContinue("1 + 1\nundefined_name\n3 + 3\n");
        Assert.Contains("2", r.Outputs);
        Assert.Contains("6", r.Outputs);
        Assert.Single(r.Errors);
        Assert.Equal(ErrorKind.Undefined, r.Errors[0].Kind);
    }

    [Fact]
    public void EvaluateContinue_NoErrors_OutputsInSourceOrder_EmptyErrors()
    {
        var r = new Session().EvaluateContinue("1+1\n2+2\n3+3");
        Assert.Equal(new[] { "2", "4", "6" }, r.Outputs);
        Assert.Empty(r.Errors);
    }

    [Fact]
    public void EvaluateContinue_MultipleErrors_CollectsAllInOrder()
    {
        var r = new Session().EvaluateContinue("undef1\n2+2\nundef2");
        Assert.Contains("4", r.Outputs);
        Assert.Equal(2, r.Errors.Length);
        Assert.All(r.Errors, e => Assert.Equal(ErrorKind.Undefined, e.Kind));
    }

    [Fact]
    public void EvaluateContinue_ParseErrorMidScript_IsolatedToChunk()
    {
        var r = new Session().EvaluateContinue("1+1\n)bad\n3+3");
        Assert.Contains("2", r.Outputs);
        Assert.Contains("6", r.Outputs);
        Assert.Single(r.Errors);
        Assert.Equal(ErrorKind.Parse, r.Errors[0].Kind);
    }

    [Fact]
    public void EvaluateContinue_BindingPersistsAcrossChunksAfterError()
    {
        var r = new Session().EvaluateContinue("let x = 5\nundefined_name\nx + 1");
        Assert.Contains("6", r.Outputs);
        Assert.Single(r.Errors);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n  ")]
    public void EvaluateContinue_BlankSource_NoOutputsNoErrors(string source)
    {
        var r = new Session().EvaluateContinue(source);
        Assert.Empty(r.Outputs);
        Assert.Empty(r.Errors);
    }

    [Fact]
    public void EvaluateJsonContinue_CollectsResultsAndErrors()
    {
        var jr = new Session().EvaluateJsonContinue("1+1\nundefined_name\n3+3");
        Assert.Equal(2, jr.SafeResults.Length);
        Assert.Single(jr.SafeErrors);
    }

    [Fact]
    public void EvaluateJsonContinue_NoErrors_MatchesShape()
    {
        var jr = new Session().EvaluateJsonContinue("1+1\n2+2");
        Assert.Equal(2, jr.SafeResults.Length);
        Assert.Empty(jr.SafeErrors);
    }

    [Fact]
    public void EvaluateJsonContinue_ShowExpr_BindingsEmitted()
    {
        var jr = new Session().EvaluateJsonContinue("let x = 5\nundef\nx+1", showExpr: true);
        Assert.Contains(jr.SafeResults, i => i.Name == "x");
        Assert.Single(jr.SafeErrors);
    }

    [Fact]
    public void EvaluateJsonContinue_AfterSetAngleDegrees_ReflectsAngleInResult()
    {
        var s = new Session();
        s.SetAngleMode(AngleMode.Degrees);
        var jr = s.EvaluateJsonContinue("sin(90)");
        Assert.Equal("deg", jr.Angle);
        Assert.Single(jr.SafeResults);
    }
}
