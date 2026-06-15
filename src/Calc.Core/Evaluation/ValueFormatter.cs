using System.Globalization;
using Calc.Core.Types;

namespace Calc.Core.Evaluation;

/// <summary>
/// Renders a <see cref="CalcValue"/> to the text the CLI prints. Integers print
/// bare; decimal scalars print in auto (fixed-point) notation at the given
/// significant-digit <c>precision</c> with trailing zeros trimmed.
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
        ScalarValue s => FormatScalar(s.Value, precision),
        _ => throw new InvalidOperationException($"unhandled value {value.GetType().Name}"),
    };

    // Fixed-point at `precision` significant digits, with trailing zeros (and a
    // bare decimal point) trimmed so 2.5 -> "2.5" and 2 -> "2".
    private static string FormatScalar(decimal value, int precision)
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
