using System.Text;
using System.Text.Json;
using Calc.Lsp;

namespace Calc.Lsp.Tests;

public sealed class LspServerTests
{
    private static string Frame(string json)
    {
        var bytes = Encoding.UTF8.GetByteCount(json);
        return $"Content-Length: {bytes}\r\n\r\n{json}";
    }

    private static List<JsonDocument> ParseFramedMessages(byte[] bytes)
    {
        var messages = new List<JsonDocument>();
        var pos = 0;
        while (pos < bytes.Length)
        {
            var headerEnd = FindSequence(bytes, pos, "\r\n\r\n"u8);
            Assert.True(headerEnd >= 0, "Expected CRLFCRLF header terminator");

            var headerText = Encoding.ASCII.GetString(bytes, pos, headerEnd - pos);
            var contentLength = -1;
            foreach (var line in headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    contentLength = int.Parse(line["Content-Length:".Length..].Trim());
                }
            }

            Assert.True(contentLength >= 0, $"Missing Content-Length header in: {headerText}");
            var bodyStart = headerEnd + 4;
            var body = Encoding.UTF8.GetString(bytes, bodyStart, contentLength);
            messages.Add(JsonDocument.Parse(body));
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
    public void Run_HandlesInitializeDidOpenQueriesAndShutdown()
    {
        var docText = "let g = 9.80665 m/s^2\nlet d = 0.5 * g * (3 s)^2\nd => m\nsqtr 4\n";
        var docUri = "file:///tmp/test_calc_lsp.calc";

        var inputBuilder = new StringBuilder();
        inputBuilder.Append(Frame("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":null,"rootUri":null,"capabilities":{}}}"""));
        inputBuilder.Append(Frame("""{"jsonrpc":"2.0","method":"initialized","params":{}}"""));
        var serializedText = JsonSerializer.Serialize(docText);
        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"{{{docUri}}}","languageId":"calc","version":1,"text":{{{serializedText}}} } } }"""));
        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","id":2,"method":"textDocument/semanticTokens/full","params":{"textDocument":{"uri":"{{{docUri}}}"} } }"""));
        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","id":3,"method":"textDocument/hover","params":{"textDocument":{"uri":"{{{docUri}}}"},"position":{"line":2,"character":0} } }"""));
        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","id":4,"method":"textDocument/completion","params":{"textDocument":{"uri":"{{{docUri}}}"},"position":{"line":2,"character":6} } }"""));
        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","id":5,"method":"textDocument/definition","params":{"textDocument":{"uri":"{{{docUri}}}"},"position":{"line":2,"character":0} } }"""));
        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","id":6,"method":"textDocument/documentSymbol","params":{"textDocument":{"uri":"{{{docUri}}}"} } }"""));
        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","id":7,"method":"textDocument/inlayHint","params":{"textDocument":{"uri":"{{{docUri}}}"},"range":{"start":{"line":0,"character":0},"end":{"line":4,"character":0} } } }"""));
        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","id":8,"method":"textDocument/codeAction","params":{"textDocument":{"uri":"{{{docUri}}}"},"range":{"start":{"line":3,"character":0},"end":{"line":3,"character":4} },"context":{"diagnostics":[]} } }"""));
        inputBuilder.Append(Frame("""{"jsonrpc":"2.0","id":9,"method":"shutdown","params":null}"""));
        inputBuilder.Append(Frame("""{"jsonrpc":"2.0","method":"exit","params":null}"""));

        using var input = new MemoryStream(Encoding.UTF8.GetBytes(inputBuilder.ToString()));
        using var output = new MemoryStream();

        var server = new LspServer(input, output);
        var exitCode = server.Run();

        Assert.Equal(0, exitCode);

        var messages = ParseFramedMessages(output.ToArray());

        // 1. initialize response advertises semanticTokensProvider, hoverProvider, inlayHintProvider, etc.
        var initMsg = Assert.Single(messages, m => m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 1);
        var caps = initMsg.RootElement.GetProperty("result").GetProperty("capabilities");
        Assert.True(caps.GetProperty("hoverProvider").GetBoolean());
        Assert.True(caps.GetProperty("inlayHintProvider").GetBoolean());
        Assert.True(caps.GetProperty("semanticTokensProvider").GetProperty("full").GetBoolean());

        // 2. publishDiagnostics notification for `sqtr 4`
        var diagMsg = Assert.Single(messages, m => m.RootElement.TryGetProperty("method", out var meth) && meth.GetString() == "textDocument/publishDiagnostics");
        var diags = diagMsg.RootElement.GetProperty("params").GetProperty("diagnostics");
        Assert.Equal(1, diags.GetArrayLength());
        Assert.Equal(3, diags[0].GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());

        // 3. semanticTokens/full response has non-empty data
        var semMsg = Assert.Single(messages, m => m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 2);
        Assert.True(semMsg.RootElement.GetProperty("result").GetProperty("data").GetArrayLength() > 0);

        // 4. hover on `d` returns markdown with its value
        var hoverMsg = Assert.Single(messages, m => m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 3);
        var hoverVal = hoverMsg.RootElement.GetProperty("result").GetProperty("contents").GetProperty("value").GetString();
        Assert.NotNull(hoverVal);
        Assert.Contains("44.129925", hoverVal);

        // 5. completion after `d => m` returns unit completions
        var compMsg = Assert.Single(messages, m => m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 4);
        Assert.True(compMsg.RootElement.GetProperty("result").GetArrayLength() > 0);

        // 6. definition on `d` jumps to line 1
        var defMsg = Assert.Single(messages, m => m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 5);
        Assert.Equal(1, defMsg.RootElement.GetProperty("result").GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());

        // 7. documentSymbol lists `g` and `d`
        var symMsg = Assert.Single(messages, m => m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 6);
        Assert.Equal(2, symMsg.RootElement.GetProperty("result").GetArrayLength());

        // 8. inlayHint returns live `# => 44.129925 m`
        var hintMsg = Assert.Single(messages, m => m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 7);
        var hints = hintMsg.RootElement.GetProperty("result");
        Assert.True(hints.GetArrayLength() >= 3);
        Assert.Contains("44.129925 m", hints[2].GetProperty("label").GetString());

        // 9. codeAction suggests replacing `sqtr` with `sqrt`
        var actMsg = Assert.Single(messages, m => m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 8);
        var actions = actMsg.RootElement.GetProperty("result");
        Assert.Equal(1, actions.GetArrayLength());
        Assert.Contains("sqrt", actions[0].GetProperty("title").GetString());

        // 10. shutdown response succeeded
        var shutMsg = Assert.Single(messages, m => m.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 9);
        Assert.Equal(JsonValueKind.Null, shutMsg.RootElement.GetProperty("result").ValueKind);

        foreach (var msg in messages)
        {
            msg.Dispose();
        }
    }

    [Fact]
    public void Run_UpdatesDiagnosticsOnDidChangeAndClearsOnDidClose()
    {
        var docUri = "file:///tmp/edit_calc_lsp.calc";

        var inputBuilder = new StringBuilder();
        inputBuilder.Append(Frame("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}"""));
        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"{{{docUri}}}","languageId":"calc","version":1,"text":"1 m + 2 s"} } }"""));
        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","method":"textDocument/didChange","params":{"textDocument":{"uri":"{{{docUri}}}","version":2},"contentChanges":[{"text":"1 m + 200 cm"}]} }"""));
        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","method":"textDocument/didClose","params":{"textDocument":{"uri":"{{{docUri}}}"} } }"""));
        inputBuilder.Append(Frame("""{"jsonrpc":"2.0","id":2,"method":"shutdown","params":null}"""));
        inputBuilder.Append(Frame("""{"jsonrpc":"2.0","method":"exit","params":null}"""));

        using var input = new MemoryStream(Encoding.UTF8.GetBytes(inputBuilder.ToString()));
        using var output = new MemoryStream();

        var server = new LspServer(input, output);
        Assert.Equal(0, server.Run());

        var messages = ParseFramedMessages(output.ToArray());
        var diagNotifs = messages
            .Where(m => m.RootElement.TryGetProperty("method", out var meth) && meth.GetString() == "textDocument/publishDiagnostics")
            .ToList();

        Assert.Equal(3, diagNotifs.Count);
        Assert.Equal(1, diagNotifs[0].RootElement.GetProperty("params").GetProperty("diagnostics").GetArrayLength());
        Assert.Equal(0, diagNotifs[1].RootElement.GetProperty("params").GetProperty("diagnostics").GetArrayLength());
        Assert.Equal(0, diagNotifs[2].RootElement.GetProperty("params").GetProperty("diagnostics").GetArrayLength());

        foreach (var msg in messages)
        {
            msg.Dispose();
        }
    }

    [Fact]
    public void Run_AnalyzesAllShowcaseScriptsCleanlyWithZeroErrors()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var showcaseDir = Path.Combine(repoRoot, "sample", "showcase");
        var scripts = Directory.GetFiles(showcaseDir, "*.calc").OrderBy(p => p, StringComparer.Ordinal).ToArray();
        Assert.True(scripts.Length >= 10, $"Expected >= 10 showcase scripts in {showcaseDir}, found {scripts.Length}");

        var fileNames = scripts.Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("07_calculus_and_odes.calc", fileNames);
        Assert.Contains("08_linalg_and_fft.calc", fileNames);
        Assert.Contains("09_autodiff_and_uncertainty.calc", fileNames);
        Assert.Contains("10_plotting_and_monte_carlo.calc", fileNames);

        var inputBuilder = new StringBuilder();
        inputBuilder.Append(Frame("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}"""));
        var nextId = 2;
        var expectedUris = new List<string>();

        foreach (var scriptPath in scripts)
        {
            var uri = new Uri(scriptPath).AbsoluteUri;
            expectedUris.Add(uri);
            var text = File.ReadAllText(scriptPath);
            var jsonText = JsonSerializer.Serialize(text);
            inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"{{{uri}}}","languageId":"calc","version":1,"text":{{{jsonText}}} } } }"""));
            inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","id":{{{nextId++}}},"method":"textDocument/semanticTokens/full","params":{"textDocument":{"uri":"{{{uri}}}"} } }"""));
            inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","id":{{{nextId++}}},"method":"textDocument/inlayHint","params":{"textDocument":{"uri":"{{{uri}}}"} } }"""));
        }

        inputBuilder.Append(Frame($$$"""{"jsonrpc":"2.0","id":{{{nextId++}}},"method":"shutdown","params":null}"""));
        inputBuilder.Append(Frame("""{"jsonrpc":"2.0","method":"exit","params":null}"""));

        using var input = new MemoryStream(Encoding.UTF8.GetBytes(inputBuilder.ToString()));
        using var output = new MemoryStream();

        var server = new LspServer(input, output);
        Assert.Equal(0, server.Run());

        var messages = ParseFramedMessages(output.ToArray());
        var diagNotifs = messages
            .Where(m => m.RootElement.TryGetProperty("method", out var meth) && meth.GetString() == "textDocument/publishDiagnostics")
            .ToList();

        Assert.Equal(scripts.Length, diagNotifs.Count);
        foreach (var notif in diagNotifs)
        {
            var uri = notif.RootElement.GetProperty("params").GetProperty("uri").GetString() ?? string.Empty;
            var diags = notif.RootElement.GetProperty("params").GetProperty("diagnostics");
            var allDiags = diags.EnumerateArray()
                .Select(d => $"[sev={d.GetProperty("severity").GetInt32()}] {d.GetProperty("message").GetString()}")
                .ToList();
            Assert.True(allDiags.Count == 0, $"Unexpected LSP diagnostics in {uri}: {string.Join("; ", allDiags)}");
        }

        foreach (var msg in messages)
        {
            msg.Dispose();
        }
    }
}
