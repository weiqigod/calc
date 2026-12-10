using System.Text;
using Calc.Core.Types;

namespace Calc.Core.Evaluation;

/// <summary>
/// Pure RFC 4180 CSV formatter for <see cref="JsonRunResult"/> (zero I/O).
/// Emits clean tabular CSV suited to Unix pipelines:
/// <list type="bullet">
///   <item>Single <see cref="MatrixValue"/> → <c>rows × cols</c> numeric CSV table.</item>
///   <item>Single <see cref="VectorValue"/> → <c>value</c> (or <c>value (unit)</c>) header + 1 column.</item>
///   <item>Single <see cref="RecordValue"/> whose fields are equal-length vectors (e.g. <c>ode</c> <c>{ t, y }</c>) → header from keys + parallel data rows (expanding coupled vector-of-vectors columns into <c>key_0, key_1, ...</c>).</item>
///   <item>General / multiple results → <c>expr,value,unit</c> table.</item>
/// </list>
/// </summary>
public static class CsvOutputFormatter
{
    /// <summary>Formats <paramref name="result"/> as RFC 4180 CSV.</summary>
    /// <param name="result">The structured evaluation result to render.</param>
    /// <returns>A newline-delimited CSV string, or empty string when there are no results.</returns>
    public static string Format(in JsonRunResult result)
    {
        var items = result.SafeResults;
        if (items.IsEmpty)
        {
            return string.Empty;
        }

        var precision = result.Precision;
        var notation = result.Notation;

        if (items.Length == 1)
        {
            switch (items[0].Value)
            {
                case MatrixValue m:
                    return FormatMatrix(m, precision, notation);

                case VectorValue v:
                    return FormatVector(v, precision, notation);

                case RecordValue r when TryFormatColumnarRecord(r, precision, notation, out var recordCsv):
                    return recordCsv;
            }
        }

        var sb = new StringBuilder();
        sb.Append("expr,value,unit");
        foreach (var item in items)
        {
            sb.Append('\n');
            var expr = item.Name ?? item.Expr ?? string.Empty;
            var valText = item.Value is PlotValue p
                ? $"<plot: {p.Summary}>"
                : ValueFormatter.FormatMagnitude(item.Value, precision, notation);
            var unitText = item.Value.Unit?.DisplayName ?? string.Empty;
            sb.Append(EscapeField(expr))
              .Append(',')
              .Append(EscapeField(valText))
              .Append(',')
              .Append(EscapeField(unitText));
        }

        return sb.ToString();
    }

    private static string FormatMatrix(MatrixValue m, int precision, NotationMode notation)
    {
        var sb = new StringBuilder();
        var hasSharedUnit = m.Unit is not null;
        for (var r = 0; r < m.Rows; r++)
        {
            if (r > 0)
            {
                sb.Append('\n');
            }

            for (var c = 0; c < m.Cols; c++)
            {
                if (c > 0)
                {
                    sb.Append(',');
                }

                var elem = m.At(r, c);
                var text = hasSharedUnit
                    ? ValueFormatter.FormatMagnitude(elem, precision, notation)
                    : ValueFormatter.Format(elem, precision, notation);
                sb.Append(EscapeField(text));
            }
        }

        return sb.ToString();
    }

    private static string FormatVector(VectorValue v, int precision, NotationMode notation)
    {
        var sb = new StringBuilder();
        var header = v.Unit is { DisplayName: { } unit } ? $"value ({unit})" : "value";
        sb.Append(EscapeField(header));

        var hasSharedUnit = v.Unit is not null;
        for (var i = 0; i < v.Length; i++)
        {
            sb.Append('\n');
            var elem = v.ElementAt(i);
            var text = hasSharedUnit
                ? ValueFormatter.FormatMagnitude(elem, precision, notation)
                : ValueFormatter.Format(elem, precision, notation);
            sb.Append(EscapeField(text));
        }

        return sb.ToString();
    }

    private static bool TryFormatColumnarRecord(
        RecordValue r, int precision, NotationMode notation, out string csv)
    {
        csv = string.Empty;
        if (r.Fields.IsEmpty)
        {
            return false;
        }

        var vectors = new List<(string Key, VectorValue Vec)>(r.Fields.Length);
        int? rowCount = null;

        foreach (var (key, val) in r.Fields)
        {
            if (val is not VectorValue vec)
            {
                return false;
            }

            if (rowCount is null)
            {
                rowCount = vec.Length;
            }
            else if (vec.Length != rowCount.Value)
            {
                return false;
            }

            vectors.Add((key, vec));
        }

        var n = rowCount ?? 0;

        // Detect vector-of-vectors columns (e.g. coupled ODE state y: [[y0, y1], ...])
        // so they expand cleanly into key_0, key_1, ... columns.
        var headers = new List<string>();
        var expandedWidths = new int[vectors.Count];

        for (var f = 0; f < vectors.Count; f++)
        {
            var (key, vec) = vectors[f];
            var innerWidth = DetectUniformInnerVectorWidth(vec);
            expandedWidths[f] = innerWidth;

            if (innerWidth > 0)
            {
                var firstInnerUnit = ((VectorValue)vec.ElementAt(0)).Unit?.DisplayName ?? vec.Unit?.DisplayName;
                for (var k = 0; k < innerWidth; k++)
                {
                    var colName = firstInnerUnit is not null ? $"{key}_{k} ({firstInnerUnit})" : $"{key}_{k}";
                    headers.Add(colName);
                }
            }
            else
            {
                var colName = vec.Unit is { DisplayName: { } unit } ? $"{key} ({unit})" : key;
                headers.Add(colName);
            }
        }

        var sb = new StringBuilder();
        for (var i = 0; i < headers.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(EscapeField(headers[i]));
        }

        for (var row = 0; row < n; row++)
        {
            sb.Append('\n');
            var colIdx = 0;
            for (var f = 0; f < vectors.Count; f++)
            {
                var vec = vectors[f].Vec;
                var innerWidth = expandedWidths[f];
                if (innerWidth > 0)
                {
                    var inner = (VectorValue)vec.ElementAt(row);
                    var hasUnit = inner.Unit is not null || vec.Unit is not null;
                    for (var k = 0; k < innerWidth; k++)
                    {
                        if (colIdx++ > 0) sb.Append(',');
                        var cell = inner.ElementAt(k);
                        var text = hasUnit
                            ? ValueFormatter.FormatMagnitude(cell, precision, notation)
                            : ValueFormatter.Format(cell, precision, notation);
                        sb.Append(EscapeField(text));
                    }
                }
                else
                {
                    if (colIdx++ > 0) sb.Append(',');
                    var elem = vec.ElementAt(row);
                    var text = vec.Unit is not null
                        ? ValueFormatter.FormatMagnitude(elem, precision, notation)
                        : ValueFormatter.Format(elem, precision, notation);
                    sb.Append(EscapeField(text));
                }
            }
        }

        csv = sb.ToString();
        return true;
    }

    private static int DetectUniformInnerVectorWidth(VectorValue vec)
    {
        if (vec.Length == 0)
        {
            return 0;
        }

        if (vec.ElementAt(0) is not VectorValue firstInner || firstInner.Length == 0)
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

    private static string EscapeField(string value)
    {
        if (value.IndexOfAny([',', '"', '\n', '\r']) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
