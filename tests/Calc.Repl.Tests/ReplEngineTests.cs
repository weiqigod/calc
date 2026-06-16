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
        var code = new ReplEngine(new StringReader(input), output, error, history).Run();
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
        Assert.Contains(ReplEngine.Prompt, output);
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
        Assert.Contains("1\n", output);
    }
}
