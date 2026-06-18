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
        // P3-012: collection ops must appear in :help
        Assert.Contains("take", outcome.Output);
        Assert.Contains("reverse", outcome.Output);
        // P3-013: new collection ops must appear in :help
        Assert.Contains("sort", outcome.Output);
        Assert.Contains("unique", outcome.Output);
        Assert.Contains("zip", outcome.Output);
        Assert.Contains("flatten", outcome.Output);
        Assert.Contains("contains", outcome.Output);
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

    // --- P1-025: :type and :info commands ---

    [Fact]
    public void Dispatch_Type_BoundVariable_ReportsType()
    {
        var s = new Session();
        s.Evaluate("let x = 5");
        var outcome = ReplCommands.Dispatch(":type x", s);
        Assert.False(outcome.Exit);
        Assert.Contains("x :", outcome.Output);
        Assert.Contains("integer", outcome.Output);   // 5 → IntegerValue
    }

    [Theory]
    [InlineData(":type 3 < 5", "boolean")]
    [InlineData(":type \"hi\"", "string")]
    public void Dispatch_Type_Expression_ReportsType(string line, string expectedType)
    {
        var outcome = ReplCommands.Dispatch(line, new Session());
        Assert.Contains(expectedType, outcome.Output);
    }

    [Fact]
    public void Dispatch_Type_UndefinedName_PrintsErrorAndContinues()
    {
        var outcome = ReplCommands.Dispatch(":type undefinedName", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("Error[undefined]", outcome.Error);
        Assert.Empty(outcome.Output);
    }

    [Fact]
    public void Dispatch_Info_KnownBuiltin_PrintsArityAndDescription()
    {
        var outcome = ReplCommands.Dispatch(":info atan2", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("atan2 : built-in function, arity: 2", outcome.Output);
        Assert.Contains("arctangent", outcome.Output);   // from the description
    }

    [Fact]
    public void Dispatch_Info_Sqrt_PrintsArityOne()
    {
        var outcome = ReplCommands.Dispatch(":info sqrt", new Session());
        Assert.Contains("arity: 1", outcome.Output);
    }

    [Fact]
    public void Dispatch_Info_UnknownName_PrintsNotBuiltinAndContinues()
    {
        var outcome = ReplCommands.Dispatch(":info notafunction", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("not a built-in", outcome.Output);
    }

    [Fact]
    public void Dispatch_Type_NoArg_ReturnsUsageError()
    {
        var outcome = ReplCommands.Dispatch(":type", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("Error[usage]", outcome.Error);
        Assert.Empty(outcome.Output);
    }

    [Fact]
    public void Dispatch_Info_NoArg_ReturnsUsageError()
    {
        var outcome = ReplCommands.Dispatch(":info", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("Error[usage]", outcome.Error);
        Assert.Empty(outcome.Output);
    }

    [Fact]
    public void Dispatch_Help_ListsTypeAndInfo()
    {
        var outcome = ReplCommands.Dispatch(":help", new Session());
        Assert.Contains(":type", outcome.Output);
        Assert.Contains(":info", outcome.Output);
    }

    // P2-012: :units REPL command

    [Fact]
    public void Dispatch_Units_ListsBuiltinCategories()
    {
        var outcome = ReplCommands.Dispatch(":units", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("length", outcome.Output);
        Assert.Contains("Ohm", outcome.Output);   // electrical category member
    }

    [Fact]
    public void Dispatch_Units_ListsUserDefinedAfterBuiltins()
    {
        var s = new Session();
        s.Evaluate("unit foo = 2 m");
        var outcome = ReplCommands.Dispatch(":units", s);
        Assert.False(outcome.Exit);
        Assert.Contains("user-defined", outcome.Output);
        Assert.Contains("foo", outcome.Output);
    }

    [Fact]
    public void Dispatch_Help_ListsUnitsCommand()
    {
        var outcome = ReplCommands.Dispatch(":help", new Session());
        Assert.Contains(":units", outcome.Output);
    }
}
