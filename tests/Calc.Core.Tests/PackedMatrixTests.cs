using System.Collections.Immutable;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

/// <summary>
/// Unit tests for packed <see cref="MatrixValue"/> storage (P12-001): factories,
/// zero-copy spans, structural equality/hashing across packed and boxed representations,
/// NaN preservation, units, complex fallback, and fast paths in evaluator, built-ins,
/// and Phase 8 linear algebra decompositions.
/// </summary>
public sealed class PackedMatrixTests
{
    private static CalcValue Eval(string source, bool float64 = false)
    {
        var units = new UnitRegistry();
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens, units).ParseProgram();
        var values = new Evaluator(units).WithFloat64(float64).EvaluateProgram(program);
        return values[^1];
    }

    private static double AsDouble(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue { Binary64Value: { } b } => b,
        ScalarValue s => (double)s.Value,
        _ => throw new InvalidOperationException($"Expected real numeric value, got {value}"),
    };

    // -------------------------------------------------------------------------
    // Storage, factories, spans, and lazy materialization
    // -------------------------------------------------------------------------

    [Fact]
    public void PackedInt64_FactoriesSpansAndEquality_MatchBoxedMatrix()
    {
        var packed = MatrixValue.WrapInt64s(2, 3, [1L, 2L, 3L, 4L, 5L, 6L]);
        var boxed = new MatrixValue(
            2,
            3,
            ImmutableArray.Create<CalcValue>(
                new IntegerValue(1), new IntegerValue(2), new IntegerValue(3),
                new IntegerValue(4), new IntegerValue(5), new IntegerValue(6)));

        Assert.True(packed.IsPackedInt64);
        Assert.True(packed.IsPackedNumeric);
        Assert.False(packed.IsPackedDecimal);
        Assert.False(packed.IsPackedFloat64);
        Assert.False(packed.HasNaN);
        Assert.Equal(6, packed.Count);
        Assert.Equal(6, packed.NonNaNCount);

        Assert.True(packed.TryGetPackedInt64Span(out var i64));
        Assert.Equal(6, i64.Length);
        Assert.Equal(5L, i64[4]);
        Assert.False(packed.TryGetPackedDecimalSpan(out _));
        Assert.False(packed.TryGetPackedFloat64Span(out _));

        Assert.Equal(new IntegerValue(5), packed.At(1, 1));
        Assert.Equal(boxed, packed);
        Assert.Equal(packed, boxed);
        Assert.Equal(boxed.GetHashCode(), packed.GetHashCode());

        // Lazy Elements materialization matches boxed elements.
        Assert.True(boxed.Elements.SequenceEqual(packed.Elements));
    }

    [Fact]
    public void PackedDecimal_FactoriesSpansAndEquality_MatchBoxedMatrix()
    {
        var packed = MatrixValue.FromDecimals(
            2, 2, ImmutableArray.Create(1.0m, 2.0m, 3.0m, 4.0m), isFloat: true);
        var boxed = new MatrixValue(
            2,
            2,
            ImmutableArray.Create<CalcValue>(
                new ScalarValue(1.0m, IsFloat: true), new ScalarValue(2.0m, IsFloat: true),
                new ScalarValue(3.0m, IsFloat: true), new ScalarValue(4.0m, IsFloat: true)));

        Assert.True(packed.IsPackedDecimal);
        Assert.True(packed.IsPackedNumeric);
        Assert.True(packed.PackedIsFloat);
        Assert.False(packed.HasNaN);

        Assert.True(packed.TryGetPackedDecimalSpan(out var dec));
        Assert.Equal(4, dec.Length);
        Assert.Equal(3.0m, dec[2]);
        Assert.False(packed.TryGetPackedInt64Span(out _));
        Assert.False(packed.TryGetPackedFloat64Span(out _));

        Assert.Equal(new ScalarValue(4.0m, IsFloat: true), packed.At(1, 1));
        Assert.Equal(boxed, packed);
        Assert.Equal(packed, boxed);
        Assert.Equal(boxed.GetHashCode(), packed.GetHashCode());
    }

    [Fact]
    public void PackedFloat64_FactoriesSpansAndEquality_MatchBoxedMatrix()
    {
        var packed = MatrixValue.WrapFloat64s(2, 2, [1.5, 2.5, double.NaN, 4.5], isFloat: true);
        var boxed = new MatrixValue(
            2,
            2,
            ImmutableArray.Create<CalcValue>(
                new ScalarValue(1.5m, IsFloat: true, 1.5),
                new ScalarValue(2.5m, IsFloat: true, 2.5),
                new NaNValue(),
                new ScalarValue(4.5m, IsFloat: true, 4.5)));

        Assert.True(packed.IsPackedFloat64);
        Assert.True(packed.IsPackedNumeric);
        Assert.True(packed.PackedIsFloat);
        Assert.True(packed.HasNaN);
        Assert.Equal(3, packed.NonNaNCount);
        Assert.True(packed.IsNaNAt(1, 0));
        Assert.False(packed.IsNaNAt(0, 1));

        Assert.True(packed.TryGetPackedFloat64Span(out var f64));
        Assert.Equal(4, f64.Length);
        Assert.True(double.IsNaN(f64[2]));

        Assert.IsType<NaNValue>(packed.At(1, 0));
        Assert.Equal(boxed, packed);
        Assert.Equal(packed, boxed);
        Assert.Equal(boxed.GetHashCode(), packed.GetHashCode());
    }

    [Fact]
    public void PackedDecimal_WithNaNBitset_PreservesNaNAndEquality()
    {
        var nanBits = MatrixValue.CreateNaNBitset(4, [1, 3]);
        var packed = MatrixValue.FromDecimals(
            2, 2, ImmutableArray.Create(1.5m, 0m, 3.5m, 0m), isFloat: true, nanBits, nanCount: 2);
        var boxed = new MatrixValue(
            2,
            2,
            ImmutableArray.Create<CalcValue>(
                new ScalarValue(1.5m, IsFloat: true), new NaNValue(),
                new ScalarValue(3.5m, IsFloat: true), new NaNValue()));

        Assert.True(packed.HasNaN);
        Assert.Equal(2, packed.NonNaNCount);
        Assert.True(packed.IsNaNAt(0, 1));
        Assert.True(packed.IsNaNAt(1, 1));
        Assert.False(packed.IsNaNAt(0, 0));
        Assert.Equal(boxed, packed);
        Assert.Equal(boxed.GetHashCode(), packed.GetHashCode());
    }

    [Fact]
    public void PackedMatrix_WithUnit_PreservesPackedStorageAndRespectsUnitInEquality()
    {
        var registry = new UnitRegistry();
        var meter = registry.Resolve("m")!.Value;
        var second = registry.Resolve("s")!.Value;

        var m1 = MatrixValue.WrapInt64s(2, 2, [1, 2, 3, 4]) with { Unit = meter };
        var m2 = MatrixValue.WrapInt64s(2, 2, [1, 2, 3, 4]) with { Unit = meter };
        var m3 = MatrixValue.WrapInt64s(2, 2, [1, 2, 3, 4]) with { Unit = second };
        var m4 = MatrixValue.WrapInt64s(1, 4, [1, 2, 3, 4]) with { Unit = meter };

        Assert.True(m1.IsPackedInt64);
        Assert.Equal(m1, m2);
        Assert.Equal(m1.GetHashCode(), m2.GetHashCode());
        Assert.NotEqual(m1, m3);
        Assert.NotEqual(m1, m4);
    }

    [Fact]
    public void PackedMatrix_ToFlatVector_PreservesPackedStorageAndUnit()
    {
        var registry = new UnitRegistry();
        var meter = registry.Resolve("m")!.Value;

        var mInt = MatrixValue.WrapInt64s(2, 2, [1, 2, 3, 4]) with { Unit = meter };
        var vInt = mInt.ToFlatVector();
        Assert.True(vInt.IsPackedInt64);
        Assert.Equal(meter, vInt.Unit);
        Assert.Equal(4, vInt.Length);
        Assert.Equal(new IntegerValue(3), vInt.ElementAt(2));

        var mF64 = MatrixValue.WrapFloat64s(2, 2, [1.5, double.NaN, 3.5, 4.5]) with { Unit = meter };
        var vF64 = mF64.ToFlatVector();
        Assert.True(vF64.IsPackedFloat64);
        Assert.True(vF64.HasNaN);
        Assert.Equal(meter, vF64.Unit);
        Assert.IsType<NaNValue>(vF64.ElementAt(1));
    }

    // -------------------------------------------------------------------------
    // Evaluator literals, operators, and complex fallback
    // -------------------------------------------------------------------------

    [Fact]
    public void Eval_MatrixLiterals_PackHomogeneousNumericAndFallbackForComplex()
    {
        var intMat = Assert.IsType<MatrixValue>(Eval("[1, 2; 3, 4]"));
        Assert.True(intMat.IsPackedInt64);

        var decMat = Assert.IsType<MatrixValue>(Eval("[1.5, 2.5; 3.5, 4.5]"));
        Assert.True(decMat.IsPackedDecimal);
        Assert.True(decMat.PackedIsFloat);

        var f64Mat = Assert.IsType<MatrixValue>(Eval("[1.5, 2.5; 3.5, 4.5]", float64: true));
        Assert.True(f64Mat.IsPackedFloat64);

        var complexMat = Assert.IsType<MatrixValue>(Eval("[1+2i, 3; 4, 5]"));
        Assert.False(complexMat.IsPackedNumeric);
        Assert.IsType<ComplexValue>(complexMat.At(0, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Eval_MatrixOperations_PreservePackedStorageAndParity(bool float64)
    {
        var id = Assert.IsType<MatrixValue>(Eval("identity 4", float64));
        Assert.True(id.IsPackedInt64);
        Assert.Equal(1d, AsDouble(id.At(2, 2)), 12);
        Assert.Equal(0d, AsDouble(id.At(2, 3)), 12);

        var tr = Assert.IsType<MatrixValue>(Eval("transpose ([1.5, 2.5; 3.5, 4.5] m)", float64));
        Assert.True(tr.IsPackedNumeric);
        Assert.Equal("m", tr.Unit?.DisplayName);
        Assert.Equal(3.5d, AsDouble(tr.At(0, 1)), 12);
        Assert.Equal(2.5d, AsDouble(tr.At(1, 0)), 12);

        var mul = Assert.IsType<MatrixValue>(Eval("([1, 2; 3, 4] m) * ([5, 6; 7, 8] m)", float64));
        Assert.True(mul.IsPackedNumeric);
        Assert.Equal(2, mul.Unit?.Length);
        Assert.Equal(19d, AsDouble(mul.At(0, 0)), 12);
        Assert.Equal(50d, AsDouble(mul.At(1, 1)), 12);

        var scaled = Assert.IsType<MatrixValue>(Eval("2.5 * ([2, 4; 6, 8] m)", float64));
        Assert.True(scaled.IsPackedNumeric);
        Assert.Equal("m", scaled.Unit?.DisplayName);
        Assert.Equal(5d, AsDouble(scaled.At(0, 0)), 12);
        Assert.Equal(20d, AsDouble(scaled.At(1, 1)), 12);

        var add = Assert.IsType<MatrixValue>(Eval("([1.0, 2.0; 3.0, 4.0] m) .+ ([50.0, 100.0; 150.0, 200.0] cm)", float64));
        Assert.True(add.IsPackedNumeric);
        Assert.Equal("m", add.Unit?.DisplayName);
        Assert.Equal(1.5d, AsDouble(add.At(0, 0)), 12);
        Assert.Equal(6.0d, AsDouble(add.At(1, 1)), 12);

        var flat = Assert.IsType<VectorValue>(Eval("flatten (transpose (identity 20))", float64));
        Assert.True(flat.IsPackedInt64);
        Assert.Equal(400, flat.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Eval_BuiltinsAndDecompositions_ProduceAndConsumePackedMatrices(bool float64)
    {
        var inv = Assert.IsType<MatrixValue>(Eval("inv [1, 2; 3, 4]", float64));
        Assert.True(inv.IsPackedNumeric);
        Assert.Equal(-2d, AsDouble(inv.At(0, 0)), 10);
        Assert.Equal(1d, AsDouble(inv.At(0, 1)), 10);
        Assert.Equal(1.5d, AsDouble(inv.At(1, 0)), 10);
        Assert.Equal(-0.5d, AsDouble(inv.At(1, 1)), 10);
        if (!float64)
        {
            Assert.Equal("[-2, 1; 1.5, -0.5]", ValueFormatter.Format(inv));
        }

        var det = Eval("det [1, 2; 3, 4]", float64);
        Assert.Equal(-2d, AsDouble(det), 10);

        var sol = Assert.IsType<VectorValue>(Eval("solve [2, 1; 5, 3] [4, 7]", float64));
        Assert.True(sol.IsPackedNumeric);
        Assert.Equal(5d, AsDouble(sol.ElementAt(0)), 10);
        Assert.Equal(-6d, AsDouble(sol.ElementAt(1)), 10);
        if (!float64)
        {
            Assert.Equal("[5, -6]", ValueFormatter.Format(sol));
        }

        var nrm = Eval("norm [3, 4; 0, 0]", float64);
        Assert.Equal(5d, AsDouble(nrm), 10);

        var qr = Assert.IsType<RecordValue>(Eval("qr [12, -51; 6, 167; -4, 24]", float64));
        Assert.True(qr.TryGetField("q", out var qVal) && qVal is MatrixValue qm && qm.IsPackedNumeric);
        Assert.True(qr.TryGetField("r", out var rVal) && rVal is MatrixValue rm && rm.IsPackedNumeric);

        var svd = Assert.IsType<RecordValue>(Eval("svd [3, 2, 2; 2, 3, -2]", float64));
        Assert.True(svd.TryGetField("u", out var uVal) && uVal is MatrixValue um && um.IsPackedNumeric);
        Assert.True(svd.TryGetField("s", out var sVal) && sVal is VectorValue sv && sv.IsPackedNumeric);
        Assert.True(svd.TryGetField("vt", out var vtVal) && vtVal is MatrixValue vtm && vtm.IsPackedNumeric);

        var chol = Assert.IsType<MatrixValue>(Eval("chol [4, 12, -16; 12, 37, -43; -16, -43, 98]", float64));
        Assert.True(chol.IsPackedNumeric);
        Assert.Equal(2d, AsDouble(chol.At(0, 0)), 10);

        var pinv = Assert.IsType<MatrixValue>(Eval("pinv [1, 2; 3, 4]", float64));
        Assert.True(pinv.IsPackedNumeric);

        var eig = Assert.IsType<RecordValue>(Eval("eig [2, 1; 1, 2]", float64));
        Assert.True(eig.TryGetField("vectors", out var evVal) && evVal is MatrixValue evm && evm.IsPackedNumeric);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Eval_PackedMatrixWithNaN_PropagatesNaNAndRejectsDecompositions(bool float64)
    {
        var prod = Assert.IsType<MatrixValue>(Eval("[1.0, NaN; 3.0, 4.0] .* [2.0, 5.0; 6.0, 7.0]", float64));
        Assert.True(prod.IsPackedNumeric);
        Assert.True(prod.HasNaN);
        Assert.IsType<NaNValue>(prod.At(0, 1));
        Assert.Equal(28d, AsDouble(prod.At(1, 1)), 12);

        var err = Assert.Throws<CalcError>(() => Eval("svd [1.0, NaN; 3.0, 4.0]", float64));
        Assert.Equal(ErrorKind.Domain, err.Kind);
    }

    [Fact]
    public void Eval_LargePackedMatrix_IdentityTransposeFlattenSum_IsFast()
    {
        var res = Eval("sum (flatten (transpose (identity 500)))", float64: true);
        Assert.Equal(500d, AsDouble(res), 12);
    }
}
