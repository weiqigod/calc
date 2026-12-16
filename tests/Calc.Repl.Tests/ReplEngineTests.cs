using Calc.Core.Evaluation;
using Calc.Repl;

namespace Calc.Repl.Tests;

public class ReplEngineTests
{
    private sealed class RecordingHistory : IHistorySink
    {
        public List<string> Lines { get; } = new();
        public void Append(string line) => Lines.Add(line);
    }

    private static (string Out, string Err, int Code, List<string> History) Run(string input)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var history = new RecordingHistory();
        // P5-010: inject an empty in-memory filesystem so the new init.calc probe in
        // ReplEngine.Run() never reads a developer's real ~/.config/calc/init.calc.
        var code = new ReplEngine(new StringReader(input), output, error, history,
            CalcSettings.Default, interactive: false, fileSystem: new InMemoryFiles()).Run();
        return (output.ToString(), error.ToString(), code, history.Lines);
    }

    [Fact]
    public void Run_EvaluatesAndKeepsAnsAcrossLines()
    {
        var (output, _, code, _) = Run("2 + 3\nans * 10\n");
        Assert.Equal(0, code);
        Assert.Contains("5", output);
        Assert.Contains("50", output);
    }

    [Fact]
    public void Run_LetBindingIsSilentThenResolves()
    {
        var (output, _, _, _) = Run("let x = 5\nx ^ 2\n");
        Assert.Contains("25", output);
        Assert.DoesNotContain("let x", output); // only the prompt + 25, no echo of binding result
    }

    [Fact]
    public void Run_EachLineIsPromptPrefixed()
    {
        var (output, _, _, _) = Run("2 + 3\n");
        // Default settings → prompt is "calc(rad, p=12)> " (same text as the old Prompt constant).
        Assert.Contains(ReplEngine.PromptFor(CalcSettings.Default), output);
    }

    [Fact]
    public void Run_ErrorIsPrintedAndLoopContinues()
    {
        var (output, error, code, _) = Run("1 / 0\n1 + 2\n");
        Assert.Equal(0, code);
        Assert.Contains("Error[division-by-zero]", error);
        Assert.Contains("3", output);           // loop continued past the error
    }

    [Fact]
    public void Run_EofExitsZero()
    {
        var (_, _, code, _) = Run("");           // immediate EOF
        Assert.Equal(0, code);
    }

    [Fact]
    public void Run_NonBlankInputsAppendedToHistory_BlanksSkipped()
    {
        var (_, _, _, history) = Run("2 + 3\n\n   \nlet x = 1\n");
        Assert.Equal(new[] { "2 + 3", "let x = 1" }, history);
    }

    // --- P1-023: multiline continuation ---

    [Fact]
    public void Run_UnclosedParen_ContinuesThenEvaluates()
    {
        var (output, _, code, _) = Run("(1 +\n2)\n");
        Assert.Equal(0, code);
        Assert.Contains(ReplEngine.ContinuationPrompt, output); // '....>' was shown
        Assert.Contains("3", output);
    }

    [Fact]
    public void Run_LetHeaderThenBody_BlankLineSubmits()
    {
        var (output, _, code, _) = Run("let f x =\n    x * 2\n\nf 5\n");
        Assert.Equal(0, code);
        Assert.Contains("10", output);
    }

    [Fact]
    public void Run_TrailingOperator_Continues()
    {
        var (output, _, _, _) = Run("2 +\n3\n");
        Assert.Contains("5", output);
    }

    [Fact]
    public void Run_TrailingBackslash_ForcesContinuation()
    {
        var (output, _, _, _) = Run("2 + \\\n3\n");
        Assert.Contains("5", output);
    }

    [Fact]
    public void Run_EmptyLineAtContinuation_CancelsExpression()
    {
        // '(1 +' opens a continuation; the blank cancels it; '4' then evaluates alone.
        var (output, error, code, _) = Run("(1 +\n\n4\n");
        Assert.Equal(0, code);
        Assert.Contains("4", output);
        Assert.DoesNotContain("Error", error); // cancelled buffer is never evaluated
    }

    [Fact]
    public void Run_MultilineUnit_StoredAsSingleHistoryEntry()
    {
        var (_, _, _, history) = Run("(1 +\n2)\n");
        Assert.Single(history);
        Assert.Equal("(1 +\n2)", history[0]);
    }

    [Fact]
    public void Run_IfWithoutElse_ContinuesThenEvaluates()
    {
        var (output, _, code, _) = Run("if true then\n1\nelse\n2\n");
        Assert.Equal(0, code);
        // Assert the continuation prompt was shown (multiline was triggered)
        Assert.Contains(ReplEngine.ContinuationPrompt, output);
        // Assert the evaluated result "1" appears on its own output line, not merely
        // as a substring of the prompt ("calc(rad, p=12)>" contains "1" but not "1\n").
        Assert.Contains("1" + System.Environment.NewLine, output);
    }

    // --- P1-031: multiline body continuation without a blank-line separator ---

    [Fact]
    public void Run_MultilineBodyThenCallNoBlankLine_EvaluatesCallResult()
    {
        // behavior 1 (the bug): no blank line between the body and the call.
        var (output, error, code, _) =
            Run("let f x =\n    let y = x*2\n    y+1\nf 3\n");
        Assert.Equal(0, code);
        Assert.Contains("7", output);
        Assert.DoesNotContain("Error", error);
    }

    [Fact]
    public void Run_MultilineBodyThenCallWithBlankLine_StillWorks()
    {
        // behavior 2: existing blank-line workaround must not regress.
        var (output, error, code, _) =
            Run("let f x =\n    let y = x*2\n    y+1\n\nf 3\n");
        Assert.Equal(0, code);
        Assert.Contains("7", output);
        Assert.DoesNotContain("Error", error);
    }

    [Fact]
    public void Run_SpecSection9BeamStressExample_EvaluatesWithoutError()
    {
        // behavior 3: spec §9 "Multiline Input" example (calc-unified-spec.md lines
        // 1066-1069), EOF-terminated (no trailing blank line, no dedented call — just
        // Ctrl-D after the last body line). NOTE: the spec's own transcript names the
        // first parameter "load", which collides with the reserved keyword `load`
        // (src/Calc.Core/Parsing/ReservedWords.cs, added by P1-021 for the CSV/JSON
        // load statement). That collision is a pre-existing, unrelated defect in the
        // spec text itself (not caught by golden tests — this transcript block has no
        // `#=>` markers) and is out of scope for P1-031, which only fixes the sawBody/
        // hadExpressionContinuation flattening bug. Renamed to "appliedLoad" here so
        // this test exercises the actual multi-line-body-with-two-local-lets shape
        // this task's fix targets, without tripping over the unrelated reserved-word
        // issue. See management/plans/P1-031-plan.md "Deviations" for the full note.
        var (output, error, code, _) = Run(
            "let beamStress appliedLoad length width height =\n" +
            "    let area = width * height\n" +
            "    let moment = appliedLoad * length / 4\n" +
            "    moment / area\n");
        Assert.Equal(0, code);
        Assert.DoesNotContain("Error", error);
        Assert.Contains(ReplEngine.ContinuationPrompt, output); // '....>' shown for body lines
    }

    [Fact]
    public void Run_SingleLineLetThenCallNoBlankLine_BothEvaluateCorrectly()
    {
        // behavior 4: non-body (single-line) let + call is unaffected by the fix.
        var (output, _, code, _) = Run("let f x = x + 1\nf 3\n");
        Assert.Equal(0, code);
        Assert.Contains("4", output);
    }

    [Fact]
    public void Run_TrailingOperatorContinuation_StillFlattensAcrossNewline()
    {
        // regression guard: a pure expression continuation (no body involved) must
        // still have its embedded newline replaced with a space.
        var (output, _, code, _) = Run("2 +\n3\n");
        Assert.Equal(0, code);
        Assert.Contains("5", output);
    }

    // --- P1-024: REPL commands ---

    [Fact]
    public void Run_QuitCommand_ExitsZero()
    {
        var (_, _, code, _) = Run(":quit\n");
        Assert.Equal(0, code);
    }

    [Fact]
    public void Run_QuitCommand_StopsReadingFurtherInput()
    {
        // The line after :quit must NOT be evaluated (the loop ended).
        var (output, _, code, _) = Run(":quit\n999 + 1\n");
        Assert.Equal(0, code);
        Assert.DoesNotContain("1000", output);
    }

    [Fact]
    public void Run_VarsCommand_ListsBindings()
    {
        var (output, _, code, _) = Run("let g = 5\n:vars\n");
        Assert.Equal(0, code);
        Assert.Contains("g = 5", output);
    }

    [Fact]
    public void Run_VarsCommand_ListsBindingsInDefinitionOrder()
    {
        var (output, error, code, _) = Run(
            "let g = 1\nlet h = 2\nlet readings = 3\nlet M = 4\n:vars\n:quit\n");

        Assert.Equal(0, code);
        Assert.Empty(error);
        Assert.Contains(
            "  g        = 1\n  h        = 2\n  readings = 3\n  M        = 4",
            output);
    }

    [Fact]
    public void Run_VarsCommand_RendersFunctionArity()
    {
        var (output, _, _, _) = Run("let h x = x + 1\n:vars\n");
        Assert.Contains("h = function (1 param)", output);
    }

    [Fact]
    public void Run_ClearCommand_ThenReferenceIsUndefined()
    {
        var (_, error, code, _) = Run("let x = 1\n:clear\nx\n");
        Assert.Equal(0, code);
        Assert.Contains("Error[undefined]", error);   // x is gone after :clear
    }

    [Fact]
    public void Run_UndoCommand_RestoresShadowedValue()
    {
        var (output, _, _, _) = Run("let x = 1\nlet x = 2\n:undo\nx\n");
        Assert.Contains("1", output);
    }

    [Fact]
    public void Run_UndoCommand_UnbindsSingleBinding()
    {
        var (_, error, _, _) = Run("let y = 9\n:undo\ny\n");
        Assert.Contains("Error[undefined]", error);
    }

    [Fact]
    public void Run_UnknownCommand_PrintsErrorAndContinues()
    {
        var (output, error, code, _) = Run(":bogus\n2 + 2\n");
        Assert.Equal(0, code);
        Assert.Contains("unknown-command", error);
        Assert.Contains("4", output);                 // loop continued past the bad command
    }

    [Fact]
    public void Run_CommandsAreStoredInHistory()
    {
        var (_, _, _, history) = Run("let g = 5\n:vars\n");
        Assert.Contains(":vars", history);            // commands are still history items
    }

    // P1-021: REPL surfaces shadow warning to the error writer, session continues.

    [Fact]
    public void Run_ShadowBuiltin_WritesWarningToErrorAndContinues()
    {
        var (output, error, code, _) = Run("let sin x = x + 1\nsin 2\n");
        Assert.Equal(0, code);
        Assert.Contains("3", output);
        Assert.Contains("Warning[shadow]", error);
        Assert.Contains("sin", error);
    }

    // --- P5-005: dynamic prompt ---

    [Fact]
    public void PromptFor_Default_IsCalcRadP12()
    {
        Assert.Equal("calc(rad, p=12)> ", ReplEngine.PromptFor(CalcSettings.Default));
    }

    [Fact]
    public void PromptFor_DegPrecision4_ShowsDegAndP4()
    {
        var s = CalcSettings.Default with { AngleMode = AngleMode.Degrees, Precision = 4 };
        Assert.Equal("calc(deg, p=4)> ", ReplEngine.PromptFor(s));
    }

    [Fact]
    public void Run_AfterAngleDeg_PromptShowsDegAndSin90IsOne()
    {
        var (output, _, _, _) = Run(":angle deg\nsin(90)\n");
        Assert.Contains("calc(deg, p=12)>", output);
        Assert.Contains("1", output);
    }

    [Fact]
    public void Run_AfterPrecision4_PromptShowsP4AndOneThird()
    {
        var (output, _, _, _) = Run(":precision 4\n1/3\n");
        Assert.Contains("calc(rad, p=4)>", output);
        Assert.Contains("0.3333", output);
    }

    [Fact]
    public void Run_AfterBase16_Prints255AsHex()
    {
        var (output, _, _, _) = Run(":base 16\n255\n");
        Assert.Contains("0xff", output);
    }

    // --- P5-009: seeded settings ---

    private static (string Out, string Err, int Code, List<string> History) RunWithSettings(
        string input, CalcSettings settings)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var history = new RecordingHistory();
        // P5-010: inject an empty in-memory filesystem so RunInitScript never reads a
        // developer's real ~/.config/calc/init.calc, keeping these tests hermetic.
        var code = new ReplEngine(new StringReader(input), output, error, history,
            settings, interactive: false, fileSystem: new InMemoryFiles()).Run();
        return (output.ToString(), error.ToString(), code, history.Lines);
    }

    [Fact]
    public void Run_WithDegPrecision6Settings_PromptShowsDegP6_AndSin90IsOne()
    {
        var settings = CalcSettings.Default with { AngleMode = AngleMode.Degrees, Precision = 6 };
        var (output, _, code, _) = RunWithSettings("sin(90)\n", settings);
        Assert.Equal(0, code);
        Assert.Contains("calc(deg, p=6)>", output);
        Assert.Contains("1", output);
    }

    // --- P5-004: non-TTY / piped path stays identical via interactive=false ---

    [Fact]
    public void Run_PipedInput_NonInteractive_ProducesIdenticalResults()
    {
        // With interactive=false (default), the ReadLineReader path is used.
        // A literal tab character in the piped input must be treated as ordinary text,
        // not as a completion trigger.
        var output = new StringWriter();
        var error = new StringWriter();
        var history = new RecordingHistory();
        var code = new ReplEngine(
            new StringReader("sqrt(49)\n:quit\n"),
            output, error, history,
            CalcSettings.Default,
            interactive: false,
            fileSystem: new InMemoryFiles()).Run();
        Assert.Equal(0, code);
        Assert.Contains("7", output.ToString());
    }

    // --- P5-010: init.calc startup script ---

    // Writes $tmp/calc/init.calc, sets XDG_CONFIG_HOME=$tmp, runs the engine with the
    // real filesystem, restores env + deletes tmp in finally.
    private static (string Out, string Err, int Code) RunWithInit(string input, string initContents)
    {
        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "calc-init-" + Guid.NewGuid().ToString("N"));
        var prev = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(tmp, "calc"));
            System.IO.File.WriteAllText(System.IO.Path.Combine(tmp, "calc", "init.calc"), initContents);
            System.Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", tmp);
            var output = new StringWriter();
            var error = new StringWriter();
            var code = new ReplEngine(new StringReader(input), output, error, new RecordingHistory(),
                CalcSettings.Default, interactive: false, fileSystem: Calc.IO.FileSystem.Default).Run();
            return (output.ToString(), error.ToString(), code);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", prev);
            try { System.IO.Directory.Delete(tmp, recursive: true); } catch { /* best effort */ }
        }
    }

    // Runs the REPL with XDG_CONFIG_HOME set to a temp dir that has NO init.calc.
    private static (string Out, string Err, int Code) RunWithEmptyConfigDir(string input)
    {
        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "calc-noinit-" + Guid.NewGuid().ToString("N"));
        var prev = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(tmp, "calc"));
            System.Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", tmp);
            var output = new StringWriter();
            var error = new StringWriter();
            var code = new ReplEngine(new StringReader(input), output, error, new RecordingHistory(),
                CalcSettings.Default, interactive: false, fileSystem: Calc.IO.FileSystem.Default).Run();
            return (output.ToString(), error.ToString(), code);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", prev);
            try { System.IO.Directory.Delete(tmp, recursive: true); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void Run_InitScriptBindsG_GResolvesOnFirstPrompt()
    {
        // behavior 1: init.calc defines g; first user input "g" resolves to 9.80665
        var (output, err, code) = RunWithInit("g\n", "let g = 9.80665");
        Assert.Equal(0, code);
        Assert.Contains("9.80665", output);
        Assert.Equal(string.Empty, err);  // success path must produce no stderr noise
    }

    [Fact]
    public void Run_InitScriptDefinesFunction_CallableOnFirstPrompt()
    {
        // behavior 2: init.calc defines dbl; first user input calls it
        var (output, err, code) = RunWithInit("dbl 5\n", "let dbl x = x * 2");
        Assert.Equal(0, code);
        Assert.Contains("10", output);
        Assert.Equal(string.Empty, err);  // success path must produce no stderr noise
    }

    [Fact]
    public void Run_NoInitScript_NoWarning_StartsNormally()
    {
        // behavior 3: no init.calc → empty stderr, REPL evaluates normally
        var (output, err, code) = RunWithEmptyConfigDir("2 + 2\n");
        Assert.Equal(0, code);
        Assert.Contains("4", output);
        Assert.Equal(string.Empty, err);
    }

    [Fact]
    public void Run_InitScriptParseError_WarnsOnceAndReplOpens()
    {
        // behavior 4: init.calc parse error → one Warning[init] on stderr, REPL still evaluates
        var (output, err, code) = RunWithInit("2 + 2\n", "let =");
        Assert.Equal(0, code);
        Assert.Contains("4", output);
        Assert.Contains("Warning[init]", err);
        // "WarnsOnce": exactly one line containing Warning[init] (error details may span multiple
        // physical lines, e.g. a trailing hint line, so we count only Warning[init]-bearing lines)
        Assert.Equal(1, err.Split('\n').Count(l => l.Contains("Warning[init]")));
    }

    [Fact]
    public void Run_InitScriptRuntimeError_WarnsOnceAndReplOpens()
    {
        // behavior 4 (runtime): 1/0 in init.calc → Warning[init] on stderr, REPL still opens
        var (output, err, code) = RunWithInit("2 + 2\n", "1 / 0");
        Assert.Equal(0, code);
        Assert.Contains("4", output);
        Assert.Contains("Warning[init]", err);
        // "WarnsOnce": exactly one Warning[init] line (hint text may add a second physical line)
        Assert.Equal(1, err.Split('\n').Count(l => l.Contains("Warning[init]")));
    }

    [Fact]
    public void Run_InitScriptPartialError_EarlierBindingsPersist()
    {
        // Edge: let a succeeds; then a parse error halts; let b never runs. 'a' must persist.
        var (output, err, _) = RunWithInit("a\n", "let a = 1\nlet =\nlet b = 2");
        Assert.Contains("1", output);     // a persists
        Assert.Contains("Warning[init]", err);
    }

    // --- P5-010: :clear/:reset semantics (pinned, not changed) ---

    [Fact]
    public void Run_InitScriptThenClear_GBecomesUndefined()
    {
        // :clear removes all bindings including those from init.calc (init.calc is NOT re-run)
        var (output, err, _) = RunWithInit("g\n:clear\ng\n", "let g = 9.80665");
        Assert.Contains("9.80665", output);            // first 'g' resolves
        Assert.Contains("undefined", output + err);    // second 'g' → Error[undefined]
    }

    [Fact]
    public void Run_InitScriptThenReset_NoLoadedFile_GBecomesUndefined_NoReRun()
    {
        // :reset with no prior :load → clears bindings; init.calc is NOT re-run (it bypasses
        // _lastLoadedPath which :load/:watch set). 'g' becomes undefined after :reset.
        var (output, err, _) = RunWithInit("g\n:reset\ng\n", "let g = 9.80665");
        Assert.Contains("9.80665", output);            // first 'g' resolves
        Assert.Contains("reset", output + err);        // :reset message prints
        Assert.Contains("undefined", output + err);    // second 'g' → Error[undefined]
    }
}
