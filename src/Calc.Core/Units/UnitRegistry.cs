using System.Collections.Generic;

namespace Calc.Core.Units;

/// <summary>
/// Resolves unit names to <see cref="UnitDimension"/> and answers compatibility /
/// conversion questions (engineering §2.3). Seeded with the complete built-in catalog
/// from <see cref="UnitCatalog"/> (all spec §6 categories: length, mass, time,
/// temperature, volume, speed, force, energy, power, pressure, area, data,
/// electrical, angle). Pure (no I/O) — lives in Calc.Core.
/// </summary>
public sealed class UnitRegistry
{
    private readonly Dictionary<string, UnitDimension> _builtins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UnitDimension> _userDefined = new(StringComparer.Ordinal);

    /// <summary>
    /// SI prefix multipliers (engineering §2.3). Ordered longest-name-first so the
    /// two-char "da" (deca) is tried before single-char "d" (deci). Factors are exact
    /// decimals. Greek mu U+03BC is not listed — single canonical micro spelling is
    /// U+00B5 (µ), matching the spec grammar and the lexer change in P2-007.
    /// </summary>
    private static readonly (string Prefix, decimal Factor)[] SiPrefixes =
    [
        ("da", 10m),
        ("T", 1_000_000_000_000m),
        ("G", 1_000_000_000m),
        ("M", 1_000_000m),
        ("k", 1_000m),
        ("h", 100m),
        ("d", 0.1m),
        ("c", 0.01m),
        ("m", 0.001m),
        ("µ", 0.000_001m),
        ("n", 0.000_000_001m),
        ("p", 0.000_000_000_001m),
    ];

    /// <summary>Creates a registry seeded with the full built-in unit catalog (engineering §6.1).</summary>
    public UnitRegistry()
    {
        foreach (var (name, dim) in UnitCatalog.Units)
        {
            _builtins[name] = dim;
        }
    }

    /// <summary>
    /// Resolves a unit name to its dimension. Resolution order (engineering §2.3):
    /// (1) user-defined exact match, (2) built-in catalog exact match,
    /// (3) SI prefix + known base. Exact matches always win over prefix-splitting, so
    /// catalog names that look prefixable — e.g. <c>min</c> (not milli-<c>in</c>),
    /// <c>mph</c>, <c>cal</c> — are never mis-split. Returns <see langword="null"/>
    /// when no path resolves (e.g. <c>kzorp</c>); callers surface that as
    /// <see cref="Errors.ErrorKind.UnknownUnit"/>.
    /// </summary>
    /// <param name="name">The unit name to resolve (case-sensitive).</param>
    /// <returns>The dimension for the unit, or <see langword="null"/> if not found.</returns>
    public UnitDimension? Resolve(string name)
    {
        if (_userDefined.TryGetValue(name, out var u)) return u;
        if (_builtins.TryGetValue(name, out var b)) return b;
        return ResolvePrefixed(name);
    }

    /// <summary>
    /// Attempts to split a known SI prefix off the front of <paramref name="name"/>
    /// and resolve the remainder as a base unit, returning the prefix-scaled dimension.
    /// The prefix table is scanned in longest-first order. The base is looked up in
    /// exact maps only (no recursion) — there is no such thing as a doubly-prefixed
    /// unit (e.g. <c>kkN</c>). Returns <see langword="null"/> when no valid split exists.
    /// </summary>
    private UnitDimension? ResolvePrefixed(string name)
    {
        foreach (var (prefix, factor) in SiPrefixes)
        {
            if (name.Length <= prefix.Length ||
                !name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var baseName = name[prefix.Length..];

            UnitDimension baseDim;
            if (_userDefined.TryGetValue(baseName, out var ub)) { baseDim = ub; }
            else if (_builtins.TryGetValue(baseName, out var bb)) { baseDim = bb; }
            else { continue; }  // this prefix split to an unknown base; try the next prefix

            // Scale the base by the prefix factor. Offset is forced to 0 — prefixing
            // is purely multiplicative; offset units (degC/degF) are never prefixed.
            return baseDim with
            {
                Scale = baseDim.Scale * factor,
                Offset = 0m,
                DisplayName = name,
            };
        }

        return null;
    }

    /// <summary>True when two dimensions share the same exponent vector (ignoring scale/offset).</summary>
    /// <param name="a">First dimension.</param>
    /// <param name="b">Second dimension.</param>
    /// <returns>True if the exponent vectors match.</returns>
    public bool AreDimensionsCompatible(UnitDimension a, UnitDimension b) =>
        a.Length == b.Length &&
        a.Mass == b.Mass &&
        a.Time == b.Time &&
        a.Current == b.Current &&
        a.Temperature == b.Temperature &&
        a.Amount == b.Amount &&
        a.Luminosity == b.Luminosity &&
        a.Angle == b.Angle &&
        a.Data == b.Data;

    /// <summary>
    /// The factor that converts a value in <paramref name="from"/> to <paramref name="to"/>
    /// (scale ratio). Caller must check compatibility first. Offset handling is P2 temperature work.
    /// </summary>
    /// <param name="from">The source unit dimension.</param>
    /// <param name="to">The target unit dimension.</param>
    /// <returns>The multiplicative conversion factor.</returns>
    public decimal ConversionFactor(UnitDimension from, UnitDimension to) => from.Scale / to.Scale;

    /// <summary>Registers a user-defined unit (used by <c>unit NAME = …</c>).</summary>
    /// <param name="name">The unit name.</param>
    /// <param name="dimension">The dimension definition.</param>
    public void RegisterUnit(string name, UnitDimension dimension) => _userDefined[name] = dimension;

    /// <summary>True when <paramref name="name"/> is a built-in unit (cannot be redefined).</summary>
    /// <param name="name">The unit name to check.</param>
    public bool IsBuiltin(string name) => _builtins.ContainsKey(name);

    /// <summary>True when <paramref name="name"/> is already a user-defined unit.</summary>
    /// <param name="name">The unit name to check.</param>
    public bool IsUserDefined(string name) => _userDefined.ContainsKey(name);

    /// <summary>The known unit names, for did-you-mean suggestions on UnknownUnit.</summary>
    public IEnumerable<string> Names => _builtins.Keys.Concat(_userDefined.Keys);

    /// <summary>
    /// Built-in unit categories and their members in catalog order (spec §6).
    /// Backs the REPL <c>:units</c> listing. Delegates to <see cref="UnitCatalog.Categories"/>.
    /// </summary>
    public IEnumerable<(string Category, IReadOnlyList<string> Members)> BuiltinCategories =>
        UnitCatalog.Categories.Select(c => (c.Category, (IReadOnlyList<string>)c.Members));

    /// <summary>
    /// User-defined unit names registered via <c>unit NAME = …</c>, in name order.
    /// Backs the REPL <c>:units</c> listing of user additions.
    /// </summary>
    public IEnumerable<string> UserDefinedNames =>
        _userDefined.Keys.OrderBy(n => n, StringComparer.Ordinal);

    /// <summary>
    /// Returns the preferred display name for a compound dimension when its exponent
    /// vector AND scale exactly match a registered named derived unit (engineering §6.2
    /// step 1) — e.g. {L:1,M:1,T:-2,Scale:1} → "N". Returns <see langword="null"/>
    /// when no derived unit matches, so the caller keeps the compound form.
    /// Exact-scale match only: a km-based force (Scale 1000) keeps its compound spelling.
    /// </summary>
    /// <param name="dim">The dimension to look up.</param>
    /// <returns>The canonical derived-unit name, or <see langword="null"/> if none matches.</returns>
    public string? NormalizeDisplayName(in UnitDimension dim)
    {
        foreach (var (name, derived) in UnitCatalog.Derived)
        {
            if (AreDimensionsCompatible(dim, derived) && dim.Scale == derived.Scale)
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the SI base-unit symbol when <paramref name="dim"/> reduces to a single
    /// base dimension at exponent 1 with base scale and no offset (e.g. {Length:1,
    /// Scale:1} → "m", {Time:1, Scale:1} → "s", P2-013). Returns <see langword="null"/>
    /// otherwise — higher powers (m^2), compound dimensions (m/s), and non-base scales
    /// (km) keep their existing spelling. Complements <see cref="NormalizeDisplayName"/>;
    /// the two shapes never both match (every <see cref="UnitCatalog.Derived"/> entry has
    /// two or more nonzero exponents). Applied only to the arithmetic-derived display name
    /// built by <see cref="UnitArithmetic.CombineMultiplicative"/> — never to user-authored
    /// unit spellings, so an imported <c>deltaC</c> reading is never silently relabelled.
    /// </summary>
    /// <param name="dim">The dimension to look up.</param>
    /// <returns>The base-unit symbol, or <see langword="null"/> if none matches.</returns>
    public string? NormalizeBaseUnitName(in UnitDimension dim)
    {
        foreach (var (name, baseDim) in UnitCatalog.Base)
        {
            if (AreDimensionsCompatible(dim, baseDim)
                && dim.Scale == baseDim.Scale
                && dim.Offset == baseDim.Offset)
            {
                return name;
            }
        }

        return null;
    }
}
