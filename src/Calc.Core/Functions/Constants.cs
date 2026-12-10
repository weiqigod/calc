using System.Collections.Immutable;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Functions;

/// <summary>
/// The built-in mathematical constants (<c>pi</c>, <c>tau</c>, <c>e</c>, <c>phi</c>,
/// spec §4) and the CODATA 2022 physical constants record (<c>phys</c>, Phase 9).
/// Mathematical constants are stored at ~28-digit decimal precision; CODATA 2022
/// constants carry full SI <see cref="UnitDimension"/>s and populate
/// <see cref="ScalarValue.Binary64Value"/> for sub-decimal/extreme-exponent quantities
/// so arithmetic auto-promotes cleanly without underflowing in <c>decimal</c>.
/// </summary>
public static class Constants
{
    private static readonly RecordValue PhysRecord = BuildPhysRecord();

    // 28-29 significant digits (decimal's full range) for mathematical irrationals,
    // plus the immutable CODATA 2022 physical constants record `phys`.
    private static readonly IReadOnlyDictionary<string, CalcValue> Table =
        new Dictionary<string, CalcValue>
        {
            ["pi"] = new ScalarValue(3.1415926535897932384626433833m, IsFloat: true),
            ["tau"] = new ScalarValue(6.2831853071795864769252867666m, IsFloat: true),
            ["e"] = new ScalarValue(2.7182818284590452353602874714m, IsFloat: true),
            ["phi"] = new ScalarValue(1.6180339887498948482045868344m, IsFloat: true),
            ["phys"] = PhysRecord,
        };

    /// <summary>The names of all built-in constants (for did-you-mean, completions, and tests).</summary>
    public static IEnumerable<string> Names => Table.Keys;

    /// <summary>The immutable CODATA 2022 physical constants record (<c>phys</c>).</summary>
    public static RecordValue Phys => PhysRecord;

    /// <summary>Resolves a constant by name, or returns <see langword="null"/>.</summary>
    public static CalcValue? Lookup(string name) =>
        Table.TryGetValue(name, out var value) ? value : null;

    private static RecordValue BuildPhysRecord()
    {
        static UnitDimension Dim(
            string displayName,
            int l = 0, int m = 0, int t = 0, int i = 0, int th = 0, int n = 0) =>
            new(l, m, t, i, th, n, Luminosity: 0, Angle: 0, Data: 0, Scale: 1m, Offset: 0m, DisplayName: displayName);

        static ScalarValue Bin64(double value, UnitDimension unit)
        {
            decimal shadow;
            try
            {
                shadow = (decimal)value;
            }
            catch (OverflowException)
            {
                shadow = decimal.Zero;
            }

            return new ScalarValue(shadow, IsFloat: true, Binary64Value: value) { Unit = unit };
        }

        // Exact CODATA 2022 values and SI dimensions.
        const double planckH = 6.62607015e-34;
        const double planckHbar = planckH / (2.0 * Math.PI);

        var fields = ImmutableArray.Create<(string Key, CalcValue Value)>(
            // Speed of light in vacuum: 299792458 m/s (exact)
            ("c", new IntegerValue(299_792_458L) { Unit = Dim("m/s", l: 1, t: -1) }),
            // Standard acceleration of gravity: 9.80665 m/s^2 (exact)
            ("g0", new ScalarValue(9.80665m, IsFloat: true) { Unit = Dim("m/s^2", l: 1, t: -2) }),
            // Planck constant: 6.62607015e-34 J*s (exact)
            ("h", Bin64(planckH, Dim("J*s", l: 2, m: 1, t: -1))),
            // Reduced Planck constant: h / (2*pi) J*s
            ("hbar", Bin64(planckHbar, Dim("J*s", l: 2, m: 1, t: -1))),
            // Boltzmann constant: 1.380649e-23 J/K (exact)
            ("kB", Bin64(1.380649e-23, Dim("J/K", l: 2, m: 1, t: -2, th: -1))),
            // Avogadro constant: 6.02214076e23 1/mol (exact)
            ("NA", Bin64(6.02214076e23, Dim("1/mol", n: -1))),
            // Molar gas constant: NA * kB = 8.31446261815324 J/(mol*K) (exact)
            ("R", new ScalarValue(8.31446261815324m, IsFloat: true) { Unit = Dim("J/(mol*K)", l: 2, m: 1, t: -2, th: -1, n: -1) }),
            // Newtonian constant of gravitation: 6.67430e-11 m^3/(kg*s^2)
            ("G", Bin64(6.67430e-11, Dim("m^3/(kg*s^2)", l: 3, m: -1, t: -2))),
            // Elementary charge: 1.602176634e-19 C (exact)
            ("qe", Bin64(1.602176634e-19, Dim("C", t: 1, i: 1))),
            // Electron mass: 9.1093837139e-31 kg
            ("me", Bin64(9.1093837139e-31, Dim("kg", m: 1))),
            // Proton mass: 1.67262192595e-27 kg
            ("mp", Bin64(1.67262192595e-27, Dim("kg", m: 1))),
            // Vacuum electric permittivity: 8.8541878188e-12 F/m
            ("eps0", Bin64(8.8541878188e-12, Dim("F/m", l: -3, m: -1, t: 4, i: 2))),
            // Vacuum magnetic permeability: 1.25663706127e-6 H/m
            ("mu0", Bin64(1.25663706127e-6, Dim("H/m", l: 1, m: 1, t: -2, i: -2))),
            // Stefan-Boltzmann constant: 5.670374419e-8 W/(m^2*K^4)
            ("sigma", Bin64(5.670374419e-8, Dim("W/(m^2*K^4)", m: 1, t: -3, th: -4))));

        return new RecordValue(fields);
    }
}
