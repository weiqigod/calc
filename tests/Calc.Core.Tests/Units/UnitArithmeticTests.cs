using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Units;
using Xunit;

namespace Calc.Core.Tests.Units;

/// <summary>
/// Tests for <see cref="UnitArithmetic"/>: operator-level dimension combination and
/// mismatch detection for +, -, *, /, ^.
/// </summary>
public sealed class UnitArithmeticTests
{
    private static readonly UnitRegistry Registry = new();
    private static readonly SourceSpan TestSpan = new(1, 5, 1);

    private static UnitDimension Meter => Registry.Resolve("m")!.Value;
    private static UnitDimension Kilometer => Registry.Resolve("km")!.Value;
    private static UnitDimension Second => Registry.Resolve("s")!.Value;
    private static UnitDimension Hour => Registry.Resolve("h")!.Value;

    // ─── CombineMultiplicative ───────────────────────────────────────────────

    [Fact]
    public void Multiplicative_MetreTimesSecond_IsLengthTime()
    {
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(Meter, Second, sign: +1, TestSpan);

        Assert.NotNull(unit);
        Assert.Equal(1, unit!.Value.Length);
        Assert.Equal(1, unit!.Value.Time);
        Assert.Equal("m*s", unit!.Value.DisplayName);
        Assert.Equal(1m, fixup);
    }

    [Fact]
    public void Multiplicative_MetreOverSecond_IsLengthPerTime()
    {
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(Meter, Second, sign: -1, TestSpan);

        Assert.NotNull(unit);
        Assert.Equal(1, unit!.Value.Length);
        Assert.Equal(-1, unit!.Value.Time);
        Assert.Equal("m/s", unit!.Value.DisplayName);
        Assert.Equal(1m, fixup);
    }

    [Fact]
    public void Multiplicative_MetreOverMetre_CancelsToDimensionless()
    {
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(Meter, Meter, sign: -1, TestSpan);

        Assert.Null(unit);
        Assert.Equal(1m, fixup);    // same scale, no residual factor
    }

    [Fact]
    public void Multiplicative_KmOverM_CancelsToDimensionless_WithScaleFixup()
    {
        // km / m → dimensionless, but the magnitude needs ×1000 (1 km / 1 m = 1000)
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(Kilometer, Meter, sign: -1, TestSpan);

        Assert.Null(unit);
        Assert.Equal(1000m, fixup);  // km.Scale / m.Scale = 1000 / 1
    }

    [Fact]
    public void Multiplicative_NullLeftTimesUnit_KeepsRightUnit()
    {
        // null × m → m (scalar * unit)
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(null, Meter, sign: +1, TestSpan);

        Assert.NotNull(unit);
        Assert.Equal(1, unit!.Value.Length);
        Assert.Equal("m", unit!.Value.DisplayName);
        Assert.Equal(1m, fixup);
    }

    [Fact]
    public void Multiplicative_UnitTimesNull_KeepsLeftUnit()
    {
        // m × null → m (unit * scalar)
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(Meter, null, sign: +1, TestSpan);

        Assert.NotNull(unit);
        Assert.Equal(1, unit!.Value.Length);
        Assert.Equal("m", unit!.Value.DisplayName);
        Assert.Equal(1m, fixup);
    }

    [Fact]
    public void Multiplicative_NullDividedByUnit_KeepsRightUnitNegated()
    {
        // null / m → 1/m (dimensionless / unit)
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(null, Meter, sign: -1, TestSpan);

        Assert.NotNull(unit);
        Assert.Equal(-1, unit!.Value.Length);
        Assert.Equal(1m, fixup);
        // Finding #5: DisplayName must be set so the unit is visible in output
        Assert.NotNull(unit!.Value.DisplayName);
        Assert.Equal("1/m", unit!.Value.DisplayName);
    }

    [Fact]
    public void Multiplicative_InvertedKmTimesM_CancelsWithScaleFixup()
    {
        // (1/km) × m → dimensionless; scale fixup should be 1/1000 = 0.001
        // Simulate: inverted km has Length = -1, Scale = 1/1000
        var invertedKm = Kilometer with
        {
            Length = -Kilometer.Length,
            Mass = -Kilometer.Mass,
            Time = -Kilometer.Time,
            Current = -Kilometer.Current,
            Temperature = -Kilometer.Temperature,
            Amount = -Kilometer.Amount,
            Luminosity = -Kilometer.Luminosity,
            Angle = -Kilometer.Angle,
            Data = -Kilometer.Data,
            Scale = 1m / Kilometer.Scale,
            DisplayName = "1/km"
        };

        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(invertedKm, Meter, sign: +1, TestSpan);

        // Dimensions cancel: Length(-1) + Length(+1) = 0
        Assert.Null(unit);
        // fixup = residual scale = (1/1000) × 1 = 0.001 (per Combine logic)
        Assert.Equal(0.001m, fixup);
    }

    // ─── CombineAdditive ─────────────────────────────────────────────────────

    [Fact]
    public void Additive_SameUnit_AdoptsLeft_FactorOne()
    {
        var (unit, factor) = UnitArithmetic.CombineAdditive(Meter, Meter, isAdd: true, TestSpan);

        Assert.NotNull(unit);
        Assert.Equal("m", unit!.Value.DisplayName);
        Assert.Equal(1m, factor);
    }

    [Fact]
    public void Additive_KmPlusM_AdoptsLeft_ConvertsRight()
    {
        // km + m → result in km; right factor converts m→km = 1/1000
        var (unit, factor) = UnitArithmetic.CombineAdditive(Kilometer, Meter, isAdd: true, TestSpan);

        Assert.NotNull(unit);
        Assert.Equal("km", unit!.Value.DisplayName);
        Assert.Equal(1m / 1000m, factor);   // m.Scale / km.Scale = 1 / 1000
    }

    [Fact]
    public void Additive_MPlusKm_AdoptsLeft_ConvertsRight()
    {
        // m + km → result in m; right factor converts km→m = 1000
        var (unit, factor) = UnitArithmetic.CombineAdditive(Meter, Kilometer, isAdd: true, TestSpan);

        Assert.NotNull(unit);
        Assert.Equal("m", unit!.Value.DisplayName);
        Assert.Equal(1000m, factor);  // km.Scale / m.Scale = 1000 / 1
    }

    [Fact]
    public void Additive_NullPlusNull_ReturnsNullFactorOne()
    {
        // dimensionless + dimensionless = dimensionless
        var (unit, factor) = UnitArithmetic.CombineAdditive(null, null, isAdd: true, TestSpan);

        Assert.Null(unit);
        Assert.Equal(1m, factor);
    }

    [Fact]
    public void Additive_Incompatible_RaisesUnitMismatch()
    {
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(Meter, Second, isAdd: true, TestSpan));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
    }

    [Fact]
    public void Additive_Mismatch_MessageNamesBracketLAndT()
    {
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(Meter, Second, isAdd: true, TestSpan));

        Assert.Contains("[L]", ex.Message);
        Assert.Contains("[T]", ex.Message);
    }

    [Fact]
    public void Additive_Mismatch_HintContainsConvert()
    {
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(Meter, Second, isAdd: true, TestSpan));

        Assert.NotNull(ex.Hint);
        Assert.Contains("convert", ex.Hint!);
    }

    [Fact]
    public void Additive_Mismatch_AnchoredAtOperatorSpan()
    {
        var span = new SourceSpan(1, 5, 1);
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(Meter, Second, isAdd: true, span));

        Assert.Equal(span, ex.Span);
    }

    [Fact]
    public void Additive_Sub_Mismatch_MessageSaysSub()
    {
        // The message should use "subtract" not "add" for isAdd=false
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(Meter, Second, isAdd: false, TestSpan));

        Assert.Contains("subtract", ex.Message);
        Assert.NotNull(ex.Hint);
        Assert.Contains("subtracting", ex.Hint!);
    }

    [Fact]
    public void Additive_NullPlusUnit_RaisesUnitMismatch()
    {
        // dimensionless + unit is a type mismatch
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(null, Meter, isAdd: true, TestSpan));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
    }

    [Fact]
    public void Additive_UnitPlusNull_RaisesUnitMismatch()
    {
        // unit + dimensionless is a type mismatch
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(Meter, null, isAdd: true, TestSpan));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
    }

    // ─── CombinePower ────────────────────────────────────────────────────────

    [Fact]
    public void Power_UnitBaseIntegerExponent_MultipliesExponents()
    {
        var unit = UnitArithmetic.CombinePower(Meter, null, exponentValue: 2m, TestSpan);

        Assert.NotNull(unit);
        Assert.Equal(2, unit!.Value.Length);
        Assert.Equal("m^2", unit!.Value.DisplayName);
    }

    [Fact]
    public void Power_DimensionlessBase_ReturnsNull()
    {
        var unit = UnitArithmetic.CombinePower(null, null, exponentValue: 3m, TestSpan);

        Assert.Null(unit);
    }

    [Fact]
    public void Power_UnitBaseFractionalExponent_RaisesUnitMismatch()
    {
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombinePower(Meter, null, exponentValue: 2.5m, TestSpan));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
    }

    [Fact]
    public void Power_UnitExponent_RaisesUnitMismatch()
    {
        // Any unit-bearing exponent is invalid (exponent must be dimensionless)
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombinePower(null, Meter, exponentValue: 2m, TestSpan));

        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
    }

    [Fact]
    public void Power_UnitBaseExponent1_ReturnsBaseNameUnmodified()
    {
        var unit = UnitArithmetic.CombinePower(Meter, null, exponentValue: 1m, TestSpan);

        Assert.NotNull(unit);
        Assert.Equal(1, unit!.Value.Length);
        Assert.Equal("m", unit!.Value.DisplayName);  // ^1 collapses to the bare name
    }

    [Fact]
    public void Power_UnitBaseExponent0_ReturnsDimensionless()
    {
        // m^0 = 1 (dimensionless) — valid for unit-bearing base
        var unit = UnitArithmetic.CombinePower(Meter, null, exponentValue: 0m, TestSpan);

        Assert.Null(unit);
    }
}
