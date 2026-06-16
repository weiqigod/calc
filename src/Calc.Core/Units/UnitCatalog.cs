using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;

namespace Calc.Core.Units;

/// <summary>
/// Loads the built-in unit catalog from the embedded <c>Units/units.tsv</c>
/// resource (engineering §6.1, §12 item 2). Pure — reads assembly metadata
/// only via <see cref="Assembly.GetManifestResourceStream"/>, no filesystem
/// I/O — so it respects the Calc.Core zero-I/O boundary.
/// </summary>
internal static class UnitCatalog
{
    /// <summary>
    /// Every built-in unit, keyed by name (ordinal, case-sensitive).
    /// </summary>
    public static ImmutableDictionary<string, UnitDimension> Units { get; }

    /// <summary>
    /// Named derived units eligible for display normalization (engineering §6.2
    /// step 1), in load order so the first registered name wins for a given
    /// (exponent-vector, scale) pair.
    /// </summary>
    public static ImmutableArray<(string Name, UnitDimension Dim)> Derived { get; }

    static UnitCatalog()
    {
        var units = ImmutableDictionary.CreateBuilder<string, UnitDimension>(StringComparer.Ordinal);
        var derived = ImmutableArray.CreateBuilder<(string, UnitDimension)>();

        foreach (var (name, dim, isDerived) in ParseEmbedded())
        {
            units[name] = dim;
            if (isDerived) { derived.Add((name, dim)); }
        }

        Units = units.ToImmutable();
        Derived = derived.ToImmutable();
    }

    private static IEnumerable<(string Name, UnitDimension Dim, bool Derived)> ParseEmbedded()
    {
        var asm = typeof(UnitCatalog).Assembly;
        // Manifest resource id: <RootNamespace>.<folder>.<file> = "Calc.Core.Units.units.tsv".
        // System.IO.StreamReader over an in-memory manifest stream is NOT filesystem I/O.
        using var stream = asm.GetManifestResourceStream("Calc.Core.Units.units.tsv")
            ?? throw new InvalidOperationException(
                "embedded unit catalog 'Calc.Core.Units.units.tsv' is missing from the assembly; " +
                "ensure Units/units.tsv is marked <EmbeddedResource> in Calc.Core.csproj");
        using var reader = new System.IO.StreamReader(stream);

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) { continue; }
            yield return ParseRow(trimmed);
        }
    }

    private static (string, UnitDimension, bool) ParseRow(string row)
    {
        var c = row.Split('\t');
        // 12 required columns (name + 9 dimension ints + Scale + Offset) + optional 13th "derived" flag.
        if (c.Length < 12)
        {
            throw new InvalidOperationException(
                $"unit catalog row has {c.Length} columns (expected ≥ 12): '{row}'");
        }

        int I(int i) => int.Parse(c[i], CultureInfo.InvariantCulture);
        decimal D(int i) => decimal.Parse(c[i], CultureInfo.InvariantCulture);

        var name = c[0];
        var dim = new UnitDimension(
            Length:      I(1),
            Mass:        I(2),
            Time:        I(3),
            Current:     I(4),
            Temperature: I(5),
            Amount:      I(6),
            Luminosity:  I(7),
            Angle:       I(8),
            Data:        I(9),
            Scale:       D(10),
            Offset:      D(11),
            DisplayName: name);

        var isDerived = c.Length > 12 && c[12].Trim() == "1";
        return (name, dim, isDerived);
    }
}
