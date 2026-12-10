using System.Collections.Immutable;

namespace Calc.Lsp;

/// <summary>Zero-based UTF-16 position in a text document (LSP Position).</summary>
/// <param name="Line">Zero-based line number.</param>
/// <param name="Character">Zero-based UTF-16 character offset on the line.</param>
public readonly record struct LspPosition(int Line, int Character) : IComparable<LspPosition>
{
    /// <inheritdoc />
    public int CompareTo(LspPosition other)
    {
        var cmp = Line.CompareTo(other.Line);
        return cmp != 0 ? cmp : Character.CompareTo(other.Character);
    }
}

/// <summary>A half-open range <c>[Start, End)</c> in a text document (LSP Range).</summary>
/// <param name="Start">Inclusive start position.</param>
/// <param name="End">Exclusive end position.</param>
public readonly record struct LspRange(LspPosition Start, LspPosition End)
{
    /// <summary>Whether <paramref name="position"/> lies within <c>[Start, End]</c>.</summary>
    public bool Contains(LspPosition position) =>
        position.CompareTo(Start) >= 0 && position.CompareTo(End) <= 0;

    /// <summary>Whether this range intersects <paramref name="other"/>.</summary>
    public bool Overlaps(LspRange other) =>
        Start.CompareTo(other.End) <= 0 && other.Start.CompareTo(End) <= 0;
}

/// <summary>Semantic token types matching the LSP legend emitted on <c>initialize</c>.</summary>
public enum SemanticTokenKind
{
    /// <summary>Comments and <c>#!calc</c> headers.</summary>
    Comment = 0,

    /// <summary>Hard keywords, soft keywords (<c>unit</c>, <c>withUnit</c>, <c>load</c>), and directives.</summary>
    Keyword = 1,

    /// <summary>Integer, float, and complex literals.</summary>
    Number = 2,

    /// <summary>Double-quoted string literals.</summary>
    String = 3,

    /// <summary>Arithmetic, logical, comparison, conversion (<c>=&gt;</c>), and lambda (<c>-&gt;</c>) operators.</summary>
    Operator = 4,

    /// <summary>Built-in and user-defined physical units (e.g. <c>m</c>, <c>s</c>, <c>kJ</c>, <c>fortnight</c>).</summary>
    Type = 5,

    /// <summary>Built-in, higher-order, and user-defined functions.</summary>
    Function = 6,

    /// <summary>User <c>let</c> variables, <c>ans</c>, and built-in mathematical constants.</summary>
    Variable = 7,

    /// <summary>Function parameters, lambda parameters, and comprehension loop variables.</summary>
    Parameter = 8,
}

/// <summary>Bitmask of LSP semantic token modifiers.</summary>
[Flags]
public enum SemanticTokenModifiers
{
    /// <summary>No modifiers.</summary>
    None = 0,

    /// <summary>Declaration site (e.g. <c>let x</c>, <c>let f a =</c>, <c>unit u =</c>).</summary>
    Declaration = 1 << 0,

    /// <summary>Read-only / constant symbol (e.g. <c>pi</c>, <c>e</c>).</summary>
    Readonly = 1 << 1,

    /// <summary>Built-in standard library symbol (built-in function, constant, or unit).</summary>
    DefaultLibrary = 1 << 2,
}

/// <summary>A single classified semantic token in a document.</summary>
public readonly record struct SemanticToken(
    int Line,
    int Character,
    int Length,
    SemanticTokenKind Kind,
    SemanticTokenModifiers Modifiers = SemanticTokenModifiers.None);

/// <summary>Diagnostic severity matching LSP DiagnosticSeverity.</summary>
public enum DiagnosticSeverity
{
    /// <summary>Fatal syntax, type, unit, or runtime error.</summary>
    Error = 1,

    /// <summary>Non-fatal advisory warning.</summary>
    Warning = 2,

    /// <summary>Informational diagnostic.</summary>
    Information = 3,
}

/// <summary>A diagnostic emitted for a document.</summary>
public sealed record DiagnosticItem(
    LspRange Range,
    DiagnosticSeverity Severity,
    string Code,
    string Message,
    string? Hint = null,
    string? Suggestion = null);

/// <summary>Document symbol category.</summary>
public enum SymbolKind
{
    /// <summary>A <c>let</c> value binding.</summary>
    Variable = 13,

    /// <summary>A <c>let f x = ...</c> function definition.</summary>
    Function = 12,

    /// <summary>A <c>unit NAME = ...</c> custom unit definition.</summary>
    Unit = 26,
}

/// <summary>A top-level symbol declared in a document.</summary>
public sealed record SymbolInfo(
    string Name,
    SymbolKind Kind,
    string Detail,
    LspRange Range,
    LspRange SelectionRange);

/// <summary>Markdown hover payload anchored to a range.</summary>
public sealed record HoverInfo(string Markdown, LspRange Range);

/// <summary>Completion item kind (LSP CompletionItemKind subset).</summary>
public enum CompletionKind
{
    /// <summary>Built-in or user-defined function.</summary>
    Function = 3,

    /// <summary>User binding or local variable.</summary>
    Variable = 6,

    /// <summary>Physical unit.</summary>
    Unit = 11,

    /// <summary>Language keyword or directive.</summary>
    Keyword = 14,

    /// <summary>Built-in mathematical constant.</summary>
    Constant = 21,
}

/// <summary>A completion candidate returned by <see cref="AnalyzedDocument.GetCompletions"/>.</summary>
public sealed record CompletionEntry(
    string Label,
    CompletionKind Kind,
    string Detail,
    string? Documentation = null);

/// <summary>An inline evaluation result displayed as an LSP inlay hint.</summary>
public sealed record InlayHintItem(
    LspPosition Position,
    string Label,
    string? Tooltip = null);

/// <summary>A Quick Fix code action replacing a range with new text.</summary>
public sealed record CodeActionItem(
    string Title,
    LspRange EditRange,
    string NewText,
    DiagnosticItem Diagnostic);

/// <summary>A single evaluated statement item returned by the <c>calc/preview</c> LSP request.</summary>
/// <param name="Line">Zero-based source line where the statement starts.</param>
/// <param name="Expression">Trimmed source expression text.</param>
/// <param name="BindingName">Optional <c>let</c> binding name when the statement binds a variable.</param>
/// <param name="Kind">Value classification (<c>scalar</c>, <c>complex</c>, <c>vector</c>, <c>matrix</c>, <c>record</c>, <c>plot</c>, <c>string</c>, <c>boolean</c>, <c>function</c>, or <c>error</c>).</param>
/// <param name="Text">Human-readable summary or formatted value.</param>
/// <param name="Unit">Optional unit display name.</param>
/// <param name="MatrixRows">Formatted rows/cells when <paramref name="Kind"/> is <c>matrix</c> (capped at 50×50).</param>
/// <param name="Svg">Standalone responsive SVG markup when <paramref name="Kind"/> is <c>plot</c>.</param>
public sealed record PreviewItem(
    int Line,
    string Expression,
    string? BindingName,
    string Kind,
    string Text,
    string? Unit = null,
    ImmutableArray<ImmutableArray<string>>? MatrixRows = null,
    string? Svg = null);

/// <summary>How the LSP handles <c>load "path"</c> statements during background evaluation.</summary>
public enum LoadEvaluationMode
{
    /// <summary>Evaluate loads with an in-memory file cache keyed by path and mtime.</summary>
    Cached,

    /// <summary>Skip executing <c>load</c> statements during background LSP evaluation.</summary>
    Off,
}

/// <summary>Configuration options controlling document analysis and evaluation.</summary>
public sealed record LspOptions(
    bool InlineResults = true,
    int EvalTimeoutMs = 150,
    LoadEvaluationMode EvaluateLoads = LoadEvaluationMode.Cached)
{
    /// <summary>Default LSP analysis options.</summary>
    public static readonly LspOptions Default = new();
}
