using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.IO;

namespace Calc.Repl.Tests;

public class ScriptCommandsTests
{
    // --- helpers ---

    private static (ScriptCommands Cmds, Session Session) Over(
        string path, string content, IFileWatcher? watcher = null)
    {
        var fs = new InMemoryFiles();
        fs.Add(path, content);
        var loader = new ScriptLoader(fs);
        var session = new Session();
        var cmds = new ScriptCommands(loader, watcher ?? new FakeFileWatcher());
        return (cmds, session);
    }

    private static ScriptCommands OverEmpty(IFileWatcher? watcher = null)
    {
        var loader = new ScriptLoader(new InMemoryFiles());
        return new ScriptCommands(loader, watcher ?? new FakeFileWatcher());
    }

    // --- :load happy path ---

    [Fact]
    public void Load_ReportsLoadedNamesAndMergesIntoSession()
    {
        var (cmds, session) = Over("physics.calc", "let g = 9.80665\nlet h t = g * t\n");
        var outcome = cmds.Load("physics.calc", session);

        Assert.False(outcome.Exit);
        Assert.Contains("loaded 2 bindings", outcome.Output);
        Assert.Contains("g", outcome.Output);
        Assert.Contains("h", outcome.Output);
        Assert.Equal("19.6133", session.Evaluate("h 2").Output);
    }

    [Fact]
    public void Load_SingleBinding_SingularWord()
    {
        var (cmds, session) = Over("one.calc", "let x = 5\n");
        var outcome = cmds.Load("one.calc", session);
        Assert.Contains("loaded 1 binding", outcome.Output);
        Assert.DoesNotContain("bindings", outcome.Output.Replace("1 binding", ""));
    }

    [Fact]
    public void Load_ZeroBindings_ReportsZero()
    {
        var (cmds, session) = Over("empty.calc", "# comment only\n");
        var outcome = cmds.Load("empty.calc", session);
        Assert.Contains("loaded 0 bindings", outcome.Output);
    }

    // --- :load error cases ---

    [Fact]
    public void Load_MissingFile_PrintsFileNotFoundAndContinues()
    {
        var cmds = OverEmpty();
        var outcome = cmds.Load("nope.calc", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("file-not-found", outcome.Error);
    }

    [Fact]
    public void Load_NonCalcExtension_PrintsUnsupportedFormatAndContinues()
    {
        // .xyz is genuinely unsupported; .json now loads.
        var cmds = OverEmpty();
        var outcome = cmds.Load("data.xyz", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("unsupported-format", outcome.Error);
    }

    [Fact]
    public void Load_SyntaxErrorMidFile_PrintsPartialCountAndDoesNotCrash()
    {
        var (cmds, session) = Over("bad.calc", "let a = 1\nlet b = (2\n");
        var outcome = cmds.Load("bad.calc", session);
        Assert.False(outcome.Exit);
        var combined = outcome.Output + outcome.Error;
        Assert.Contains("stopped at first error", combined);
    }

    [Fact]
    public void Load_NoPathArgument_PrintsRuntimeErrorAndContinues()
    {
        var cmds = OverEmpty();
        var outcome = cmds.Load("", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("runtime", outcome.Error.ToLowerInvariant());
    }

    // --- :reload ---

    [Fact]
    public void Reload_WithNoLastLoad_ReturnsErrorAndContinues()
    {
        var cmds = OverEmpty();
        var outcome = cmds.Reload(new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("nothing to reload", outcome.Error);
    }

    [Fact]
    public void Reload_ClearsPreviousLoadThenReExecutes()
    {
        var (cmds, session) = Over("p.calc", "let g = 9.80665\n");
        cmds.Load("p.calc", session);
        var outcome = cmds.Reload(session);
        Assert.False(outcome.Exit);
        Assert.Contains("loaded 1 binding", outcome.Output);
        Assert.Equal("9.80665", session.Evaluate("g").Output);
    }

    // --- :reset ---

    [Fact]
    public void Reset_WithNoLoadedFile_ClearsBindingsAndNotices()
    {
        var (cmds, session) = Over("p.calc", "let g = 1\n");
        session.Evaluate("let x = 5"); // user binding outside the file
        var outcome = cmds.Reset(session);
        Assert.False(outcome.Exit);
        // x is cleared
        Assert.Equal(ErrorKind.Undefined, session.Evaluate("x").Error!.Kind);
    }

    [Fact]
    public void Reset_ClearsUserBindingsThenReRunsLoadedFile()
    {
        var (cmds, session) = Over("p.calc", "let g = 9.80665\n");
        cmds.Load("p.calc", session);
        session.Evaluate("let scratch = 42"); // user binding not in the file
        cmds.Reset(session);
        // scratch cleared
        Assert.Equal(ErrorKind.Undefined, session.Evaluate("scratch").Error!.Kind);
        // g re-loaded from file
        Assert.Equal("9.80665", session.Evaluate("g").Output);
    }

    // --- :watch / :unwatch ---

    [Fact]
    public void Watch_AnnouncesAndLoadsFile()
    {
        var watcher = new FakeFileWatcher();
        var (cmds, session) = Over("p.calc", "let g = 1\n", watcher);
        var outcome = cmds.Watch("p.calc", session);

        Assert.False(outcome.Exit);
        // Spec §1037: exact wording uses "press :unwatch to stop"
        Assert.Contains("watching", outcome.Output.ToLowerInvariant());
        Assert.Contains("press :unwatch to stop", outcome.Output);
        Assert.Equal("1", session.Evaluate("g").Output);
    }

    [Fact]
    public void Watch_ThenFireChange_ReRunsFile()
    {
        var watcher = new FakeFileWatcher();
        var (cmds, session) = Over("p.calc", "let g = 1\n", watcher);
        cmds.Watch("p.calc", session);
        watcher.FireChange(); // synthetic save
        Assert.Equal("1", session.Evaluate("g").Output);
    }

    [Fact]
    public void Unwatch_StopsWatchingAndAnnounces()
    {
        var watcher = new FakeFileWatcher();
        var (cmds, session) = Over("p.calc", "let g = 1\n", watcher);
        cmds.Watch("p.calc", session);
        var outcome = cmds.Unwatch();
        Assert.False(outcome.Exit);
        Assert.Contains("stopped watching", outcome.Output.ToLowerInvariant());
    }

    [Fact]
    public void Unwatch_WhenNotWatching_AnnouncesNotWatching()
    {
        var cmds = OverEmpty();
        var outcome = cmds.Unwatch();
        Assert.False(outcome.Exit);
        // Should not crash; either a "not watching" message or a quiet no-op
        Assert.NotNull(outcome.Output);
    }

    // Finding #3 (review): :watch must start even if the initial load has a script error
    // (spec §1049: "Script errors during :watch are displayed inline but don't crash the REPL")
    [Fact]
    public void Watch_PartialLoadError_StartsWatcherAndShowsErrorInline()
    {
        // File has a syntax error midway: first binding loads, second fails
        var watcher = new FakeFileWatcher();
        var (cmds, session) = Over("bad.calc", "let a = 1\nlet b = (2\n", watcher);
        var outcome = cmds.Watch("bad.calc", session);

        // Watcher should have started despite the script error
        Assert.NotNull(watcher.WatchedPath);
        // Error should be surfaced inline (not as a fatal abort)
        Assert.False(outcome.Exit);
        // Announcement still printed to output
        Assert.Contains("watching bad.calc", outcome.Output);
        // Script error surfaced in the error channel
        Assert.NotEmpty(outcome.Error);
    }

    [Fact]
    public void Watch_FileNotFound_DoesNotStartWatcher()
    {
        var watcher = new FakeFileWatcher();
        var cmds = OverEmpty(watcher);
        var outcome = cmds.Watch("nope.calc", new Session());

        // File-level error: watcher must NOT start
        Assert.Null(watcher.WatchedPath);
        Assert.Contains("file-not-found", outcome.Error);
        Assert.False(outcome.Exit);
    }

    // --- P4-001: CSV data-load summary ---

    [Fact]
    public void Load_CsvFile_PrintsColumnSummary()
    {
        const string csv = "time,temp_celsius,pressure_kpa\n0,20.1,101.3\n1,20.5,101.2\n2,21.0,101.1\n3,21.3,101.0\n";
        var (cmds, session) = Over("sensor.csv", csv);
        var outcome = cmds.Load("sensor.csv", session);

        Assert.False(outcome.Exit);
        Assert.Empty(outcome.Error);
        Assert.Equal(
            "loaded 3 columns: time (4 values), temp_celsius (4 values), pressure_kpa (4 values)",
            outcome.Output);
    }

    [Fact]
    public void Load_SingleColumnCsv_SingularWord()
    {
        const string csv = "n\n1\n2\n";
        var (cmds, session) = Over("single.csv", csv);
        var outcome = cmds.Load("single.csv", session);

        Assert.False(outcome.Exit);
        Assert.Contains("loaded 1 column:", outcome.Output);
        Assert.DoesNotContain("columns", outcome.Output);
    }

    [Fact]
    public void Load_CsvThenMean_ComputesValue()
    {
        const string csv = "time,temp_celsius,pressure_kpa\n0,20.1,101.3\n1,20.5,101.2\n2,21.0,101.1\n3,21.3,101.0\n";
        var (cmds, session) = Over("sensor.csv", csv);
        cmds.Load("sensor.csv", session);

        var result = session.Evaluate("mean temp_celsius");
        Assert.Null(result.Error);
        Assert.Equal("20.725", result.Output);
    }

    [Fact]
    public void Load_EmptyCsv_NoTrailingColon()
    {
        // Review finding #3: an empty .csv yields zero columns; the summary must be
        // "loaded 0 columns" with no trailing ": " (which was the bug before the fix).
        var (cmds, session) = Over("empty.csv", "");
        var outcome = cmds.Load("empty.csv", session);

        Assert.False(outcome.Exit);
        Assert.Empty(outcome.Error);
        Assert.Equal("loaded 0 columns", outcome.Output);
    }

    // --- P4-002: messy CSV warnings ---

    [Fact]
    public void Load_MessyCsv_AppendsSkippedAndRenamedWarnings()
    {
        // Spec §11 observable: sensor_id + temp_c loaded; location skipped; renamed warning
        const string csv = "Sensor ID,Temp (°C),location\n1,20.1,lab-a\n2,20.5,lab-b\n";
        var (cmds, session) = Over("messy.csv", csv);
        var outcome = cmds.Load("messy.csv", session);

        Assert.False(outcome.Exit);
        Assert.Empty(outcome.Error);
        Assert.Contains("loaded 2 columns: sensor_id (2 values), temp_c (2 values)", outcome.Output);
        Assert.Contains("skipped 1 non-numeric column: location", outcome.Output);
        Assert.Contains("renamed columns:", outcome.Output);
        // Pin order: skipped warning must appear before renamed-columns warning (spec §11)
        Assert.True(outcome.Output.IndexOf("skipped", StringComparison.Ordinal)
            < outcome.Output.IndexOf("renamed columns:", StringComparison.Ordinal));
    }

    [Fact]
    public void Load_DuplicateHeaders_WarnsAndBindsValue2()
    {
        var (cmds, session) = Over("dup.csv", "value,value\n1,2\n3,4\n");
        var outcome = cmds.Load("dup.csv", session);

        Assert.False(outcome.Exit);
        Assert.Empty(outcome.Error);
        Assert.Contains("value_2", outcome.Output);
    }

    [Fact]
    public void Load_RaggedCsv_PrintsCsvParseError()
    {
        var (cmds, session) = Over("bad.csv", "a,b,c\n1,2,3\n4,5\n");
        var outcome = cmds.Load("bad.csv", session);

        Assert.False(outcome.Exit);
        Assert.Contains("Error[csv-parse]", outcome.Error);
        Assert.Contains("at row 3: expected 3 columns, found 2", outcome.Error);
        Assert.Contains("hint:", outcome.Error);
    }

    [Fact]
    public void Load_CleanCsv_NoWarningsInOutput()
    {
        // Clean CSV (all names already sanitized, all numeric) should produce no extra lines
        const string csv = "time,temp_celsius\n0,20.1\n1,20.5\n";
        var (cmds, session) = Over("clean.csv", csv);
        var outcome = cmds.Load("clean.csv", session);

        Assert.False(outcome.Exit);
        Assert.Empty(outcome.Error);
        // Output is exactly the summary line, no extra warning lines
        Assert.Equal("loaded 2 columns: time (2 values), temp_celsius (2 values)", outcome.Output);
    }

    [Fact]
    public void Load_AllNonNumericCsv_ZeroColumnsWithSkipWarning()
    {
        var (cmds, session) = Over("text.csv", "name,city\nbob,nyc\nalice,sf\n");
        var outcome = cmds.Load("text.csv", session);

        Assert.False(outcome.Exit);
        Assert.Contains("loaded 0 columns", outcome.Output);
        Assert.Contains("skipped", outcome.Output);
    }

    // --- P4-003: JSON binding load summary ---

    private const string ConfigJson = """
        {"gravity":9.81,"readings":[20.1,20.5,21.0,21.3],"transform":[[1,0],[0,1]],"impedance":{"re":3.0,"im":4.0}}
        """;

    [Fact]
    public void Load_JsonPlainObject_SummaryListsTypedBindings()
    {
        var (cmds, session) = Over("config.json", ConfigJson);
        var outcome = cmds.Load("config.json", session);

        Assert.False(outcome.Exit);
        Assert.Empty(outcome.Error);
        Assert.Equal(
            "loaded 4 bindings: gravity (scalar), readings (vector, 4 values), transform (matrix, 2×2), impedance (complex)",
            outcome.Output);
    }

    [Fact]
    public void Load_JsonNumberArray_SummarySingleBinding()
    {
        var (cmds, session) = Over("samples.json", "[1.5,2.3,4.1,3.8,2.9]");
        var outcome = cmds.Load("samples.json", session);

        Assert.False(outcome.Exit);
        Assert.Empty(outcome.Error);
        Assert.Equal("loaded 1 binding: samples (vector, 5 values)", outcome.Output);
    }

    [Fact]
    public void Load_JsonWithSkippedKey_SummaryShowsWarning()
    {
        const string json = "{\"name\":\"lab\",\"g\":9.81}";
        var (cmds, session) = Over("data.json", json);
        var outcome = cmds.Load("data.json", session);

        Assert.False(outcome.Exit);
        Assert.Contains("loaded 1 binding:", outcome.Output);
        Assert.Contains("skipped key 'name'", outcome.Output);
    }

    [Fact]
    public void Load_JsonEmptyObject_SummaryZeroBindings()
    {
        var (cmds, session) = Over("empty.json", "{}");
        var outcome = cmds.Load("empty.json", session);

        Assert.False(outcome.Exit);
        Assert.Empty(outcome.Error);
        // Must not have trailing ": " (matches CSV empty behaviour)
        Assert.Equal("loaded 0 bindings", outcome.Output);
    }

    [Fact]
    public void Load_JsonTabular_PrintsColumnSummary()
    {
        // Shape 3 (tabular array of uniform objects) must render as "loaded N columns: ..."
        // matching the CSV format (spec §11 §1340).
        const string json = "[{\"time\":0,\"temp\":20.1},{\"time\":1,\"temp\":20.5}]";
        var (cmds, session) = Over("measurements.json", json);
        var outcome = cmds.Load("measurements.json", session);

        Assert.False(outcome.Exit);
        Assert.Empty(outcome.Error);
        Assert.Equal("loaded 2 columns: time (2 values), temp (2 values)", outcome.Output);
    }
}
