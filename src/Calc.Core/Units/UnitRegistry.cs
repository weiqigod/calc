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

    /// <summary>Creates a registry seeded with the full built-in unit catalog (engineering §6.1).</summary>
    public UnitRegistry()
    {
        foreach (var (name, dim) in UnitCatalog.Units)
        {
            _builtins[name] = dim;
        }
    }

    /// <summary>Resolves a unit name to its dimension, or <see langword="null"/> if unknown.</summary>
    /// <param name="name">The unit name to resolve (case-sensitive).</param>
    /// <returns>The dimension for the unit, or <see langword="null"/> if not found.</returns>
    public UnitDimension? Resolve(string name) =>
        _userDefined.TryGetValue(name, out var u) ? u
        : _builtins.TryGetValue(name, out var b) ? b
        : null;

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
}
