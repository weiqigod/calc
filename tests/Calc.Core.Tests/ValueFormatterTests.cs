using System.Globalization;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

public class ValueFormatterTests
{
    [Theory]
    [InlineData(5L, "5")]
    [InlineData(14L, "14")]
    [InlineData(20L, "20")]
    [InlineData(0L, "0")]
    public void Format_Integer_Bare(long value, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(new IntegerValue(value)));
    }

    [Theory]
    // IsFloat = true: division results — must retain a decimal point at all magnitudes.
    [InlineData("2.5", "2.5")]   // fractional digits kept
    [InlineData("2.50", "2.5")]  // redundant trailing zero trimmed
    [InlineData("2", "2.0")]     // whole-number float keeps a decimal point (spec: 7/1 -> 7.0)
    [InlineData("7", "7.0")]
    [InlineData("0", "0")]       // zero-valued scalar stays bare
    public void Format_FloatScalar_KeepsDecimalPoint(string input, string expected)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);

        Assert.Equal(expected, ValueFormatter.Format(value));
    }

    [Theory]
    // IsFloat = false: oversized integer literals and integer-arithmetic overflow
    // results below the scientific threshold (magnitude ≤ 12) — printed bare like integers
    // (no ".0" appended). Values at magnitude > 12 switch to scientific (see P1-016 tests).
    [InlineData("100000000000", "100000000000")]   // magnitude 11, below threshold → bare
    public void Format_IntegerOriginScalar_PrintsBare(string input, string expected)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: false);

        Assert.Equal(expected, ValueFormatter.Format(value));
    }

    [Theory]
    // IsFloat = false: values at magnitude > 12 switch to scientific (spec §10 `auto`).
    // P1-016: the old test `99999999999999999999999999 → bare` is superseded by scientific.
    [InlineData("99999999999999999999999999", "1e26")]   // ~1e26, magnitude 26 > 12 → scientific
    public void Format_LargeIntegerOriginScalar_AboveMaxDecimalMagnitude_UsesScientific(
        string input, string expected)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: false);

        Assert.Equal(expected, ValueFormatter.Format(value));
    }

    [Theory]
    // Division results with ≥ 12 integer digits must keep their decimal point.
    // At magnitude ≥ precision the "F0" format produces no "." in the string,
    // so the .0-retention must not rely on Contains('.') alone (Finding 1).
    [InlineData("100000000000", "100000000000.0")]   // 12 digits (magnitude 11 = precision-1; boundary)
    [InlineData("1000000000000", "1000000000000.0")] // 13 digits (magnitude 12 ≥ precision)
    [InlineData("999999999999", "999999999999.0")]   // 12 digits (all nines)
    public void Format_LargeWholeFloat_KeepsDecimalPoint(string input, string expected)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);

        Assert.Equal(expected, ValueFormatter.Format(value));
    }

    // P1-006: boolean rendering
    [Theory]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public void Format_Boolean_LowercaseWord(bool value, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(new BooleanValue(value)));
    }

    // P1-014: complex number rendering
    [Theory]
    [InlineData("3", "4", "3+4i")]
    [InlineData("3", "-4", "3-4i")]
    [InlineData("0", "5", "0+5i")]    // purely imaginary keeps the 0 real part
    [InlineData("3", "0", "3")]       // zero imaginary collapses to a real
    [InlineData("0", "0", "0")]       // 0+0i collapses to 0
    [InlineData("150", "3", "150+3i")]
    [InlineData("1", "300", "1+300i")]
    [InlineData("-5", "10", "-5+10i")]
    public void Format_Complex_RendersAndCollapses(string re, string im, string expected)
    {
        var value = new ComplexValue(
            decimal.Parse(re, CultureInfo.InvariantCulture),
            decimal.Parse(im, CultureInfo.InvariantCulture));
        Assert.Equal(expected, ValueFormatter.Format(value));
    }

    // P1-016: scientific notation for large magnitudes (spec §10 `auto` mode).
    // The formatter switches to scientific when magnitude > precision (default 12),
    // i.e. when the value has more than 12 integer digits.

    [Theory]
    // Integer-overflow-origin scalars (IsFloat: false) at magnitude > precision.
    [InlineData("9223372036854775808", "9.22337e18")] // long.MaxValue + 1 (observable)
    [InlineData("10000000000000", "1e13")]             // magnitude 13 (boundary: switches at 13 digits)
    [InlineData("12345678901234567", "1.23457e16")]    // mantissa rounds to 6 sig figs
    public void Format_LargeIntegerOriginScalar_UsesScientific(string input, string expected)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: false);
        Assert.Equal(expected, ValueFormatter.Format(value));
    }

    [Theory]
    // IsFloat: true (division-origin) scalars switch on the same threshold.
    [InlineData("10000000000000", "1e13")]
    public void Format_LargeFloatScalar_UsesScientific(string input, string expected)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);
        Assert.Equal(expected, ValueFormatter.Format(value));
    }

    [Theory]
    // Below the threshold must stay fixed-point (regression guard for the locked goldens).
    [InlineData("1000000000000")] // magnitude 12 → fixed-point, NOT scientific
    public void Format_AtThreshold_StaysFixedPoint(string input)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: false);
        Assert.DoesNotContain("e", ValueFormatter.Format(value));
    }

    // Characterization tests for the interim (P1-001) fixed-point-only formatter.
    // The spec "auto" notation switches to scientific for magnitudes > 10^precision
    // or < 10^-4 (calc-unified-spec.md §1097). The P1-001 formatter uses fixed-point
    // only; these tests lock the CURRENT interim rendering so future slices can see
    // exactly what changes when they implement the auto→scientific switch.
    // (The plan's claim that these regimes are "unreachable for P1-001 inputs" was
    // incorrect — `1 / 10000000` and `1000000000000 / 1` are valid P1-001 syntax.)
    [Theory]
    [InlineData("0.0000001", "0.0000001")]           // spec auto: 1e-7; interim: fixed 0.0000001
    [InlineData("0.000001", "0.000001")]             // magnitude -7 < -4; spec would use scientific
    public void Format_SmallDecimalFloat_InterimFixed_Characterization(string input, string expected)
    {
        // NOTE: this characterization is intentionally NOT the final spec behaviour.
        // When the auto→scientific switch is implemented, these assertions must be
        // updated to reflect the new notation (e.g. "1e-7", "1e-6").
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);

        Assert.Equal(expected, ValueFormatter.Format(value));
    }

    // P1-015: NaN formatting

    [Fact]
    public void Format_NaNValue_PrintsNaN() =>
        Assert.Equal("NaN", ValueFormatter.Format(new NaNValue()));

    // P1-017: string formatting
    [Theory]
    [InlineData("hello", "hello")]
    [InlineData("Grade: A", "Grade: A")]
    [InlineData("", "")]
    public void Format_StringValue_PrintsContentUnquoted(string content, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(new StringValue(content)));
    }

    // P2-001: unit suffix in formatting

    [Fact]
    public void Format_ValueWithUnit_AppendsDisplayName()
    {
        var m = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, "m");
        Assert.Equal("5 m", ValueFormatter.Format(new IntegerValue(5) { Unit = m }));
    }

    [Fact]
    public void Format_CompoundUnit_EchoesSource()
    {
        var acc = new UnitDimension(1, 0, -2, 0, 0, 0, 0, 0, 0, 1m, 0m, "m/s^2");
        Assert.Equal("9.8 m/s^2",
            ValueFormatter.Format(new ScalarValue(9.8m, IsFloat: true) { Unit = acc }));
    }

    [Fact]
    public void Format_KmHUnit_EchoesSource()
    {
        var kmh = new UnitDimension(1, 0, 1, 0, 0, 0, 0, 0, 0, 1000m, 0m, "km/h");
        Assert.Equal("30 km/h",
            ValueFormatter.Format(new IntegerValue(30) { Unit = kmh }));
    }

    [Fact]
    public void Format_NoUnit_Unchanged() =>
        Assert.Equal("5", ValueFormatter.Format(new IntegerValue(5)));

    [Fact]
    public void Format_FloatNoUnit_Unchanged() =>
        Assert.Equal("9.8", ValueFormatter.Format(new ScalarValue(9.8m, IsFloat: true)));

    // P3-001: vector formatting
    [Theory]
    [InlineData(new long[] { 1, 2, 3 }, "[1, 2, 3]")]
    [InlineData(new long[] { 1 }, "[1]")]
    [InlineData(new long[] { }, "[]")]
    public void Format_IntegerVector_BracketsCommaSpace(long[] xs, string expected)
    {
        var elements = System.Collections.Immutable.ImmutableArray.CreateRange(
            xs.Select(x => (CalcValue)new IntegerValue(x)));
        Assert.Equal(expected, ValueFormatter.Format(new VectorValue(elements)));
    }

    [Fact]
    public void Format_MixedVector_RetainsMagnitudeRules() =>
        Assert.Equal("[1.5, 2, 3]", ValueFormatter.Format(new VectorValue(
            [new ScalarValue(1.5m, IsFloat: true), new IntegerValue(2), new IntegerValue(3)])));

    [Fact]
    public void Format_NestedVector_RendersRecursively() =>
        Assert.Equal("[[1, 2], [3, 4]]", ValueFormatter.Format(new VectorValue(
        [
            new VectorValue([new IntegerValue(1), new IntegerValue(2)]),
            new VectorValue([new IntegerValue(3), new IntegerValue(4)]),
        ])));

    // P3-005: matrix display
    [Fact]
    public void Format_Matrix2x2_RowsSeparatedBySemicolonSpace() =>
        Assert.Equal("[1, 2; 3, 4]", ValueFormatter.Format(new MatrixValue(2, 2,
            [new IntegerValue(1), new IntegerValue(2), new IntegerValue(3), new IntegerValue(4)])));

    [Fact]
    public void Format_Matrix1x3_SingleRow() =>
        Assert.Equal("[1, 2, 3]", ValueFormatter.Format(new MatrixValue(1, 3,
            [new IntegerValue(1), new IntegerValue(2), new IntegerValue(3)])));

    [Fact]
    public void Format_Matrix3x1_ColumnMatrix() =>
        Assert.Equal("[1; 2; 3]", ValueFormatter.Format(new MatrixValue(3, 1,
            [new IntegerValue(1), new IntegerValue(2), new IntegerValue(3)])));

    // P3-017: vector display with shared and normalised units

    [Fact]
    public void Format_VectorWithSharedUnit_AppendsUnitOnce()
    {
        // km/h: L=1, T=1 (hour in denominator gives T exponent usage), scale=1000/3600
        // For display only we need the correct DisplayName; use arbitrary dimensions.
        var kmh = new UnitDimension(1, 0, -1, 0, 0, 0, 0, 0, 0, 1000m / 3600m, 0m, "km/h");
        var v = new VectorValue([new IntegerValue(60), new IntegerValue(85), new IntegerValue(120)]) { Unit = kmh };
        Assert.Equal("[60, 85, 120] km/h", ValueFormatter.Format(v));
    }

    [Fact]
    public void Format_NormalisedUnitVector_RendersElementsBare()
    {
        var metre = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, "m");
        var v = new VectorValue([new IntegerValue(5), new IntegerValue(3)]) { Unit = metre };
        Assert.Equal("[5, 3] m", ValueFormatter.Format(v));
    }

    [Fact]
    public void Format_DimensionlessVector_HasNoUnitSuffix()
    {
        var v = new VectorValue([new IntegerValue(1), new IntegerValue(2), new IntegerValue(3)]);
        Assert.Equal("[1, 2, 3]", ValueFormatter.Format(v));
    }

    [Fact]
    public void Format_EmptyVectorWithUnit_StillShowsUnit()
    {
        var metre = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, "m");
        var v = new VectorValue([]) { Unit = metre };
        Assert.Equal("[] m", ValueFormatter.Format(v));
    }

    // P2-012: a unit-bearing complex renders with parentheses around the number.
    [Theory]
    [InlineData("3", "4", "Ohm", "(3+4i) Ohm")]
    [InlineData("4", "6", "Ohm", "(4+6i) Ohm")]
    [InlineData("3", "-4", "m", "(3-4i) m")]
    [InlineData("0", "5", "Ohm", "(0+5i) Ohm")]    // purely imaginary keeps the 0 real part
    [InlineData("3", "0", "Ohm", "3 Ohm")]          // zero imaginary collapses → no parens
    public void Format_ComplexWithUnit_Parenthesizes(string re, string im, string unit, string expected)
    {
        // Use Ohm's dimensions: L=2, M=1, T=-3, I=-2 (electrical resistance)
        var dim = new UnitDimension(2, 1, -3, -2, 0, 0, 0, 0, 0, 1m, 0m, unit);
        var value = new ComplexValue(
            decimal.Parse(re, CultureInfo.InvariantCulture),
            decimal.Parse(im, CultureInfo.InvariantCulture))
        {
            Unit = dim,
        };
        Assert.Equal(expected, ValueFormatter.Format(value));
    }
}
