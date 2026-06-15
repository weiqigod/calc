using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

public class SessionTests
{
    [Fact]
    public void Evaluate_AnsPersistsAcrossLines_ReturnsUpdatedResult()
    {
        var session = new Session();
        Assert.Equal("5", session.Evaluate("2 + 3").Output);
        Assert.Equal("50", session.Evaluate("ans * 10").Output);
    }

    [Fact]
    public void Evaluate_LetBindingPersistsAcrossLines_ResolvesLater()
    {
        var session = new Session();
        var bind = session.Evaluate("let x = 5");
        Assert.Equal(string.Empty, bind.Output);   // bindings are silent
        Assert.Null(bind.Error);
        Assert.Equal("25", session.Evaluate("x ^ 2").Output);
    }

    [Fact]
    public void Evaluate_BindingOnlyLine_ProducesNoOutput()
    {
        var session = new Session();
        var result = session.Evaluate("let y = 7");
        Assert.Equal(string.Empty, result.Output);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("# just a comment")]
    public void Evaluate_BlankOrCommentLine_ProducesNoOutputNoError(string line)
    {
        var result = new Session().Evaluate(line);
        Assert.Equal(string.Empty, result.Output);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Evaluate_DivisionByZero_ReturnsErrorAndLeavesSessionUsable()
    {
        var session = new Session();
        var failed = session.Evaluate("1 / 0");
        Assert.NotNull(failed.Error);
        Assert.Equal(ErrorKind.DivisionByZero, failed.Error!.Kind);
        // session still works after an error
        Assert.Equal("3", session.Evaluate("1 + 2").Output);
    }

    [Fact]
    public void Evaluate_ErrorDoesNotCorruptAns_PriorAnsStillResolves()
    {
        var session = new Session();
        session.Evaluate("10");                 // ans = 10
        session.Evaluate("1 / 0");              // error: env must not advance
        Assert.Equal("10", session.Evaluate("ans").Output);
    }

    [Fact]
    public void Evaluate_UndefinedAnsBeforeAnyExpression_ReturnsUndefinedError()
    {
        var result = new Session().Evaluate("ans");
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Undefined, result.Error!.Kind);
    }
}
