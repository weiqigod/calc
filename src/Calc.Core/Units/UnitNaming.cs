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
    /// or just "<paramref name="baseName"/>" when the exponent is 1.
    /// </summary>
    /// <param name="baseName">The display name of the base unit.</param>
    /// <param name="exponent">The integer exponent.</param>
    /// <returns>The compound display name.</returns>
    public static string Power(string baseName, int exponent) =>
        exponent == 1 ? baseName : $"{baseName}^{exponent.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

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
