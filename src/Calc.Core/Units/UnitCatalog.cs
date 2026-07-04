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

    /// <summary>
    /// SI base units: catalog entries whose dimension vector has exactly one
    /// nonzero exponent, equal to 1, at base scale (1) with no offset — e.g.
    /// {Length:1} → "m", {Time:1} → "s". In load order, so the first entry wins
    /// when two names share an identical vector (K before deltaC). Backs P2-013's
    /// base-unit display normalization; complements <see cref="Derived"/>, whose
    /// entries always have two or more nonzero exponents (mutually exclusive shapes).
    /// </summary>
    public static ImmutableArray<(string Name, UnitDimension Dim)> Base { get; }

    /// <summary>
    /// Built-in unit categories in file order (matching the spec §6 grouping:
    /// length, mass, time, temperature, …, electrical, angle). Each entry holds
    /// the category name (first word after <c>#</c> in the section header) and
    /// the ordered member names. Empty categories (prose-only comment blocks) are
    /// excluded. Backs the REPL <c>:units</c> command.
    /// </summary>
    public static ImmutableArray<(string Category, ImmutableArray<string> Members)> Categories { get; }

    static UnitCatalog()
    {
        var units = ImmutableDictionary.CreateBuilder<string, UnitDimension>(StringComparer.Ordinal);
        var derived = ImmutableArray.CreateBuilder<(string, UnitDimension)>();
        var baseUnits = ImmutableArray.CreateBuilder<(string, UnitDimension)>();

        // Build category groups in parallel with the unit dict.
        // Category detection: the TSV file is structured as:
        //   header comment block (lines 1-5, no data before)
        //   blank line
        //   # category name (optional description)         ← CATEGORY HEADER
        //   [optional additional prose comment lines]
        //   data rows…
        //   blank line
        //   # next category header
        //   …
        // A blank line ends the current comment block so the next comment line
        // is the start of a NEW block. Only the FIRST comment line in each
        // post-header block is used as the category label. The preamble block
        // (before the FIRST blank-line separator) is skipped.
        string? pendingCategory = null;
        bool inCommentBlock = false;
        bool seenBlankSeparator = false;  // true once we've passed the first blank line after header
        var categoryBuilder = ImmutableArray.CreateBuilder<(string, ImmutableArray<string>)>();
        string? currentCategory = null;
        var currentMembers = ImmutableArray.CreateBuilder<string>();

        foreach (var (name, dim, isDerived, rawLine, isBlank) in ParseEmbeddedWithComments())
        {
            if (isBlank)
            {
                // A blank line ends the current comment block.
                inCommentBlock = false;
                seenBlankSeparator = true;
                continue;
            }

            if (rawLine is { } comment)
            {
                // A comment line: if we were collecting members for a category, close it.
                if (currentCategory is not null && currentMembers.Count > 0)
                {
                    categoryBuilder.Add((currentCategory, currentMembers.ToImmutable()));
                    currentCategory = null;
                    currentMembers.Clear();
                }

                // Only latch a new candidate when we are at the START of a comment block
                // (first comment in a block) AND we have passed the first blank separator
                // (so the file-header block is silently discarded).
                if (!inCommentBlock && seenBlankSeparator)
                {
                    pendingCategory = ExtractCategoryName(comment);
                }

                inCommentBlock = true;
                // Subsequent comments in the same block are prose — ignore.
                continue;
            }

            // A data row: commit the pending category if any.
            inCommentBlock = false;
            if (pendingCategory is not null)
            {
                currentCategory = pendingCategory;
                pendingCategory = null;
            }

            // Accumulate the member under the current category (may be null for
            // rows that appear before any category header — shouldn't happen in
            // the well-formed TSV, but handle gracefully).
            if (currentCategory is not null)
            {
                currentMembers.Add(name!);
            }

            units[name!] = dim;
            if (isDerived) { derived.Add((name!, dim)); }
            if (IsBaseUnit(dim)) { baseUnits.Add((name!, dim)); }
        }

        // Close the last open category if any.
        if (currentCategory is not null && currentMembers.Count > 0)
        {
            categoryBuilder.Add((currentCategory, currentMembers.ToImmutable()));
        }

        Units = units.ToImmutable();
        Derived = derived.ToImmutable();
        Base = baseUnits.ToImmutable();
        Categories = categoryBuilder.ToImmutable();
    }

    // A base unit: exactly one of the nine dimension exponents is nonzero, and it
    // equals 1 (not m^2, not 1/s) — at base scale (1) with no offset. Enumerated
    // explicitly (rather than counted) so every valid shape is visible at a glance
    // and nothing but these nine vectors can ever match.
    private static bool IsBaseUnit(in UnitDimension d)
    {
        if (d.Scale != 1m || d.Offset != 0m) { return false; }

        return (d.Length, d.Mass, d.Time, d.Current, d.Temperature, d.Amount, d.Luminosity, d.Angle, d.Data) switch
        {
            (1, 0, 0, 0, 0, 0, 0, 0, 0) => true,
            (0, 1, 0, 0, 0, 0, 0, 0, 0) => true,
            (0, 0, 1, 0, 0, 0, 0, 0, 0) => true,
            (0, 0, 0, 1, 0, 0, 0, 0, 0) => true,
            (0, 0, 0, 0, 1, 0, 0, 0, 0) => true,
            (0, 0, 0, 0, 0, 1, 0, 0, 0) => true,
            (0, 0, 0, 0, 0, 0, 1, 0, 0) => true,
            (0, 0, 0, 0, 0, 0, 0, 1, 0) => true,
            (0, 0, 0, 0, 0, 0, 0, 0, 1) => true,
            _ => false,
        };
    }

    // Extract the category name: the first whitespace-delimited word after '#'.
    // E.g. "# length (SI base: m)" → "length"; "# temperature. K is …" → "temperature".
    // Returns null when the comment has no non-whitespace word after '#'.
    private static string? ExtractCategoryName(string commentLine)
    {
        var afterHash = commentLine.TrimStart().TrimStart('#').TrimStart();
        if (afterHash.Length == 0) return null;

        // Take the first word; strip trailing punctuation that appears before a space
        // (e.g. "temperature." → "temperature").
        var spaceIdx = afterHash.IndexOf(' ');
        var word = spaceIdx < 0 ? afterHash : afterHash[..spaceIdx];
        word = word.TrimEnd('.', ',', ';', ':');
        return word.Length > 0 ? word : null;
    }

    private static IEnumerable<(string? Name, UnitDimension Dim, bool Derived)> ParseEmbedded()
    {
        foreach (var (name, dim, isDerived, _, _) in ParseEmbeddedWithComments())
        {
            if (name is null) continue;
            yield return (name, dim, isDerived);
        }
    }

    // Extended internal parse: yields comment lines (name=null, rawLine=string, isBlank=false),
    // blank lines (name=null, rawLine=null, isBlank=true), and data rows (name=non-null,
    // rawLine=null, isBlank=false). Used by the static constructor to build both the unit
    // dict and the Categories grouping in a single pass.
    private static IEnumerable<(string? Name, UnitDimension Dim, bool Derived, string? RawLine, bool IsBlank)> ParseEmbeddedWithComments()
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
            if (trimmed.Length == 0)
            {
                yield return (null, default, false, null, true);
                continue;
            }

            if (trimmed.StartsWith('#'))
            {
                yield return (null, default, false, trimmed, false);
                continue;
            }

            var (name, dim, isDerived) = ParseRow(trimmed);
            yield return (name, dim, isDerived, null, false);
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
            Length: I(1),
            Mass: I(2),
            Time: I(3),
            Current: I(4),
            Temperature: I(5),
            Amount: I(6),
            Luminosity: I(7),
            Angle: I(8),
            Data: I(9),
            Scale: D(10),
            Offset: D(11),
            DisplayName: name);

        var isDerived = c.Length > 12 && c[12].Trim() == "1";
        return (name, dim, isDerived);
    }
}
