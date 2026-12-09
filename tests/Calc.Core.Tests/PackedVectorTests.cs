using System.Collections.Immutable;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using Calc.Core.Units;
using Xunit;

namespace Calc.Core.Tests;

/// <summary>
/// Unit tests for packed numeric storage in <see cref="VectorValue"/>: immutability,
/// structural equality/hash parity with boxed vectors, NaN bitset handling, <c>with</c>
/// preservation, and zero-boxing accessors.
/// </summary>
public sealed class PackedVectorTests
{
    private static readonly UnitDimension Meter = new UnitRegistry().Resolve("m")!.Value;

    [Fact]
    public void FromInt64s_MatchesBoxedVector_EqualityHashAndElements()
    {
        var packed = VectorValue.FromInt64s([10L, 20L, 30L]);
        var boxed = new VectorValue([
            new IntegerValue(10L),
            new IntegerValue(20L),
            new IntegerValue(30L),
        ]);

        Assert.True(packed.IsPackedInt64);
        Assert.False(packed.HasNaN);
        Assert.Equal(3, packed.Length);
        Assert.Equal(3, packed.NonNaNCount);
        Assert.Equal(new IntegerValue(20L), packed.ElementAt(1));
        Assert.Equal(boxed, packed);
        Assert.Equal(packed, boxed);
        Assert.Equal(boxed.GetHashCode(), packed.GetHashCode());
        Assert.True(boxed.Elements.SequenceEqual(packed.Elements));
    }

    [Fact]
    public void FromInt64s_WithNaNBitset_RoundTripsNaNAndFilterNaNStaysPacked()
    {
        var nanBits = VectorValue.CreateNaNBitset(4, [1, 3]);
        var packed = VectorValue.FromInt64s([5L, 0L, 9L, 0L], nanBits, nanCount: 2) with { Unit = Meter };
        var boxed = new VectorValue([
            new IntegerValue(5L),
            new NaNValue(),
            new IntegerValue(9L),
            new NaNValue(),
        ])
        { Unit = Meter };

        Assert.True(packed.IsPackedInt64);
        Assert.True(packed.HasNaN);
        Assert.Equal(4, packed.Length);
        Assert.Equal(2, packed.NonNaNCount);
        Assert.True(packed.IsNaNAt(1));
        Assert.False(packed.IsNaNAt(2));
        Assert.IsType<NaNValue>(packed.ElementAt(1));
        Assert.Equal(new IntegerValue(9L), packed.ElementAt(2));
        Assert.Equal(boxed, packed);
        Assert.Equal(boxed.GetHashCode(), packed.GetHashCode());

        var filtered = packed.FilterNaN();
        Assert.True(filtered.IsPackedInt64);
        Assert.False(filtered.HasNaN);
        Assert.Equal(Meter, filtered.Unit);
        Assert.Equal(2, filtered.Length);
        Assert.Equal(new IntegerValue(5L), filtered.ElementAt(0));
        Assert.Equal(new IntegerValue(9L), filtered.ElementAt(1));
    }

    [Fact]
    public void FromDecimals_WithAndWithoutNaN_PreservesIsFloatAndUnitOnWith()
    {
        var nanBits = VectorValue.CreateNaNBitset(3, [1]);
        var packed = VectorValue.FromDecimals([1.5m, 0m, 2.5m], isFloat: true, nanBits, nanCount: 1);
        var withUnit = packed with { Unit = Meter };
        var boxed = new VectorValue([
            new ScalarValue(1.5m, IsFloat: true),
            new NaNValue(),
            new ScalarValue(2.5m, IsFloat: true),
        ])
        { Unit = Meter };

        Assert.True(withUnit.IsPackedDecimal);
        Assert.True(withUnit.PackedIsFloat);
        Assert.Equal(Meter, withUnit.Unit);
        Assert.Equal(3, withUnit.Length);
        Assert.Equal(2, withUnit.NonNaNCount);
        Assert.Equal(boxed, withUnit);
        Assert.Equal(boxed.GetHashCode(), withUnit.GetHashCode());

        var filtered = withUnit.FilterNaN();
        Assert.True(filtered.IsPackedDecimal);
        Assert.True(filtered.PackedIsFloat);
        Assert.False(filtered.HasNaN);
        Assert.Equal(Meter, filtered.Unit);
        Assert.Equal(2, filtered.Length);
        Assert.Equal(1.5m, filtered.AsDecimalSpan()[0]);
        Assert.Equal(2.5m, filtered.AsDecimalSpan()[1]);
    }

    [Fact]
    public void FromFloat64s_WithNaN_MatchesBoxedBinary64Vector()
    {
        var packed = VectorValue.FromFloat64s([1.25d, double.NaN, 3.75d], isFloat: true);
        var boxed = new VectorValue([
            new ScalarValue(1.25m, IsFloat: true, Binary64Value: 1.25d),
            new NaNValue(),
            new ScalarValue(3.75m, IsFloat: true, Binary64Value: 3.75d),
        ]);

        Assert.True(packed.IsPackedFloat64);
        Assert.True(packed.HasNaN);
        Assert.Equal(3, packed.Length);
        Assert.Equal(2, packed.NonNaNCount);
        Assert.IsType<NaNValue>(packed.ElementAt(1));
        Assert.Equal(boxed, packed);
        Assert.Equal(boxed.GetHashCode(), packed.GetHashCode());

        var filtered = packed.FilterNaN();
        Assert.True(filtered.IsPackedFloat64);
        Assert.False(filtered.HasNaN);
        Assert.Equal(2, filtered.Length);
        Assert.Equal(1.25d, filtered.AsFloat64Span()[0]);
        Assert.Equal(3.75d, filtered.AsFloat64Span()[1]);
    }

    [Fact]
    public void PackedVectors_InSession_SupportStatsConversionsAndIndexing()
    {
        var session = new Session();
        var nanBits = VectorValue.CreateNaNBitset(4, [1]);
        session.MergeImport(
            "packed.csv",
            [
                ("v_int", VectorValue.FromInt64s([10L, 20L, 30L, 40L])),
                ("v_dec", VectorValue.FromDecimals([1.5m, 2.5m, 3.5m, 4.5m], isFloat: true)),
                ("v_nan", VectorValue.FromDecimals([10m, 0m, 20m, 30m], isFloat: true, nanBits, nanCount: 1)),
            ]);

        Assert.Equal("100", session.Evaluate("sum v_int").Output);
        Assert.Equal("25.0", session.Evaluate("mean v_int").Output);
        Assert.Equal("25.0", session.Evaluate("median v_int").Output);
        Assert.Equal("10", session.Evaluate("min v_int").Output);
        Assert.Equal("40", session.Evaluate("max v_int").Output);
        Assert.Equal("30", session.Evaluate("v_int[2]").Output);

        Assert.Equal("12.0", session.Evaluate("sum v_dec").Output);
        Assert.Equal("3.0", session.Evaluate("mean v_dec").Output);
        Assert.Equal("3.0", session.Evaluate("median v_dec").Output);
        Assert.Equal("1.66666666667", session.Evaluate("variance v_dec").Output);

        Assert.Equal("4", session.Evaluate("length v_nan").Output);
        Assert.Equal("3", session.Evaluate("count v_nan").Output);
        Assert.Equal("NaN", session.Evaluate("sum v_nan").Output);
        Assert.Equal("60.0", session.Evaluate("nansum v_nan").Output);
        Assert.Equal("20.0", session.Evaluate("nanmean v_nan").Output);
        Assert.Equal("20", session.Evaluate("nanmedian v_nan").Output);
        Assert.Equal("10.0", session.Evaluate("nanstdev v_nan").Output);

        Assert.Equal("[0.01, 0.02, 0.03, 0.04] km", session.Evaluate("(withUnit m v_int) => km").Output);
    }
}
