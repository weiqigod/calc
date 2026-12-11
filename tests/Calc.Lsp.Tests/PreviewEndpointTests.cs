using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Calc.Lsp;

namespace Calc.Lsp.Tests;

/// <summary>
/// Phase 10 (P10-004) tests for <see cref="AnalyzedDocument.PreviewItems"/>,
/// concise plot inlay hints, and the <c>calc/preview</c> JSON-RPC endpoint.
/// </summary>
public sealed class PreviewEndpointTests
{
    private static string Frame(string json) =>
        $"Content-Length: {Encoding.UTF8.GetByteCount(json)}\r\n\r\n{json}";

    private static List<JsonDocument> ParseFramedMessages(byte[] bytes)
    {
        var messages = new List<JsonDocument>();
        var pos = 0;
        while (pos < bytes.Length)
        {
            var headerEnd = FindSequence(bytes, pos, "\r\n\r\n"u8);
            Assert.True(headerEnd >= 0);
            var headerText = Encoding.ASCII.GetString(bytes, pos, headerEnd - pos);
            var contentLength = -1;
            foreach (var line in headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    contentLength = int.Parse(line["Content-Length:".Length..].Trim());
                }
            }

            var bodyStart = headerEnd + 4;
            messages.Add(JsonDocument.Parse(Encoding.UTF8.GetString(bytes, bodyStart, contentLength)));
            pos = bodyStart + contentLength;
        }

        return messages;
    }

    private static int FindSequence(byte[] haystack, int start, ReadOnlySpan<byte> needle)
    {
        for (var i = start; i <= haystack.Length - needle.Length; i++)
        {
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle))
            {
                return i;
            }
        }

        return -1;
    }

    [Fact]
    public void Analyze_ProducesPreviewItemsForScalarsMatricesPlotsAndCleanPlotInlayHint()
    {
        const string source =
            "let v = 90 km/h\n" +
            "let M = [1, 2; 3, 4] m\n" +
            "plot (x -> sin x) 0 tau\n";

        var doc = DocumentAnalyzer.Analyze(source);

        Assert.Equal(3, doc.PreviewItems.Length);

        var scalar = doc.PreviewItems[0];
        Assert.Equal(0, scalar.Line);
        Assert.Equal("v", scalar.BindingName);
        Assert.Equal("scalar", scalar.Kind);
        Assert.Equal("km/h", scalar.Unit);

        var matrix = doc.PreviewItems[1];
        Assert.Equal(1, matrix.Line);
        Assert.Equal("M", matrix.BindingName);
        Assert.Equal("matrix", matrix.Kind);
        Assert.Equal("m", matrix.Unit);
        Assert.NotNull(matrix.MatrixRows);
        Assert.Equal(2, matrix.MatrixRows!.Value.Length);
        Assert.Equal(["1", "2"], matrix.MatrixRows.Value[0].AsEnumerable());
        Assert.Equal(["3", "4"], matrix.MatrixRows.Value[1].AsEnumerable());

        var plot = doc.PreviewItems[2];
        Assert.Equal(2, plot.Line);
        Assert.Null(plot.BindingName);
        Assert.Equal("plot", plot.Kind);
        Assert.NotNull(plot.Svg);
        var svgDoc = XDocument.Parse(plot.Svg!);
        Assert.Equal("svg", svgDoc.Root?.Name.LocalName);

        // Inlay hint for PlotValue is concise `<plot: ...>` instead of garbled Braille!
        var plotHint = doc.InlayHints.Single(h => h.Position.Line == 2);
        Assert.Contains("<plot:", plotHint.Label);
        Assert.DoesNotContain(plotHint.Label, c => c >= '\u2800' && c <= '\u28FF');
    }

    [Fact]
    public void LspServer_CalcPreview_ReturnsScalarsMatricesAndSvgPlotsOverJsonRpc()
    {
        const string uri = "file:///tmp/preview_test.calc";
        const string docText =
            "let a = 42 m\n" +
            "[1, 2; 3, 4]\n" +
            "plotXY ([0, 1, 2] s) ([0, 1, 4] m)\n";

        var req =
            Frame("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""") +
            Frame(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new
                {
                    textDocument = new
                    {
                        uri,
                        languageId = "calc",
                        version = 1,
                        text = docText,
                    },
                },
            })) +
            Frame(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "calc/preview",
                @params = new { textDocument = new { uri } },
            })) +
            Frame("""{"jsonrpc":"2.0","id":3,"method":"shutdown","params":null}""") +
            Frame("""{"jsonrpc":"2.0","method":"exit","params":null}""");

        using var input = new MemoryStream(Encoding.UTF8.GetBytes(req));
        using var output = new MemoryStream();
        var exit = new LspServer(input, output).Run();

        Assert.Equal(0, exit);
        var messages = ParseFramedMessages(output.ToArray());
        var previewResp = messages.Single(m =>
            m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 2);

        var result = previewResp.RootElement.GetProperty("result");
        Assert.Equal(uri, result.GetProperty("uri").GetString());

        var items = result.GetProperty("items");
        Assert.Equal(3, items.GetArrayLength());

        Assert.Equal("scalar", items[0].GetProperty("kind").GetString());
        Assert.Equal("a", items[0].GetProperty("bindingName").GetString());
        Assert.Equal("m", items[0].GetProperty("unit").GetString());

        Assert.Equal("matrix", items[1].GetProperty("kind").GetString());
        Assert.Equal(2, items[1].GetProperty("matrixRows").GetArrayLength());

        Assert.Equal("plot", items[2].GetProperty("kind").GetString());
        var svg = items[2].GetProperty("svg").GetString();
        Assert.NotNull(svg);
        Assert.Contains("<svg", svg);
        XDocument.Parse(svg!);
    }

    [Fact]
    public void Analyze_ExposesNotebookWithProseMathMlAndRichOutputs()
    {
        const string source =
            "# @title Kinematics Check\n" +
            "## Velocity\n" +
            "let v = (10 +- 0.2) m / (2 s)\n" +
            "v => km/h\n";

        var analyzed = DocumentAnalyzer.Analyze(source);

        Assert.NotNull(analyzed.Notebook);
        Assert.Equal("Kinematics Check", analyzed.Notebook.Title);
        var cells = analyzed.Notebook.Blocks.OfType<Calc.Core.Presentation.CellBlock>().ToList();
        Assert.Equal(2, cells.Count);
        Assert.Contains("<math", cells[0].MathMl);
        Assert.NotNull(cells[0].Output);
        Assert.Equal("uncertain", cells[0].Output!.Kind);
        Assert.NotNull(cells[0].Output!.RelativeErrorText);
    }

    [Fact]
    public void LspServer_CalcPreview_ReturnsRichNotebookHtmlStylesheetMarkdownAndPreservesItems()
    {
        const string uri = "file:///tmp/notebook_preview_test.calc";
        const string docText =
            "# @title Harmonic & Matrix Notebook\n" +
            "# ## Setup\n" +
            "let a = 42 m\n" +
            "let u = (10 +- 0.5) m/s\n" +
            "[1, 2; 3, 4]\n" +
            "plotXY ([0, 1, 2] s) ([0, 1, 4] m)\n";

        var req =
            Frame("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""") +
            Frame(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new
                {
                    textDocument = new
                    {
                        uri,
                        languageId = "calc",
                        version = 1,
                        text = docText,
                    },
                },
            })) +
            Frame(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "calc/preview",
                @params = new { textDocument = new { uri } },
            })) +
            Frame("""{"jsonrpc":"2.0","id":3,"method":"shutdown","params":null}""") +
            Frame("""{"jsonrpc":"2.0","method":"exit","params":null}""");

        using var input = new MemoryStream(Encoding.UTF8.GetBytes(req));
        using var output = new MemoryStream();
        var exit = new LspServer(input, output).Run();

        Assert.Equal(0, exit);
        var messages = ParseFramedMessages(output.ToArray());
        var previewResp = messages.Single(m =>
            m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 2);

        var result = previewResp.RootElement.GetProperty("result");
        Assert.Equal(uri, result.GetProperty("uri").GetString());
        Assert.Equal("Harmonic & Matrix Notebook", result.GetProperty("title").GetString());
        Assert.Equal(4, result.GetProperty("cellCount").GetInt32());

        var bodyHtml = result.GetProperty("bodyHtml").GetString();
        Assert.NotNull(bodyHtml);
        Assert.Contains("<math", bodyHtml);
        Assert.Contains("<h2>Setup</h2>", bodyHtml);
        Assert.Contains("calc-unit-pill", bodyHtml);
        Assert.Contains("calc-badge-unc", bodyHtml);
        Assert.Contains("<svg", bodyHtml);
        Assert.DoesNotContain("onclick=", bodyHtml);

        var stylesheet = result.GetProperty("stylesheet").GetString();
        Assert.NotNull(stylesheet);
        Assert.Contains(".calc-notebook", stylesheet);
        Assert.Contains(".calc-cell", stylesheet);

        var standaloneHtml = result.GetProperty("standaloneHtml").GetString();
        Assert.NotNull(standaloneHtml);
        Assert.StartsWith("<!DOCTYPE html>", standaloneHtml);
        Assert.Contains("<math", standaloneHtml);
        Assert.Contains("Harmonic &amp; Matrix Notebook", standaloneHtml);

        var markdown = result.GetProperty("markdown").GetString();
        Assert.NotNull(markdown);
        Assert.Contains("# Harmonic & Matrix Notebook", markdown);
        Assert.Contains("$$", markdown);

        // Backwards-compatible items array is preserved intact.
        var items = result.GetProperty("items");
        Assert.Equal(4, items.GetArrayLength());
        Assert.Equal("scalar", items[0].GetProperty("kind").GetString());
        Assert.Equal("matrix", items[2].GetProperty("kind").GetString());
        Assert.Equal("plot", items[3].GetProperty("kind").GetString());
    }

    [Theory]
    [InlineData("07_calculus_and_odes.calc", "Chapter 7", "<mo>&#x222B;</mo>")]
    [InlineData("09_autodiff_and_uncertainty.calc", "Chapter 9", "calc-badge-unc")]
    public void LspServer_CalcPreview_RendersShowcaseScriptWithRichMathMlAndZeroErrors(
        string scriptName,
        string expectedTitleFragment,
        string expectedBodyToken)
    {
        var repoRoot = FindRepoRoot();
        var scriptPath = Path.Combine(repoRoot, "sample", "showcase", scriptName);
        Assert.True(File.Exists(scriptPath), $"Expected showcase script at {scriptPath}");

        var uri = new Uri(scriptPath).AbsoluteUri;
        var docText = File.ReadAllText(scriptPath, Encoding.UTF8);

        var req =
            Frame("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"initializationOptions":{"evalTimeoutMs":2000}}}""") +
            Frame(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new
                {
                    textDocument = new
                    {
                        uri,
                        languageId = "calc",
                        version = 1,
                        text = docText,
                    },
                },
            })) +
            Frame(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "calc/preview",
                @params = new { textDocument = new { uri } },
            })) +
            Frame("""{"jsonrpc":"2.0","id":3,"method":"shutdown","params":null}""") +
            Frame("""{"jsonrpc":"2.0","method":"exit","params":null}""");

        using var input = new MemoryStream(Encoding.UTF8.GetBytes(req));
        using var output = new MemoryStream();
        var exit = new LspServer(input, output).Run();

        Assert.Equal(0, exit);
        var messages = ParseFramedMessages(output.ToArray());

        var diagNotif = messages.Single(m =>
            m.RootElement.TryGetProperty("method", out var method)
            && method.GetString() == "textDocument/publishDiagnostics");
        Assert.Equal(0, diagNotif.RootElement.GetProperty("params").GetProperty("diagnostics").GetArrayLength());

        var previewResp = messages.Single(m =>
            m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 2);
        var result = previewResp.RootElement.GetProperty("result");

        Assert.Contains(expectedTitleFragment, result.GetProperty("title").GetString() ?? string.Empty);
        Assert.True(result.GetProperty("cellCount").GetInt32() > 5);

        var bodyHtml = result.GetProperty("bodyHtml").GetString()!;
        Assert.Contains("<math", bodyHtml);
        Assert.Contains(expectedBodyToken, bodyHtml);
        Assert.DoesNotContain("calc-error-box", bodyHtml);

        var standaloneHtml = result.GetProperty("standaloneHtml").GetString()!;
        Assert.StartsWith("<!DOCTYPE html>", standaloneHtml);

        var markdown = result.GetProperty("markdown").GetString()!;
        Assert.Contains("$$", markdown);
        Assert.DoesNotContain("[!CAUTION]", markdown);
    }

    [Fact]
    public void LspServer_CalcPreview_FallsBackToFilenameWhenNoTitleAndHandlesUnopenedUri()
    {
        const string openUri = "file:///tmp/beam_calc.calc";
        const string missingUri = "file:///tmp/not_opened.calc";

        var req =
            Frame("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""") +
            Frame(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new
                {
                    textDocument = new
                    {
                        uri = openUri,
                        languageId = "calc",
                        version = 1,
                        text = "let x = 3 m\nx^2\n",
                    },
                },
            })) +
            Frame(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "calc/preview",
                @params = new { textDocument = new { uri = openUri } },
            })) +
            Frame(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "calc/preview",
                @params = new { textDocument = new { uri = missingUri } },
            })) +
            Frame("""{"jsonrpc":"2.0","id":4,"method":"shutdown","params":null}""") +
            Frame("""{"jsonrpc":"2.0","method":"exit","params":null}""");

        using var input = new MemoryStream(Encoding.UTF8.GetBytes(req));
        using var output = new MemoryStream();
        var exit = new LspServer(input, output).Run();

        Assert.Equal(0, exit);
        var messages = ParseFramedMessages(output.ToArray());

        var openRes = messages.Single(m =>
            m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 2)
            .RootElement.GetProperty("result");
        Assert.Equal("beam_calc.calc", openRes.GetProperty("title").GetString());
        Assert.Equal(2, openRes.GetProperty("cellCount").GetInt32());
        Assert.Contains("beam_calc.calc", openRes.GetProperty("bodyHtml").GetString()!);

        var missingRes = messages.Single(m =>
            m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 3)
            .RootElement.GetProperty("result");
        Assert.Equal(missingUri, missingRes.GetProperty("uri").GetString());
        Assert.Equal("not_opened.calc", missingRes.GetProperty("title").GetString());
        Assert.Equal(0, missingRes.GetProperty("cellCount").GetInt32());
        Assert.Equal(string.Empty, missingRes.GetProperty("bodyHtml").GetString());
        Assert.Contains(".calc-notebook", missingRes.GetProperty("stylesheet").GetString()!);
        Assert.Equal(0, missingRes.GetProperty("items").GetArrayLength());
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "sample", "showcase")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing sample/showcase.");
    }
}
