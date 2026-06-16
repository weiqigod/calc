using System.Globalization;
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

    /// <summary>Formats a value for display.</summary>
    /// <param name="value">The value to render.</param>
    /// <param name="precision">Significant digits for decimal scalars.</param>
    /// <returns>The display string.</returns>
    public static string Format(CalcValue value, int precision = DefaultPrecision) => value switch
    {
        IntegerValue i => i.Value.ToString(CultureInfo.InvariantCulture),
        ScalarValue { IsFloat: true } s => FormatFloat(s.Value, precision),
        ScalarValue { IsFloat: false } s => FormatIntegerOriginScalar(s.Value, precision),
        BooleanValue b => b.Value ? "true" : "false",
        Types.ComplexValue c => FormatComplex(c, precision),
        // FunctionValue is not printable: a bare function reference must raise an
        // arity error before reaching the formatter. This arm exists as a defensive
        // guard so a leak is an obvious programmer bug rather than a silent fall-through.
        Types.FunctionValue => throw new InvalidOperationException(
            "a FunctionValue is not printable; a bare function reference must raise "
            + "an arity error before reaching the formatter"),
        _ => throw new InvalidOperationException($"unhandled value {value.GetType().Name}"),
    };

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
    private static string FormatFloat(decimal value, int precision)
    {
        if (value == 0m)
        {
            return "0";
        }

        var magnitude = (int)Math.Floor(Math.Log10((double)Math.Abs(value)));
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
    private static string FormatIntegerOriginScalar(decimal value, int precision)
    {
        if (value == 0m)
        {
            return "0";
        }

        var magnitude = (int)Math.Floor(Math.Log10((double)Math.Abs(value)));
        var places = Math.Max(0, precision - magnitude - 1);
        var text = value.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        if (text.Contains('.'))
        {
            text = text.TrimEnd('0').TrimEnd('.');
        }

        return text;
    }
}
