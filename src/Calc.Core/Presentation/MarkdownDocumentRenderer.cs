using System.Text;

namespace Calc.Core.Presentation;

/// <summary>
/// Pure, zero-I/O renderer that converts a <see cref="CalcDocument"/> into clean
/// GitHub-Flavored Markdown (GFM) with display LaTeX equations (<c>$$...$$</c>),
/// GFM alerts (<c>[!NOTE]</c>, <c>[!WARNING]</c>), and GFM tables for matrices and records.
/// </summary>
public static class MarkdownDocumentRenderer
{
    /// <summary>
    /// Renders <paramref name="doc"/> as GitHub-Flavored Markdown with LaTeX equations.
    /// </summary>
    /// <param name="doc">The evaluated notebook document.</param>
    /// <returns>A GFM Markdown document string.</returns>
    public static string Render(CalcDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);

        var sb = new StringBuilder(2048);
        var hasTitleBlock = doc.Blocks.Any(b => b is ProseBlock { Kind: ProseKind.Title });

        if (!hasTitleBlock && !string.IsNullOrWhiteSpace(doc.Title))
        {
            sb.Append("# ").Append(doc.Title).Append("\n\n");
        }

        foreach (var block in doc.Blocks)
        {
            switch (block)
            {
                case ProseBlock prose:
                    RenderProse(sb, prose);
                    break;

                case CellBlock cell:
                    if (cell.IsHidden)
                    {
                        continue;
                    }

                    RenderCell(sb, cell);
                    break;
            }
        }

        return sb.ToString().TrimEnd() + "\n";
    }

    private static void RenderProse(StringBuilder sb, ProseBlock prose)
    {
        switch (prose.Kind)
        {
            case ProseKind.Title:
                sb.Append("# ").Append(prose.MarkdownText).Append("\n\n");
                break;

            case ProseKind.Heading:
                var hashes = new string('#', Math.Clamp(prose.HeadingLevel, 1, 6));
                sb.Append(hashes).Append(' ').Append(prose.MarkdownText).Append("\n\n");
                break;

            case ProseKind.NoteCallout:
                sb.Append("> [!NOTE]\n> ").Append(prose.MarkdownText.Replace("\n", "\n> ")).Append("\n\n");
                break;

            case ProseKind.WarnCallout:
                sb.Append("> [!WARNING]\n> ").Append(prose.MarkdownText.Replace("\n", "\n> ")).Append("\n\n");
                break;

            case ProseKind.Divider:
                sb.Append("---\n\n");
                break;

            default:
                sb.Append(prose.MarkdownText).Append("\n\n");
                break;
        }
    }

    private static void RenderCell(StringBuilder sb, CellBlock cell)
    {
        if (!string.IsNullOrEmpty(cell.Latex))
        {
            sb.Append("$$\n").Append(cell.Latex).Append("\n$$\n\n");
        }
        else
        {
            sb.Append("```calc\n").Append(cell.Source).Append("\n```\n\n");
        }

        if (!string.IsNullOrWhiteSpace(cell.InlineComment))
        {
            sb.Append('_').Append(cell.InlineComment).Append("_\n\n");
        }

        if (cell.Error is not null)
        {
            sb.Append("> [!CAUTION]\n> **")
              .Append(cell.Error.Code).Append("**: ").Append(cell.Error.Message).Append('\n');
            if (!string.IsNullOrWhiteSpace(cell.Error.Hint))
            {
                sb.Append("> Hint: ").Append(cell.Error.Hint).Append('\n');
            }

            sb.Append('\n');
            return;
        }

        if (cell.Output is not null)
        {
            RenderOutput(sb, cell.Output);
        }

        if (!cell.Warnings.IsDefaultOrEmpty)
        {
            foreach (var warning in cell.Warnings)
            {
                sb.Append("> [!WARNING]\n> ").Append(warning).Append("\n\n");
            }
        }
    }

    private static void RenderOutput(StringBuilder sb, CellOutput output)
    {
        switch (output.Kind)
        {
            case "matrix" when output.Matrix is { } mat:
                RenderMatrixTable(sb, mat, output.Unit);
                break;

            case "record" when output.Record is { } rec:
                if (rec.ColumnarTable is { } table)
                {
                    RenderColumnarTable(sb, table);
                }
                else
                {
                    sb.Append("| Field | Value |\n| --- | --- |\n");
                    foreach (var (key, val, unit) in rec.Fields)
                    {
                        var fullVal = unit is not null ? $"{val} {unit}" : val;
                        sb.Append("| ").Append(EscapePipe(key)).Append(" | ")
                          .Append(EscapePipe(fullVal)).Append(" |\n");
                    }

                    sb.Append('\n');
                }

                break;

            case "vector" when output.VectorStats is { } stats:
                var unitSuffix = output.Unit is not null ? $" {output.Unit}" : string.Empty;
                sb.Append("**Vector** (").Append(stats.Count).Append(" items").Append(unitSuffix)
                  .Append("): min `").Append(stats.Min)
                  .Append("`, max `").Append(stats.Max)
                  .Append("`, mean `").Append(stats.Mean).Append("`\n\n");
                break;

            case "plot":
                sb.Append("**Plot:** ").Append(output.PlotSummary ?? output.FormattedText).Append("\n\n");
                if (!string.IsNullOrEmpty(output.BraillePlot))
                {
                    sb.Append("```text\n").Append(output.BraillePlot).Append("\n```\n\n");
                }

                break;

            case "uncertain":
                sb.Append("**Result:** `").Append(output.FormattedText).Append('`');
                if (!string.IsNullOrWhiteSpace(output.RelativeErrorText))
                {
                    sb.Append(" (").Append(output.RelativeErrorText).Append(')');
                }

                sb.Append("\n\n");
                break;

            case "complex":
                sb.Append("**Result:** `").Append(output.FormattedText).Append('`');
                if (!string.IsNullOrWhiteSpace(output.PolarText))
                {
                    sb.Append(" (").Append(output.PolarText).Append(')');
                }

                sb.Append("\n\n");
                break;

            default:
                sb.Append("**Result:** `").Append(output.FormattedText).Append("`\n\n");
                break;
        }
    }

    private static void RenderMatrixTable(StringBuilder sb, MatrixPreview mat, string? unit)
    {
        if (mat.Cells.IsDefaultOrEmpty || mat.Cols == 0)
        {
            sb.Append("**Matrix:** `[]`\n\n");
            return;
        }

        var colCount = mat.Cells[0].Length;
        sb.Append('|');
        for (var c = 0; c < colCount; c++)
        {
            sb.Append("  |");
        }

        sb.Append("\n|");
        for (var c = 0; c < colCount; c++)
        {
            sb.Append(" ---: |");
        }

        sb.Append('\n');
        foreach (var row in mat.Cells)
        {
            sb.Append('|');
            foreach (var cell in row)
            {
                sb.Append(' ').Append(EscapePipe(cell)).Append(" |");
            }

            sb.Append('\n');
        }

        if (mat.Truncated || !string.IsNullOrWhiteSpace(unit))
        {
            sb.Append("\n_").Append(mat.Rows).Append('×').Append(mat.Cols).Append(" matrix");
            if (!string.IsNullOrWhiteSpace(unit)) sb.Append(" (").Append(unit).Append(')');
            if (mat.Truncated) sb.Append(", preview truncated");
            sb.Append("_\n");
        }

        sb.Append('\n');
    }

    private static void RenderColumnarTable(StringBuilder sb, ColumnarTablePreview table)
    {
        sb.Append('|');
        foreach (var h in table.Headers)
        {
            sb.Append(' ').Append(EscapePipe(h)).Append(" |");
        }

        sb.Append("\n|");
        for (var i = 0; i < table.Headers.Length; i++)
        {
            sb.Append(" ---: |");
        }

        sb.Append('\n');
        foreach (var row in table.Rows)
        {
            sb.Append('|');
            foreach (var cell in row)
            {
                sb.Append(' ').Append(EscapePipe(cell)).Append(" |");
            }

            sb.Append('\n');
        }

        if (table.Truncated)
        {
            sb.Append("\n_Showing first ").Append(table.Rows.Length)
              .Append(" of ").Append(table.TotalRows).Append(" rows._\n");
        }

        sb.Append('\n');
    }

    private static string EscapePipe(string text) =>
        text.Replace("|", @"\|", StringComparison.Ordinal)
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\n', ' ');
}
