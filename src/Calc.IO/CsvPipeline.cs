using System.Collections.Immutable;
using System.Globalization;
using Calc.Core.Types;

namespace Calc.IO;

/// <summary>
/// Parses delimited text (CSV or TSV) into typed column vectors.
/// This is a pure function over text — no I/O, no file system access.
/// Each numeric column becomes an <see cref="ImportedColumn"/> carrying a
/// <see cref="VectorValue"/> of <see cref="IntegerValue"/>, <see cref="ScalarValue"/>,
/// or <see cref="NaNValue"/> elements.
/// </summary>
public static class CsvPipeline
{
    /// <summary>
    /// Parses <paramref name="text"/> into one <see cref="ImportedColumn"/> per header
    /// field. The first non-empty line is the header row; subsequent lines are data rows.
    /// </summary>
    /// <param name="text">The full file text (UTF-8, any line ending).</param>
    /// <param name="delimiter">Field separator: <c>','</c> for CSV, <c>'\t'</c> for TSV.</param>
    /// <returns>
    /// One column per header field, in order. Columns with all-empty cells produce an
    /// empty <see cref="VectorValue"/>. Non-numeric columns are not filtered here; that
    /// responsibility belongs to P4-002.
    /// </returns>
    public static ImmutableArray<ImportedColumn> Process(string text, char delimiter)
    {
        if (string.IsNullOrEmpty(text))
        {
            return ImmutableArray<ImportedColumn>.Empty;
        }

        // Split on '\n', strip '\r' from every line, drop a trailing empty line.
        var rawLines = text.Split('\n');
        var lines = new List<string>(rawLines.Length);
        foreach (var raw in rawLines)
        {
            lines.Add(raw.TrimEnd('\r'));
        }

        // Drop a single trailing empty line produced by a trailing '\n'.
        if (lines.Count > 0 && string.IsNullOrEmpty(lines[^1]))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        if (lines.Count == 0)
        {
            return ImmutableArray<ImportedColumn>.Empty;
        }

        // First line is the header row.
        var headerLine = lines[0];
        var headers = headerLine.Split(delimiter);
        var colCount = headers.Length;

        // Collect raw cell strings column-major. For simplicity we truncate each row
        // to colCount fields (ragged-row robustness is P4-002).
        var rawColumns = new List<string>[colCount];
        for (var c = 0; c < colCount; c++)
        {
            rawColumns[c] = new List<string>();
        }

        for (var r = 1; r < lines.Count; r++)
        {
            var parts = lines[r].Split(delimiter);
            for (var c = 0; c < colCount; c++)
            {
                rawColumns[c].Add(c < parts.Length ? parts[c].Trim() : string.Empty);
            }
        }

        // Build each column.
        var builder = ImmutableArray.CreateBuilder<ImportedColumn>(colCount);
        for (var c = 0; c < colCount; c++)
        {
            var name = headers[c].Trim();
            var cells = rawColumns[c];

            // Determine per-column integer-vs-float by scanning non-empty cells.
            // A column is integer-typed iff every non-empty cell has no '.', 'e', or 'E'.
            var isFloat = false;
            foreach (var cell in cells)
            {
                if (string.IsNullOrWhiteSpace(cell))
                {
                    continue; // empty cells are ignored for type detection
                }

                if (cell.Contains('.') || cell.Contains('e') || cell.Contains('E'))
                {
                    isFloat = true;
                    break;
                }
            }

            // Build elements.
            var elemBuilder = ImmutableArray.CreateBuilder<CalcValue>(cells.Count);
            foreach (var cell in cells)
            {
                if (string.IsNullOrWhiteSpace(cell))
                {
                    elemBuilder.Add(new NaNValue());
                    continue;
                }

                if (!decimal.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                {
                    // Non-numeric cell: treat as NaN (robustness deferred to P4-002).
                    elemBuilder.Add(new NaNValue());
                    continue;
                }

                CalcValue element = isFloat
                    ? new ScalarValue(parsed, IsFloat: true)
                    : new IntegerValue((long)parsed);

                elemBuilder.Add(element);
            }

            var vector = new VectorValue(elemBuilder.MoveToImmutable());
            builder.Add(new ImportedColumn(name, vector));
        }

        return builder.MoveToImmutable();
    }
}
