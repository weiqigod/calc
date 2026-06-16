using System.Collections.Generic;

namespace Calc.Core.Units;

/// <summary>
/// Resolves unit names to <see cref="UnitDimension"/> and answers compatibility /
/// conversion questions (engineering §2.3). Seeded with the minimal m/km/s/h/kg set the
/// Phase-2 foundation needs; the full catalog and SI-prefix decomposition land in P2-006.
/// Pure (no I/O) — lives in Calc.Core.
/// </summary>
public sealed class UnitRegistry
{
    private readonly Dictionary<string, UnitDimension> _builtins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UnitDimension> _userDefined = new(StringComparer.Ordinal);

    /// <summary>Creates a registry seeded with the base/SI units this slice needs.</summary>
    public UnitRegistry()
    {
        Seed("m", new(Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 1m, Offset: 0m, DisplayName: "m"));
        Seed("km", new(Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 1000m, Offset: 0m, DisplayName: "km"));
        Seed("s", new(Length: 0, Mass: 0, Time: 1, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 1m, Offset: 0m, DisplayName: "s"));
        Seed("h", new(Length: 0, Mass: 0, Time: 1, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 3600m, Offset: 0m, DisplayName: "h"));
        // kg: SI base unit of mass (Scale 1 — the unprefixed mass base in this engine).
        // The full mass family (g, mg, t, …) and SI-prefix decomposition land in P2-006;
        // kg is seeded here because P2-003's observable (weight / height^2 → kg/m^2) needs it.
        Seed("kg", new(Length: 0, Mass: 1, Time: 0, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 1m, Offset: 0m, DisplayName: "kg"));
        // ft: imperial foot (1 ft = 0.3048 m exactly), needed by the => conversion slice (P2-004).
        // The full imperial length family (yd, mile, …) lands with the catalog in P2-006.
        Seed("ft", new(Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 0.3048m, Offset: 0m, DisplayName: "ft"));
        // cm / inch: needed by P2-005's mixed-unit comparison + conversion observables
        // (30 cm < 0.5 m; (4 ft + 10 m) => inch). 1 cm = 0.01 m; 1 inch = 0.0254 m (= 2.54 cm exactly).
        // The full length family lands with the catalog in P2-006.
        Seed("cm", new(Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 0.01m, Offset: 0m, DisplayName: "cm"));
        Seed("inch", new(Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 0.0254m, Offset: 0m, DisplayName: "inch"));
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

    /// <summary>Registers a user-defined unit (used by <c>unit N = …</c> in a later slice).</summary>
    /// <param name="name">The unit name.</param>
    /// <param name="dimension">The dimension definition.</param>
    public void RegisterUnit(string name, UnitDimension dimension) => _userDefined[name] = dimension;

    /// <summary>The known unit names, for did-you-mean suggestions on UnknownUnit.</summary>
    public IEnumerable<string> Names => _builtins.Keys.Concat(_userDefined.Keys);

    private void Seed(string name, UnitDimension dim) => _builtins[name] = dim;
}
