using System.Collections.Immutable;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.IO;

namespace Calc.IO.Tests;

public class ScriptLoaderTests
{
    [Fact]
    public void Load_FileAt100Mb_IsAccepted()
    {
        var files = new InMemoryFiles();
        files.Add("limit.calc", "let x = 1\n", reportedSize: 100_000_000);

        var result = new ScriptLoader(files).Load("limit.calc", new Session());

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Load_FileOver100Mb_RaisesSystemLimitErrorBeforeRead()
    {
        var files = new InMemoryFiles();
        files.Add("huge.calc", "let x = 1\n", reportedSize: 100_000_001);

        var error = Assert.Throws<CalcError>(
            () => new ScriptLoader(files).Load("huge.calc", new Session()));

        Assert.Equal(ErrorKind.Overflow, error.Kind);
        Assert.Contains("file size exceeds the maximum of 100 MB", error.Message);
    }

    // --- helpers ---

    private static (ScriptLoader Loader, Session Session) LoaderOver(string path, string content)
    {
        var fs = new InMemoryFiles();
        fs.Add(path, content);
        return (new ScriptLoader(fs), new Session());
    }

    // --- happy path ---

    [Fact]
    public void Load_CalcFileWithBindings_MergesAndReportsNames()
    {
        var (loader, session) = LoaderOver("physics.calc", "let g = 9.80665\nlet h t = g * t\n");
        var result = loader.Load("physics.calc", session);

        Assert.True(result.Succeeded);
        Assert.Contains("g", result.Names);
        Assert.Contains("h", result.Names);
        Assert.Equal(2, result.Names.Length);
        // h is callable immediately
        Assert.Equal("19.6133", session.Evaluate("h 2").Output);
    }

    [Fact]
    public void Load_EmptyCalcFile_ReturnsZeroBindings()
    {
        var (loader, session) = LoaderOver("empty.calc", "");
        var result = loader.Load("empty.calc", session);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Names);
    }

    [Fact]
    public void Load_CommentOnlyFile_ReturnsZeroBindings()
    {
        var (loader, session) = LoaderOver("comments.calc", "# just a comment\n");
        var result = loader.Load("comments.calc", session);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Names);
    }

    // --- error cases ---

    [Fact]
    public void Load_MissingFile_ThrowsFileNotFound()
    {
        var loader = new ScriptLoader(new InMemoryFiles()); // nothing present
        var ex = Assert.Throws<CalcError>(() => loader.Load("nope.calc", new Session()));
        Assert.Equal(ErrorKind.FileNotFound, ex.Kind);
    }

    // (Load_JsonExtension_ThrowsUnsupportedFormat deleted — .json now loads as of P4-003)

    [Fact]
    public void Load_UnknownExtension_ThrowsUnsupportedFormat()
    {
        var fs = new InMemoryFiles();
        fs.Add("data.xyz", "content");
        var loader = new ScriptLoader(fs);
        var ex = Assert.Throws<CalcError>(() => loader.Load("data.xyz", new Session()));
        Assert.Equal(ErrorKind.UnsupportedFormat, ex.Kind);
    }

    [Fact]
    public void Load_CsvFile_MergesColumnsAsVectors()
    {
        const string csvContent = "time,temp_celsius,pressure_kpa\n0,20.1,101.3\n1,20.5,101.2\n2,21.0,101.1\n3,21.3,101.0\n";
        var (loader, session) = LoaderOver("sensor.csv", csvContent);
        var result = loader.Load("sensor.csv", session);

        Assert.True(result.Succeeded);
        // temp_celsius vector should be accessible
        Assert.Equal("[20.1, 20.5, 21.0, 21.3]", session.Evaluate("temp_celsius").Output);
        // mean of temp_celsius should be 20.725
        Assert.Equal("20.725", session.Evaluate("mean temp_celsius").Output);
    }

    [Fact]
    public void Load_CsvFile_ResultCarriesColumnCounts()
    {
        const string csvContent = "time,temp_celsius,pressure_kpa\n0,20.1,101.3\n1,20.5,101.2\n2,21.0,101.1\n3,21.3,101.0\n";
        var (loader, session) = LoaderOver("sensor.csv", csvContent);
        var result = loader.Load("sensor.csv", session);

        Assert.True(result.IsDataLoad);
        Assert.Equal(3, result.Columns.Length);
        Assert.All(result.Columns, col => Assert.Equal(4, col.Count));
    }

    [Fact]
    public void Load_TsvFile_UsesTabDelimiter()
    {
        const string tsvContent = "a\tb\n1\t2\n3\t4\n";
        var (loader, session) = LoaderOver("data.tsv", tsvContent);
        var result = loader.Load("data.tsv", session);

        Assert.True(result.Succeeded);
        Assert.True(result.IsDataLoad);
        Assert.Equal(2, result.Columns.Length);
        Assert.Equal("a", result.Columns[0].Name);
        Assert.Equal("b", result.Columns[1].Name);
        Assert.Equal("[1, 3]", session.Evaluate("a").Output);
        Assert.Equal("[2, 4]", session.Evaluate("b").Output);
    }

    [Fact]
    public void Load_SyntaxErrorMidFile_ReturnsPartialResult()
    {
        // first binding commits, second line is a parse error
        var (loader, session) = LoaderOver("bad.calc", "let a = 1\nlet b = (2\n");
        var result = loader.Load("bad.calc", session);

        Assert.False(result.Succeeded);
        Assert.Contains("a", result.Names);       // a loaded before the error
        Assert.DoesNotContain("b", result.Names); // b did not
        Assert.Equal(ErrorKind.Parse, result.Error!.Kind);
    }

    [Fact]
    public void Load_RuntimeErrorMidFile_ReturnsPartialResult()
    {
        // let a commits, then division by zero stops execution
        var (loader, session) = LoaderOver("rt.calc", "let a = 1\nlet b = 1 / 0\nlet c = 3\n");
        var result = loader.Load("rt.calc", session);

        Assert.False(result.Succeeded);
        Assert.Contains("a", result.Names);
        Assert.DoesNotContain("b", result.Names);
        Assert.DoesNotContain("c", result.Names);
        Assert.Equal(ErrorKind.DivisionByZero, result.Error!.Kind);
    }

    [Fact]
    public void Load_CircularLoad_ThrowsCircularLoad()
    {
        // Load "a.calc" which contains itself on the load stack
        var (loader, session) = LoaderOver("a.calc", "let x = 1\n");
        // Exercise the circular-load guard by calling the internal test helper
        var ex = Assert.Throws<CalcError>(
            () => loader.LoadForTest("a.calc", session, alreadyLoading: "a.calc"));
        Assert.Equal(ErrorKind.CircularLoad, ex.Kind);
    }

    // --- shadowing ---

    [Fact]
    public void Load_FileRebindsExistingName_ReportedInNames()
    {
        // A load that shadows an existing user binding reports the new name
        var (loader, session) = LoaderOver("rebind.calc", "let x = 42\n");
        session.Evaluate("let x = 1"); // pre-existing binding
        var result = loader.Load("rebind.calc", session);

        Assert.True(result.Succeeded);
        Assert.Contains("x", result.Names);
        Assert.Equal("42", session.Evaluate("x").Output);
    }

    // --- P4-001 review findings: IO-layer wiring + script-relative path resolution ---

    [Fact]
    public void Load_CalcScriptWithEmbeddedCalcLoad_BindsNestedScriptNames()
    {
        var fs = new InMemoryFiles();
        fs.Add("/scripts/analysis.calc", "load \"constants.calc\"\nlet doubled = g * 2\n");
        fs.Add("/scripts/constants.calc", "let g = 9.8\n");
        var loader = new ScriptLoader(fs);
        var session = new Session();

        var result = loader.Load("/scripts/analysis.calc", session);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Contains("g", result.Names);
        Assert.Contains("doubled", result.Names);
        Assert.Equal("19.6", session.Evaluate("doubled").Output);
    }

    [Fact]
    public void Load_NestedCalcParseError_AttributesNestedFileAndLine()
    {
        var fs = new InMemoryFiles();
        fs.Add("/scripts/analysis.calc", "load \"constants.calc\"\n");
        fs.Add("/scripts/constants.calc", "let g = 9.8\nlet broken = @\n");
        var result = new ScriptLoader(fs).Load("/scripts/analysis.calc", new Session());

        Assert.False(result.Succeeded);
        Assert.Equal(ErrorKind.Parse, result.Error!.Kind);
        Assert.Equal(fs.GetFullPath("/scripts/constants.calc"), result.Error.Span.FileName);
        Assert.Equal(2, result.Error.Span.Line);
    }

    [Fact]
    public void Load_CircularNestedCalcLoad_ReturnsCircularLoadError()
    {
        var fs = new InMemoryFiles();
        fs.Add("/scripts/a.calc", "load \"b.calc\"\n");
        fs.Add("/scripts/b.calc", "load \"a.calc\"\n");

        var result = new ScriptLoader(fs).Load("/scripts/a.calc", new Session());

        Assert.False(result.Succeeded);
        Assert.Equal(ErrorKind.CircularLoad, result.Error!.Kind);
        Assert.Contains("already being loaded", result.Error.Message);
    }

    [Fact]
    public void Load_CalcScriptWithEmbeddedCsvLoad_BindsColumns()
    {
        // Finding #2: exercises the ScriptLoader.Execute → session.SetImportResolver →
        // DataImporter chain for a .calc file that itself contains `load "sensor.csv"`.
        // Tests behavior 6 (in-script `load "PATH"` works) through the IO layer.
        const string csvContent = "time,temp_celsius\n0,20.1\n1,20.5\n2,21.0\n3,21.3\n";
        const string calcContent = "load \"sensor.csv\"\n";

        var fs = new InMemoryFiles();
        fs.Add("/scripts/analysis.calc", calcContent);
        fs.Add("/scripts/sensor.csv", csvContent);
        var loader = new ScriptLoader(fs);
        var session = new Session();

        // Spec §11: relative path resolved from the script's directory (/scripts/)
        var result = loader.Load("/scripts/analysis.calc", session);

        Assert.True(result.Succeeded);
        Assert.Equal("[20.1, 20.5, 21.0, 21.3]", session.Evaluate("temp_celsius").Output);
        Assert.Equal("20.725", session.Evaluate("mean temp_celsius").Output);
    }

    [Fact]
    public void Load_CalcScriptWithEmbeddedMessyCsvLoad_CarriesImportWarnings()
    {
        var fs = new InMemoryFiles();
        fs.Add("/scripts/analysis.calc", "load \"messy.csv\"\n");
        fs.Add(
            "/scripts/messy.csv",
            "Sensor ID,Temp (°C),location\n1,20.1,lab-a\n2,20.5,lab-b\n");

        var result = new ScriptLoader(fs).Load("/scripts/analysis.calc", new Session());

        Assert.True(result.Succeeded);
        Assert.Collection(
            result.SafeEvaluationWarnings,
            warning =>
            {
                Assert.Equal("import", warning.Kind);
                Assert.Contains("skipped 1 non-numeric column: location", warning.Message);
            },
            warning =>
            {
                Assert.Equal("import", warning.Kind);
                Assert.Contains("renamed columns:", warning.Message);
            });
    }

    [Fact]
    public void Load_NestedCalcWarnings_ArePreservedOnceInSourceOrder()
    {
        var fs = new InMemoryFiles();
        fs.Add("/scripts/root.calc", "load \"nested.calc\"\n");
        fs.Add(
            "/scripts/nested.calc",
            "let sqrt = 1\nload \"messy.csv\"\nlet sin = 2\n");
        fs.Add(
            "/scripts/messy.csv",
            "Sensor ID,Temp (°C),location\n1,20.1,lab-a\n2,20.5,lab-b\n");

        var result = new ScriptLoader(fs).Load("/scripts/root.calc", new Session());

        Assert.Equal(
            ["shadow", "import", "import", "shadow"],
            result.SafeEvaluationWarnings.Select(warning => warning.Kind));
        Assert.Equal(4, result.SafeEvaluationWarnings.Length);
    }

    [Fact]
    public void Load_CalcScriptWithEmbeddedLargeJsonLoad_CarriesPerformanceWarning()
    {
        var fs = new InMemoryFiles();
        fs.Add("/scripts/analysis.calc", "load \"large.json\"\n");
        fs.Add(
            "/scripts/large.json",
            "{\"payload\":\"" + new string('x', 10_000_001) + "\",\"g\":9.81}");

        var result = new ScriptLoader(fs).Load("/scripts/analysis.calc", new Session());

        Assert.Contains(
            result.SafeEvaluationWarnings,
            warning => warning.Kind == "performance" && warning.Message.Contains("over 10 MB"));
    }

    [Fact]
    public void Load_CalcScriptWithEmbeddedCsvLoad_NotInCwd_StillFinds()
    {
        // Finding #3 (regression test): spec §11 "relative to the script's directory".
        // The CSV is ONLY beside the script (not at CWD). Before the fix, GetFullPath
        // resolved relative to CWD → FileNotFound. After the fix, path is combined with
        // the script's directory first.
        const string csvContent = "col\n1\n2\n";
        const string calcContent = "load \"data.csv\"\n";

        var fs = new InMemoryFiles();
        fs.Add("/data/scripts/analysis.calc", calcContent);
        // CSV is beside the script, NOT at CWD
        fs.Add("/data/scripts/data.csv", csvContent);
        // Deliberately do NOT add Path.GetFullPath("data.csv") — i.e. CWD version absent

        var loader = new ScriptLoader(fs);
        var session = new Session();

        // Should succeed with script-relative resolution
        var result = loader.Load("/data/scripts/analysis.calc", session);

        Assert.True(result.Succeeded);
        var colResult = session.Evaluate("col");
        Assert.Null(colResult.Error);
        Assert.Equal("[1, 2]", colResult.Output);
    }

    // --- P4-002: ragged CSV and messy CSV via ScriptLoader ---

    [Fact]
    public void Load_RaggedCsv_ThrowsCsvParseError()
    {
        // 3-col header + 1 good row + 1 short row -> CalcError(CsvParse) surfaced
        const string csvContent = "a,b,c\n1,2,3\n4,5\n";
        var (loader, session) = LoaderOver("bad.csv", csvContent);

        var ex = Assert.Throws<CalcError>(() => loader.Load("bad.csv", session));
        Assert.Equal(ErrorKind.CsvParse, ex.Kind);
        Assert.Contains("at row 3: expected 3 columns, found 2", ex.Message);
    }

    [Fact]
    public void Load_MessyCsv_LoadResultCarriesWarnings()
    {
        const string csvContent = "Sensor ID,Temp (°C),location\n1,20.1,lab-a\n2,20.5,lab-b\n";
        var (loader, session) = LoaderOver("messy.csv", csvContent);
        var result = loader.Load("messy.csv", session);

        Assert.True(result.IsDataLoad);
        Assert.Equal(2, result.Columns.Length);
        Assert.Contains(result.SafeWarnings, w => w.Contains("skipped 1 non-numeric column: location"));
        Assert.Contains(result.SafeWarnings, w => w.Contains("renamed columns:"));
    }

    [Fact]
    public void Load_CalcScriptWithEmbeddedCsvLoad_SameFileTwice_DropsRemovedColumns()
    {
        // Finding #1 end-to-end (IO-layer wiring for reload + column replacement).
        // Exercises the ScriptLoader → resolver → MergeImportInto chain for reload semantics.
        const string calcContent1 = "load \"sensor.csv\"\n";
        const string csvFirst = "a,b\n1,2\n";
        const string csvSecond = "a\n99\n";

        var fs = new InMemoryFiles();
        fs.Add("/scripts/run.calc", calcContent1);
        // First CSV with two columns; second CSV with only 'a'
        var loader = new ScriptLoader(fs);
        var session = new Session();

        // Load with columns a and b
        fs.Add("/scripts/sensor.csv", csvFirst);
        loader.Load("/scripts/run.calc", session);
        Assert.Equal("[1]", session.Evaluate("a").Output);
        Assert.Equal("[2]", session.Evaluate("b").Output);

        // Reload the same CSV path but now sensor.csv only has column 'a'
        fs.Add("/scripts/sensor.csv", csvSecond);
        loader.Load("/scripts/run.calc", session);
        Assert.Equal("[99]", session.Evaluate("a").Output);
        var bResult = session.Evaluate("b");
        Assert.NotNull(bResult.Error);
        Assert.Equal(ErrorKind.Undefined, bResult.Error!.Kind);
    }

    // --- P4-003: JSON data-load via ScriptLoader ---

    private const string ConfigJson = """
        {"gravity":9.81,"readings":[20.1,20.5,21.0,21.3],"transform":[[1,0],[0,1]],"impedance":{"re":3.0,"im":4.0}}
        """;

    [Fact]
    public void Load_JsonPlainObject_MergesBindings()
    {
        var (loader, session) = LoaderOver("config.json", ConfigJson);
        var result = loader.Load("config.json", session);

        Assert.True(result.Succeeded);
        Assert.Equal("3+4i", session.Evaluate("impedance").Output);
        Assert.Null(session.Evaluate("gravity").Error);
        Assert.Null(session.Evaluate("readings").Error);
        Assert.Null(session.Evaluate("transform").Error);
    }

    [Fact]
    public void Load_JsonPlainObject_ResultCarriesBindings()
    {
        var (loader, session) = LoaderOver("config.json", ConfigJson);
        var result = loader.Load("config.json", session);

        Assert.True(result.IsDataLoad);
        Assert.True(result.IsBindingLoad);
        Assert.Equal(4, result.SafeBindings.Length);
        Assert.Equal("gravity", result.SafeBindings[0].Name);
        Assert.Equal("scalar", result.SafeBindings[0].Descriptor);
        Assert.Equal("readings", result.SafeBindings[1].Name);
        Assert.Equal("vector, 4 values", result.SafeBindings[1].Descriptor);
        Assert.Equal("transform", result.SafeBindings[2].Name);
        Assert.Equal("matrix, 2×2", result.SafeBindings[2].Descriptor);
        Assert.Equal("impedance", result.SafeBindings[3].Name);
        Assert.Equal("complex", result.SafeBindings[3].Descriptor);
    }

    [Fact]
    public void Load_JsonNumberArray_NamedAfterStem()
    {
        var (loader, session) = LoaderOver("samples.json", "[1.5,2.3]");
        var result = loader.Load("samples.json", session);

        Assert.True(result.Succeeded);
        Assert.True(result.IsBindingLoad);
        Assert.Single(result.SafeBindings);
        Assert.Equal("samples", result.SafeBindings[0].Name);
    }

    [Fact]
    public void Load_JsonTabular_MergesColumnVectors()
    {
        const string json = "[{\"time\":0,\"temp\":20.1},{\"time\":1,\"temp\":20.5}]";
        var (loader, session) = LoaderOver("measurements.json", json);
        var result = loader.Load("measurements.json", session);

        Assert.True(result.Succeeded);
        Assert.True(result.IsDataLoad);
        Assert.False(result.IsBindingLoad);
        Assert.Equal(2, result.Columns.Length);
        Assert.Null(session.Evaluate("time").Error);
        Assert.Null(session.Evaluate("temp").Error);
    }

    [Fact]
    public void Load_JsonSkippedKey_CarriesWarning()
    {
        const string json = "{\"name\":\"lab\",\"g\":9.81}";
        var (loader, session) = LoaderOver("data.json", json);
        var result = loader.Load("data.json", session);

        Assert.True(result.Succeeded);
        Assert.Single(result.SafeBindings);
        Assert.Equal("g", result.SafeBindings[0].Name);
        Assert.Single(result.SafeWarnings);
        Assert.Contains("name", result.SafeWarnings[0]);
    }

    [Fact]
    public void Load_CalcScriptWithEmbeddedJsonLoad_BindsBindings()
    {
        var fs = new InMemoryFiles();
        fs.Add("/scripts/analysis.calc", "load \"config.json\"\n");
        fs.Add("/scripts/config.json", ConfigJson);
        var loader = new ScriptLoader(fs);
        var session = new Session();

        var result = loader.Load("/scripts/analysis.calc", session);

        Assert.True(result.Succeeded);
        Assert.Equal("3+4i", session.Evaluate("impedance").Output);
    }

    [Fact]
    public void Load_JsonReload_ReplacesBindings()
    {
        var fs = new InMemoryFiles();
        fs.Add("data.json", "{\"x\":1,\"y\":2}");
        var loader = new ScriptLoader(fs);
        var session = new Session();

        loader.Load("data.json", session);
        Assert.Null(session.Evaluate("x").Error);
        Assert.Null(session.Evaluate("y").Error);

        // Reload with only x.
        fs.Add("data.json", "{\"x\":99}");
        loader.Load("data.json", session);
        Assert.Equal("99", session.Evaluate("x").Output);
        // y was bound by the first load under this path; reload replaces the import.
        var yResult = session.Evaluate("y");
        Assert.NotNull(yResult.Error);
        Assert.Equal(ErrorKind.Undefined, yResult.Error!.Kind);
    }

    [Fact]
    public void Load_UnknownExtension_MessageContainsExpectedExtensions()
    {
        // P4-011: spec §11 shows no hint for unsupported-format; the expected extensions
        // are now embedded in the message itself ("expected .calc, .csv, .tsv, or .json").
        var fs = new InMemoryFiles();
        fs.Add("data.xyz", "content");
        var loader = new ScriptLoader(fs);
        var ex = Assert.Throws<CalcError>(() => loader.Load("data.xyz", new Session()));
        Assert.Equal(ErrorKind.UnsupportedFormat, ex.Kind);
        Assert.Contains(".json", ex.Message);
        Assert.Null(ex.Hint);   // hint removed; expected extensions are now in the message
    }

    [Fact]
    public void Load_CalcScriptWithEmbeddedJsonTabularLoad_BindsColumns()
    {
        // Regression guard: in-script `load "measurements.json"` must merge Shape 3
        // tabular columns (now in the Columns channel) into the session correctly.
        var fs = new InMemoryFiles();
        fs.Add("/scripts/analysis.calc", "load \"measurements.json\"\n");
        fs.Add("/scripts/measurements.json", "[{\"time\":0,\"temp\":20.1},{\"time\":1,\"temp\":20.5}]");
        var loader = new ScriptLoader(fs);
        var session = new Session();

        var result = loader.Load("/scripts/analysis.calc", session);

        Assert.True(result.Succeeded);
        Assert.Null(session.Evaluate("time").Error);
        Assert.Null(session.Evaluate("temp").Error);
    }

    // P4-006 Step 3: WireImportResolver wires in-script load relative to scriptDir.
    // Used by the CLI -f .calc path so that `load "data.csv"` inside the script
    // resolves relative to the .calc file's directory (spec §11).
    [Fact]
    public void WireImportResolver_InScriptLoadResolvesRelativeToScriptDir()
    {
        var fs = new InMemoryFiles();
        // Use numeric columns so the CSV pipeline includes them (string columns are skipped).
        fs.Add("/project/readings.csv", "x,y\n1.0,2.0\n3.0,4.0\n");

        var loader = new ScriptLoader(fs);
        var session = new Session();

        // Wire the resolver as if the CLI is about to evaluate analysis text whose
        // "home" directory is /project/.
        loader.WireImportResolver(session, "/project");

        // Evaluate load statement directly — simulates what RunSessionText does.
        var evalResult = session.Evaluate("load \"readings.csv\"");
        Assert.Null(evalResult.Error);

        // The CSV columns should now be in scope.
        var xResult = session.Evaluate("x");
        Assert.Null(xResult.Error);
        var yResult = session.Evaluate("y");
        Assert.Null(yResult.Error);
    }

    // --- P5-011: file-size performance warnings ---

    private static string MakeLargeContent(long sizeBytes)
    {
        // Build a text string that is ≥ sizeBytes UTF-8 bytes (ASCII only, so 1 byte per char)
        // wrapped in a valid CSV structure so the data loader can parse it.
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("value");
        // Each row is "1.0\n" = 4 bytes. Add enough to reach the target size.
        while (sb.Length < (int)sizeBytes)
            sb.AppendLine("1.0");
        return sb.ToString();
    }

    [Fact]
    public void Load_LargeDataFile_Over10MB_CarriesPerformanceWarning()
    {
        // Seed an InMemoryFiles with a CSV whose UTF-8 size is > 10 MB.
        long over10Mb = 10L * 1000 * 1000 + 1;
        var content = MakeLargeContent(over10Mb);
        var (loader, session) = LoaderOver("big.csv", content);

        var result = loader.Load("big.csv", session);

        Assert.True(result.Succeeded);
        Assert.Contains(result.SafePerformanceWarnings,
            w => w.Kind == "performance" && w.Message.Contains("over 10 MB"));
    }

    [Fact]
    public void Load_SmallDataFile_NoPerformanceWarning()
    {
        var (loader, session) = LoaderOver("tiny.csv", "x,y\n1.0,2.0\n");
        var result = loader.Load("tiny.csv", session);
        Assert.True(result.Succeeded);
        Assert.Empty(result.SafePerformanceWarnings);
    }

    [Fact]
    public void Load_FileExactly10MB_NoWarning()
    {
        // Boundary: exactly 10 MB (10 * 1000 * 1000 bytes, SI) → no warning (strict >)
        long exactly10Mb = 10L * 1000 * 1000;
        var content = MakeLargeContent(exactly10Mb);
        // Trim to exactly 10 MB (SI)
        var bytes = System.Text.Encoding.UTF8.GetBytes(content);
        if (bytes.Length > (int)exactly10Mb)
            content = System.Text.Encoding.UTF8.GetString(bytes, 0, (int)exactly10Mb);

        var fs = new InMemoryFiles();
        fs.Add("boundary.csv", content);
        var loader = new ScriptLoader(fs);

        var result = loader.Load("boundary.csv", new Session());
        // No performance warning at exactly 10 MB
        Assert.Empty(result.SafePerformanceWarnings);
    }

    [Fact]
    public void Load_FileJustOver10MB_Warns()
    {
        // Just over 10 MB → warning
        long justOver = 10L * 1000 * 1000 + 100;
        var content = MakeLargeContent(justOver);
        var (loader, session) = LoaderOver("justbig.csv", content);

        var result = loader.Load("justbig.csv", session);
        Assert.Contains(result.SafePerformanceWarnings,
            w => w.Kind == "performance" && w.Message.Contains("over 10 MB"));
    }

    [Fact]
    public void Load_LargeCalcScript_Over10MB_CarriesPerformanceWarning()
    {
        // A .calc script file > 10 MB should carry a file-size warning
        long over10Mb = 10L * 1000 * 1000 + 1;
        // Build content that is a valid .calc script (lots of comments)
        var sb = new System.Text.StringBuilder();
        while (sb.Length < (int)over10Mb)
            sb.AppendLine("# padding comment for size test");
        var content = sb.ToString();

        var (loader, session) = LoaderOver("large.calc", content);
        var result = loader.Load("large.calc", session);

        Assert.True(result.Succeeded);
        Assert.Contains(result.SafePerformanceWarnings,
            w => w.Kind == "performance" && w.Message.Contains("over 10 MB"));
    }
}
