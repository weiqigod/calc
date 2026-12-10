using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Functions;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

/// <summary>
/// TDD tests for Phase 6 slices P6-005 (extended descriptive &amp; bivariate stats)
/// and P6-006 (probability distributions). Covers decimal mode, <c>--float64</c>
/// mode, packed <see cref="VectorValue"/> fast paths, units, NaN propagation,
/// and all domain/dimension/empty-collection error paths.
/// </summary>
public sealed class Phase6StatsAndDistributionsTests
{
    private static readonly SourceSpan Span = new(1, 1, 1);

    private sealed record EvalOutcome(string Output, CalcValue? Value, CalcError? Error);

    private static EvalOutcome Eval(string source, bool useFloat64 = false)
    {
        try
        {
            var units = new UnitRegistry();
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens, units).ParseProgram();
            var evaluator = new Evaluator(
                units, null, null, default, AngleMode.Radians, complex: true, strict: false, unitsEnabled: true, useFloat64: useFloat64);
            var last = evaluator.EvaluateProgram(program).LastOrDefault();
            var output = last is not null ? ValueFormatter.Format(last) : string.Empty;
            return new EvalOutcome(output, last, null);
        }
        catch (CalcError err)
        {
            return new EvalOutcome(string.Empty, null, err);
        }
    }

    private static double AsDouble(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue { Binary64Value: { } b } => b,
        ScalarValue s => (double)s.Value,
        _ => throw new Xunit.Sdk.XunitException($"Expected real scalar, got {value.GetType().Name}"),
    };

    // =========================================================================
    // P6-005: percentile, quantile, iqr, cov, corr, cumsum, diff, weightedMean
    // =========================================================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PercentileQuantileIqr_LinearInterpolationUnitsAndNaN(bool useFloat64)
    {
        Assert.Equal("1", Eval("percentile 0 [1, 2, 3, 4, 5]", useFloat64: useFloat64).Output);
        Assert.Equal("3", Eval("percentile 50 [5, 1, 4, 2, 3]", useFloat64: useFloat64).Output);
        Assert.Equal("5", Eval("percentile 100 [1, 2, 3, 4, 5]", useFloat64: useFloat64).Output);
        Assert.Equal(2.5, AsDouble(Eval("percentile 50 [1, 2, 3, 4]", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(1.75, AsDouble(Eval("quantile 0.25 [1, 2, 3, 4]", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(3.25, AsDouble(Eval("quantile 0.75 [1, 2, 3, 4]", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(1.5, AsDouble(Eval("iqr [1, 2, 3, 4]", useFloat64: useFloat64).Value!), 12);
        Assert.Equal("0", Eval("iqr [42]", useFloat64: useFloat64).Output);

        // Units preserved
        Assert.Equal("3 m", Eval("percentile 50 ([1, 2, 3, 4, 5] m)", useFloat64: useFloat64).Output);
        Assert.Equal("2 m", Eval("quantile 0.25 ([1, 2, 3, 4, 5] m)", useFloat64: useFloat64).Output);
        Assert.Equal("2 m", Eval("iqr ([1, 2, 3, 4, 5] m)", useFloat64: useFloat64).Output);

        // NaN propagation
        Assert.IsType<NaNValue>(Eval("percentile 50 [1, NaN, 3]", useFloat64: useFloat64).Value);
        Assert.IsType<NaNValue>(Eval("quantile 0.5 [1, NaN, 3]", useFloat64: useFloat64).Value);
        Assert.IsType<NaNValue>(Eval("iqr [1, NaN, 3]", useFloat64: useFloat64).Value);

        // Sad paths
        Assert.Equal(ErrorKind.Domain, Eval("percentile (-1) [1, 2, 3]", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("percentile 101 [1, 2, 3]", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("quantile (-0.1) [1, 2, 3]", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("quantile 1.1 [1, 2, 3]", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.EmptyCollection, Eval("percentile 50 []", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.EmptyCollection, Eval("quantile 0.5 []", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.EmptyCollection, Eval("iqr []", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("percentile (50 m) [1, 2, 3]", useFloat64: useFloat64).Error?.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CovAndCorr_SampleCovariancePearsonCorrelationUnitsAndErrors(bool useFloat64)
    {
        // cov([1,2,3], [2,4,6]) = 2.0 (sample divisor n-1 = 2)
        Assert.Equal(2d, AsDouble(Eval("cov [1, 2, 3] [2, 4, 6]", useFloat64: useFloat64).Value!), 12);
        // cov(x, x) == variance(x)
        var covSelf = Eval("cov [1, 2, 3, 4, 5] [1, 2, 3, 4, 5]", useFloat64: useFloat64);
        Assert.Equal(2.5, AsDouble(covSelf.Value!), 12);

        // Units multiply in cov
        var covUnit = Eval("cov ([1, 2, 3] m) ([2, 4, 6] s)", useFloat64: useFloat64);
        Assert.Null(covUnit.Error);
        Assert.Equal("2 m*s", covUnit.Output);

        // corr is dimensionless and scale-invariant
        Assert.Equal(1d, AsDouble(Eval("corr [1, 2, 3] [2, 4, 6]", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(-1d, AsDouble(Eval("corr [1, 2, 3] [6, 4, 2]", useFloat64: useFloat64).Value!), 12);
        var corrUnit = Eval("corr ([1, 2, 3] m) ([2, 4, 6] s)", useFloat64: useFloat64);
        Assert.Null(corrUnit.Error);
        Assert.Null(corrUnit.Value!.Unit);
        Assert.Equal(1d, AsDouble(corrUnit.Value!), 12);

        // NaN propagation
        var covNaN = Eval("cov ([1, NaN, 3] m) ([2, 4, 6] s)", useFloat64: useFloat64);
        Assert.IsType<NaNValue>(covNaN.Value);
        Assert.IsType<NaNValue>(Eval("corr [1, NaN, 3] [2, 4, 6]", useFloat64: useFloat64).Value);

        // Sad paths
        Assert.Equal(ErrorKind.DimensionMismatch, Eval("cov [1, 2] [1, 2, 3]", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.DimensionMismatch, Eval("corr [1, 2] [1, 2, 3]", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.EmptyCollection, Eval("cov [] []", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.EmptyCollection, Eval("corr [] []", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("cov [1] [2]", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("corr [1] [2]", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("corr [5, 5, 5] [1, 2, 3]", useFloat64: useFloat64).Error?.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CumsumDiffWeightedMean_BehaviorUnitsAndErrors(bool useFloat64)
    {
        Assert.Equal("[1, 3, 6, 10]", Eval("cumsum [1, 2, 3, 4]", useFloat64: useFloat64).Output);
        Assert.Equal("[]", Eval("cumsum []", useFloat64: useFloat64).Output);
        Assert.Equal("[1, 3, 6] m", Eval("cumsum ([1, 2, 3] m)", useFloat64: useFloat64).Output);
        Assert.Equal("[1, NaN, NaN]", Eval("cumsum [1, NaN, 3]", useFloat64: useFloat64).Output);

        Assert.Equal("[3, 5, 7]", Eval("diff [1, 4, 9, 16]", useFloat64: useFloat64).Output);
        Assert.Equal("[]", Eval("diff []", useFloat64: useFloat64).Output);
        Assert.Equal("[]", Eval("diff [42]", useFloat64: useFloat64).Output);
        Assert.Equal("[3, 5] m", Eval("diff ([1, 4, 9] m)", useFloat64: useFloat64).Output);
        Assert.Equal("[NaN, NaN, 2]", Eval("diff [1, NaN, 3, 5]", useFloat64: useFloat64).Output);

        Assert.Equal(2.5, AsDouble(Eval("weightedMean [1, 3] [1, 3]", useFloat64: useFloat64).Value!), 12);
        Assert.Equal("2.5 m", Eval("weightedMean [1, 3] ([1, 3] m)", useFloat64: useFloat64).Output);
        Assert.Equal("2.5 m", Eval("weightedMean ([1, 3] kg) ([1, 3] m)", useFloat64: useFloat64).Output);
        Assert.IsType<NaNValue>(Eval("weightedMean [1, 2] [1, NaN]", useFloat64: useFloat64).Value);

        Assert.Equal(ErrorKind.DimensionMismatch, Eval("weightedMean [1, 2] [1, 2, 3]", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.EmptyCollection, Eval("weightedMean [] []", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("weightedMean [-1, 2] [10, 20]", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("weightedMean [0, 0] [10, 20]", useFloat64: useFloat64).Error?.Kind);
    }

    [Fact]
    public void ExtendedStats_PackedVectorFastPaths_PreservePackingAndAccuracy()
    {
        var packedLongs = VectorValue.FromInt64s([10L, 20L, 30L, 40L]);
        var packedDecimals = VectorValue.FromDecimals([1.5m, 2.5m, 3.5m, 4.5m]);
        var packedFloats = VectorValue.FromFloat64s([1.0, 4.0, 9.0, 16.0]);

        var cs = Assert.IsType<VectorValue>(
            BuiltinFunctions.Apply("cumsum", [packedLongs], Span));
        Assert.True(cs.IsPackedInt64);
        Assert.Equal([10L, 30L, 60L, 100L], cs.AsInt64Span().ToArray());

        var df = Assert.IsType<VectorValue>(
            BuiltinFunctions.Apply("diff", [packedLongs], Span));
        Assert.True(df.IsPackedInt64);
        Assert.Equal([10L, 10L, 10L], df.AsInt64Span().ToArray());

        var dfDec = Assert.IsType<VectorValue>(
            BuiltinFunctions.Apply("diff", [packedDecimals], Span));
        Assert.True(dfDec.IsPackedDecimal);
        Assert.Equal([1.0m, 1.0m, 1.0m], dfDec.AsDecimalSpan().ToArray());

        var csF64 = Assert.IsType<VectorValue>(
            BuiltinFunctions.Apply("cumsum", [packedFloats], Span, useFloat64: true));
        Assert.True(csF64.IsPackedFloat64);
        Assert.Equal([1.0, 5.0, 14.0, 30.0], csF64.AsFloat64Span().ToArray());

        var wm = BuiltinFunctions.Apply("weightedMean", [packedLongs, packedDecimals], Span);
        Assert.Equal(3.5, AsDouble(wm), 12);
    }

    // =========================================================================
    // P6-006: normPdf, normCdf, normInv, binomPmf, poissonPmf, tCdf
    // =========================================================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NormalDistribution_PdfCdfInvAndRoundTrip(bool useFloat64)
    {
        // Standard normal at 0
        Assert.Equal(
            1d / Math.Sqrt(2d * Math.PI),
            AsDouble(Eval("normPdf 0 0 1", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(0.5, AsDouble(Eval("normCdf 0 0 1", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(0d, AsDouble(Eval("normInv 0.5 0 1", useFloat64: useFloat64).Value!), 12);

        // 97.5th percentile z ≈ 1.959963984540054
        var z975 = AsDouble(Eval("normInv 0.975 0 1", useFloat64: useFloat64).Value!);
        Assert.Equal(1.959963984540054, z975, 11);

        // Round-trip with non-standard mu, sigma
        foreach (var p in new[] { "0.001", "0.025", "0.25", "0.5", "0.975", "0.9999" })
        {
            var rt = Eval($"normCdf (normInv {p} 100 15) 100 15", useFloat64: useFloat64);
            Assert.Null(rt.Error);
            Assert.Equal(double.Parse(p, System.Globalization.CultureInfo.InvariantCulture), AsDouble(rt.Value!), 10);
        }

        // Domain errors
        Assert.Equal(ErrorKind.Domain, Eval("normPdf 0 0 0", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("normPdf 0 0 (-1)", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("normCdf 0 0 0", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("normInv 0.5 0 0", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("normInv 0 0 1", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("normInv 1 0 1", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("normInv (-0.1) 0 1", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("normInv 1.2 0 1", useFloat64: useFloat64).Error?.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BinomAndPoissonPmf_ExactLargeNAndErrors(bool useFloat64)
    {
        // Binomial: C(10, 3) * 0.5^10 = 120 / 1024 = 0.1171875
        Assert.Equal(0.1171875, AsDouble(Eval("binomPmf 3 10 0.5", useFloat64: useFloat64).Value!), 12);
        Assert.Equal("1", Eval("binomPmf 0 5 0", useFloat64: useFloat64).Output);
        Assert.Equal("0", Eval("binomPmf 1 5 0", useFloat64: useFloat64).Output);
        Assert.Equal("1", Eval("binomPmf 5 5 1", useFloat64: useFloat64).Output);
        Assert.Equal("0", Eval("binomPmf (-1) 5 0.5", useFloat64: useFloat64).Output);
        Assert.Equal("0", Eval("binomPmf 6 5 0.5", useFloat64: useFloat64).Output);

        // Large n without factorial overflow: binomPmf(500, 1000, 0.5) ≈ 0.0252250181783608
        var largeBinom = Eval("binomPmf 500 1000 0.5", useFloat64: useFloat64);
        Assert.Null(largeBinom.Error);
        Assert.Equal(0.0252250181783608, AsDouble(largeBinom.Value!), 10);

        // Poisson: e^-2 * 2^3 / 3! = (4/3) * e^-2
        Assert.Equal((4d / 3d) * Math.Exp(-2d), AsDouble(Eval("poissonPmf 3 2", useFloat64: useFloat64).Value!), 12);
        Assert.Equal("1", Eval("poissonPmf 0 0", useFloat64: useFloat64).Output);
        Assert.Equal("0", Eval("poissonPmf 1 0", useFloat64: useFloat64).Output);
        Assert.Equal("0", Eval("poissonPmf (-1) 2", useFloat64: useFloat64).Output);

        // Large k without overflow: poissonPmf(500, 500) ≈ 0.017838267869512373
        var largePois = Eval("poissonPmf 500 500", useFloat64: useFloat64);
        Assert.Null(largePois.Error);
        Assert.Equal(0.017838267869512373, AsDouble(largePois.Value!), 12);

        // Domain errors
        Assert.Equal(ErrorKind.Domain, Eval("binomPmf 1 (-5) 0.5", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("binomPmf 1.5 5 0.5", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("binomPmf 1 5.5 0.5", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("binomPmf 1 5 (-0.1)", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("binomPmf 1 5 1.1", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("poissonPmf 1 (-1)", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("poissonPmf 1.5 2", useFloat64: useFloat64).Error?.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StudentTCdf_AnalyticalCasesSymmetryLargeDfAndErrors(bool useFloat64)
    {
        // tCdf(0, df) = 0.5
        Assert.Equal(0.5, AsDouble(Eval("tCdf 0 10", useFloat64: useFloat64).Value!), 12);

        // df = 1 (Cauchy): tCdf(1, 1) = 0.75, tCdf(-1, 1) = 0.25
        Assert.Equal(0.75, AsDouble(Eval("tCdf 1 1", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(0.25, AsDouble(Eval("tCdf (-1) 1", useFloat64: useFloat64).Value!), 12);

        // df = 2: tCdf(x, 2) = 0.5 + x / (2 * sqrt(x^2 + 2))
        var expectedDf2 = 0.5 + 2d / (2d * Math.Sqrt(6d));
        Assert.Equal(expectedDf2, AsDouble(Eval("tCdf 2 2", useFloat64: useFloat64).Value!), 12);

        // df = 10, t = 2.2281388519649385 -> 0.975 (classic 95% two-tailed critical value)
        Assert.Equal(0.975, AsDouble(Eval("tCdf 2.2281388519649385 10", useFloat64: useFloat64).Value!), 11);

        // Large df converges to standard normal
        var normalRef = AsDouble(Eval("normCdf 1.96 0 1", useFloat64: useFloat64).Value!);
        var tLarge = AsDouble(Eval("tCdf 1.96 1000000", useFloat64: useFloat64).Value!);
        Assert.Equal(normalRef, tLarge, 5);

        // Domain errors and NaN
        Assert.Equal(ErrorKind.Domain, Eval("tCdf 1 0", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("tCdf 1 (-5)", useFloat64: useFloat64).Error?.Kind);
        Assert.IsType<NaNValue>(Eval("tCdf NaN 5", useFloat64: useFloat64).Value);
        Assert.IsType<NaNValue>(Eval("tCdf 1 NaN", useFloat64: useFloat64).Value);
    }
}
