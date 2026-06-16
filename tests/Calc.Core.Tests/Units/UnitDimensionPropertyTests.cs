using Calc.Core.Units;
using FsCheck;
using FsCheck.Xunit;

namespace Calc.Core.Tests.Units;

/// <summary>
/// Property-based checks for <see cref="UnitDimension"/> algebra.
/// These exercise the <c>Pow</c> and <c>Combine</c> methods over randomly generated
/// inputs to verify the mathematical laws they must uphold (CLAUDE.md: "property tests
/// for unit algebra").
/// </summary>
public class UnitDimensionPropertyTests
{
    // Create a dimension with Scale=`scale` and Time=1 (all other exponents zero).
    // Scale is restricted to positive non-zero values to keep division well-defined.
    private static UnitDimension TimeDim(decimal scale) =>
        new(Length: 0, Mass: 0, Time: 1, Current: 0, Temperature: 0,
            Amount: 0, Luminosity: 0, Angle: 0, Data: 0,
            Scale: scale, Offset: 0m, DisplayName: null);

    /// <summary>
    /// d.Pow(0) must be fully dimensionless (all exponents 0) with Scale = 1 for any dimension.
    /// </summary>
    [Property]
    public bool Pow_ZeroExponent_IsDimensionlessScaleOne(PositiveInt scalePInt)
    {
        var scale = (decimal)scalePInt.Get;
        var dim = TimeDim(scale);
        var raised = dim.Pow(0);
        return raised.Time == 0
            && raised.Length == 0
            && raised.Scale == 1m;
    }

    /// <summary>
    /// For a positive integer exponent n, Scale^n must equal the product of Scale multiplied n times.
    /// </summary>
    [Property]
    public bool Pow_PositiveExponent_ScaleIsScalePowN(PositiveInt scalePInt)
    {
        var scale = (decimal)scalePInt.Get;
        var dim = TimeDim(scale);

        // Test n = 1, 2, 3 — small enough to avoid decimal overflow with moderate scales.
        var ok = true;
        for (var n = 1; n <= 3; n++)
        {
            var raised = dim.Pow(n);
            var expectedScale = 1m;
            for (var i = 0; i < n; i++) expectedScale *= scale;
            if (raised.Scale != expectedScale) ok = false;
        }

        return ok;
    }

    /// <summary>
    /// For a negative integer exponent -n, Scale must equal 1/Scale^n.
    /// E.g. km.Pow(-1).Scale == 1/1000 == 0.001.
    /// </summary>
    [Property]
    public bool Pow_NegativeExponent_ScaleIsInverseOfScalePowN(PositiveInt scalePInt)
    {
        var scale = (decimal)scalePInt.Get;
        if (scale == 0m) return true; // skip degenerate case
        var dim = TimeDim(scale);

        // Test n = -1, -2, -3.
        var ok = true;
        for (var n = 1; n <= 3; n++)
        {
            var raised = dim.Pow(-n);
            var expectedScale = 1m;
            for (var i = 0; i < n; i++) expectedScale /= scale;
            if (raised.Scale != expectedScale) ok = false;
        }

        return ok;
    }

    /// <summary>
    /// Exponents add under Pow followed by Combine (multiplication).
    /// d.Pow(a).Combine(d.Pow(b), 1) must have exponent a+b.
    /// </summary>
    [Property]
    public bool Combine_PowSum_AddsExponents(byte rawA, byte rawB)
    {
        // Keep exponents small to avoid overflow; restrict to 0..4.
        var a = rawA % 5;
        var b = rawB % 5;
        var dim = TimeDim(scale: 2m);  // fixed scale, focus on exponent law

        var raised = dim.Pow(a).Combine(dim.Pow(b), sign: 1);
        return raised.Time == a + b;
    }
}
