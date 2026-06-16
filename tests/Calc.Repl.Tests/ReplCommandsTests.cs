using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Repl.Tests;

public class ReplCommandsTests
{
    [Theory]
    [InlineData(":vars")]
    [InlineData("  :vars  ")]
    [InlineData(":quit")]
    public void IsCommand_DetectsColonPrefix(string line) =>
        Assert.True(ReplCommands.IsCommand(line));

    [Theory]
    [InlineData("2 + 2")]
    [InlineData("let x = 1")]
    public void IsCommand_RejectsNonColonLines(string line) =>
        Assert.False(ReplCommands.IsCommand(line));

    [Fact]
    public void Dispatch_Quit_SignalsExit()
    {
        var outcome = ReplCommands.Dispatch(":quit", new Session());
        Assert.True(outcome.Exit);
    }

    [Fact]
    public void Dispatch_Help_ListsCommands()
    {
        var outcome = ReplCommands.Dispatch(":help", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains(":vars", outcome.Output);
        Assert.Contains(":undo", outcome.Output);
        Assert.Contains(":clear", outcome.Output);
        Assert.Contains(":quit", outcome.Output);
        // P1-026: new script commands must appear in :help
        Assert.Contains(":load", outcome.Output);
        Assert.Contains(":reload", outcome.Output);
        Assert.Contains(":watch", outcome.Output);
        Assert.Contains(":unwatch", outcome.Output);
        Assert.Contains(":reset", outcome.Output);
    }

    [Fact]
    public void Dispatch_Vars_WithTrailingSpaces_StillWorks()
    {
        // Argument-splitting must not break existing no-arg commands.
        var s = new Session();
        s.Evaluate("let x = 1");
        var outcome = ReplCommands.Dispatch(":vars   ", s);
        Assert.Contains("x = 1", outcome.Output);
    }

    [Fact]
    public void Dispatch_Vars_RendersValueAndFunctionArity()
    {
        var s = new Session();
        s.Evaluate("let g = 5");
        s.Evaluate("let h x = x + 1");
        var outcome = ReplCommands.Dispatch(":vars", s);
        Assert.Contains("g = 5", outcome.Output);
        Assert.Contains("h = function (1 param)", outcome.Output);
    }

    [Fact]
    public void Dispatch_Vars_EmptySession_ShowsNotice()
    {
        var outcome = ReplCommands.Dispatch(":vars", new Session());
        Assert.Contains("(no bindings)", outcome.Output);
    }

    [Fact]
    public void Dispatch_Clear_RemovesBindings()
    {
        var s = new Session();
        s.Evaluate("let x = 1");
        var outcome = ReplCommands.Dispatch(":clear", s);
        Assert.False(outcome.Exit);
        Assert.Equal(ErrorKind.Undefined, s.Evaluate("x").Error!.Kind);
    }

    [Fact]
    public void Dispatch_Undo_RestoresShadowedValue()
    {
        var s = new Session();
        s.Evaluate("let x = 1");
        s.Evaluate("let x = 2");
        var outcome = ReplCommands.Dispatch(":undo", s);
        Assert.False(outcome.Exit);
        Assert.Equal("1", s.Evaluate("x").Output);
    }

    [Fact]
    public void Dispatch_Undo_NothingToUndo_FailsWithoutExit()
    {
        var outcome = ReplCommands.Dispatch(":undo", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("nothing to undo", outcome.Error);
    }

    [Fact]
    public void Dispatch_UnknownCommand_FailsAndContinues()
    {
        var outcome = ReplCommands.Dispatch(":bogus", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("unknown-command", outcome.Error);
        Assert.Empty(outcome.Output);
    }
}
