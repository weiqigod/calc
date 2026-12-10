using System.Xml.Linq;
using Calc.Core.Evaluation;
using Calc.Repl;
using Calc.TestSupport;

namespace Calc.Repl.Tests;

/// <summary>
/// Unit tests for the <c>:plot-save</c> REPL command and <c>saveSvg</c> inside <see cref="ReplEngine"/>.
/// </summary>
public sealed class PlotSaveCommandTests
{
    [Fact]
    public void PlotSave_AfterPlotExpression_WritesValidSvgFile()
    {
        var fs = new InMemoryFiles();
        var session = new Session();
        var eval = session.Evaluate("plot (x -> sin x) 0 tau");
        Assert.Null(eval.Error);

        var outcome = ReplCommands.Dispatch(":plot-save /tmp/wave.svg", session, fileSystem: fs);

        Assert.Equal(string.Empty, outcome.Error);
        Assert.Contains("wave.svg", outcome.Output);
        Assert.True(fs.Exists("/tmp/wave.svg"));
        var doc = XDocument.Parse(fs.ReadAllText("/tmp/wave.svg"));
        Assert.Equal("svg", doc.Root?.Name.LocalName);
    }

    [Fact]
    public void PlotSave_WithoutPriorPlot_ReturnsClearError()
    {
        var fs = new InMemoryFiles();
        var session = new Session();

        var outcome = ReplCommands.Dispatch(":plot-save /tmp/none.svg", session, fileSystem: fs);

        Assert.NotEmpty(outcome.Error);
        Assert.Contains("no plot", outcome.Error);
        Assert.False(fs.Exists("/tmp/none.svg"));
    }

    [Fact]
    public void PlotSave_MissingPath_ReturnsUsageError()
    {
        var fs = new InMemoryFiles();
        var session = new Session();

        var outcome = ReplCommands.Dispatch(":plot-save", session, fileSystem: fs);

        Assert.Contains("Error[usage]", outcome.Error);
    }

    [Fact]
    public void ReplEngine_WiresSvgWriterAndHandlesPlotSaveCommand()
    {
        var fs = new InMemoryFiles();
        var input = new StringReader(
            "plotXY [0, 1, 2] [0, 1, 4]\n" +
            ":plot-save /mem/a.svg\n" +
            "saveSvg \"/mem/b.svg\" (hist [1, 2, 2, 3] 3)\n" +
            ":quit\n");
        var output = new StringWriter();
        var error = new StringWriter();
        var engine = new ReplEngine(
            input, output, error, new NullHistory(), CalcSettings.Default,
            interactive: false, fileSystem: fs);

        var exit = engine.Run();

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, error.ToString());
        Assert.True(fs.Exists("/mem/a.svg"));
        Assert.True(fs.Exists("/mem/b.svg"));
        XDocument.Parse(fs.ReadAllText("/mem/a.svg"));
        XDocument.Parse(fs.ReadAllText("/mem/b.svg"));
    }

    [Fact]
    public void Completer_CompletesPlotSaveCommand()
    {
        var fs = new InMemoryFiles();
        var completer = new Completer(new Session(), fs);

        var result = completer.Complete(":plot", 5);
        Assert.Contains(":plot-save", result.Candidates);
    }

    private sealed class NullHistory : IHistorySink
    {
        public IReadOnlyList<string> Load() => [];
        public void Append(string entry) { }
    }
}
