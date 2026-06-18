using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using Calc.Core.Types;

namespace Calc.Core.Evaluation;

/// <summary>
/// Serialises a <see cref="CalcValue"/> magnitude to a compact JSON value string,
/// reusing <see cref="ValueFormatter"/>'s number rules so JSON numbers are
/// byte-identical to text output at the same precision (spec §10 JSON Output).
/// <para>
/// The shared unit (if any) is emitted separately by the envelope formatter;
/// vectors and matrices render their elements bare here — mirrors
/// <see cref="ValueFormatter"/>'s "shared unit ⇒ render elements bare" rule.
/// </para>
/// <para>
/// Pure string production — no I/O — so the <c>Calc.Core</c> zero-I/O boundary holds.
/// </para>
/// </summary>
public static class JsonValueFormatter
{
    /// <summary>
    /// Returns the compact JSON encoding of the value's magnitude (no unit). Vectors
    /// become <c>[1,2,3]</c>, matrices become <c>[[1,2],[3,4]]</c>, complex values
    /// become <c>{"re":3,"im":4}</c>, NaN becomes the quoted string <c>"NaN"</c>,
    /// booleans become <c>true</c>/<c>false</c>, and scalars/integers become their
    /// bare decimal representation (valid JSON numbers per spec §10).
    /// </summary>
    /// <param name="value">The value to serialise.</param>
    /// <param name="precision">Significant digits for decimal scalars (default <see cref="ValueFormatter.DefaultPrecision"/>).</param>
    public static string FormatValue(CalcValue value, int precision = ValueFormatter.DefaultPrecision) =>
        value switch
        {
            VectorValue v => "[" + string.Join(",", v.Elements.Select(e => FormatValue(e, precision))) + "]",
            MatrixValue m => FormatMatrix(m, precision),
            Types.ComplexValue c => FormatComplex(c, precision),
            NaNValue => "\"NaN\"",
            StringValue s => JsonString(s.Value),
            BooleanValue b => b.Value ? "true" : "false",
            // FunctionValue is not JSON-serialisable: a bare function reference must
            // raise an arity error before reaching the formatter. This arm exists as a
            // defensive guard so a leak is a loud programmer bug, not a silent fall-through.
            Types.FunctionValue => throw new InvalidOperationException(
                "a FunctionValue is not JSON-serialisable; a bare function reference must "
                + "raise an arity error before reaching the formatter"),
            // Integer / scalar (and unit-bearing scalar): bare magnitude is a valid JSON number.
            _ => ValueFormatter.FormatMagnitude(value, precision),
        };

    /// <summary>
    /// Returns the <c>DisplayName</c> of the value's shared unit, or <see langword="null"/>
    /// when the value is dimensionless. Used by the envelope formatter to emit the
    /// single <c>"unit"</c> key for homogeneous-unit vectors and matrices (spec §10).
    /// </summary>
    public static string? UnitOf(CalcValue value) => value.Unit?.DisplayName;

    private static string FormatMatrix(MatrixValue m, int precision)
    {
        var rows = new string[m.Rows];
        for (var r = 0; r < m.Rows; r++)
        {
            var cells = new string[m.Cols];
            for (var c = 0; c < m.Cols; c++)
            {
                cells[c] = FormatValue(m.At(r, c), precision);
            }

            rows[r] = "[" + string.Join(",", cells) + "]";
        }

        return "[" + string.Join(",", rows) + "]";
    }

    private static string FormatComplex(Types.ComplexValue c, int precision)
    {
        // ComponentReal/ComponentImag wrap the decimal in an integer-vs-float-origin
        // scalar so FormatMagnitude renders 3 (not 3.0) for integral components —
        // matching ValueFormatter.FormatRealComponent's behaviour.
        var re = FormatComponent(c.Real, precision);
        var im = FormatComponent(c.Imaginary, precision);
        return "{\"re\":" + re + ",\"im\":" + im + "}";
    }

    private static string FormatComponent(decimal d, int precision)
    {
        var sv = d == Math.Truncate(d)
            ? (CalcValue)new ScalarValue(d, IsFloat: false)
            : new ScalarValue(d, IsFloat: true);
        return ValueFormatter.FormatMagnitude(sv, precision);
    }

    private static string JsonString(string s)
    {
        var sb = new StringBuilder(s.Length + 2);
        sb.Append('"');
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (ch < 0x20)
                    {
                        sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(ch);
                    }

                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }
}
