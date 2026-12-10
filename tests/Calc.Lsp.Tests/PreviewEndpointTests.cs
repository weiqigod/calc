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
}
