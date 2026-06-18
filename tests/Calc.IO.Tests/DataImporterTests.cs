using Calc.IO;

namespace Calc.IO.Tests;

public class DataImporterTests
{
    // ─────────────────────────────────────────────
    // Classify extension dispatch
    // ─────────────────────────────────────────────

    [Theory]
    [InlineData("a.json", DataImporter.ImportKind.Json)]
    [InlineData("A.JSON", DataImporter.ImportKind.Json)]           // case-insensitive
    [InlineData("a.csv", DataImporter.ImportKind.Csv)]             // regression
    [InlineData("a.tsv", DataImporter.ImportKind.Tsv)]             // regression
    [InlineData("a.calc", DataImporter.ImportKind.Calc)]           // regression
    [InlineData("a.xyz", DataImporter.ImportKind.Unsupported)]     // still unsupported
    public void Classify_Extension_ReturnsKind(string path, DataImporter.ImportKind expected) =>
        Assert.Equal(expected, DataImporter.Classify(path));

    // ─────────────────────────────────────────────
    // ProcessJson delegation
    // ─────────────────────────────────────────────

    [Fact]
    public void ProcessJson_DelegatesToPipeline()
    {
        var result = DataImporter.ProcessJson("{\"x\":1}", "file");
        Assert.Single(result.Bindings);
        Assert.Equal("x", result.Bindings[0].Name);
    }
}
