using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Calc.Core.Types;

namespace Calc.Core.Evaluation;

/// <summary>
/// Renders a <see cref="CalcValue"/> to the text the CLI prints.
/// <list type="bullet">
/// <item><see cref="IntegerValue"/>: printed bare (e.g. <c>42</c>).</item>
/// <item>
///   <see cref="ScalarValue"/> with <c>IsFloat = true</c> (a division result): printed
///   in fixed-point notation at <c>precision</c> significant digits with redundant
///   trailing zeros trimmed, but always keeping a decimal point so the result stays
///   visually distinct from an integer (spec "Numeric Type Promotion":
///   <c>7 / 1</c> → <c>7.0</c>, <c>20 / 5 / 2</c> → <c>2.0</c>). The <c>.0</c>
///   guarantee holds at every magnitude — including ≥ 12-digit whole numbers where
///   the fixed-point specifier is <c>F0</c> and produces no decimal point.
/// </item>
/// <item>
///   <see cref="ScalarValue"/> with <c>IsFloat = false</c> (an oversized integer
///   literal or an integer-arithmetic result that overflowed <c>long</c>): printed
///   bare like an integer.
/// </item>
/// </list>
/// </summary>
public static class ValueFormatter
{
    /// <summary>The default number of significant digits (spec section 10).</summary>
    public const int DefaultPrecision = 12;

    // Number of significant figures used in scientific notation output (D4: matches
    // spec examples and the task observable — 9.22337e18, 1.23457e9, etc.).
    private const int ScientificSignificantDigits = 6;

    /// <summary>Formats a value for display.</summary>
    /// <param name="value">The value to render.</param>
    /// <param name="precision">Significant digits for decimal scalars.</param>
    /// <returns>The display string.</returns>
    public static string Format(CalcValue value, int precision = DefaultPrecision)
    {
        var text = FormatMagnitude(value, precision);
        if (value.Unit is not { DisplayName: { } unit })
        {
            return text;
        }

        // A unit-bearing complex value is parenthesized so the unit binds to the whole
        // number, not just the imaginary term: `(3+4i) Ohm`, not `3+4i Ohm` (spec §6).
        // The parens appear ONLY when a complex carries a unit AND has a non-zero imaginary
        // part; a bare complex stays `3+4i`, a zero-imaginary complex collapses to the real
        // part and renders `3 Ohm` (no parens), and a real/integer with a unit stays `5 m`.
        var body = value is Types.ComplexValue { Imaginary: not 0m } ? $"({text})" : text;
        return $"{body} {unit}";
    }

    // The per-type magnitude renderer. The unit suffix (if any) is appended by
    // Format after this method returns. Widened to internal so JsonValueFormatter
    // can reuse the exact same number strings as the text formatter (single source
    // of truth for the .0 rule, bare integers, scientific auto-switch, complex).
    internal static string FormatMagnitude(CalcValue value, int precision) => value switch
    {
        IntegerValue i => i.Value.ToString(CultureInfo.InvariantCulture),
        ScalarValue { IsFloat: true } s => FormatFloat(s.Value, precision),
        ScalarValue { IsFloat: false } s => FormatIntegerOriginScalar(s.Value, precision),
        BooleanValue b => b.Value ? "true" : "false",
        NaNValue => "NaN",
        StringValue s => s.Value,
        Types.ComplexValue c => FormatComplex(c, precision),
        VectorValue v => FormatVector(v, precision),
        MatrixValue m => FormatMatrix(m, precision),
        // FunctionValue is not printable: a bare function reference must raise an
        // arity error before reaching the formatter. This arm exists as a defensive
        // guard so a leak is an obvious programmer bug rather than a silent fall-through.
        Types.FunctionValue => throw new InvalidOperationException(
            "a FunctionValue is not printable; a bare function reference must raise "
            + "an arity error before reaching the formatter"),
        _ => throw new InvalidOperationException($"unhandled value {value.GetType().Name}"),
    };

    /// <summary>
    /// Renders a vector as comma-space-separated elements inside square brackets.
    /// A homogeneous-unit vector carries its shared unit on the <see cref="VectorValue"/>
    /// itself (set at construction in <c>EvalVector</c>); each element is rendered bare
    /// so <see cref="Format"/> appends the unit exactly once after the closing bracket
    /// (spec §"Vector Display"). A dimensionless vector keeps the existing per-element
    /// rendering. Empty → <c>[]</c> (or <c>[] unit</c> when a unit is present).
    /// </summary>
    private static string FormatVector(VectorValue value, int precision)
    {
        // When the vector carries a shared unit, render each element via FormatMagnitude
        // (suppresses any per-element unit suffix). After Step 2 the elements are always
        // dimensionless, but this is explicit and defensive.
        var renderElement = value.Unit is null
            ? (Func<CalcValue, string>)(element => Format(element, precision))
            : element => FormatMagnitude(element, precision);
        return "[" + string.Join(", ", value.Elements.Select(renderElement)) + "]";
    }

    /// <summary>
    /// Renders a matrix as rows of comma-space-separated elements, rows joined by
    /// <c>"; "</c>, inside square brackets: <c>[1, 2; 3, 4]</c> (spec §7).
    /// </summary>
    private static string FormatMatrix(MatrixValue m, int precision)
    {
        var rows = new string[m.Rows];
        for (var r = 0; r < m.Rows; r++)
        {
            var cells = new string[m.Cols];
            for (var c = 0; c < m.Cols; c++)
            {
                cells[c] = Format(m.At(r, c), precision);
            }

            rows[r] = string.Join(", ", cells);
        }

        return "[" + string.Join("; ", rows) + "]";
    }

    // Render a complex value as `a+bi` / `a-bi`. A zero imaginary part collapses
    // to the real part alone (spec §12: `3+0i` prints `3`). Each component is
    // rendered by the same real-number rules used elsewhere: an integral component
    // prints bare, a fractional one with a decimal point. The imaginary sign is
    // emitted explicitly, and the magnitude of the imaginary coefficient is what
    // follows it (so `3-4i`, not `3+-4i`).
    private static string FormatComplex(Types.ComplexValue c, int precision)
    {
        if (c.Imaginary == 0m)
        {
            return FormatRealComponent(c.Real, precision);
        }

        var real = FormatRealComponent(c.Real, precision);
        var sign = c.Imaginary < 0m ? "-" : "+";
        var imag = FormatRealComponent(Math.Abs(c.Imaginary), precision);
        return $"{real}{sign}{imag}i";
    }

    // Render one real component of a complex value. Integral values print bare
    // (3, 0, 150); non-integral values use the float renderer so they keep a
    // decimal point. This mirrors how IntegerValue vs ScalarValue would render.
    private static string FormatRealComponent(decimal value, int precision) =>
        value == Math.Truncate(value)
            ? FormatIntegerOriginScalar(value, precision)
            : FormatFloat(value, precision);

    // Division results: fixed-point at `precision` significant digits with
    // redundant trailing zeros trimmed (2.50 -> "2.5"), but always keeping a
    // decimal point (7.0 -> "7.0") so a float is visually distinct from an integer.
    //
    // The `.0` guarantee holds at every magnitude: when magnitude ≥ precision the
    // format specifier is "F0" which produces no decimal point. We trim first and
    // then unconditionally re-add ".0" if no decimal point survives.
    //
    // Spec §10 `auto`: switch to scientific when magnitude > precision (D5: strict
    // `>` keeps all fixed-point goldens at magnitude ≤ 12 and switches at magnitude 13+).
    private static string FormatFloat(decimal value, int precision)
    {
        if (value == 0m)
        {
            return "0";
        }

        var magnitude = (int)Math.Floor(Math.Log10((double)Math.Abs(value)));

        // Switch to scientific notation for large magnitudes (spec §10 `auto`).
        if (magnitude > precision)
        {
            return FormatScientific(value, magnitude);
        }

        var places = Math.Max(0, precision - magnitude - 1);
        var text = value.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        // Trim redundant trailing zeros and the decimal point from fractional strings.
        if (text.Contains('.'))
        {
            text = text.TrimEnd('0').TrimEnd('.');
        }

        // Re-add ".0" when no decimal point remains (post-trim, or never had one due
        // to F0 format for values with magnitude ≥ precision).
        if (!text.Contains('.'))
        {
            text += ".0";
        }

        return text;
    }

    // Oversized integer literals and integer-arithmetic overflow results: these are
    // integer-origin values that happen to be stored as decimal. They print bare
    // (no ".0"), matching the integer display contract, at precision significant
    // digits with trailing zeros trimmed.
    //
    // Spec §10 `auto`: switch to scientific when magnitude > precision (same threshold
    // as FormatFloat so `long.MaxValue + 1` renders `9.22337e18`, not 19 bare digits).
    private static string FormatIntegerOriginScalar(decimal value, int precision)
    {
        if (value == 0m)
        {
            return "0";
        }

        var magnitude = (int)Math.Floor(Math.Log10((double)Math.Abs(value)));

        // Switch to scientific notation for large magnitudes (spec §10 `auto`).
        if (magnitude > precision)
        {
            return FormatScientific(value, magnitude);
        }

        var places = Math.Max(0, precision - magnitude - 1);
        var text = value.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        if (text.Contains('.'))
        {
            text = text.TrimEnd('0').TrimEnd('.');
        }

        return text;
    }

    // Render `value` in scientific form: one digit before the decimal point, a
    // mantissa rounded to ScientificSignificantDigits significant figures with
    // trailing zeros trimmed, and a bare integer exponent (e.g. 9223372036854775808
    // → "9.22337e18"). The decimal point is dropped when the rounded mantissa is
    // whole (1e20 → "1e20", not "1.0e20").
    private static string FormatScientific(decimal value, int magnitude)
    {
        // Scale the value to [1, 10) by dividing by 10^magnitude. Using exact decimal
        // arithmetic (not double) to avoid precision loss for values within decimal range.
        var mantissa = value / Pow10(magnitude);

        // Round to ScientificSignificantDigits significant figures: since the mantissa
        // is in [1, 10), we need ScientificSignificantDigits - 1 decimal places.
        var rounded = Math.Round(mantissa, ScientificSignificantDigits - 1, MidpointRounding.ToEven);
        var text = rounded.ToString(
            "F" + (ScientificSignificantDigits - 1).ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture);

        // Trim trailing zeros and the decimal point (so "1.00000" → "1", not "1.0e13").
        if (text.Contains('.'))
        {
            text = text.TrimEnd('0').TrimEnd('.');
        }

        return $"{text}e{magnitude.ToString(CultureInfo.InvariantCulture)}";
    }

    // Compute 10^n as an exact decimal value. The `magnitude` parameter here is the
    // floor(log10(abs(value))) of an in-range decimal, so it is always in [0, 28].
    private static decimal Pow10(int n)
    {
        var result = 1m;
        for (var i = 0; i < n; i++)
        {
            result *= 10m;
        }

        return result;
    }
}
