using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;
using CalcProgram = Calc.Core.Ast.Program;

namespace Calc.Core.Presentation;

/// <summary>
/// Pure, zero-I/O builder that parses a <c>.calc</c> script into an evaluated notebook
/// <see cref="CalcDocument"/> containing prose blocks, directives, MathML/LaTeX equations,
/// rich typed outputs, and non-fatal error cells.
/// </summary>
public static class DocumentBuilder
{
    private const int ShortVectorMaxLength = 10;
    private const int VectorPreviewItemCount = 6;
    private const int SparklineMaxPoints = 48;
    private const int SmallMatrixMaxDim = 8;
    private const int MatrixPreviewMaxDim = 20;
    private const int RecordTableMaxRows = 50;

    /// <summary>
    /// Builds a <see cref="CalcDocument"/> by parsing prose comments/directives and
    /// evaluating statements sequentially in <paramref name="source"/>.
    /// </summary>
    /// <param name="source">Full text of the <c>.calc</c> script.</param>
    /// <param name="existingSession">Optional pre-configured session to evaluate within (reuses its bindings, units, and resolvers).</param>
    /// <param name="settings">Optional settings override applied before evaluation.</param>
    /// <param name="importResolver">Optional <c>load</c> resolver delegate for data/script files.</param>
    /// <param name="cancellation">Cancellation token to interrupt long-running evaluations.</param>
    /// <param name="evalTimeoutMs">Optional per-statement timeout in milliseconds (0 = unlimited).</param>
    /// <returns>The immutable evaluated <see cref="CalcDocument"/>.</returns>
    public static CalcDocument Build(
        string source,
        Session? existingSession = null,
        CalcSettings? settings = null,
        Func<string, ImportResult>? importResolver = null,
        CancellationToken cancellation = default,
        int evalTimeoutMs = 0)
    {
        ArgumentNullException.ThrowIfNull(source);

        var session = existingSession ?? new Session();
        if (settings is not null)
        {
            session.ApplySettings(settings);
        }

        if (importResolver is not null)
        {
            session.SetImportResolver(importResolver);
        }

        var currentSettings = session.Settings;
        var normalized = source.Replace("\r\n", "\n");
        var lines = normalized.Split('\n');

        string? pragma = null;
        string? title = null;
        var blocks = ImmutableArray.CreateBuilder<DocumentBlock>();

        var lineIdx = 0;
        if (lines.Length > 0 && lines[0].TrimStart().StartsWith("#!calc", StringComparison.Ordinal))
        {
            pragma = lines[0].Trim();
            lineIdx = 1;
        }

        var seenFirstCell = false;
        var pendingHidden = false;
        var pendingCollapsed = false;
        var cellIndex = 0;

        while (lineIdx < lines.Length)
        {
            if (cancellation.IsCancellationRequested)
            {
                break;
            }

            var rawLine = lines[lineIdx];
            var trimmed = rawLine.TrimStart();

            if (string.IsNullOrWhiteSpace(trimmed))
            {
                lineIdx++;
                continue;
            }

            // 1. Comment lines -> directives or prose blocks.
            if (trimmed.StartsWith('#'))
            {
                var content = StripCommentPrefix(trimmed);
                if (TryHandleDirective(
                        content,
                        lineIdx,
                        ref title,
                        ref pendingHidden,
                        ref pendingCollapsed,
                        blocks))
                {
                    lineIdx++;
                    continue;
                }

                if (IsDividerText(content))
                {
                    blocks.Add(new ProseBlock(lineIdx, lineIdx, ProseKind.Divider, "---", "<hr />", "---"));
                    lineIdx++;
                    continue;
                }

                if (TryExtractExplicitHeading(content, out var level, out var headingText))
                {
                    var headingHtml = $"<h{level}>{RenderMarkdownInline(headingText)}</h{level}>";
                    blocks.Add(new ProseBlock(
                        lineIdx,
                        lineIdx,
                        ProseKind.Heading,
                        content,
                        headingHtml,
                        headingText,
                        HeadingLevel: level));
                    lineIdx++;
                    continue;
                }

                // Collect contiguous plain comment lines (stopping at directives, explicit headings, or dividers).
                var startLine = lineIdx;
                var commentLines = new List<string>();
                while (lineIdx < lines.Length)
                {
                    var nextTrimmed = lines[lineIdx].TrimStart();
                    if (!nextTrimmed.StartsWith('#'))
                    {
                        break;
                    }

                    var nextContent = StripCommentPrefix(nextTrimmed);
                    if (IsDirective(nextContent) || IsDividerText(nextContent) || TryExtractExplicitHeading(nextContent, out _, out _))
                    {
                        break;
                    }

                    commentLines.Add(nextContent);
                    lineIdx++;
                }

                var endLine = lineIdx - 1;
                EmitPlainCommentProse(
                    commentLines,
                    startLine,
                    endLine,
                    lines,
                    seenFirstCell,
                    ref title,
                    blocks);
                continue;
            }

            // 2. Batch directives (:precision, :angle, :base).
            if (trimmed.StartsWith(':'))
            {
                ApplyBatchDirective(trimmed, ref currentSettings);
                session.ApplySettings(currentSettings);
                lineIdx++;
                continue;
            }

            // 3. Executable statement chunk (possibly multi-line).
            var chunkStart = lineIdx;
            var buffer = new StringBuilder();
            buffer.Append(rawLine);
            lineIdx++;

            while (lineIdx < lines.Length && InputCompleteness.Classify(buffer.ToString()) != Completeness.Complete)
            {
                buffer.Append('\n').Append(lines[lineIdx]);
                lineIdx++;
            }

            var chunkEnd = lineIdx - 1;
            while (chunkEnd > chunkStart && string.IsNullOrWhiteSpace(lines[chunkEnd]))
            {
                chunkEnd--;
            }

            var chunkText = JoinLines(lines, chunkStart, chunkEnd);
            var (codeSource, inlineComment) = SplitInlineComment(chunkText);

            seenFirstCell = true;
            EvaluateStatementChunk(
                codeSource,
                inlineComment,
                chunkStart,
                chunkEnd,
                session,
                currentSettings,
                evalTimeoutMs,
                cancellation,
                ref cellIndex,
                ref pendingHidden,
                ref pendingCollapsed,
                blocks);
        }

        return new CalcDocument(title, pragma, blocks.ToImmutable(), currentSettings);
    }

    // -------------------------------------------------------------------------
    // Comment, Directive, and Lightweight Markdown Processing
    // -------------------------------------------------------------------------

    private static string StripCommentPrefix(string trimmedCommentLine)
    {
        if (trimmedCommentLine.Length <= 1)
        {
            return string.Empty;
        }

        var afterHash = trimmedCommentLine[1..];
        return afterHash.StartsWith(' ') ? afterHash[1..] : afterHash;
    }

    private static bool IsDirective(string content)
    {
        var t = content.TrimStart();
        return t.StartsWith("@title", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("@hide", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("@collapse", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("@note", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("@warn", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryHandleDirective(
        string content,
        int lineIdx,
        ref string? title,
        ref bool pendingHidden,
        ref bool pendingCollapsed,
        ImmutableArray<DocumentBlock>.Builder blocks)
    {
        var t = content.Trim();
        if (TryMatchDirectivePrefix(t, "@title", out var titleArg))
        {
            title = titleArg;
            var html = $"<h1>{RenderMarkdownInline(titleArg)}</h1>";
            blocks.Add(new ProseBlock(lineIdx, lineIdx, ProseKind.Title, content, html, titleArg, HeadingLevel: 1));
            return true;
        }

        if (t.Equals("@hide", StringComparison.OrdinalIgnoreCase))
        {
            pendingHidden = true;
            return true;
        }

        if (t.Equals("@collapse", StringComparison.OrdinalIgnoreCase))
        {
            pendingCollapsed = true;
            return true;
        }

        if (TryMatchDirectivePrefix(t, "@note", out var noteArg))
        {
            var html = $"<p>{RenderMarkdownInline(noteArg)}</p>";
            blocks.Add(new ProseBlock(lineIdx, lineIdx, ProseKind.NoteCallout, content, html, noteArg));
            return true;
        }

        if (TryMatchDirectivePrefix(t, "@warn", out var warnArg))
        {
            var html = $"<p>{RenderMarkdownInline(warnArg)}</p>";
            blocks.Add(new ProseBlock(lineIdx, lineIdx, ProseKind.WarnCallout, content, html, warnArg));
            return true;
        }

        return false;
    }

    private static bool TryMatchDirectivePrefix(string text, string directive, out string argument)
    {
        if (text.StartsWith(directive, StringComparison.OrdinalIgnoreCase)
            && (text.Length == directive.Length || char.IsWhiteSpace(text[directive.Length])))
        {
            argument = text[directive.Length..].Trim();
            return true;
        }

        argument = string.Empty;
        return false;
    }

    private static bool IsDividerText(string content)
    {
        var t = content.Trim();
        if (t.Length < 3)
        {
            return false;
        }

        var ch = t[0];
        if (ch is not ('-' or '*' or '_'))
        {
            return false;
        }

        var count = 0;
        foreach (var c in t)
        {
            if (c == ch) count++;
            else if (!char.IsWhiteSpace(c)) return false;
        }

        return count >= 3;
    }

    private static bool TryExtractExplicitHeading(string content, out int level, out string text)
    {
        var t = content.TrimStart();
        if (t.StartsWith("###", StringComparison.Ordinal) && (t.Length == 3 || char.IsWhiteSpace(t[3])))
        {
            level = 3;
            text = t[3..].Trim();
            return true;
        }

        if (t.StartsWith("##", StringComparison.Ordinal) && (t.Length == 2 || char.IsWhiteSpace(t[2])))
        {
            level = 2;
            text = t[2..].Trim();
            return true;
        }

        level = 0;
        text = string.Empty;
        return false;
    }

    private static void EmitPlainCommentProse(
        List<string> commentLines,
        int startLine,
        int endLine,
        string[] allLines,
        bool seenFirstCell,
        ref string? title,
        ImmutableArray<DocumentBlock>.Builder blocks)
    {
        if (commentLines.Count == 0)
        {
            return;
        }

        if (commentLines.Count == 1)
        {
            var single = commentLines[0].Trim();
            if (single.Length == 0)
            {
                return;
            }

            // Promote top-of-file single-line comment before first code cell to Title.
            if (!seenFirstCell && title is null)
            {
                title = single;
                var html = $"<h1>{RenderMarkdownInline(single)}</h1>";
                blocks.Add(new ProseBlock(startLine, endLine, ProseKind.Title, single, html, single, HeadingLevel: 1));
                return;
            }

            // Promote standalone single-line comment separated by a blank line right before code to H3 heading.
            var precededByBreak = startLine == 0
                || string.IsNullOrWhiteSpace(allLines[startLine - 1])
                || allLines[startLine - 1].TrimStart().StartsWith("#!calc", StringComparison.Ordinal);
            var followedByCode = endLine + 1 < allLines.Length
                && !string.IsNullOrWhiteSpace(allLines[endLine + 1])
                && !allLines[endLine + 1].TrimStart().StartsWith('#');

            if (precededByBreak && followedByCode)
            {
                var html = $"<h3>{RenderMarkdownInline(single)}</h3>";
                blocks.Add(new ProseBlock(startLine, endLine, ProseKind.Heading, single, html, single, HeadingLevel: 3));
                return;
            }
        }

        var rawMarkdown = string.Join('\n', commentLines);
        var htmlBlock = RenderMarkdownBlock(commentLines);
        blocks.Add(new ProseBlock(startLine, endLine, ProseKind.Paragraph, rawMarkdown, htmlBlock, rawMarkdown));
    }

    /// <summary>
    /// Lightweight zero-dependency Markdown-to-HTML renderer for comment blocks,
    /// supporting headings, bold, italic, inline code, bullet/ordered lists, dividers,
    /// and strict HTML escaping.
    /// </summary>
    internal static string RenderMarkdownBlock(IReadOnlyList<string> lines)
    {
        var sb = new StringBuilder(128);
        var i = 0;

        while (i < lines.Count)
        {
            var line = lines[i].Trim();
            if (line.Length == 0)
            {
                i++;
                continue;
            }

            if (IsDividerText(line))
            {
                sb.Append("<hr />");
                i++;
                continue;
            }

            if (IsBulletItem(line, out _))
            {
                sb.Append("<ul>");
                while (i < lines.Count && IsBulletItem(lines[i].Trim(), out var itemText))
                {
                    sb.Append("<li>").Append(RenderMarkdownInline(itemText)).Append("</li>");
                    i++;
                }

                sb.Append("</ul>");
                continue;
            }

            if (IsOrderedItem(line, out _))
            {
                sb.Append("<ol>");
                while (i < lines.Count && IsOrderedItem(lines[i].Trim(), out var itemText))
                {
                    sb.Append("<li>").Append(RenderMarkdownInline(itemText)).Append("</li>");
                    i++;
                }

                sb.Append("</ol>");
                continue;
            }

            var paraLines = new List<string>();
            while (i < lines.Count)
            {
                var cur = lines[i].Trim();
                if (cur.Length == 0 || IsDividerText(cur) || IsBulletItem(cur, out _) || IsOrderedItem(cur, out _))
                {
                    break;
                }

                paraLines.Add(cur);
                i++;
            }

            if (paraLines.Count > 0)
            {
                sb.Append("<p>");
                for (var p = 0; p < paraLines.Count; p++)
                {
                    if (p > 0) sb.Append("<br />");
                    sb.Append(RenderMarkdownInline(paraLines[p]));
                }

                sb.Append("</p>");
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Renders inline Markdown (<c>**bold**</c>, <c>*italic*</c>, <c>`code`</c>) with strict HTML escaping.
    /// </summary>
    internal static string RenderMarkdownInline(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length + 16);
        var i = 0;
        while (i < text.Length)
        {
            // Inline code `...`
            if (text[i] == '`')
            {
                var close = text.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    sb.Append("<code>")
                      .Append(MathFormatter.EscapeHtml(text[(i + 1)..close]))
                      .Append("</code>");
                    i = close + 1;
                    continue;
                }
            }

            // Bold **...**
            if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '*')
            {
                var close = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    sb.Append("<strong>")
                      .Append(RenderMarkdownInline(text[(i + 2)..close]))
                      .Append("</strong>");
                    i = close + 2;
                    continue;
                }
            }

            // Italic *...*
            if (text[i] == '*')
            {
                var close = text.IndexOf('*', i + 1);
                if (close > i + 1)
                {
                    sb.Append("<em>")
                      .Append(RenderMarkdownInline(text[(i + 1)..close]))
                      .Append("</em>");
                    i = close + 1;
                    continue;
                }
            }

            AppendEscapedChar(sb, text[i]);
            i++;
        }

        return sb.ToString();
    }

    private static void AppendEscapedChar(StringBuilder sb, char ch)
    {
        switch (ch)
        {
            case '&': sb.Append("&amp;"); break;
            case '<': sb.Append("&lt;"); break;
            case '>': sb.Append("&gt;"); break;
            case '"': sb.Append("&quot;"); break;
            case '\'': sb.Append("&#39;"); break;
            default: sb.Append(ch); break;
        }
    }

    private static bool IsBulletItem(string trimmed, out string itemText)
    {
        if (trimmed.Length >= 2 && (trimmed[0] == '-' || trimmed[0] == '*') && char.IsWhiteSpace(trimmed[1]))
        {
            itemText = trimmed[2..].TrimStart();
            return true;
        }

        itemText = string.Empty;
        return false;
    }

    private static bool IsOrderedItem(string trimmed, out string itemText)
    {
        var idx = 0;
        while (idx < trimmed.Length && char.IsAsciiDigit(trimmed[idx]))
        {
            idx++;
        }

        if (idx > 0 && idx + 1 < trimmed.Length && trimmed[idx] == '.' && char.IsWhiteSpace(trimmed[idx + 1]))
        {
            itemText = trimmed[(idx + 2)..].TrimStart();
            return true;
        }

        itemText = string.Empty;
        return false;
    }

    // -------------------------------------------------------------------------
    // Batch Directives & Statement Chunk Evaluation
    // -------------------------------------------------------------------------

    private static void ApplyBatchDirective(string line, ref CalcSettings settings)
    {
        var hashIdx = line.IndexOf('#');
        var codePart = hashIdx >= 0 ? line[..hashIdx] : line;
        var parts = codePart.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return;
        }

        switch (parts[0])
        {
            case ":precision":
                if (int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) && p >= 1)
                {
                    settings = settings with { Precision = p };
                }

                break;

            case ":angle":
                var angle = parts[1] switch
                {
                    "rad" => AngleMode.Radians,
                    "deg" => AngleMode.Degrees,
                    "grad" => AngleMode.Gradians,
                    _ => (AngleMode?)null,
                };
                if (angle is { } mode)
                {
                    settings = settings with { AngleMode = mode };
                }

                break;

            case ":base":
                if (int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var radix)
                    && radix is 2 or 8 or 10 or 16)
                {
                    settings = settings with { IntegerBase = radix };
                }

                break;
        }
    }

    private static void EvaluateStatementChunk(
        string codeSource,
        string? inlineComment,
        int startLine,
        int endLine,
        Session session,
        CalcSettings settings,
        int evalTimeoutMs,
        CancellationToken cancellation,
        ref int cellIndex,
        ref bool pendingHidden,
        ref bool pendingCollapsed,
        ImmutableArray<DocumentBlock>.Builder blocks)
    {
        var isHidden = pendingHidden;
        var isCollapsed = pendingCollapsed;
        pendingHidden = false;
        pendingCollapsed = false;

        IReadOnlyList<Token> tokens;
        CalcProgram program;
        try
        {
            tokens = new Lexer(codeSource).Tokenize();
            var env = session.CurrentEnvironment;
            program = new Parser(tokens, session.Units, env.BoundNames, env.CallableNames).ParseProgram();
        }
        catch (CalcError parseErr)
        {
            cellIndex++;
            blocks.Add(new CellBlock(
                startLine,
                endLine,
                cellIndex,
                codeSource,
                inlineComment,
                BindingName: null,
                IsHelperBinding: false,
                IsHidden: isHidden,
                IsCollapsed: isCollapsed,
                MathMl: string.Empty,
                Latex: string.Empty,
                Output: null,
                Error: ToDiagnostic(parseErr),
                Warnings: ImmutableArray<string>.Empty));
            return;
        }

        for (var sIdx = 0; sIdx < program.Statements.Length; sIdx++)
        {
            var stmt = program.Statements[sIdx];
            cellIndex++;

            var mathMl = MathFormatter.ToMathMl(stmt);
            var latex = MathFormatter.ToLatex(stmt);
            var (bindingName, isHelper) = ClassifyStatement(stmt);
            var cellComment = sIdx == 0 ? inlineComment : null;

            using var evalCts = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            if (evalTimeoutMs > 0)
            {
                evalCts.CancelAfter(evalTimeoutMs);
            }

            var evaluator = session.CurrentEvaluator
                .WithCancellation(evalCts.Token)
                .WithAngleMode(settings.AngleMode)
                .WithComplexStrict(settings.Complex, settings.Strict)
                .WithUnitsEnabled(settings.UnitsEnabled)
                .WithFloat64(settings.UseFloat64);

            try
            {
                var (values, nextEnv, warnings) = evaluator.EvaluateProgramWithWarnings(
                    new CalcProgram([stmt]),
                    session.CurrentEnvironment);
                session.CurrentEnvironment = nextEnv;

                var warnStrings = warnings.IsDefaultOrEmpty
                    ? ImmutableArray<string>.Empty
                    : warnings.Select(w => w.Message).ToImmutableArray();

                CellOutput? output = null;
                if (stmt is LetBinding letB && nextEnv.TryLookup(letB.Name, out var boundVal) && boundVal is not null)
                {
                    output = BuildCellOutput(boundVal, settings);
                }
                else if (stmt is not FunctionDefinition and not UnitDefinition and not LoadStatement && values.Length > 0)
                {
                    output = BuildCellOutput(values[^1], settings);
                }

                blocks.Add(new CellBlock(
                    startLine,
                    endLine,
                    cellIndex,
                    codeSource,
                    cellComment,
                    bindingName,
                    isHelper,
                    isHidden,
                    isCollapsed,
                    mathMl,
                    latex,
                    output,
                    Error: null,
                    warnStrings));
            }
            catch (CalcError evalErr)
            {
                blocks.Add(new CellBlock(
                    startLine,
                    endLine,
                    cellIndex,
                    codeSource,
                    cellComment,
                    bindingName,
                    isHelper,
                    isHidden,
                    isCollapsed,
                    mathMl,
                    latex,
                    Output: null,
                    Error: ToDiagnostic(evalErr),
                    Warnings: ImmutableArray<string>.Empty));
            }
            catch (OperationCanceledException)
            {
                blocks.Add(new CellBlock(
                    startLine,
                    endLine,
                    cellIndex,
                    codeSource,
                    cellComment,
                    bindingName,
                    isHelper,
                    isHidden,
                    isCollapsed,
                    mathMl,
                    latex,
                    Output: null,
                    Error: new CellDiagnostic("timeout", "evaluation timed out"),
                    Warnings: ImmutableArray<string>.Empty));
            }
        }
    }

    private static (string? BindingName, bool IsHelper) ClassifyStatement(Expr stmt) => stmt switch
    {
        LetBinding letB => (letB.Name, true),
        FunctionDefinition fnDef => (fnDef.Name, true),
        UnitDefinition unitDef => (unitDef.Name, true),
        _ => (null, false),
    };

    private static CellDiagnostic ToDiagnostic(CalcError err) =>
        new(ErrorFormatter.KindToken(err.Kind), err.Message, err.Hint, err.Suggestion);

    private static string JoinLines(string[] lines, int start, int end)
    {
        if (start == end)
        {
            return lines[start];
        }

        var sb = new StringBuilder();
        for (var i = start; i <= end; i++)
        {
            if (i > start) sb.Append('\n');
            sb.Append(lines[i]);
        }

        return sb.ToString();
    }

    private static (string Code, string? Comment) SplitInlineComment(string chunkText)
    {
        // Only strip trailing inline `# comment` on single-line chunks (preserving multi-line bodies verbatim).
        if (chunkText.Contains('\n'))
        {
            return (chunkText.TrimEnd(), null);
        }

        var inString = false;
        for (var i = 0; i < chunkText.Length; i++)
        {
            var ch = chunkText[i];
            if (ch == '"' && (i == 0 || chunkText[i - 1] != '\\'))
            {
                inString = !inString;
            }
            else if (ch == '#' && !inString)
            {
                var code = chunkText[..i].TrimEnd();
                var comment = chunkText[(i + 1)..].Trim();
                return (code, comment.Length > 0 ? comment : null);
            }
        }

        return (chunkText.TrimEnd(), null);
    }

    // -------------------------------------------------------------------------
    // Rich CellOutput Construction
    // -------------------------------------------------------------------------

    internal static CellOutput BuildCellOutput(CalcValue value, CalcSettings settings)
    {
        var unit = value.Unit?.DisplayName;
        var siDim = value.Unit is { } u ? FormatSiDimension(u) : null;

        return value switch
        {
            PlotValue pv => new CellOutput(
                Kind: "plot",
                FormattedText: pv.Summary,
                Unit: unit,
                SiDimension: siDim,
                Svg: pv.RenderSvg(),
                PlotSummary: pv.Summary,
                BraillePlot: pv.RenderBraille()),

            UncertainValue uv => new CellOutput(
                Kind: "uncertain",
                FormattedText: ValueFormatter.Format(uv, settings.Precision, settings.Notation, settings.IntegerBase),
                Unit: unit,
                SiDimension: siDim,
                RelativeErrorText: FormatRelativeError(uv)),

            ComplexValue cx => new CellOutput(
                Kind: "complex",
                FormattedText: ValueFormatter.Format(cx, settings.Precision, settings.Notation, settings.IntegerBase),
                Unit: unit,
                SiDimension: siDim,
                PolarText: FormatComplexPolar(cx)),

            VectorValue vec => BuildVectorOutput(vec, settings, unit, siDim),

            MatrixValue mat => BuildMatrixOutput(mat, settings, unit, siDim),

            RecordValue rec => BuildRecordOutput(rec, settings, unit, siDim),

            StringValue str => new CellOutput(
                Kind: "string",
                FormattedText: str.Value,
                Unit: unit,
                SiDimension: siDim),

            BooleanValue b => new CellOutput(
                Kind: "boolean",
                FormattedText: b.Value ? "true" : "false",
                Unit: unit,
                SiDimension: siDim),

            FunctionValue fn => new CellOutput(
                Kind: "function",
                FormattedText: ValueFormatter.Format(fn, settings.Precision, settings.Notation, settings.IntegerBase),
                Unit: unit,
                SiDimension: siDim),

            _ => new CellOutput(
                Kind: "scalar",
                FormattedText: ValueFormatter.Format(value, settings.Precision, settings.Notation, settings.IntegerBase),
                Unit: unit,
                SiDimension: siDim),
        };
    }

    private static CellOutput BuildVectorOutput(
        VectorValue vec,
        CalcSettings settings,
        string? unit,
        string? siDim)
    {
        var hasSharedUnit = vec.Unit is not null;
        if (vec.Length <= ShortVectorMaxLength)
        {
            var items = ImmutableArray.CreateBuilder<string>(vec.Length);
            for (var i = 0; i < vec.Length; i++)
            {
                var el = vec.ElementAt(i);
                items.Add(hasSharedUnit
                    ? ValueFormatter.FormatMagnitude(el, settings.Precision, settings.Notation, settings.IntegerBase)
                    : ValueFormatter.Format(el, settings.Precision, settings.Notation, settings.IntegerBase));
            }

            return new CellOutput(
                Kind: "vector",
                FormattedText: ValueFormatter.Format(vec, settings.Precision, settings.Notation, settings.IntegerBase),
                Unit: unit,
                SiDimension: siDim,
                ShortVectorItems: items.MoveToImmutable());
        }

        // Long vector: compute stats, sparkline, and 6-item preview.
        var previewCount = Math.Min(VectorPreviewItemCount, vec.Length);
        var preview = ImmutableArray.CreateBuilder<string>(previewCount);
        for (var i = 0; i < previewCount; i++)
        {
            var el = vec.ElementAt(i);
            preview.Add(hasSharedUnit
                ? ValueFormatter.FormatMagnitude(el, settings.Precision, settings.Notation, settings.IntegerBase)
                : ValueFormatter.Format(el, settings.Precision, settings.Notation, settings.IntegerBase));
        }

        var numericValues = new List<double>(Math.Min(vec.Length, 4096));
        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;
        double sum = 0.0;
        var finiteCount = 0;

        for (var i = 0; i < vec.Length; i++)
        {
            if (TryExtractDouble(vec.ElementAt(i), out var d) && double.IsFinite(d))
            {
                numericValues.Add(d);
                if (d < min) min = d;
                if (d > max) max = d;
                sum += d;
                finiteCount++;
            }
        }

        string minStr, maxStr, meanStr;
        ImmutableArray<double> sparkline;
        if (finiteCount > 0)
        {
            var mean = sum / finiteCount;
            minStr = FormatSummaryDouble(min, settings.Precision);
            maxStr = FormatSummaryDouble(max, settings.Precision);
            meanStr = FormatSummaryDouble(mean, settings.Precision);
            sparkline = BuildSparkline(numericValues, min, max);
        }
        else
        {
            minStr = "—";
            maxStr = "—";
            meanStr = "—";
            sparkline = ImmutableArray<double>.Empty;
        }

        var summary = new VectorSummary(
            vec.Length,
            minStr,
            maxStr,
            meanStr,
            sparkline,
            preview.MoveToImmutable());

        var unitSuffix = unit is not null ? $" {unit}" : string.Empty;
        var compactText = $"[{vec.Length} items{unitSuffix}: min {minStr}, max {maxStr}, mean {meanStr}]";

        return new CellOutput(
            Kind: "vector",
            FormattedText: compactText,
            Unit: unit,
            SiDimension: siDim,
            VectorStats: summary);
    }

    private static ImmutableArray<double> BuildSparkline(List<double> values, double min, double max)
    {
        if (values.Count == 0)
        {
            return ImmutableArray<double>.Empty;
        }

        var span = max - min;
        var count = Math.Min(SparklineMaxPoints, values.Count);
        var pts = ImmutableArray.CreateBuilder<double>(count);

        if (values.Count <= SparklineMaxPoints)
        {
            foreach (var v in values)
            {
                var norm = span <= 0.0 ? 0.5 : Math.Clamp((v - min) / span, 0.0, 1.0);
                pts.Add(norm);
            }
        }
        else
        {
            var step = (double)values.Count / count;
            for (var b = 0; b < count; b++)
            {
                var start = (int)Math.Floor(b * step);
                var end = Math.Min(values.Count, (int)Math.Floor((b + 1) * step));
                if (end <= start) end = Math.Min(values.Count, start + 1);

                var acc = 0.0;
                for (var k = start; k < end; k++)
                {
                    acc += values[k];
                }

                var avg = acc / (end - start);
                var norm = span <= 0.0 ? 0.5 : Math.Clamp((avg - min) / span, 0.0, 1.0);
                pts.Add(norm);
            }
        }

        return pts.MoveToImmutable();
    }

    private static CellOutput BuildMatrixOutput(
        MatrixValue mat,
        CalcSettings settings,
        string? unit,
        string? siDim)
    {
        var showRows = Math.Min(mat.Rows, MatrixPreviewMaxDim);
        var showCols = Math.Min(mat.Cols, MatrixPreviewMaxDim);
        var truncated = mat.Rows > MatrixPreviewMaxDim || mat.Cols > MatrixPreviewMaxDim;
        var isSmall = mat.Rows <= SmallMatrixMaxDim && mat.Cols <= SmallMatrixMaxDim;
        var hasSharedUnit = mat.Unit is not null;

        var rowsBuilder = ImmutableArray.CreateBuilder<ImmutableArray<string>>(showRows);
        for (var r = 0; r < showRows; r++)
        {
            var rowBuilder = ImmutableArray.CreateBuilder<string>(showCols);
            for (var c = 0; c < showCols; c++)
            {
                var cell = mat.At(r, c);
                rowBuilder.Add(hasSharedUnit
                    ? ValueFormatter.FormatMagnitude(cell, settings.Precision, settings.Notation, settings.IntegerBase)
                    : ValueFormatter.Format(cell, settings.Precision, settings.Notation, settings.IntegerBase));
            }

            rowsBuilder.Add(rowBuilder.MoveToImmutable());
        }

        var preview = new MatrixPreview(
            mat.Rows,
            mat.Cols,
            rowsBuilder.MoveToImmutable(),
            truncated,
            isSmall);

        var formatted = truncated
            ? $"[{mat.Rows}×{mat.Cols} matrix{(unit is not null ? " " + unit : string.Empty)}]"
            : ValueFormatter.Format(mat, settings.Precision, settings.Notation, settings.IntegerBase);

        return new CellOutput(
            Kind: "matrix",
            FormattedText: formatted,
            Unit: unit,
            SiDimension: siDim,
            Matrix: preview);
    }

    private static CellOutput BuildRecordOutput(
        RecordValue rec,
        CalcSettings settings,
        string? unit,
        string? siDim)
    {
        var fields = ImmutableArray.CreateBuilder<(string Key, string Value, string? Unit)>(rec.Fields.Length);
        foreach (var (key, val) in rec.Fields)
        {
            var valText = val switch
            {
                VectorValue v when v.Length > ShortVectorMaxLength => $"[{v.Length} items]",
                MatrixValue m when m.Rows > 4 || m.Cols > 4 => $"[{m.Rows}×{m.Cols} matrix]",
                PlotValue p => $"<plot: {p.Summary}>",
                _ => ValueFormatter.FormatMagnitude(val, settings.Precision, settings.Notation, settings.IntegerBase),
            };
            fields.Add((key, valText, val.Unit?.DisplayName));
        }

        var columnar = TryBuildColumnarTable(rec, settings);
        var formatted = columnar is not null
            ? $"{{ {string.Join(", ", rec.FieldNames)} }} ({columnar.TotalRows} rows)"
            : ValueFormatter.Format(rec, settings.Precision, settings.Notation, settings.IntegerBase);

        return new CellOutput(
            Kind: "record",
            FormattedText: formatted,
            Unit: unit,
            SiDimension: siDim,
            Record: new RecordPreview(fields.MoveToImmutable(), columnar));
    }

    private static ColumnarTablePreview? TryBuildColumnarTable(RecordValue rec, CalcSettings settings)
    {
        if (rec.Fields.IsEmpty)
        {
            return null;
        }

        var vectors = new List<(string Key, VectorValue Vec)>(rec.Fields.Length);
        int? rowCount = null;
        foreach (var (key, val) in rec.Fields)
        {
            if (val is not VectorValue vec)
            {
                return null;
            }

            if (rowCount is null)
            {
                rowCount = vec.Length;
            }
            else if (vec.Length != rowCount.Value)
            {
                return null;
            }

            vectors.Add((key, vec));
        }

        var totalRows = rowCount ?? 0;
        if (totalRows < 2)
        {
            return null;
        }

        var headers = ImmutableArray.CreateBuilder<string>();
        var expandedWidths = new int[vectors.Count];

        for (var f = 0; f < vectors.Count; f++)
        {
            var (key, vec) = vectors[f];
            var innerWidth = DetectUniformInnerVectorWidth(vec);
            expandedWidths[f] = innerWidth;

            if (innerWidth > 0)
            {
                var firstUnit = ((VectorValue)vec.ElementAt(0)).Unit?.DisplayName ?? vec.Unit?.DisplayName;
                for (var k = 0; k < innerWidth; k++)
                {
                    headers.Add(firstUnit is not null ? $"{key}_{k} ({firstUnit})" : $"{key}_{k}");
                }
            }
            else
            {
                headers.Add(vec.Unit is { DisplayName: { } u } ? $"{key} ({u})" : key);
            }
        }

        var showRows = Math.Min(totalRows, RecordTableMaxRows);
        var rows = ImmutableArray.CreateBuilder<ImmutableArray<string>>(showRows);
        for (var r = 0; r < showRows; r++)
        {
            var row = ImmutableArray.CreateBuilder<string>(headers.Count);
            for (var f = 0; f < vectors.Count; f++)
            {
                var vec = vectors[f].Vec;
                var innerWidth = expandedWidths[f];
                if (innerWidth > 0)
                {
                    var inner = (VectorValue)vec.ElementAt(r);
                    var hasUnit = inner.Unit is not null || vec.Unit is not null;
                    for (var k = 0; k < innerWidth; k++)
                    {
                        var el = inner.ElementAt(k);
                        row.Add(hasUnit
                            ? ValueFormatter.FormatMagnitude(el, settings.Precision, settings.Notation, settings.IntegerBase)
                            : ValueFormatter.Format(el, settings.Precision, settings.Notation, settings.IntegerBase));
                    }
                }
                else
                {
                    var el = vec.ElementAt(r);
                    row.Add(vec.Unit is not null
                        ? ValueFormatter.FormatMagnitude(el, settings.Precision, settings.Notation, settings.IntegerBase)
                        : ValueFormatter.Format(el, settings.Precision, settings.Notation, settings.IntegerBase));
                }
            }

            rows.Add(row.MoveToImmutable());
        }

        return new ColumnarTablePreview(
            headers.ToImmutable(),
            rows.MoveToImmutable(),
            totalRows,
            totalRows > RecordTableMaxRows);
    }

    private static int DetectUniformInnerVectorWidth(VectorValue vec)
    {
        if (vec.Length == 0 || vec.ElementAt(0) is not VectorValue firstInner || firstInner.Length == 0)
        {
            return 0;
        }

        var width = firstInner.Length;
        for (var i = 1; i < vec.Length; i++)
        {
            if (vec.ElementAt(i) is not VectorValue inner || inner.Length != width)
            {
                return 0;
            }
        }

        return width;
    }

    private static string? FormatRelativeError(UncertainValue u)
    {
        var val = u.Binary64Value ?? (double)u.Value;
        var err = u.Binary64Error ?? (double)u.Error;
        if (val == 0.0 || !double.IsFinite(val) || !double.IsFinite(err))
        {
            return null;
        }

        var pct = Math.Abs(err / val) * 100.0;
        var formatted = pct >= 0.01
            ? pct.ToString("0.##", CultureInfo.InvariantCulture)
            : pct.ToString("G3", CultureInfo.InvariantCulture);
        return $"±{formatted}%";
    }

    private static string FormatComplexPolar(ComplexValue c)
    {
        var re = c.Binary64Real ?? (double)c.Real;
        var im = c.Binary64Imaginary ?? (double)c.Imaginary;
        var r = Math.Sqrt(re * re + im * im);
        var deg = Math.Atan2(im, re) * (180.0 / Math.PI);
        var rStr = r.ToString("G6", CultureInfo.InvariantCulture);
        var degStr = deg.ToString("0.##", CultureInfo.InvariantCulture);
        return $"{rStr} ∠ {degStr}°";
    }

    private static bool TryExtractDouble(CalcValue value, out double result)
    {
        switch (value)
        {
            case IntegerValue iv:
                result = iv.Value;
                return true;
            case ScalarValue sv:
                result = sv.Binary64Value ?? (double)sv.Value;
                return true;
            case UncertainValue uv:
                result = uv.Binary64Value ?? (double)uv.Value;
                return true;
            case ComplexValue cx:
                var re = cx.Binary64Real ?? (double)cx.Real;
                var im = cx.Binary64Imaginary ?? (double)cx.Imaginary;
                result = Math.Sqrt(re * re + im * im);
                return true;
            default:
                result = double.NaN;
                return false;
        }
    }

    private static string FormatSummaryDouble(double value, int precision)
    {
        var sig = Math.Clamp(precision, 3, 6);
        return value.ToString($"G{sig}", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Formats a <see cref="UnitDimension"/> as human-readable base SI units
    /// (e.g. <c>kg·m²/s²</c>), or <see langword="null"/> when dimensionless.
    /// </summary>
    internal static string? FormatSiDimension(UnitDimension dim)
    {
        var num = new List<string>();
        var den = new List<string>();

        AddDim("kg", dim.Mass, num, den);
        AddDim("m", dim.Length, num, den);
        AddDim("s", dim.Time, num, den);
        AddDim("A", dim.Current, num, den);
        AddDim("K", dim.Temperature, num, den);
        AddDim("mol", dim.Amount, num, den);
        AddDim("cd", dim.Luminosity, num, den);
        AddDim("rad", dim.Angle, num, den);
        AddDim("B", dim.Data, num, den);

        if (num.Count == 0 && den.Count == 0)
        {
            return null;
        }

        if (num.Count > 0 && den.Count > 0)
        {
            var numText = string.Join("·", num);
            var denText = den.Count > 1 ? $"({string.Join("·", den)})" : den[0];
            return $"{numText}/{denText}";
        }

        if (num.Count > 0)
        {
            return string.Join("·", num);
        }

        // Only negative exponents (e.g. Hz -> 1/s or s⁻¹).
        return den.Count == 1 ? $"1/{den[0]}" : $"1/({string.Join("·", den)})";

        static void AddDim(string symbol, int exp, List<string> numList, List<string> denList)
        {
            if (exp > 0)
            {
                numList.Add(exp == 1 ? symbol : symbol + ToSuperscript(exp));
            }
            else if (exp < 0)
            {
                var abs = -exp;
                denList.Add(abs == 1 ? symbol : symbol + ToSuperscript(abs));
            }
        }
    }

    private static string ToSuperscript(int n)
    {
        var s = n.ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            sb.Append(ch switch
            {
                '0' => '⁰',
                '1' => '¹',
                '2' => '²',
                '3' => '³',
                '4' => '⁴',
                '5' => '⁵',
                '6' => '⁶',
                '7' => '⁷',
                '8' => '⁸',
                '9' => '⁹',
                '-' => '⁻',
                _ => ch,
            });
        }

        return sb.ToString();
    }
}
