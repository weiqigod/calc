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
}
