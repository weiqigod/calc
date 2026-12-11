using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Presentation;
using Calc.IO;

namespace Calc.Lsp;

/// <summary>
/// Minimal, zero-dependency, NativeAOT-compatible Language Server Protocol (LSP 3.17)
/// server for <c>calc</c> speaking JSON-RPC 2.0 over arbitrary byte streams (stdin/stdout
/// in production via <c>calc --lsp</c>, in-memory streams in tests).
/// </summary>
public sealed class LspServer
{
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly Dictionary<string, OpenDocument> _documents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CachedImport> _importCache = new(StringComparer.Ordinal);
    private LspOptions _options = LspOptions.Default;
    private bool _shutdownRequested;

    /// <summary>Creates an LSP server reading from <paramref name="input"/> and writing to <paramref name="output"/>.</summary>
    /// <param name="input">Input byte stream (typically <see cref="Console.OpenStandardInput"/>).</param>
    /// <param name="output">Output byte stream (typically <see cref="Console.OpenStandardOutput"/>).</param>
    public LspServer(Stream input, Stream output)
    {
        _input = input;
        _output = output;
    }

    /// <summary>
    /// Runs the JSON-RPC message loop until <c>exit</c> or EOF. Returns 0 after a clean
    /// <c>shutdown</c> + <c>exit</c> sequence, or 1 if <c>exit</c> arrived without <c>shutdown</c>.
    /// </summary>
    public int Run()
    {
        while (true)
        {
            var payload = ReadMessage(_input);
            if (payload is null)
            {
                return _shutdownRequested ? 0 : 0;
            }

            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (!root.TryGetProperty("method", out var methodProp) || methodProp.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var method = methodProp.GetString()!;
            var hasId = root.TryGetProperty("id", out var idElem);
            var hasParams = root.TryGetProperty("params", out var paramsElem);

            switch (method)
            {
                case "initialize":
                    if (hasId)
                    {
                        HandleInitialize(idElem, hasParams ? paramsElem : default);
                    }

                    break;

                case "initialized":
                    break;

                case "shutdown":
                    _shutdownRequested = true;
                    if (hasId)
                    {
                        WriteResult(idElem, static w => w.WriteNullValue());
                    }

                    break;

                case "exit":
                    return _shutdownRequested ? 0 : 1;

                case "workspace/didChangeConfiguration":
                    if (hasParams)
                    {
                        ApplyConfiguration(paramsElem);
                        ReanalyzeAllAndPublish();
                    }

                    break;

                case "textDocument/didOpen":
                    if (hasParams)
                    {
                        HandleDidOpen(paramsElem);
                    }

                    break;

                case "textDocument/didChange":
                    if (hasParams)
                    {
                        HandleDidChange(paramsElem);
                    }

                    break;

                case "textDocument/didSave":
                    if (hasParams)
                    {
                        HandleDidSave(paramsElem);
                    }

                    break;

                case "textDocument/didClose":
                    if (hasParams)
                    {
                        HandleDidClose(paramsElem);
                    }

                    break;

                case "textDocument/semanticTokens/full":
                    if (hasId && hasParams)
                    {
                        HandleSemanticTokensFull(idElem, paramsElem);
                    }

                    break;

                case "textDocument/hover":
                    if (hasId && hasParams)
                    {
                        HandleHover(idElem, paramsElem);
                    }

                    break;

                case "textDocument/completion":
                    if (hasId && hasParams)
                    {
                        HandleCompletion(idElem, paramsElem);
                    }

                    break;

                case "textDocument/definition":
                    if (hasId && hasParams)
                    {
                        HandleDefinition(idElem, paramsElem);
                    }

                    break;

                case "textDocument/documentSymbol":
                    if (hasId && hasParams)
                    {
                        HandleDocumentSymbol(idElem, paramsElem);
                    }

                    break;

                case "textDocument/inlayHint":
                    if (hasId && hasParams)
                    {
                        HandleInlayHint(idElem, paramsElem);
                    }

                    break;

                case "textDocument/codeAction":
                    if (hasId && hasParams)
                    {
                        HandleCodeAction(idElem, paramsElem);
                    }

                    break;

                case "calc/preview":
                    if (hasId && hasParams)
                    {
                        HandleCalcPreview(idElem, paramsElem);
                    }

                    break;

                default:
                    if (hasId)
                    {
                        WriteError(idElem, -32601, $"Method not found: {method}");
                    }

                    break;
            }
        }
    }

    private void HandleInitialize(JsonElement id, JsonElement initParams)
    {
        if (initParams.ValueKind == JsonValueKind.Object
            && initParams.TryGetProperty("initializationOptions", out var initOpts))
        {
            ApplyOptionsObject(initOpts);
        }

        WriteResult(id, static w =>
        {
            w.WriteStartObject();
            w.WritePropertyName("serverInfo");
            w.WriteStartObject();
            w.WriteString("name", "calc-lsp");
            w.WriteString("version", "1.0.0");
            w.WriteEndObject();

            w.WritePropertyName("capabilities");
            w.WriteStartObject();
            w.WriteNumber("textDocumentSync", 1); // Full document sync
            w.WriteBoolean("hoverProvider", true);
            w.WriteBoolean("definitionProvider", true);
            w.WriteBoolean("documentSymbolProvider", true);
            w.WriteBoolean("inlayHintProvider", true);
            w.WriteBoolean("codeActionProvider", true);

            w.WritePropertyName("completionProvider");
            w.WriteStartObject();
            w.WritePropertyName("triggerCharacters");
            w.WriteStartArray();
            w.WriteStringValue(" ");
            w.WriteStringValue(">");
            w.WriteStringValue(":");
            w.WriteStringValue("/");
            w.WriteStringValue("*");
            w.WriteStringValue(".");
            w.WriteEndArray();
            w.WriteEndObject();

            w.WritePropertyName("semanticTokensProvider");
            w.WriteStartObject();
            w.WritePropertyName("legend");
            w.WriteStartObject();
            w.WritePropertyName("tokenTypes");
            w.WriteStartArray();
            foreach (var name in DocumentAnalyzer.SemanticTokenTypeNames)
            {
                w.WriteStringValue(name);
            }

            w.WriteEndArray();
            w.WritePropertyName("tokenModifiers");
            w.WriteStartArray();
            foreach (var mod in DocumentAnalyzer.SemanticTokenModifierNames)
            {
                w.WriteStringValue(mod);
            }

            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteBoolean("full", true);
            w.WriteEndObject();

            w.WriteEndObject(); // capabilities
            w.WriteEndObject();
        });
    }

    private void ApplyConfiguration(JsonElement configParams)
    {
        if (configParams.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (configParams.TryGetProperty("settings", out var settings))
        {
            if (settings.ValueKind == JsonValueKind.Object && settings.TryGetProperty("calc", out var calcSec))
            {
                if (calcSec.ValueKind == JsonValueKind.Object && calcSec.TryGetProperty("lsp", out var lspSec))
                {
                    ApplyOptionsObject(lspSec);
                }
                else
                {
                    ApplyOptionsObject(calcSec);
                }
            }
            else
            {
                ApplyOptionsObject(settings);
            }
        }
    }

    private void ApplyOptionsObject(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var inline = _options.InlineResults;
        var timeoutMs = _options.EvalTimeoutMs;
        var loadMode = _options.EvaluateLoads;

        if (obj.TryGetProperty("inlineResults", out var ir) && ir.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            inline = ir.GetBoolean();
        }

        if (obj.TryGetProperty("evalTimeoutMs", out var tm) && tm.ValueKind == JsonValueKind.Number && tm.TryGetInt32(out var ms) && ms >= 10)
        {
            timeoutMs = ms;
        }

        if (obj.TryGetProperty("evaluateLoads", out var el) && el.ValueKind == JsonValueKind.String)
        {
            loadMode = el.GetString() switch
            {
                "off" => LoadEvaluationMode.Off,
                _ => LoadEvaluationMode.Cached,
            };
        }

        _options = new LspOptions(inline, timeoutMs, loadMode);
    }

    private void HandleDidOpen(JsonElement p)
    {
        if (!p.TryGetProperty("textDocument", out var td))
        {
            return;
        }

        var uri = td.GetProperty("uri").GetString() ?? string.Empty;
        var text = td.GetProperty("text").GetString() ?? string.Empty;
        AnalyzeAndPublish(uri, text);
    }

    private void HandleDidChange(JsonElement p)
    {
        if (!p.TryGetProperty("textDocument", out var td) || !p.TryGetProperty("contentChanges", out var changes))
        {
            return;
        }

        var uri = td.GetProperty("uri").GetString() ?? string.Empty;
        if (changes.ValueKind == JsonValueKind.Array && changes.GetArrayLength() > 0)
        {
            var lastChange = changes[changes.GetArrayLength() - 1];
            if (lastChange.TryGetProperty("text", out var textElem) && textElem.ValueKind == JsonValueKind.String)
            {
                AnalyzeAndPublish(uri, textElem.GetString() ?? string.Empty);
            }
        }
    }

    private void HandleDidSave(JsonElement p)
    {
        if (!p.TryGetProperty("textDocument", out var td))
        {
            return;
        }

        var uri = td.GetProperty("uri").GetString() ?? string.Empty;
        if (p.TryGetProperty("text", out var textElem) && textElem.ValueKind == JsonValueKind.String)
        {
            AnalyzeAndPublish(uri, textElem.GetString() ?? string.Empty);
        }
        else if (_documents.TryGetValue(uri, out var existing))
        {
            AnalyzeAndPublish(uri, existing.Text);
        }
    }

    private void HandleDidClose(JsonElement p)
    {
        if (!p.TryGetProperty("textDocument", out var td))
        {
            return;
        }

        var uri = td.GetProperty("uri").GetString() ?? string.Empty;
        _documents.Remove(uri);
        PublishDiagnostics(uri, ImmutableArray<DiagnosticItem>.Empty);
    }

    private void ReanalyzeAllAndPublish()
    {
        foreach (var (uri, doc) in _documents.ToList())
        {
            AnalyzeAndPublish(uri, doc.Text);
        }
    }

    private void AnalyzeAndPublish(string uri, string text)
    {
        var resolver = BuildImportResolverForUri(uri);
        var analyzed = DocumentAnalyzer.Analyze(text, _options, resolver);
        _documents[uri] = new OpenDocument(uri, text, analyzed);
        PublishDiagnostics(uri, analyzed.Diagnostics);
    }

    private void PublishDiagnostics(string uri, ImmutableArray<DiagnosticItem> diagnostics)
    {
        WriteNotification("textDocument/publishDiagnostics", w =>
        {
            w.WriteStartObject();
            w.WriteString("uri", uri);
            w.WritePropertyName("diagnostics");
            w.WriteStartArray();
            foreach (var d in diagnostics)
            {
                WriteDiagnostic(w, d);
            }

            w.WriteEndArray();
            w.WriteEndObject();
        });
    }

    private void HandleSemanticTokensFull(JsonElement id, JsonElement p)
    {
        if (!TryGetDocument(p, out var doc))
        {
            WriteResult(id, static w =>
            {
                w.WriteStartObject();
                w.WritePropertyName("data");
                w.WriteStartArray();
                w.WriteEndArray();
                w.WriteEndObject();
            });
            return;
        }

        var data = doc.Analyzed.GetSemanticTokensData();
        WriteResult(id, w =>
        {
            w.WriteStartObject();
            w.WritePropertyName("data");
            w.WriteStartArray();
            foreach (var n in data)
            {
                w.WriteNumberValue(n);
            }

            w.WriteEndArray();
            w.WriteEndObject();
        });
    }

    private void HandleHover(JsonElement id, JsonElement p)
    {
        if (!TryGetDocument(p, out var doc) || !TryReadPosition(p, "position", out var pos))
        {
            WriteResult(id, static w => w.WriteNullValue());
            return;
        }

        var hover = doc.Analyzed.GetHover(pos);
        if (hover is null)
        {
            WriteResult(id, static w => w.WriteNullValue());
            return;
        }

        WriteResult(id, w =>
        {
            w.WriteStartObject();
            w.WritePropertyName("contents");
            w.WriteStartObject();
            w.WriteString("kind", "markdown");
            w.WriteString("value", hover.Markdown);
            w.WriteEndObject();
            w.WritePropertyName("range");
            WriteRange(w, hover.Range);
            w.WriteEndObject();
        });
    }

    private void HandleCompletion(JsonElement id, JsonElement p)
    {
        if (!TryGetDocument(p, out var doc) || !TryReadPosition(p, "position", out var pos))
        {
            WriteResult(id, static w =>
            {
                w.WriteStartArray();
                w.WriteEndArray();
            });
            return;
        }

        var items = doc.Analyzed.GetCompletions(pos);
        WriteResult(id, w =>
        {
            w.WriteStartArray();
            foreach (var item in items)
            {
                w.WriteStartObject();
                w.WriteString("label", item.Label);
                w.WriteNumber("kind", (int)item.Kind);
                w.WriteString("detail", item.Detail);
                if (item.Documentation is not null)
                {
                    w.WritePropertyName("documentation");
                    w.WriteStartObject();
                    w.WriteString("kind", "markdown");
                    w.WriteString("value", item.Documentation);
                    w.WriteEndObject();
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
        });
    }

    private void HandleDefinition(JsonElement id, JsonElement p)
    {
        if (!TryGetDocument(p, out var doc) || !TryReadPosition(p, "position", out var pos))
        {
            WriteResult(id, static w => w.WriteNullValue());
            return;
        }

        var range = doc.Analyzed.GetDefinition(pos);
        if (range is not { } r)
        {
            WriteResult(id, static w => w.WriteNullValue());
            return;
        }

        WriteResult(id, w =>
        {
            w.WriteStartObject();
            w.WriteString("uri", doc.Uri);
            w.WritePropertyName("range");
            WriteRange(w, r);
            w.WriteEndObject();
        });
    }

    private void HandleDocumentSymbol(JsonElement id, JsonElement p)
    {
        if (!TryGetDocument(p, out var doc))
        {
            WriteResult(id, static w =>
            {
                w.WriteStartArray();
                w.WriteEndArray();
            });
            return;
        }

        WriteResult(id, w =>
        {
            w.WriteStartArray();
            foreach (var sym in doc.Analyzed.Symbols)
            {
                w.WriteStartObject();
                w.WriteString("name", sym.Name);
                w.WriteString("detail", sym.Detail);
                w.WriteNumber("kind", (int)sym.Kind);
                w.WritePropertyName("range");
                WriteRange(w, sym.Range);
                w.WritePropertyName("selectionRange");
                WriteRange(w, sym.SelectionRange);
                w.WriteEndObject();
            }

            w.WriteEndArray();
        });
    }

    private void HandleInlayHint(JsonElement id, JsonElement p)
    {
        if (!TryGetDocument(p, out var doc))
        {
            WriteResult(id, static w =>
            {
                w.WriteStartArray();
                w.WriteEndArray();
            });
            return;
        }

        LspRange? visibleRange = TryReadRange(p, "range", out var r) ? r : null;
        var hints = doc.Analyzed.GetInlayHints(visibleRange);

        WriteResult(id, w =>
        {
            w.WriteStartArray();
            foreach (var hint in hints)
            {
                w.WriteStartObject();
                w.WritePropertyName("position");
                WritePosition(w, hint.Position);
                w.WriteString("label", hint.Label);
                w.WriteBoolean("paddingLeft", true);
                if (hint.Tooltip is not null)
                {
                    w.WriteString("tooltip", hint.Tooltip);
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
        });
    }

    private void HandleCodeAction(JsonElement id, JsonElement p)
    {
        if (!TryGetDocument(p, out var doc) || !TryReadRange(p, "range", out var range))
        {
            WriteResult(id, static w =>
            {
                w.WriteStartArray();
                w.WriteEndArray();
            });
            return;
        }

        var actions = doc.Analyzed.GetCodeActions(range);
        WriteResult(id, w =>
        {
            w.WriteStartArray();
            foreach (var act in actions)
            {
                w.WriteStartObject();
                w.WriteString("title", act.Title);
                w.WriteString("kind", "quickfix");
                w.WriteBoolean("isPreferred", true);
                w.WritePropertyName("diagnostics");
                w.WriteStartArray();
                WriteDiagnostic(w, act.Diagnostic);
                w.WriteEndArray();

                w.WritePropertyName("edit");
                w.WriteStartObject();
                w.WritePropertyName("changes");
                w.WriteStartObject();
                w.WritePropertyName(doc.Uri);
                w.WriteStartArray();
                w.WriteStartObject();
                w.WritePropertyName("range");
                WriteRange(w, act.EditRange);
                w.WriteString("newText", act.NewText);
                w.WriteEndObject();
                w.WriteEndArray();
                w.WriteEndObject();
                w.WriteEndObject();

                w.WriteEndObject();
            }

            w.WriteEndArray();
        });
    }

    private void HandleCalcPreview(JsonElement id, JsonElement p)
    {
        var stylesheet = HtmlDocumentRenderer.GetNotebookStylesheet();

        if (!TryGetDocument(p, out var doc))
        {
            var requestedUri = p.ValueKind == JsonValueKind.Object
                && p.TryGetProperty("textDocument", out var td)
                && td.TryGetProperty("uri", out var uriProp)
                && uriProp.ValueKind == JsonValueKind.String
                ? uriProp.GetString() ?? string.Empty
                : string.Empty;
            var fallbackTitle = ExtractDisplayFileName(requestedUri);

            WriteResult(id, w =>
            {
                w.WriteStartObject();
                w.WriteString("uri", requestedUri);
                if (fallbackTitle is not null)
                {
                    w.WriteString("title", fallbackTitle);
                }
                else
                {
                    w.WriteNull("title");
                }

                w.WriteString("bodyHtml", string.Empty);
                w.WriteString("stylesheet", stylesheet);
                w.WriteString("standaloneHtml", string.Empty);
                w.WriteString("markdown", string.Empty);
                w.WriteNumber("cellCount", 0);
                w.WritePropertyName("items");
                w.WriteStartArray();
                w.WriteEndArray();
                w.WriteEndObject();
            });
            return;
        }

        var notebook = doc.Analyzed.Notebook;
        var effectiveTitle = !string.IsNullOrWhiteSpace(notebook.Title)
            ? notebook.Title
            : ExtractDisplayFileName(doc.Uri);
        var bodyHtml = HtmlDocumentRenderer.RenderBodyFragment(
            notebook,
            new HtmlRenderOptions(TitleOverride: effectiveTitle, IncludeToolbar: false));
        var standaloneHtml = HtmlDocumentRenderer.Render(
            notebook,
            new HtmlRenderOptions(TitleOverride: effectiveTitle));
        var markdown = MarkdownDocumentRenderer.Render(notebook);
        var cellCount = notebook.Blocks.Count(static b => b is CellBlock);

        WriteResult(id, w =>
        {
            w.WriteStartObject();
            w.WriteString("uri", doc.Uri);
            if (effectiveTitle is not null)
            {
                w.WriteString("title", effectiveTitle);
            }
            else
            {
                w.WriteNull("title");
            }

            w.WriteString("bodyHtml", bodyHtml);
            w.WriteString("stylesheet", stylesheet);
            w.WriteString("standaloneHtml", standaloneHtml);
            w.WriteString("markdown", markdown);
            w.WriteNumber("cellCount", cellCount);
            w.WritePropertyName("items");
            w.WriteStartArray();
            foreach (var item in doc.Analyzed.PreviewItems)
            {
                w.WriteStartObject();
                w.WriteNumber("line", item.Line);
                w.WriteString("expression", item.Expression);
                if (item.BindingName is not null)
                {
                    w.WriteString("bindingName", item.BindingName);
                }

                w.WriteString("kind", item.Kind);
                w.WriteString("text", item.Text);
                if (item.Unit is not null)
                {
                    w.WriteString("unit", item.Unit);
                }

                if (item.MatrixRows is { } rows)
                {
                    w.WritePropertyName("matrixRows");
                    w.WriteStartArray();
                    foreach (var row in rows)
                    {
                        w.WriteStartArray();
                        foreach (var cell in row)
                        {
                            w.WriteStringValue(cell);
                        }

                        w.WriteEndArray();
                    }

                    w.WriteEndArray();
                }

                if (item.Svg is not null)
                {
                    w.WriteString("svg", item.Svg);
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        });
    }

    private static string? ExtractDisplayFileName(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return null;
        }

        var localPath = TryUriToLocalPath(uri);
        if (!string.IsNullOrEmpty(localPath))
        {
            var fileName = Path.GetFileName(localPath);
            return string.IsNullOrEmpty(fileName) ? null : fileName;
        }

        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && !string.IsNullOrEmpty(parsed.AbsolutePath))
        {
            var fileName = Path.GetFileName(Uri.UnescapeDataString(parsed.AbsolutePath));
            return string.IsNullOrEmpty(fileName) ? null : fileName;
        }

        var fallback = Path.GetFileName(uri);
        return string.IsNullOrEmpty(fallback) ? null : fallback;
    }

    private Func<string, ImportResult>? BuildImportResolverForUri(string uri)
    {
        if (_options.EvaluateLoads == LoadEvaluationMode.Off)
        {
            return null;
        }

        var localPath = TryUriToLocalPath(uri);
        if (localPath is null)
        {
            return null;
        }

        var baseDir = Path.GetDirectoryName(localPath);
        if (string.IsNullOrEmpty(baseDir))
        {
            return null;
        }

        return BuildScopedResolver(baseDir, ImmutableHashSet<string>.Empty.Add(Path.GetFullPath(localPath)));
    }

    private Func<string, ImportResult> BuildScopedResolver(string baseDir, ImmutableHashSet<string> loadStack) =>
        rawPath =>
        {
            var resolved = Path.IsPathRooted(rawPath) ? rawPath : Path.Combine(baseDir, rawPath);
            var full = Path.GetFullPath(resolved);

            if (loadStack.Contains(full))
            {
                throw new CalcError(ErrorKind.CircularLoad, SourceSpan.None, $"circular load detected for '{rawPath}'");
            }

            if (!File.Exists(full))
            {
                throw new CalcError(ErrorKind.FileNotFound, SourceSpan.None, $"file not found: '{rawPath}'");
            }

            var info = new FileInfo(full);
            if (_importCache.TryGetValue(full, out var cached)
                && cached.LastWriteUtc == info.LastWriteTimeUtc
                && cached.Length == info.Length)
            {
                return cached.Result;
            }

            var kind = DataImporter.Classify(full);
            ImportResult result;
            switch (kind)
            {
                case DataImporter.ImportKind.Calc:
                    {
                        var text = File.ReadAllText(full, Encoding.UTF8);
                        var nestedDir = Path.GetDirectoryName(full) ?? baseDir;
                        result = new ImportResult(
                            full,
                            ImmutableArray<(string, Calc.Core.Types.CalcValue)>.Empty,
                            ScriptSource: text,
                            NestedResolver: BuildScopedResolver(nestedDir, loadStack.Add(full)));
                        break;
                    }

                case DataImporter.ImportKind.Csv:
                case DataImporter.ImportKind.Tsv:
                    {
                        var text = File.ReadAllText(full, Encoding.UTF8);
                        var parseResult = DataImporter.ProcessData(text, kind);
                        var bindings = parseResult.Columns
                            .Select(c => (c.Name, (Calc.Core.Types.CalcValue)c.Values))
                            .ToImmutableArray();
                        result = new ImportResult(full, bindings);
                        break;
                    }

                case DataImporter.ImportKind.Json:
                    {
                        var text = File.ReadAllText(full, Encoding.UTF8);
                        var stem = Path.GetFileNameWithoutExtension(full);
                        var jsonResult = DataImporter.ProcessJson(text, stem);
                        var bindings = jsonResult.Bindings
                            .Select(b => (b.Name, b.Value))
                            .Concat(jsonResult.SafeColumns.Select(c => (c.Name, (Calc.Core.Types.CalcValue)c.Values)))
                            .ToImmutableArray();
                        result = new ImportResult(full, bindings);
                        break;
                    }

                default:
                    throw new CalcError(
                        ErrorKind.UnsupportedFormat,
                        SourceSpan.None,
                        $"unsupported file format for '{rawPath}'");
            }

            _importCache[full] = new CachedImport(info.LastWriteTimeUtc, info.Length, result);
            return result;
        };

    private static string? TryUriToLocalPath(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile)
        {
            return parsed.LocalPath;
        }

        return null;
    }

    private bool TryGetDocument(JsonElement p, out OpenDocument doc)
    {
        if (p.ValueKind == JsonValueKind.Object
            && p.TryGetProperty("textDocument", out var td)
            && td.TryGetProperty("uri", out var uriProp)
            && uriProp.ValueKind == JsonValueKind.String
            && _documents.TryGetValue(uriProp.GetString()!, out doc!))
        {
            return true;
        }

        doc = null!;
        return false;
    }

    private static bool TryReadPosition(JsonElement p, string propName, out LspPosition pos)
    {
        if (p.ValueKind == JsonValueKind.Object
            && p.TryGetProperty(propName, out var elem)
            && elem.ValueKind == JsonValueKind.Object
            && elem.TryGetProperty("line", out var lineProp)
            && elem.TryGetProperty("character", out var charProp))
        {
            pos = new LspPosition(lineProp.GetInt32(), charProp.GetInt32());
            return true;
        }

        pos = default;
        return false;
    }

    private static bool TryReadRange(JsonElement p, string propName, out LspRange range)
    {
        if (p.ValueKind == JsonValueKind.Object
            && p.TryGetProperty(propName, out var elem)
            && TryReadPosition(elem, "start", out var start)
            && TryReadPosition(elem, "end", out var end))
        {
            range = new LspRange(start, end);
            return true;
        }

        range = default;
        return false;
    }

    private static void WriteDiagnostic(Utf8JsonWriter w, DiagnosticItem d)
    {
        w.WriteStartObject();
        w.WritePropertyName("range");
        WriteRange(w, d.Range);
        w.WriteNumber("severity", (int)d.Severity);
        w.WriteString("code", d.Code);
        w.WriteString("source", "calc");
        w.WriteString("message", d.Message);
        if (d.Suggestion is not null)
        {
            w.WritePropertyName("data");
            w.WriteStartObject();
            w.WriteString("suggestion", d.Suggestion);
            w.WriteEndObject();
        }

        w.WriteEndObject();
    }

    private static void WriteRange(Utf8JsonWriter w, LspRange r)
    {
        w.WriteStartObject();
        w.WritePropertyName("start");
        WritePosition(w, r.Start);
        w.WritePropertyName("end");
        WritePosition(w, r.End);
        w.WriteEndObject();
    }

    private static void WritePosition(Utf8JsonWriter w, LspPosition p)
    {
        w.WriteStartObject();
        w.WriteNumber("line", p.Line);
        w.WriteNumber("character", p.Character);
        w.WriteEndObject();
    }

    private void WriteResult(JsonElement id, Action<Utf8JsonWriter> writeValue)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("jsonrpc", "2.0");
            w.WritePropertyName("id");
            id.WriteTo(w);
            w.WritePropertyName("result");
            writeValue(w);
            w.WriteEndObject();
        }

        WriteFramedMessage(ms.ToArray());
    }

    private void WriteError(JsonElement id, int code, string message)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("jsonrpc", "2.0");
            w.WritePropertyName("id");
            id.WriteTo(w);
            w.WritePropertyName("error");
            w.WriteStartObject();
            w.WriteNumber("code", code);
            w.WriteString("message", message);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        WriteFramedMessage(ms.ToArray());
    }

    private void WriteNotification(string method, Action<Utf8JsonWriter> writeParams)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("jsonrpc", "2.0");
            w.WriteString("method", method);
            w.WritePropertyName("params");
            writeParams(w);
            w.WriteEndObject();
        }

        WriteFramedMessage(ms.ToArray());
    }

    private void WriteFramedMessage(byte[] body)
    {
        var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        _output.Write(header, 0, header.Length);
        _output.Write(body, 0, body.Length);
        _output.Flush();
    }

    private static byte[]? ReadMessage(Stream input)
    {
        var contentLength = -1;
        while (true)
        {
            var line = ReadHeaderLine(input);
            if (line is null)
            {
                return null;
            }

            if (line.Length == 0)
            {
                break;
            }

            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                var valueText = line["Content-Length:".Length..].Trim();
                if (int.TryParse(valueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0)
                {
                    contentLength = parsed;
                }
            }
        }

        if (contentLength < 0)
        {
            return null;
        }

        var buffer = new byte[contentLength];
        var read = 0;
        while (read < contentLength)
        {
            var n = input.Read(buffer, read, contentLength - read);
            if (n <= 0)
            {
                return null;
            }

            read += n;
        }

        return buffer;
    }

    private static string? ReadHeaderLine(Stream input)
    {
        var bytes = new List<byte>(64);
        while (true)
        {
            var b = input.ReadByte();
            if (b < 0)
            {
                return bytes.Count == 0 ? null : Encoding.ASCII.GetString(bytes.ToArray());
            }

            if (b == '\n')
            {
                if (bytes.Count > 0 && bytes[^1] == '\r')
                {
                    bytes.RemoveAt(bytes.Count - 1);
                }

                return Encoding.ASCII.GetString(bytes.ToArray());
            }

            bytes.Add((byte)b);
        }
    }

    private sealed record OpenDocument(string Uri, string Text, AnalyzedDocument Analyzed);

    private sealed record CachedImport(DateTime LastWriteUtc, long Length, ImportResult Result);
}
