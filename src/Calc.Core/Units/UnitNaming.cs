using System.Text;

namespace Calc.Core.Units;

/// <summary>
/// Reconstructs compound unit display names from operand spellings (e.g. <c>m*s</c>,
/// <c>m/s</c>, <c>m^2</c>) and renders a bracketed base-dimension summary
/// (e.g. <c>[L]</c>, <c>[T]</c>, <c>[L/T^2]</c>) for unit-mismatch diagnostics.
/// Plain compound formatting only — named-derived-unit recognition (<c>N</c>, <c>J</c>,
/// …) lands with the catalog in P2-006.
/// </summary>
public static class UnitNaming
{
    // SI base-dimension symbols in canonical order matching the UnitDimension fields.
    // Engineering §6.2 convention: L M T I Θ N J A D.
    private static readonly string[] BaseSymbols = ["L", "M", "T", "I", "Θ", "N", "J", "A", "D"];

    /// <summary>Display name for a product: "<paramref name="left"/>*<paramref name="right"/>".</summary>
    /// <param name="left">The display name of the left operand unit.</param>
    /// <param name="right">The display name of the right operand unit.</param>
    /// <returns>The compound display name.</returns>
    public static string Multiply(string left, string right) => $"{left}*{right}";

    /// <summary>Display name for a quotient: "<paramref name="left"/>/<paramref name="right"/>".</summary>
    /// <param name="left">The display name of the numerator unit.</param>
    /// <param name="right">The display name of the denominator unit.</param>
    /// <returns>The compound display name.</returns>
    public static string Divide(string left, string right) => $"{left}/{right}";

    /// <summary>
    /// Display name for a power: "<paramref name="baseName"/>^<paramref name="exponent"/>",
    /// or just "<paramref name="baseName"/>" when the exponent is 1. For a compound base,
    /// the exponent is distributed over every factor so <c>(m/s)^2</c> renders as the
    /// unambiguous, parseable <c>m^2/s^2</c>.
    /// </summary>
    /// <param name="baseName">The display name of the base unit.</param>
    /// <param name="exponent">The integer exponent.</param>
    /// <returns>The compound display name.</returns>
    public static string Power(string baseName, int exponent)
    {
        if (exponent == 1)
        {
            return baseName;
        }

        if (baseName.IndexOfAny(['*', '/', '(']) >= 0
            && TryRaiseCompound(baseName, exponent, out var compound))
        {
            return compound;
        }

        return $"{baseName}^{exponent.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// Attempts to compute the display name and simplified factor list for an integer
    /// root (e.g. square root or cube root) of a unit expression: <c>m^2</c> with root 2
    /// → <c>m</c>, <c>m^2/s^2</c> with root 2 → <c>m/s</c>, <c>m^3</c> with root 3 → <c>m</c>.
    /// Returns <see langword="false"/> if the expression cannot be parsed or any combined
    /// factor exponent is not evenly divisible by <paramref name="root"/>.
    /// </summary>
    /// <param name="baseName">The display name of the base unit.</param>
    /// <param name="root">The positive integer root degree (e.g. 2 for sqrt, 3 for cbrt).</param>
    /// <param name="result">The formatted rooted unit display name on success.</param>
    /// <param name="rootedFactors">The rooted (name, exponent) factors on success.</param>
    /// <returns><see langword="true"/> when every factor exponent divides evenly by <paramref name="root"/>.</returns>
    public static bool TryRoot(
        string baseName,
        int root,
        out string result,
        out IReadOnlyList<(string Name, int Exponent)> rootedFactors)
    {
        result = string.Empty;
        rootedFactors = [];
        if (root <= 0 || string.IsNullOrWhiteSpace(baseName))
        {
            return false;
        }

        var ordered = new List<(string Name, int Exponent)>();
        if (!TryCollectFactors(baseName, sign: 1, ordered))
        {
            return false;
        }

        var combined = CombineFactors(ordered);
        if (combined.Count == 0)
        {
            return false;
        }

        var divided = new List<(string Name, int Exponent)>(combined.Count);
        foreach (var (name, exp) in combined)
        {
            if (exp % root != 0)
            {
                return false;
            }

            divided.Add((name, exp / root));
        }

        result = FormatFactors(divided);
        rootedFactors = divided;
        return true;
    }

    /// <summary>
    /// Formats a dimension vector using SI base unit symbols (<c>m</c>, <c>kg</c>, <c>s</c>,
    /// <c>A</c>, <c>K</c>, <c>mol</c>, <c>cd</c>, <c>rad</c>, <c>B</c>) when no named unit
    /// spelling is available.
    /// </summary>
    /// <param name="dim">The dimension vector to render.</param>
    /// <returns>An SI compound unit spelling such as <c>m/s</c> or <c>kg*m/s^2</c>.</returns>
    public static string SiBaseName(in UnitDimension dim)
    {
        ReadOnlySpan<int> exponents = [
            dim.Length, dim.Mass, dim.Time, dim.Current, dim.Temperature,
            dim.Amount, dim.Luminosity, dim.Angle, dim.Data
        ];
        ReadOnlySpan<string> symbols = ["m", "kg", "s", "A", "K", "mol", "cd", "rad", "B"];
        var factors = new List<(string Name, int Exponent)>();
        for (var i = 0; i < exponents.Length; i++)
        {
            if (exponents[i] != 0)
            {
                factors.Add((symbols[i], exponents[i]));
            }
        }

        return FormatFactors(factors);
    }

    private static bool TryRaiseCompound(string expression, int multiplier, out string result)
    {
        var ordered = new List<(string Name, int Exponent)>();
        if (!TryCollectFactors(expression, sign: 1, ordered))
        {
            result = string.Empty;
            return false;
        }

        var combined = new List<(string Name, int Exponent)>();
        foreach (var (name, factorExponent) in ordered)
        {
            var raisedExponent = factorExponent * multiplier;
            var index = combined.FindIndex(item => item.Name == name);
            if (index < 0)
            {
                combined.Add((name, raisedExponent));
            }
            else
            {
                var current = combined[index];
                combined[index] = (name, current.Exponent + raisedExponent);
            }
        }

        result = FormatFactors(combined);
        return true;
    }

    private static List<(string Name, int Exponent)> CombineFactors(
        List<(string Name, int Exponent)> ordered)
    {
        var combined = new List<(string Name, int Exponent)>();
        foreach (var (name, factorExponent) in ordered)
        {
            var index = combined.FindIndex(item => item.Name == name);
            if (index < 0)
            {
                combined.Add((name, factorExponent));
            }
            else
            {
                var current = combined[index];
                combined[index] = (name, current.Exponent + factorExponent);
            }
        }

        combined.RemoveAll(item => item.Exponent == 0);
        return combined;
    }

    private static string FormatFactors(List<(string Name, int Exponent)> combined)
    {
        var numerator = combined
            .Where(item => item.Exponent > 0)
            .Select(item => FormatFactor(item.Name, item.Exponent))
            .ToArray();
        var denominator = combined
            .Where(item => item.Exponent < 0)
            .Select(item => FormatFactor(item.Name, -item.Exponent))
            .ToArray();

        var numeratorText = numerator.Length == 0 ? "1" : string.Join('*', numerator);
        if (denominator.Length == 0)
        {
            return numeratorText;
        }

        var denominatorText = denominator.Length == 1
            ? denominator[0]
            : $"({string.Join('*', denominator)})";
        return $"{numeratorText}/{denominatorText}";
    }

    private static bool TryCollectFactors(
        string expression,
        int sign,
        List<(string Name, int Exponent)> factors)
    {
        expression = expression.Trim();
        while (IsWrappedGroup(expression))
        {
            expression = expression[1..^1].Trim();
        }

        var depth = 0;
        var start = 0;
        var factorSign = sign;
        var foundSeparator = false;
        for (var index = 0; index < expression.Length; index++)
        {
            switch (expression[index])
            {
                case '(':
                    depth++;
                    break;
                case ')':
                    if (--depth < 0)
                    {
                        return false;
                    }
                    break;
                case '*' or '/' when depth == 0:
                    if (!TryCollectFactors(expression[start..index], factorSign, factors))
                    {
                        return false;
                    }

                    factorSign = expression[index] == '/' ? -sign : sign;
                    start = index + 1;
                    foundSeparator = true;
                    break;
            }
        }

        if (depth != 0)
        {
            return false;
        }

        if (foundSeparator)
        {
            return TryCollectFactors(expression[start..], factorSign, factors);
        }

        var caret = expression.LastIndexOf('^');
        var name = caret < 0 ? expression : expression[..caret];
        var exponent = 1;
        if (caret >= 0
            && !int.TryParse(
                expression[(caret + 1)..],
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out exponent))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(name)
            || name.IndexOfAny(['*', '/', '(', ')', '^']) >= 0)
        {
            return false;
        }

        factors.Add((name, sign * exponent));
        return true;
    }

    private static bool IsWrappedGroup(string expression)
    {
        if (expression.Length < 2 || expression[0] != '(' || expression[^1] != ')')
        {
            return false;
        }

        var depth = 0;
        for (var index = 0; index < expression.Length; index++)
        {
            if (expression[index] == '(')
            {
                depth++;
            }
            else if (expression[index] == ')' && --depth == 0)
            {
                return index == expression.Length - 1;
            }
        }

        return false;
    }

    private static string FormatFactor(string name, int exponent) =>
        exponent == 1
            ? name
            : $"{name}^{exponent.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// A human-readable category name for a single-base dimension
    /// (<c>length</c>, <c>mass</c>, <c>time</c>, <c>electric current</c>,
    /// <c>temperature</c>, <c>amount</c>, <c>luminosity</c>), or the bracket
    /// <see cref="DimensionSummary"/> (e.g. <c>[L/T]</c>) for a compound or
    /// dimensionless dimension. Used in unit-mismatch and conversion messages.
    /// </summary>
    /// <param name="dim">The dimension to name.</param>
    /// <returns>A human-readable category name, or a bracket dimension summary for compound/dimensionless.</returns>
    public static string CategoryName(in UnitDimension dim)
    {
        if (dim.Length == 1 && IsOnlyLength(dim)) return "length";
        if (dim.Mass == 1 && IsOnlyMass(dim)) return "mass";
        if (dim.Time == 1 && IsOnlyTime(dim)) return "time";
        if (dim.Current == 1 && IsOnlyCurrent(dim)) return "electric current";
        if (dim.Temperature == 1 && IsOnlyTemperature(dim)) return "temperature";
        if (dim.Amount == 1 && IsOnlyAmount(dim)) return "amount";
        if (dim.Luminosity == 1 && IsOnlyLuminosity(dim)) return "luminosity";

        // Compound or dimensionless: fall back to the bracket summary.
        return DimensionSummary(dim);
    }

    // Single-base-dimension predicates: true when only the named field is non-zero.
    private static bool IsOnlyLength(in UnitDimension d) =>
        d.Mass == 0 && d.Time == 0 && d.Current == 0 && d.Temperature == 0 &&
        d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyMass(in UnitDimension d) =>
        d.Length == 0 && d.Time == 0 && d.Current == 0 && d.Temperature == 0 &&
        d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyTime(in UnitDimension d) =>
        d.Length == 0 && d.Mass == 0 && d.Current == 0 && d.Temperature == 0 &&
        d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyCurrent(in UnitDimension d) =>
        d.Length == 0 && d.Mass == 0 && d.Time == 0 && d.Temperature == 0 &&
        d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyTemperature(in UnitDimension d) =>
        d.Length == 0 && d.Mass == 0 && d.Time == 0 && d.Current == 0 &&
        d.Amount == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyAmount(in UnitDimension d) =>
        d.Length == 0 && d.Mass == 0 && d.Time == 0 && d.Current == 0 &&
        d.Temperature == 0 && d.Luminosity == 0 && d.Angle == 0 && d.Data == 0;

    private static bool IsOnlyLuminosity(in UnitDimension d) =>
        d.Length == 0 && d.Mass == 0 && d.Time == 0 && d.Current == 0 &&
        d.Temperature == 0 && d.Amount == 0 && d.Angle == 0 && d.Data == 0;

    /// <summary>
    /// A bracketed base-dimension summary like <c>[L]</c>, <c>[T]</c>, <c>[L*T]</c>,
    /// or <c>[L/T^2]</c> for use in unit-mismatch messages. Uses the SI base symbols
    /// L M T I Θ N J A D (engineering §6.2). A fully-cancelled (dimensionless)
    /// dimension renders as <c>[1]</c>.
    /// </summary>
    /// <param name="dim">The dimension to summarise.</param>
    /// <returns>A bracket-wrapped human-readable summary of the dimension.</returns>
    public static string DimensionSummary(in UnitDimension dim)
    {
        // Collect the nine exponent values in base-symbol order.
        ReadOnlySpan<int> exponents = [
            dim.Length, dim.Mass, dim.Time, dim.Current, dim.Temperature,
            dim.Amount, dim.Luminosity, dim.Angle, dim.Data
        ];

        var numerator = new StringBuilder();
        var denominator = new StringBuilder();

        for (var i = 0; i < exponents.Length; i++)
        {
            var exp = exponents[i];
            if (exp == 0)
            {
                continue;
            }

            var abs = Math.Abs(exp);
            var symbol = abs == 1 ? BaseSymbols[i] : $"{BaseSymbols[i]}^{abs}";

            if (exp > 0)
            {
                if (numerator.Length > 0)
                {
                    numerator.Append('*');
                }

                numerator.Append(symbol);
            }
            else
            {
                if (denominator.Length > 0)
                {
                    denominator.Append('*');
                }

                denominator.Append(symbol);
            }
        }

        if (numerator.Length == 0 && denominator.Length == 0)
        {
            return "[1]";
        }

        if (denominator.Length == 0)
        {
            return $"[{numerator}]";
        }

        if (numerator.Length == 0)
        {
            return $"[1/{denominator}]";
        }

        return $"[{numerator}/{denominator}]";
    }
}
