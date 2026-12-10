using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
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
    /// <param name="mode">The notation mode (auto, scientific, or engineering).</param>
    /// <param name="integerBase">The display radix for integer scalars (2, 8, 10, or 16). Default 10.</param>
    /// <returns>The display string.</returns>
    public static string Format(CalcValue value, int precision = DefaultPrecision,
        NotationMode mode = NotationMode.Auto, int integerBase = 10)
    {
        var text = FormatMagnitude(value, precision, mode, integerBase);
        if (value.Unit is not { DisplayName: { } unit })
        {
            return text;
        }

        // A unit-bearing complex value is parenthesized so the unit binds to the whole
        // number, not just the imaginary term: `(3+4i) Ohm`, not `3+4i Ohm` (spec §6).
        // The parens appear ONLY when a complex carries a unit AND has a non-zero imaginary
        // part; a bare complex stays `3+4i`, a zero-imaginary complex collapses to the real
        // part and renders `3 Ohm` (no parens), and a real/integer with a unit stays `5 m`.
        var body = value is Types.ComplexValue complex && ComplexHasImaginaryPart(complex)
            ? $"({text})"
            : text;
        return $"{body} {unit}";
    }

    // The per-type magnitude renderer. The unit suffix (if any) is appended by
    // Format after this method returns. Widened to internal so JsonValueFormatter
    // can reuse the exact same number strings as the text formatter (single source
    // of truth for the .0 rule, bare integers, scientific auto-switch, complex).
    // integerBase applies only to the IntegerValue arm in Auto mode.
    internal static string FormatMagnitude(CalcValue value, int precision,
        NotationMode mode = NotationMode.Auto, int integerBase = 10) => value switch
        {
            // Non-decimal bases (2/8/16) always take precedence over decimal scientific/
            // engineering notation for IntegerValue. Base-10 integers follow the active
            // notation mode and Auto magnitude threshold (P4-013).
            IntegerValue i => integerBase != 10
                ? FormatInteger(i.Value, integerBase)
                : FormatNumber((decimal)i.Value, precision, mode, isFloat: false),
            ScalarValue { Binary64Value: { } d } s =>
                FormatBinary64(d, precision, mode, s.IsFloat),
            ScalarValue { IsFloat: true } s => FormatNumber(s.Value, precision, mode, isFloat: true),
            ScalarValue { IsFloat: false } s => FormatNumber(s.Value, precision, mode, isFloat: false),
            BooleanValue b => b.Value ? "true" : "false",
            NaNValue => "NaN",
            StringValue s => s.Value,
            Types.ComplexValue c => FormatComplex(c, precision, mode),
            UncertainValue u => FormatUncertain(u, precision, mode),
            DualValue d => FormatDual(d, precision, mode),
            VectorValue v => FormatVector(v, precision, mode),
            MatrixValue m => FormatMatrix(m, precision, mode),
            RecordValue r => FormatRecord(r, precision, mode, integerBase),
            PlotValue p => p.RenderBraille(),
            Types.FunctionValue fn => FormatFunction(fn),
            _ => throw new InvalidOperationException($"unhandled value {value.GetType().Name}"),
        };

    // Sign-then-magnitude radix formatter for IntegerValue. Handles long.MinValue safely
    // by computing magnitude as an unsigned long. For base 10 falls through to the standard
    // invariant-culture formatter. Prefix conventions: 0x/0b/0o for 16/2/8.
    // The settings layer validates that integerBase is one of 2, 8, 10, 16 before reaching here.
    private static string FormatInteger(long value, int integerBase)
    {
        if (integerBase == 10)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        var (prefix, radix) = integerBase switch
        {
            16 => ("0x", 16UL),
            2 => ("0b", 2UL),
            8 => ("0o", 8UL),
            _ => ("", 10UL), // defensive: should never hit this path
        };

        if (radix == 10UL)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        var negative = value < 0;
        // Handle long.MinValue: -(long.MinValue + 1) avoids the positive-overflow;
        // then add 1 back via unsigned arithmetic.
        var magnitude = negative
            ? (ulong)(-(value + 1)) + 1UL
            : (ulong)value;

        if (magnitude == 0UL)
        {
            return prefix + "0";
        }

        const string Digits = "0123456789abcdef";
        var sb = new StringBuilder();
        while (magnitude > 0UL)
        {
            sb.Insert(0, Digits[(int)(magnitude % radix)]);
            magnitude /= radix;
        }

        return (negative ? "-" : "") + prefix + sb;
    }

    // Dispatch a scalar magnitude to the right renderer for the notation mode.
    private static string FormatNumber(decimal value, int precision, NotationMode mode, bool isFloat)
        => mode switch
        {
            NotationMode.Scientific => FormatExplicitScientific(value, precision),
            NotationMode.Engineering => FormatEngineering(value, precision),
            _ => isFloat ? FormatFloat(value, precision) : FormatIntegerOriginScalar(value, precision),
        };

    // Binary64 Auto output uses the runtime's round-trip representation rather than
    // the decimal engine's user-selected precision. This is the contract that makes
    // `0.1 + 0.2` visibly demonstrate binary floating-point as
    // `0.30000000000000004`. Explicit notation still honours the requested number of
    // significant digits.
    private static string FormatBinary64(
        double value, int precision, NotationMode mode, bool isFloat) => mode switch
        {
            NotationMode.Scientific => NormalizeBinary64Exponent(
                value.ToString($"E{Math.Clamp(precision - 1, 0, 16)}", CultureInfo.InvariantCulture),
                keepFloatMarker: false),
            NotationMode.Engineering => FormatBinary64Engineering(value, precision),
            _ => NormalizeBinary64Exponent(
                value.ToString("R", CultureInfo.InvariantCulture), isFloat),
        };

    private static string FormatBinary64Engineering(double value, int precision)
    {
        if (value == 0d)
        {
            return "0e0";
        }

        var exponent = (int)Math.Floor(Math.Log10(Math.Abs(value)) / 3d) * 3;
        var mantissa = value / Math.Pow(10d, exponent);
        var wholeDigits = Math.Max(1, (int)Math.Floor(Math.Log10(Math.Abs(mantissa))) + 1);
        var decimalPlaces = Math.Clamp(precision - wholeDigits, 0, 16);
        var body = mantissa.ToString($"F{decimalPlaces}", CultureInfo.InvariantCulture)
            .TrimEnd('0')
            .TrimEnd('.');
        return $"{body}e{exponent.ToString(CultureInfo.InvariantCulture)}";
    }

    private static string NormalizeBinary64Exponent(string text, bool keepFloatMarker)
    {
        var exponentIndex = text.IndexOfAny(['e', 'E']);
        if (exponentIndex < 0)
        {
            return keepFloatMarker && !text.Contains('.') ? text + ".0" : text;
        }

        var mantissa = text[..exponentIndex].TrimEnd('0').TrimEnd('.');
        if (mantissa is "" or "-")
        {
            mantissa += "0";
        }

        var exponent = int.Parse(
            text[(exponentIndex + 1)..],
            NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture);
        return $"{mantissa}e{exponent.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// Renders a vector as comma-space-separated elements inside square brackets.
    /// A homogeneous-unit vector carries its shared unit on the <see cref="VectorValue"/>
    /// itself (set at construction in <c>EvalVector</c>); each element is rendered bare
    /// so <see cref="Format"/> appends the unit exactly once after the closing bracket
    /// (spec §"Vector Display"). A dimensionless vector keeps the existing per-element
    /// rendering. Empty → <c>[]</c> (or <c>[] unit</c> when a unit is present).
    /// </summary>
    private static string FormatVector(VectorValue value, int precision,
        NotationMode mode = NotationMode.Auto)
    {
        var len = value.Length;
        if (len == 0)
        {
            return "[]";
        }

        var sb = new StringBuilder();
        sb.Append('[');
        var hasSharedUnit = value.Unit is not null;
        for (var i = 0; i < len; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            var element = value.ElementAt(i);
            sb.Append(hasSharedUnit
                ? FormatMagnitude(element, precision, mode)
                : Format(element, precision, mode));
        }

        sb.Append(']');
        return sb.ToString();
    }

    /// <summary>
    /// Renders a matrix as rows of comma-space-separated elements, rows joined by
    /// <c>"; "</c>, inside square brackets: <c>[1, 2; 3, 4]</c> (spec §7).
    /// </summary>
    private static string FormatMatrix(MatrixValue m, int precision,
        NotationMode mode = NotationMode.Auto)
    {
        var rows = new string[m.Rows];
        for (var r = 0; r < m.Rows; r++)
        {
            var cells = new string[m.Cols];
            for (var c = 0; c < m.Cols; c++)
            {
                cells[c] = Format(m.At(r, c), precision, mode);
            }

            rows[r] = string.Join(", ", cells);
        }

        return "[" + string.Join("; ", rows) + "]";
    }

    private static string FormatRecord(RecordValue r, int precision,
        NotationMode mode = NotationMode.Auto, int integerBase = 10)
    {
        if (r.Fields.IsEmpty)
        {
            return "{}";
        }

        var sb = new StringBuilder();
        sb.Append("{ ");
        for (var i = 0; i < r.Fields.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            var (key, val) = r.Fields[i];
            sb.Append(key).Append(": ").Append(Format(val, precision, mode, integerBase));
        }

        sb.Append(" }");
        return sb.ToString();
    }

    private static string FormatFunction(Types.FunctionValue fn) => fn.Kind switch
    {
        FunctionKind.Lambda => $"<lambda({string.Join(", ", fn.Parameters)})>",
        FunctionKind.Builtin or FunctionKind.HigherOrder => $"<builtin {fn.Name}>",
        _ => $"<function {fn.Name}({string.Join(", ", fn.Parameters)})>",
    };

    private static string FormatUncertain(UncertainValue u, int precision,
        NotationMode mode = NotationMode.Auto)
    {
        if (u is { Binary64Value: { } bv, Binary64Error: { } be })
        {
            var bvText = FormatBinary64(bv, precision, mode, isFloat: false);
            var beText = FormatBinary64(be, precision, mode, isFloat: false);
            return $"{bvText} ± {beText}";
        }

        var valText = FormatNumber(u.Value, precision, mode, isFloat: false);
        var errText = FormatNumber(u.Error, precision, mode, isFloat: false);
        return $"{valText} ± {errText}";
    }

    private static string FormatDual(DualValue d, int precision,
        NotationMode mode = NotationMode.Auto)
    {
        if (d is { Binary64Value: { } bv, Binary64Deriv: { } bd })
        {
            var bvText = FormatBinary64(bv, precision, mode, isFloat: false);
            var bdText = FormatBinary64(bd, precision, mode, isFloat: false);
            return $"{bvText} + {bdText}ε";
        }

        var valText = FormatRealComponent(d.Value, precision, mode);
        var derivText = FormatRealComponent(d.Deriv, precision, mode);
        return $"{valText} + {derivText}ε";
    }

    // Render a complex value as `a+bi` / `a-bi`. A zero imaginary part collapses
    // to the real part alone (spec §12: `3+0i` prints `3`). Each component is
    // rendered by the same real-number rules used elsewhere: an integral component
    // prints bare, a fractional one with a decimal point. The imaginary sign is
    // emitted explicitly, and the magnitude of the imaginary coefficient is what
    // follows it (so `3-4i`, not `3+-4i`).
    private static string FormatComplex(Types.ComplexValue c, int precision,
        NotationMode mode = NotationMode.Auto)
    {
        if (c is { Binary64Real: { } binaryReal, Binary64Imaginary: { } binaryImaginary })
        {
            if (binaryImaginary == 0d)
            {
                return FormatBinary64(binaryReal, precision, mode, isFloat: false);
            }

            var binaryRealText = FormatBinary64(
                binaryReal, precision, mode, isFloat: false);
            var binarySign = binaryImaginary < 0d ? "-" : "+";
            var binaryImaginaryText = FormatBinary64(
                Math.Abs(binaryImaginary), precision, mode, isFloat: false);
            return $"{binaryRealText}{binarySign}{binaryImaginaryText}i";
        }

        if (c.Imaginary == 0m)
        {
            return FormatRealComponent(c.Real, precision, mode);
        }

        var real = FormatRealComponent(c.Real, precision, mode);
        var sign = c.Imaginary < 0m ? "-" : "+";
        var imag = FormatRealComponent(Math.Abs(c.Imaginary), precision, mode);
        return $"{real}{sign}{imag}i";
    }

    private static bool ComplexHasImaginaryPart(Types.ComplexValue value) =>
        value.Binary64Imaginary is { } binary
            ? binary != 0d
            : value.Imaginary != 0m;

    // Render one real component of a complex value. Integral values print bare
    // (3, 0, 150); non-integral values use the float renderer so they keep a
    // decimal point. This mirrors how IntegerValue vs ScalarValue would render.
    private static string FormatRealComponent(decimal value, int precision,
        NotationMode mode = NotationMode.Auto) =>
        mode != NotationMode.Auto
            ? FormatNumber(value, precision, mode, isFloat: value != Math.Truncate(value))
            : value == Math.Truncate(value)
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

    // Auto path: render `value` in scientific form using the fixed ScientificSignificantDigits
    // constant (6). This keeps auto-mode output byte-identical to the pre-P4-009 formatter
    // (regression guard: `9.22337e18`, `1e26`, `1e13` must not change). The magnitude is
    // pre-computed by the caller (FormatFloat / FormatIntegerOriginScalar) and passed in.
    private static string FormatScientific(decimal value, int magnitude)
    {
        // Scale the value to [1, 10) by dividing by 10^magnitude. Using exact decimal
        // arithmetic (not double) to avoid precision loss for values within decimal range.
        var mantissa = value / Pow10Signed(magnitude);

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

    // Explicit --notation scientific: one digit before the decimal point, `precision`
    // significant figures. Delegates to FormatExponential with step=1.
    private static string FormatExplicitScientific(decimal value, int precision)
        => FormatExponential(value, precision, exponentStep: 1);

    // Explicit --notation engineering: exponent a multiple of 3 (SI-prefix aligned),
    // 1-3 digits before the decimal point, `precision` significant figures.
    private static string FormatEngineering(decimal value, int precision)
        => FormatExponential(value, precision, exponentStep: 3);

    // Shared exponential renderer. exponentStep=1 => scientific, 3 => engineering.
    // `precision` is the number of significant figures in the mantissa (spec §10).
    private static string FormatExponential(decimal value, int precision, int exponentStep)
    {
        if (value == 0m)
        {
            return "0";
        }

        var negative = value < 0m;
        var abs = Math.Abs(value);
        var magnitude = (int)Math.Floor(Math.Log10((double)abs));

        // Snap the exponent DOWN to the nearest multiple of exponentStep. Math.Floor handles
        // negative magnitudes correctly: -5 -> -6 for step 3 (C# integer -5/3*3 would give -3).
        var exponent = (int)Math.Floor(magnitude / (double)exponentStep) * exponentStep;

        var mantissa = abs / Pow10Signed(exponent);           // in [1, 10^exponentStep)
        var leadDigits = (int)Math.Floor(Math.Log10((double)mantissa)) + 1; // 1..exponentStep
        var places = Math.Max(0, precision - leadDigits);
        var rounded = Math.Round(mantissa, places, MidpointRounding.ToEven);

        // Rounding may carry into a new order of magnitude (9.999 -> 10, or 999.9 -> 1000):
        // bump the exponent one full step and re-divide so the mantissa is back in range.
        if (rounded >= Pow10Signed(exponentStep))
        {
            exponent += exponentStep;
            mantissa = abs / Pow10Signed(exponent);
            leadDigits = (int)Math.Floor(Math.Log10((double)mantissa)) + 1;
            places = Math.Max(0, precision - leadDigits);
            rounded = Math.Round(mantissa, places, MidpointRounding.ToEven);
        }

        var text = rounded.ToString(
            "F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        if (text.Contains('.'))
        {
            text = text.TrimEnd('0').TrimEnd('.');
        }

        if (negative)
        {
            text = "-" + text;
        }

        return $"{text}e{exponent.ToString(CultureInfo.InvariantCulture)}";
    }

    // Compute 10^n as an exact decimal value for any integer n (positive or negative).
    // Positive: multiply up; negative: divide down. Exact within decimal's range.
    private static decimal Pow10Signed(int n)
    {
        var p = 1m;
        for (var i = 0; i < Math.Abs(n); i++)
        {
            p *= 10m;
        }

        return n < 0 ? 1m / p : p;
    }
}
