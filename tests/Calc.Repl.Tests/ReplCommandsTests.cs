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
    public void Dispatch_Info_KnownBuiltin_PrintsSignatureArityAndDescription()
    {
        // §9 golden (behavior #1) — verifies full line format including signature segment
        var outcome = ReplCommands.Dispatch(":info atan2", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("atan2 : built-in function, signature: atan2(y, x), arity: 2", outcome.Output);
        Assert.Contains("arctangent", outcome.Output);     // description
    }

    [Fact]   // behavior #2
    public void Dispatch_Info_Round_ShowsOptionalArgSignature()
    {
        var outcome = ReplCommands.Dispatch(":info round", new Session());
        Assert.Contains("signature: round(x[, places])", outcome.Output);
    }

    [Fact]   // behavior #6
    public void Dispatch_Info_Sin_NotesAngleMode()
    {
        var outcome = ReplCommands.Dispatch(":info sin", new Session());
        Assert.Contains("--angle", outcome.Output);
    }

    [Fact]
    public void Dispatch_Info_Sqrt_PrintsArityOne()
    {
        var outcome = ReplCommands.Dispatch(":info sqrt", new Session());
        Assert.Contains("arity: 1", outcome.Output);
    }

    [Fact]   // behavior #3 (close match)
    public void Dispatch_Info_UnknownName_WithCloseMatch_PrintsDidYouMean()
    {
        var outcome = ReplCommands.Dispatch(":info sqt", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("not a built-in", outcome.Output);
        Assert.Contains("did you mean 'sqrt'?", outcome.Output);
    }

    [Fact]   // behavior #3 (no close match)
    public void Dispatch_Info_UnknownName_NoCloseMatch_NoSuggestion()
    {
        var outcome = ReplCommands.Dispatch(":info zzzzzzz", new Session());
        Assert.Contains("not a built-in", outcome.Output);
        Assert.DoesNotContain("did you mean", outcome.Output);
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
        Assert.Contains("signature", outcome.Output);   // behavior #5: :help advertises signatures
    }

    // P2-012: :units REPL command

    [Fact]
    public void Dispatch_Units_ListsBuiltinCategories()
    {
        var outcome = ReplCommands.Dispatch(":units", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("length", outcome.Output);
        Assert.Contains("Ohm", outcome.Output);      // electrical category member
        Assert.Contains("amount", outcome.Output);   // P2-016
        Assert.Contains("mol", outcome.Output);      // P2-016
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

    // --- P5-005: :angle / :base / :precision commands ---

    [Theory]
    [InlineData(":angle deg", AngleMode.Degrees)]
    [InlineData(":angle grad", AngleMode.Gradians)]
    [InlineData(":angle rad", AngleMode.Radians)]
    public void Dispatch_AngleValid_UpdatesSetting(string line, AngleMode expected)
    {
        var s = new Session();
        var o = ReplCommands.Dispatch(line, s);
        Assert.False(o.Exit);
        Assert.Equal(string.Empty, o.Error);
        Assert.Equal(expected, s.Settings.AngleMode);
    }

    [Theory]
    [InlineData(":angle bogus")]
    [InlineData(":base 7")]
    [InlineData(":precision 0")]
    [InlineData(":precision -1")]
    [InlineData(":base abc")]
    public void Dispatch_InvalidArg_UsageErrorAndUnchanged(string line)
    {
        var s = new Session();
        var before = s.Settings;
        var o = ReplCommands.Dispatch(line, s);
        Assert.NotEqual(string.Empty, o.Error);
        Assert.Equal(before, s.Settings); // setting is unchanged
    }

    [Fact]
    public void Dispatch_Base16_ThenFormatsHex()
    {
        var s = new Session();
        ReplCommands.Dispatch(":base 16", s);
        Assert.Equal("0xff", s.Evaluate("255").Output);
    }

    [Theory]
    [InlineData(":base 2", 2)]
    [InlineData(":base 8", 8)]
    [InlineData(":base 10", 10)]
    [InlineData(":base 16", 16)]
    public void Dispatch_BaseValid_UpdatesSetting(string line, int expectedBase)
    {
        var s = new Session();
        var o = ReplCommands.Dispatch(line, s);
        Assert.Equal(string.Empty, o.Error);
        Assert.Equal(expectedBase, s.Settings.IntegerBase);
    }

    [Fact]
    public void Dispatch_Precision4_UpdatesSetting()
    {
        var s = new Session();
        var o = ReplCommands.Dispatch(":precision 4", s);
        Assert.Equal(string.Empty, o.Error);
        Assert.Equal(4, s.Settings.Precision);
    }

    [Fact]
    public void Dispatch_Help_ListsSettingsCommands()
    {
        var o = ReplCommands.Dispatch(":help", new Session());
        Assert.Contains(":precision", o.Output);
        Assert.Contains(":angle", o.Output);
        Assert.Contains(":base", o.Output);
    }

    // --- P5-004: CommandNames static list ---

    [Fact]
    public void CommandNames_ContainsAllDispatchedCommands()
    {
        // Every ":xxx" literal the dispatcher recognises must appear in CommandNames.
        foreach (var cmd in new[] { ":quit", ":help", ":vars", ":units", ":clear", ":undo",
            ":type", ":info", ":precision", ":angle", ":base", ":load", ":reload",
            ":watch", ":unwatch", ":reset", ":complex", ":strict" })
            Assert.Contains(cmd, ReplCommands.CommandNames);
    }

    // --- P5-004: :help mentions Tab completion ---

    [Fact]
    public void Help_MentionsTabCompletion()
    {
        var outcome = ReplCommands.Dispatch(":help", new Session());
        Assert.Contains("Tab", outcome.Output, StringComparison.OrdinalIgnoreCase);
    }

    // --- P5-007: :complex / :strict REPL commands ---

    [Theory]
    [InlineData(":complex on", true)]
    [InlineData(":complex off", false)]
    public void Dispatch_Complex_UpdatesSetting(string line, bool expected)
    {
        var s = new Session();
        var o = ReplCommands.Dispatch(line, s);
        Assert.Equal(string.Empty, o.Error);
        Assert.Equal(expected, s.Settings.Complex);
    }

    [Fact]
    public void Dispatch_ComplexInvalidArg_UsageError()
    {
        var s = new Session();
        var o = ReplCommands.Dispatch(":complex maybe", s);
        Assert.NotEqual(string.Empty, o.Error);
        // Setting unchanged: Complex default is true.
        Assert.True(s.Settings.Complex);
    }

    [Theory]
    [InlineData(":strict on", true)]
    [InlineData(":strict off", false)]
    public void Dispatch_Strict_UpdatesSetting(string line, bool expected)
    {
        var s = new Session();
        var o = ReplCommands.Dispatch(line, s);
        Assert.Equal(string.Empty, o.Error);
        Assert.Equal(expected, s.Settings.Strict);
    }

    [Fact]
    public void Dispatch_StrictThenSqrtNegative_RaisesDomain()
    {
        var s = new Session();
        ReplCommands.Dispatch(":strict on", s);
        var r = s.Evaluate("sqrt(-1)");
        Assert.NotNull(r.Error);
        Assert.Equal(Calc.Core.Errors.ErrorKind.Domain, r.Error!.Kind);
    }

    [Fact]
    public void Dispatch_ComplexOffThenSqrtNegative_RaisesDomain()
    {
        var s = new Session();
        ReplCommands.Dispatch(":complex off", s);
        var r = s.Evaluate("sqrt(-1)");
        Assert.NotNull(r.Error);
        Assert.Equal(Calc.Core.Errors.ErrorKind.Domain, r.Error!.Kind);
    }

    [Fact]
    public void CommandNames_ContainsComplexAndStrict()
    {
        Assert.Contains(":complex", ReplCommands.CommandNames);
        Assert.Contains(":strict", ReplCommands.CommandNames);
    }

    [Theory]
    [InlineData("deriv", "deriv(f, x)")]
    [InlineData("integrate", "integrate(f, a, b)")]
    [InlineData("ode", "ode(f, t0, y0, t1)")]
    [InlineData("trapz", "trapz(xs, ys)")]
    public void Dispatch_Info_Phase7CalculusAndOdeFunctions_ShowsSignature(string name, string expectedSig)
    {
        var outcome = ReplCommands.Dispatch($":info {name}", new Session());
        Assert.Equal(string.Empty, outcome.Error);
        Assert.Contains(expectedSig, outcome.Output);
    }
}
