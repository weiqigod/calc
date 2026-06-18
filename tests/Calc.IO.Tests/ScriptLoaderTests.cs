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
}
