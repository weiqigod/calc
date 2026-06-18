using System.Collections.Immutable;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

/// <summary>
/// Tests for <see cref="UnitValueOps.AttachUnit"/> — the Core helper that stamps a
/// declared unit (from text) onto a dimensionless value, reusing the same unit-parse path
/// as <c>withUnit</c> (spec §11, P4-004).
/// </summary>
public class UnitValueOpsTests
{
    private static readonly UnitRegistry Reg = new();

    [Fact]
    public void AttachUnit_SimpleUnit_StampsDimensionAndDisplay()
    {
        var v = UnitValueOps.AttachUnit(new ScalarValue(2.5m, IsFloat: true), "s", Reg);
        Assert.Equal("s", Assert.IsType<ScalarValue>(v).Unit!.Value.DisplayName);
    }

    [Fact]
    public void AttachUnit_CompoundUnit_StampsCompoundDisplay()
    {
        var v = UnitValueOps.AttachUnit(new ScalarValue(9.80665m, IsFloat: true), "m/s^2", Reg);
        Assert.Equal("m/s^2", v.Unit!.Value.DisplayName);
    }

    [Fact]
    public void AttachUnit_DerivedUnit_NormalizesDisplayName()
    {
        // kg*m/s^2 → N (NormalizeDisplayName), matching withUnit.
        var v = UnitValueOps.AttachUnit(new ScalarValue(1m, IsFloat: true), "kg*m/s^2", Reg);
        Assert.Equal("N", v.Unit!.Value.DisplayName);
    }

    [Fact]
    public void AttachUnit_Vector_StampsSharedUnit()
    {
        var vec = new VectorValue(ImmutableArray.Create<CalcValue>(
            new ScalarValue(1.2m, IsFloat: true), new ScalarValue(3.4m, IsFloat: true)));
        var v = UnitValueOps.AttachUnit(vec, "s", Reg);
        Assert.Equal("s", v.Unit!.Value.DisplayName);
    }

    [Fact]
    public void AttachUnit_UnknownUnit_ThrowsUnknownUnit()
    {
        var ex = Assert.Throws<CalcError>(() =>
            UnitValueOps.AttachUnit(new ScalarValue(1m, IsFloat: true), "zorp", Reg));
        Assert.Equal(ErrorKind.UnknownUnit, ex.Kind);
    }

    [Fact]
    public void AttachUnit_MalformedUnit_ThrowsParse()
    {
        var ex = Assert.Throws<CalcError>(() =>
            UnitValueOps.AttachUnit(new ScalarValue(1m, IsFloat: true), "m/", Reg));
        Assert.Equal(ErrorKind.Parse, ex.Kind);
    }

    [Fact]
    public void AttachUnit_Integer_StampsDimension()
    {
        var v = UnitValueOps.AttachUnit(new IntegerValue(3), "m", Reg);
        Assert.Equal("m", v.Unit!.Value.DisplayName);
    }

    // ─────────────────────────────────────────────
    // UnitFold.Build multi-factor loop coverage
    // ─────────────────────────────────────────────

    [Fact]
    public void AttachUnit_SingleFactorExponentNotOne_FoldsThroughLoop()
    {
        // "m^2" has one factor with exponent 2 — skips the exponent-1 special case and
        // exercises UnitFold.Build's multi-factor loop. Area has no derived display symbol,
        // so the display name stays verbatim.
        var v = UnitValueOps.AttachUnit(new ScalarValue(4m, IsFloat: true), "m^2", Reg);
        var unit = v.Unit!.Value;
        Assert.Equal(2, unit.Length);
        Assert.Equal(0, unit.Time);
        Assert.Equal("m^2", unit.DisplayName);
    }

    [Fact]
    public void AttachUnit_NumeratorOverDenominator_FoldsDenominatorFactor()
    {
        // "m/s" is two factors: m (+1) then s (-1). The second factor exercises the loop's
        // Combine(raised, sign=-1) denominator path in UnitFold.Build.
        var v = UnitValueOps.AttachUnit(new ScalarValue(3m, IsFloat: true), "m/s", Reg);
        var unit = v.Unit!.Value;
        Assert.Equal(1, unit.Length);
        Assert.Equal(-1, unit.Time);
        Assert.Equal("m/s", unit.DisplayName);
    }
}
