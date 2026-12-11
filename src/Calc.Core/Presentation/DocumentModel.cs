using System.Collections.Immutable;
using Calc.Core.Evaluation;

namespace Calc.Core.Presentation;

/// <summary>
/// Semantic kind of a prose block extracted from comments in a <c>.calc</c> document.
/// </summary>
public enum ProseKind
{
    /// <summary>Document title (<c># @title ...</c> or promoted top-of-file heading).</summary>
    Title,

    /// <summary>Section heading (<c>##</c>, <c>###</c>, or standalone pre-code heading comment).</summary>
    Heading,

    /// <summary>Markdown narrative paragraph or list block.</summary>
    Paragraph,

    /// <summary>Informational callout (<c># @note ...</c>).</summary>
    NoteCallout,

    /// <summary>Warning callout (<c># @warn ...</c>).</summary>
    WarnCallout,

    /// <summary>Horizontal thematic divider (<c># ---</c>).</summary>
    Divider,
}

/// <summary>
/// Immutable evaluated notebook representation of a <c>.calc</c> script,
/// ready for HTML, Markdown, or Webview rendering. Zero I/O.
/// </summary>
/// <param name="Title">Document title (from <c># @title</c> or promoted top comment), or <see langword="null"/>.</param>
/// <param name="Pragma">Leading <c>#!calc ...</c> header line, or <see langword="null"/>.</param>
/// <param name="Blocks">Ordered prose and evaluated calculation cells.</param>
/// <param name="Settings">Effective evaluation settings for the document.</param>
public sealed record CalcDocument(
    string? Title,
    string? Pragma,
    ImmutableArray<DocumentBlock> Blocks,
    CalcSettings Settings);

/// <summary>
/// Base type for an ordered block inside a <see cref="CalcDocument"/>.
/// Line indices are 0-based inclusive for direct IDE cursor sync and click-to-jump.
/// </summary>
/// <param name="StartLine">0-based inclusive starting source line.</param>
/// <param name="EndLine">0-based inclusive ending source line.</param>
public abstract record DocumentBlock(int StartLine, int EndLine);

/// <summary>
/// A narrative Markdown/comment block inside a <see cref="CalcDocument"/>.
/// </summary>
/// <param name="StartLine">0-based inclusive starting source line.</param>
/// <param name="EndLine">0-based inclusive ending source line.</param>
/// <param name="Kind">Semantic prose kind.</param>
/// <param name="RawMarkdown">Original comment text stripped of leading <c>#</c> prefixes.</param>
/// <param name="Html">Sanitized HTML fragment rendered from the Markdown prose.</param>
/// <param name="MarkdownText">Clean GFM Markdown text for the block.</param>
/// <param name="HeadingLevel">Heading depth (1–3) when <paramref name="Kind"/> is a heading or title; otherwise 0.</param>
public sealed record ProseBlock(
    int StartLine,
    int EndLine,
    ProseKind Kind,
    string RawMarkdown,
    string Html,
    string MarkdownText,
    int HeadingLevel = 0) : DocumentBlock(StartLine, EndLine);

/// <summary>
/// An executable calculation cell in a <see cref="CalcDocument"/>, carrying source text,
/// typeset MathML/LaTeX, evaluated output (or diagnostic), and presentation directives.
/// </summary>
/// <param name="StartLine">0-based inclusive starting source line.</param>
/// <param name="EndLine">0-based inclusive ending source line.</param>
/// <param name="CellIndex">1-based display index (<c>In [1]</c>, <c>In [2]</c>, ...).</param>
/// <param name="Source">Executable <c>.calc</c> source code for this cell.</param>
/// <param name="InlineComment">Optional trailing inline <c># ...</c> comment stripped from the code line.</param>
/// <param name="BindingName">Bound variable, function, or unit name, or <see langword="null"/> for bare expressions.</param>
/// <param name="IsHelperBinding"><see langword="true"/> for <c>let</c> bindings, function definitions, and <c>unit</c> definitions.</param>
/// <param name="IsHidden"><see langword="true"/> when preceded by <c># @hide</c>.</param>
/// <param name="IsCollapsed"><see langword="true"/> when preceded by <c># @collapse</c>.</param>
/// <param name="MathMl">Inline HTML5 MathML rendering of the statement AST.</param>
/// <param name="Latex">LaTeX rendering of the statement AST (without outer <c>$</c> delimiters).</param>
/// <param name="Output">Rich evaluated output metadata, or <see langword="null"/> for silent definitions or errors.</param>
/// <param name="Error">Captured lex, parse, or evaluation diagnostic, or <see langword="null"/> on success.</param>
/// <param name="Warnings">Non-fatal evaluation warnings emitted for this statement.</param>
public sealed record CellBlock(
    int StartLine,
    int EndLine,
    int CellIndex,
    string Source,
    string? InlineComment,
    string? BindingName,
    bool IsHelperBinding,
    bool IsHidden,
    bool IsCollapsed,
    string MathMl,
    string Latex,
    CellOutput? Output,
    CellDiagnostic? Error,
    ImmutableArray<string> Warnings) : DocumentBlock(StartLine, EndLine);

/// <summary>
/// Compact statistical summary and sparkline preview for long vectors (<c>Length &gt; 10</c>).
/// </summary>
/// <param name="Count">Total element count.</param>
/// <param name="Min">Formatted minimum finite element (or <c>"—"</c> when non-numeric).</param>
/// <param name="Max">Formatted maximum finite element (or <c>"—"</c> when non-numeric).</param>
/// <param name="Mean">Formatted arithmetic mean of finite elements (or <c>"—"</c> when non-numeric).</param>
/// <param name="SparklinePoints">Downsampled normalized points in <c>[0, 1]</c> (at most 48 points).</param>
/// <param name="PreviewItems">Formatted first elements (up to 6) for quick inspection.</param>
public sealed record VectorSummary(
    int Count,
    string Min,
    string Max,
    string Mean,
    ImmutableArray<double> SparklinePoints,
    ImmutableArray<string> PreviewItems);

/// <summary>
/// Structured preview of a matrix value for MathML bracket or scrollable HTML/GFM table rendering.
/// </summary>
/// <param name="Rows">Total row count of the full matrix.</param>
/// <param name="Cols">Total column count of the full matrix.</param>
/// <param name="Cells">Formatted row-major preview cells (capped at 20 × 20).</param>
/// <param name="Truncated"><see langword="true"/> when the matrix exceeds the 20 × 20 preview cap.</param>
/// <param name="IsSmallMathMatrix"><see langword="true"/> when <c>Rows &lt;= 8 &amp;&amp; Cols &lt;= 8</c>.</param>
public sealed record MatrixPreview(
    int Rows,
    int Cols,
    ImmutableArray<ImmutableArray<string>> Cells,
    bool Truncated,
    bool IsSmallMathMatrix);

/// <summary>
/// Tabular preview for a columnar record whose fields are equal-length vectors (e.g. <c>ode</c> <c>{ t, y }</c>).
/// </summary>
/// <param name="Headers">Column header labels (including expanded vector components and units).</param>
/// <param name="Rows">Formatted data rows (capped at 50 rows).</param>
/// <param name="TotalRows">Total number of rows in the underlying record vectors.</param>
/// <param name="Truncated"><see langword="true"/> when <paramref name="TotalRows"/> exceeds the preview cap.</param>
public sealed record ColumnarTablePreview(
    ImmutableArray<string> Headers,
    ImmutableArray<ImmutableArray<string>> Rows,
    int TotalRows,
    bool Truncated);

/// <summary>
/// Structured preview of a record value, carrying both key–value property fields and an
/// optional columnar data table when all fields are equal-length vectors (<c>Length &gt;= 2</c>).
/// </summary>
/// <param name="Fields">Ordered key–value property summaries.</param>
/// <param name="ColumnarTable">Optional columnar table preview, or <see langword="null"/> for general records.</param>
public sealed record RecordPreview(
    ImmutableArray<(string Key, string Value, string? Unit)> Fields,
    ColumnarTablePreview? ColumnarTable = null);

/// <summary>
/// Rich presentation model for an evaluated <see cref="Types.CalcValue"/>.
/// </summary>
/// <param name="Kind">Normalized kind token (<c>scalar</c>, <c>uncertain</c>, <c>complex</c>, <c>vector</c>, <c>matrix</c>, <c>record</c>, <c>plot</c>, <c>string</c>, <c>boolean</c>, <c>function</c>).</param>
/// <param name="FormattedText">Standard formatted value text.</param>
/// <param name="Unit">User-facing unit display string, or <see langword="null"/> when dimensionless.</param>
/// <param name="SiDimension">Human-readable base SI dimension (e.g. <c>kg·m²/s²</c>) for hover tooltips, or <see langword="null"/>.</param>
/// <param name="RelativeErrorText">Formatted relative uncertainty badge (e.g. <c>±2.69%</c>) for uncertain values, or <see langword="null"/>.</param>
/// <param name="PolarText">Formatted polar badge (e.g. <c>5 ∠ 53.13°</c>) for complex values, or <see langword="null"/>.</param>
/// <param name="VectorStats">Statistical summary and sparkline for vectors with <c>Length &gt; 10</c>.</param>
/// <param name="ShortVectorItems">Individual formatted items for short vectors (<c>Length &lt;= 10</c>).</param>
/// <param name="Matrix">Matrix preview payload when <paramref name="Kind"/> is <c>matrix</c>.</param>
/// <param name="Record">Record preview payload when <paramref name="Kind"/> is <c>record</c>.</param>
/// <param name="Svg">Standalone SVG markup when <paramref name="Kind"/> is <c>plot</c>.</param>
/// <param name="PlotSummary">Human-readable plot summary when <paramref name="Kind"/> is <c>plot</c>.</param>
/// <param name="BraillePlot">Unicode Braille rendering of the plot for plain-text/Markdown output.</param>
public sealed record CellOutput(
    string Kind,
    string FormattedText,
    string? Unit = null,
    string? SiDimension = null,
    string? RelativeErrorText = null,
    string? PolarText = null,
    VectorSummary? VectorStats = null,
    ImmutableArray<string>? ShortVectorItems = null,
    MatrixPreview? Matrix = null,
    RecordPreview? Record = null,
    string? Svg = null,
    string? PlotSummary = null,
    string? BraillePlot = null);

/// <summary>
/// Structured error diagnostic attached to a failed <see cref="CellBlock"/>.
/// </summary>
/// <param name="Code">Kebab-case error kind code (e.g. <c>division-by-zero</c>, <c>unit-mismatch</c>).</param>
/// <param name="Message">User-facing error message.</param>
/// <param name="Hint">Optional guidance hint.</param>
/// <param name="Suggestion">Optional concrete did-you-mean replacement.</param>
public sealed record CellDiagnostic(
    string Code,
    string Message,
    string? Hint = null,
    string? Suggestion = null);
