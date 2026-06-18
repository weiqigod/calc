using System.Collections.Immutable;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.IO;

namespace Calc.IO.Tests;

public class ScriptLoaderTests
{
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

    [Fact]
    public void Load_JsonExtension_ThrowsUnsupportedFormat()
    {
        // .json is explicitly deferred (P4-003/004); .csv now loads.
        var fs = new InMemoryFiles();
        fs.Add("data.json", "{\"x\":1}");
        var loader = new ScriptLoader(fs);
        var ex = Assert.Throws<CalcError>(() => loader.Load("data.json", new Session()));
        Assert.Equal(ErrorKind.UnsupportedFormat, ex.Kind);
    }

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
    public void Load_CalcScriptWithEmbeddedCalcLoad_ReturnsUnsupportedFormat()
    {
        // Review finding #1: in-script `load "other.calc"` previously crashed with an
        // InvalidOperationException from DataImporter.ProcessData (which only handles
        // Csv/Tsv). After the fix it surfaces a modelled CalcError(UnsupportedFormat).
        var fs = new InMemoryFiles();
        fs.Add("/scripts/main.calc", "load \"constants.calc\"\n");
        // Use a name that is NOT a built-in constant (pi IS a built-in, so avoid it).
        fs.Add("/scripts/constants.calc", "let myspecialconstant = 42\n");
        var loader = new ScriptLoader(fs);
        var session = new Session();

        var result = loader.Load("/scripts/main.calc", session);

        // The load must fail with a user-facing UnsupportedFormat error, not an exception.
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.UnsupportedFormat, result.Error.Kind);
        // No bindings introduced (the error stopped execution before any binding).
        Assert.Empty(result.Names);
        // The nested .calc binding must NOT have leaked into scope.
        var leakResult = session.Evaluate("myspecialconstant");
        Assert.NotNull(leakResult.Error);
        Assert.Equal(ErrorKind.Undefined, leakResult.Error.Kind);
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
}
