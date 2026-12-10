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
    /// <param name="mode">The notation mode (auto, scientific, or engineering).</param>
    public static string FormatValue(CalcValue value, int precision = ValueFormatter.DefaultPrecision,
        NotationMode mode = NotationMode.Auto) =>
        value switch
        {
            VectorValue v => FormatVector(v, precision, mode),
            MatrixValue m => FormatMatrix(m, precision, mode),
            RecordValue r => FormatRecord(r, precision, mode),
            PlotValue p => FormatPlot(p),
            Types.ComplexValue c => FormatComplex(c, precision, mode),
            UncertainValue u => FormatUncertain(u, precision, mode),
            DualValue d => FormatDual(d, precision, mode),
            NaNValue => "\"NaN\"",
            StringValue s => JsonString(s.Value),
            BooleanValue b => b.Value ? "true" : "false",
            Types.FunctionValue fn => JsonString(ValueFormatter.FormatMagnitude(fn, precision, mode)),
            // Integer / scalar (and unit-bearing scalar): bare magnitude is a valid JSON number.
            _ => ValueFormatter.FormatMagnitude(value, precision, mode),
        };

    /// <summary>
    /// Returns the <c>DisplayName</c> of the value's shared unit, or <see langword="null"/>
    /// when the value is dimensionless. Used by the envelope formatter to emit the
    /// single <c>"unit"</c> key for homogeneous-unit vectors and matrices (spec §10).
    /// </summary>
    public static string? UnitOf(CalcValue value) => value.Unit?.DisplayName;

    /// <summary>
    /// Returns the lossless decimal string for a top-level float-origin scalar whose
    /// exact value is lost when round-tripped through an IEEE-754 double (~15 significant
    /// digits), or <see langword="null"/> when the value round-trips exactly or is not an
    /// eligible scalar. Only a top-level <see cref="ScalarValue"/> with <c>IsFloat = true</c>
    /// is eligible; vector/matrix elements and complex components have no per-element repr
    /// in the schema (spec §10 high-precision repr).
    /// </summary>
    /// <param name="value">The value to inspect.</param>
    public static string? ReprOf(CalcValue value)
    {
        if (value is not ScalarValue { IsFloat: true, Binary64Value: null } s)
        {
            return null;
        }

        return IsLossyThroughDouble(s.Value)
            ? s.Value.ToString(CultureInfo.InvariantCulture)
            : null;
    }

    /// <summary>
    /// Returns the machine (double round-trippable) JSON number string for a high-precision
    /// scalar — the decimal cast to <see cref="double"/> and formatted round-trippably.
    /// On the lossy branch (where <see cref="ReprOf"/> is non-null) this carries more digits
    /// than <paramref name="precision"/>; otherwise it falls back to the precision-bounded
    /// <see cref="FormatValue"/> number, leaving every non-high-precision case unchanged.
    /// </summary>
    /// <param name="value">The value to serialise.</param>
    /// <param name="precision">Significant digits for the non-lossy fallback path.</param>
    /// <param name="mode">The notation mode (auto, scientific, or engineering).</param>
    public static string MachineValue(CalcValue value, int precision,
        NotationMode mode = NotationMode.Auto) =>
        MachineValue(value, precision, ReprOf(value), mode);

    /// <summary>
    /// As <see cref="MachineValue(CalcValue,int,NotationMode)"/>, but reuses an already-computed
    /// <paramref name="repr"/> (the result of <see cref="ReprOf"/>) to avoid recomputing the
    /// double round-trip predicate. A non-null <paramref name="repr"/> marks the lossy branch.
    /// </summary>
    /// <param name="value">The value to serialise.</param>
    /// <param name="precision">Significant digits for the non-lossy fallback path.</param>
    /// <param name="repr">The precomputed repr string from <see cref="ReprOf"/>, or <see langword="null"/>.</param>
    /// <param name="mode">The notation mode (auto, scientific, or engineering).</param>
    public static string MachineValue(CalcValue value, int precision, string? repr,
        NotationMode mode = NotationMode.Auto) =>
        repr is not null && value is ScalarValue { IsFloat: true } s
            ? DoubleRoundtrip(s.Value)
            : FormatValue(value, precision, mode);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="d"/> does not survive a round-trip
    /// through an IEEE-754 <see cref="double"/> — i.e. when carrying the value through
    /// <c>double</c> and back loses precision. A value whose double representation rounds beyond
    /// <see cref="decimal.MaxValue"/> (so the back-cast would throw <see cref="OverflowException"/>)
    /// is, by definition, not preserved and is therefore reported as lossy.
    /// </summary>
    private static bool IsLossyThroughDouble(decimal d)
    {
        var roundtrip = ((double)d).ToString("G15", CultureInfo.InvariantCulture);
        try
        {
            var back = decimal.Parse(roundtrip, NumberStyles.Float, CultureInfo.InvariantCulture);
            return back != d;
        }
        catch (OverflowException)
        {
            // The double round-trip rounded |d| beyond Decimal.MaxValue, so it cannot fit
            // back into a decimal — the value is, by definition, not preserved: treat as lossy.
            return true;
        }
    }

    private static string DoubleRoundtrip(decimal d) =>
        ((double)d).ToString("R", CultureInfo.InvariantCulture);

    private static string FormatMatrix(MatrixValue m, int precision,
        NotationMode mode = NotationMode.Auto)
    {
        var rows = new string[m.Rows];
        for (var r = 0; r < m.Rows; r++)
        {
            var cells = new string[m.Cols];
            for (var c = 0; c < m.Cols; c++)
            {
                cells[c] = FormatValue(m.At(r, c), precision, mode);
            }

            rows[r] = "[" + string.Join(",", cells) + "]";
        }

        return "[" + string.Join(",", rows) + "]";
    }

    private static string FormatUncertain(UncertainValue u, int precision,
        NotationMode mode = NotationMode.Auto)
    {
        var val = u.Binary64Value is { } binaryVal
            ? ValueFormatter.FormatMagnitude(
                new ScalarValue(u.Value, IsFloat: false, binaryVal), precision, mode)
            : FormatComponent(u.Value, precision, mode);
        var err = u.Binary64Error is { } binaryErr
            ? ValueFormatter.FormatMagnitude(
                new ScalarValue(u.Error, IsFloat: false, binaryErr), precision, mode)
            : FormatComponent(u.Error, precision, mode);
        return "{\"value\":" + val + ",\"error\":" + err + "}";
    }

    private static string FormatDual(DualValue d, int precision,
        NotationMode mode = NotationMode.Auto)
    {
        var val = d.Binary64Value is { } binaryVal
            ? ValueFormatter.FormatMagnitude(
                new ScalarValue(d.Value, IsFloat: false, binaryVal), precision, mode)
            : FormatComponent(d.Value, precision, mode);
        var deriv = d.Binary64Deriv is { } binaryDeriv
            ? ValueFormatter.FormatMagnitude(
                new ScalarValue(d.Deriv, IsFloat: false, binaryDeriv), precision, mode)
            : FormatComponent(d.Deriv, precision, mode);
        return "{\"value\":" + val + ",\"deriv\":" + deriv + "}";
    }

    private static string FormatComplex(Types.ComplexValue c, int precision,
        NotationMode mode = NotationMode.Auto)
    {
        // ComponentReal/ComponentImag wrap the decimal in an integer-vs-float-origin
        // scalar so FormatMagnitude renders 3 (not 3.0) for integral components —
        // matching ValueFormatter.FormatRealComponent's behaviour.
        var re = c.Binary64Real is { } binaryReal
            ? ValueFormatter.FormatMagnitude(
                new ScalarValue(c.Real, IsFloat: false, binaryReal), precision, mode)
            : FormatComponent(c.Real, precision, mode);
        var im = c.Binary64Imaginary is { } binaryImaginary
            ? ValueFormatter.FormatMagnitude(
                new ScalarValue(c.Imaginary, IsFloat: false, binaryImaginary), precision, mode)
            : FormatComponent(c.Imaginary, precision, mode);
        return "{\"re\":" + re + ",\"im\":" + im + "}";
    }

    private static string FormatComponent(decimal d, int precision,
        NotationMode mode = NotationMode.Auto)
    {
        var sv = d == Math.Truncate(d)
            ? (CalcValue)new ScalarValue(d, IsFloat: false)
            : new ScalarValue(d, IsFloat: true);
        return ValueFormatter.FormatMagnitude(sv, precision, mode);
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

    private static string FormatVector(VectorValue v, int precision, NotationMode mode)
    {
        var len = v.Length;
        if (len == 0)
        {
            return "[]";
        }

        var sb = new StringBuilder();
        sb.Append('[');
        for (var i = 0; i < len; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }

            sb.Append(FormatValue(v.ElementAt(i), precision, mode));
        }

        sb.Append(']');
        return sb.ToString();
    }

    private static string FormatRecord(RecordValue r, int precision, NotationMode mode)
    {
        if (r.Fields.IsEmpty)
        {
            return "{}";
        }

        var sb = new StringBuilder();
        sb.Append('{');
        for (var i = 0; i < r.Fields.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }

            var (key, val) = r.Fields[i];
            sb.Append(JsonString(key)).Append(':').Append(FormatValue(val, precision, mode));
        }

        sb.Append('}');
        return sb.ToString();
    }

    private static string FormatPlot(PlotValue p)
    {
        var titleJson = p.Title is { } title ? JsonString(title) : "null";
        var sb = new StringBuilder();
        sb.Append("{\"kind\":\"plot\",\"title\":")
          .Append(titleJson)
          .Append(",\"seriesCount\":")
          .Append(p.SeriesCount.ToString(CultureInfo.InvariantCulture))
          .Append(",\"braille\":")
          .Append(JsonString(p.RenderBraille()))
          .Append(",\"svg\":")
          .Append(JsonString(p.RenderSvg()))
          .Append('}');
        return sb.ToString();
    }
}
