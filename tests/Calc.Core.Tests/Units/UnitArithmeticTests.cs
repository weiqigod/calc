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
    public void Power_FractionalExponent_MessageUsesInvariantDecimal()
    {
        // Regression guard: the decimal exponent value must use InvariantCulture in the
        // error message, so it always reads "2.5" (period as decimal separator) and never
        // "(2,5)" on locales like sv-SE that use a comma.
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombinePower(Meter, null, exponentValue: 2.5m, TestSpan));

        Assert.Contains("2.5", ex.Message);
        Assert.DoesNotContain("2,5", ex.Message);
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

    [Fact]
    public void Power_UnitBaseNegativeIntegerExponent_ProducesInverseDimension()
    {
        // m^-2 → Length = -2, DisplayName = "m^-2" (ASCII hyphen-minus)
        var unit = UnitArithmetic.CombinePower(Meter, null, exponentValue: -2m, TestSpan);

        Assert.NotNull(unit);
        Assert.Equal(-2, unit!.Value.Length);
        Assert.Equal("m^-2", unit!.Value.DisplayName);
    }

    // ─── DimensionCategory coverage (finding #7) ─────────────────────────────
    // These tests use hand-constructed UnitDimension values to exercise the
    // IsOnlyMass, IsOnlyCurrent, IsOnlyTemperature, IsOnlyAmount, IsOnlyLuminosity
    // helpers that have 0% coverage with only m/km/s/h in the seeded registry.

    private static UnitDimension MakeDim(
        int length = 0, int mass = 0, int time = 0, int current = 0,
        int temperature = 0, int amount = 0, int luminosity = 0,
        string name = "X") =>
        new(Length: length, Mass: mass, Time: time, Current: current,
            Temperature: temperature, Amount: amount, Luminosity: luminosity,
            Angle: 0, Data: 0, Scale: 1m, Offset: 0m, DisplayName: name);

    [Fact]
    public void DimensionCategory_Mass_MismatchMessageContainsMass()
    {
        // kg (Mass=1) vs m (Length=1) → mismatch message should say "mass"
        var kg = MakeDim(mass: 1, name: "kg");
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(kg, Meter, isAdd: true, TestSpan));
        Assert.Contains("mass", ex.Message);
    }

    [Fact]
    public void DimensionCategory_Current_MismatchMessageContainsCurrent()
    {
        var amp = MakeDim(current: 1, name: "A");
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(amp, Meter, isAdd: true, TestSpan));
        Assert.Contains("electric current", ex.Message);
    }

    [Fact]
    public void DimensionCategory_Temperature_MismatchMessageContainsTemperature()
    {
        var kelvin = MakeDim(temperature: 1, name: "K");
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(kelvin, Meter, isAdd: true, TestSpan));
        Assert.Contains("temperature", ex.Message);
    }

    [Fact]
    public void DimensionCategory_Amount_MismatchMessageContainsAmount()
    {
        var mol = MakeDim(amount: 1, name: "mol");
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(mol, Meter, isAdd: true, TestSpan));
        Assert.Contains("amount", ex.Message);
    }

    [Fact]
    public void DimensionCategory_Luminosity_MismatchMessageContainsLuminosity()
    {
        var cd = MakeDim(luminosity: 1, name: "cd");
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(cd, Meter, isAdd: true, TestSpan));
        Assert.Contains("luminosity", ex.Message);
    }

    // ─── Compound/higher-power dimension mismatch message format (finding #1/#2) ──
    // When DimensionCategory returns "" (compound or higher-power dimensions such as
    // m/s or m^2), the mismatch message must NOT contain a double space and must
    // still include the bracket summary.

    [Fact]
    public void Additive_Mismatch_CompoundLeftDim_NoDoubleSpace()
    {
        // m/s (Length=1, Time=-1) vs m (Length=1): compound dimension on the left
        var mPerS = MakeDim(length: 1, time: -1, name: "m/s");
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(mPerS, Meter, isAdd: true, TestSpan));
        Assert.DoesNotContain("  ", ex.Message);   // no double space
        Assert.Contains("[L/T]", ex.Message);       // bracket summary still present
    }

    [Fact]
    public void Additive_Mismatch_HigherPowerLeftDim_NoDoubleSpace()
    {
        // m^2 (Length=2) vs s (Time=1): higher-power dimension on the left
        var mSquared = MakeDim(length: 2, name: "m^2");
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(mSquared, Second, isAdd: true, TestSpan));
        Assert.DoesNotContain("  ", ex.Message);   // no double space
        Assert.Contains("[L^2]", ex.Message);       // bracket summary still present
    }

    [Fact]
    public void Additive_Mismatch_CompoundRightDim_NoDoubleSpace()
    {
        // m vs m/s: compound dimension on the right
        var mPerS = MakeDim(length: 1, time: -1, name: "m/s");
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(Meter, mPerS, isAdd: true, TestSpan));
        Assert.DoesNotContain("  ", ex.Message);   // no double space
        Assert.Contains("[L]", ex.Message);
        Assert.Contains("[L/T]", ex.Message);
    }

    [Fact]
    public void Additive_Mismatch_SimpleLeftCompoundRight_MessageWellFormed()
    {
        // m (Length=1) vs m/s^2 (Length=1, Time=-2): ensures both sides are correct
        var accel = MakeDim(length: 1, time: -2, name: "m/s^2");
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(Meter, accel, isAdd: true, TestSpan));
        Assert.DoesNotContain("  ", ex.Message);   // no double space anywhere
        Assert.Contains("[L]", ex.Message);
        Assert.Contains("[L/T^2]", ex.Message);
    }

    [Fact]
    public void Additive_Mismatch_UnitAndDimensionless_CompoundUnit_NoDoubleSpace()
    {
        // compound unit vs dimensionless (null): should not produce double space
        var mPerS = MakeDim(length: 1, time: -1, name: "m/s");
        var ex = Assert.Throws<CalcError>(
            () => UnitArithmetic.CombineAdditive(mPerS, null, isAdd: true, TestSpan));
        Assert.DoesNotContain("  ", ex.Message);   // no double space
        Assert.Contains("[L/T]", ex.Message);
    }

    // ─── FsCheck property tests (finding #8) ─────────────────────────────────
    // CLAUDE.md requires property tests for "arithmetic identities, unit algebra".

    [FsCheck.Xunit.Property]
    public bool Additive_SameDimension_AlwaysReturnsFactorOne(byte exp)
    {
        // For any length exponent, same-dimension + should return factor 1
        // Use exp in [1..4] to avoid degenerate dimension
        var n = (int)(exp % 4) + 1;
        var dim = MakeDim(length: n, name: "m");
        var (_, factor) = UnitArithmetic.CombineAdditive(dim, dim, isAdd: true, TestSpan);
        return factor == 1m;
    }

    [FsCheck.Xunit.Property]
    public bool Multiplicative_UnitTimesNull_AlwaysReturnsSameUnit(byte lengthExp)
    {
        // unit * dimensionless → unit unchanged, fixup = 1
        var n = (int)(lengthExp % 5) + 1;
        var dim = MakeDim(length: n, name: "u");
        var (resultUnit, fixup) = UnitArithmetic.CombineMultiplicative(dim, null, sign: +1, TestSpan);
        return resultUnit is not null
            && resultUnit.Value.Length == n
            && fixup == 1m;
    }

    // ─── P2-006: normalization via registry ──────────────────────────────────

    [Fact]
    public void CombineMultiplicative_WithRegistry_KgMOverS2_NamesNewton()
    {
        var registry = new UnitRegistry();
        // Build kg*m manually (Scale = kg.Scale * m.Scale = 1*1 = 1)
        var kgm = new UnitDimension(1, 1, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, "kg*m");
        var s2 = registry.Resolve("s")!.Value.Pow(2);    // s^2: Time=2, Scale=1

        var (unit, _) = UnitArithmetic.CombineMultiplicative(kgm, s2, -1, default, registry);
        Assert.Equal("N", unit!.Value.DisplayName);
    }

    [Fact]
    public void CombineMultiplicative_WithoutRegistry_KeepsCompound() // null default unchanged
    {
        var m = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, "m");
        var s = new UnitDimension(0, 0, 1, 0, 0, 0, 0, 0, 0, 1m, 0m, "s");
        var (unit, _) = UnitArithmetic.CombineMultiplicative(m, s, 1, default);
        Assert.Equal("m*s", unit!.Value.DisplayName);
    }

    [Fact]
    public void CombineMultiplicative_WithRegistry_KmTimesH_KeepsCompound() // km*h has no named unit
    {
        var registry = new UnitRegistry();
        var km = registry.Resolve("km")!.Value;
        var h = registry.Resolve("h")!.Value;
        var (unit, _) = UnitArithmetic.CombineMultiplicative(km, h, +1, default, registry);
        // km*h is not a derived unit: compound name must not be replaced
        Assert.Equal("km*h", unit!.Value.DisplayName);
    }

    // ─── P2-013: base-unit normalization (leftover reduces to a single base unit) ──

    [Fact] // observable core: acceleration × time² → metre (was "m/s^2*s^2")
    public void CombineMultiplicative_WithRegistry_AccelTimesTimeSquared_NamesMetre()
    {
        var registry = new UnitRegistry();
        var accel = new UnitDimension(1, 0, -2, 0, 0, 0, 0, 0, 0, 1m, 0m, "m/s^2");
        var s2 = registry.Resolve("s")!.Value.Pow(2);   // s^2: Time=2, Scale=1

        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(accel, s2, +1, TestSpan, registry);

        Assert.NotNull(unit);
        Assert.Equal("m", unit!.Value.DisplayName);
        Assert.Equal(1, unit!.Value.Length);
        Assert.Equal(1m, fixup);
    }

    [Fact] // division to base: m^2 / m → m (positive side effect; no test locked "m^2/m")
    public void CombineMultiplicative_WithRegistry_LengthSquaredOverLength_NamesMetre()
    {
        var registry = new UnitRegistry();
        var m2 = Meter.Pow(2);
        var (unit, _) = UnitArithmetic.CombineMultiplicative(m2, Meter, -1, TestSpan, registry);
        Assert.Equal("m", unit!.Value.DisplayName);
        Assert.Equal(1, unit!.Value.Length);
    }

    [Fact] // regression: genuinely-compound leftover (two exponents) keeps compound naming
    public void CombineMultiplicative_WithRegistry_MetreTimesSecond_KeepsCompound()
    {
        var registry = new UnitRegistry();
        var (unit, _) = UnitArithmetic.CombineMultiplicative(Meter, Second, +1, TestSpan, registry);
        Assert.Equal("m*s", unit!.Value.DisplayName);
    }

    [Fact] // regression: km-scaled leftover must NOT be relabelled "m" (would misreport magnitude)
    public void CombineMultiplicative_WithRegistry_KmAccelTimesTimeSquared_KeepsCompound()
    {
        var registry = new UnitRegistry();
        var kmAccel = new UnitDimension(1, 0, -2, 0, 0, 0, 0, 0, 0, 1000m, 0m, "km/s^2");
        // UnitDimension.Pow() clears DisplayName by contract (callers set it via `with`,
        // matching how the real evaluator's CombinePower assigns UnitNaming.Power("s", 2)).
        var s2 = registry.Resolve("s")!.Value.Pow(2) with { DisplayName = "s^2" };
        var (unit, _) = UnitArithmetic.CombineMultiplicative(kmAccel, s2, +1, TestSpan, registry);
        Assert.Equal("km/s^2*s^2", unit!.Value.DisplayName);
    }
}
