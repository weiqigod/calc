using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

public sealed class Phase7CalculusTests
{
    private readonly record struct EvalOutcome(CalcValue? Value, string Output, CalcError? Error);

    private static EvalOutcome Eval(string source, bool float64 = false)
    {
        try
        {
            var units = new UnitRegistry();
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens, units).ParseProgram();
            var evaluator = new Evaluator(units).WithFloat64(float64);
            var values = evaluator.EvaluateProgram(program);
            var last = values.Length > 0 ? values[^1] : null;
            var output = last is null ? string.Empty : ValueFormatter.Format(last);
            return new EvalOutcome(last, output, null);
        }
        catch (CalcError err)
        {
            return new EvalOutcome(null, string.Empty, err);
        }
    }

    private static double RequireNumeric(EvalOutcome result)
    {
        Assert.True(result.Error is null, $"Unexpected error: {result.Error?.Kind}: {result.Error?.Message}");
        Assert.NotNull(result.Value);
        return ToDouble(result.Value);
    }

    private static double ToDouble(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue { Binary64Value: { } b } => b,
        ScalarValue s => (double)s.Value,
        _ => throw new Xunit.Sdk.XunitException($"Expected real scalar, got {value.GetType().Name}"),
    };

    // -------------------------------------------------------------------------
    // P7-001: Numerical Derivatives — deriv, deriv2, grad
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Deriv_PolynomialAndTranscendental_AccurateToHighPrecision(bool float64)
    {
        Assert.InRange(Math.Abs(RequireNumeric(Eval("deriv (x -> x^3) 2", float64)) - 12.0), 0.0, 1e-10);
        Assert.InRange(Math.Abs(RequireNumeric(Eval("deriv sin 0", float64)) - 1.0), 0.0, 1e-10);
        Assert.InRange(Math.Abs(RequireNumeric(Eval("deriv cos (pi / 2)", float64)) - (-1.0)), 0.0, 1e-10);
        Assert.InRange(Math.Abs(RequireNumeric(Eval("deriv exp 1", float64)) - Math.E), 0.0, 1e-10);
        Assert.InRange(Math.Abs(RequireNumeric(Eval("deriv ln 4", float64)) - 0.25), 0.0, 1e-10);
        Assert.InRange(Math.Abs(RequireNumeric(Eval("deriv (x -> x^2 + 3*x) (-5)", float64)) - (-7.0)), 0.0, 1e-10);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Deriv_ScaleAdaptive_WorksAtLargeAndZeroX(bool float64)
    {
        Assert.InRange(Math.Abs(RequireNumeric(Eval("deriv (x -> x^2) 10000", float64)) - 20000.0), 0.0, 1e-6);
        Assert.InRange(Math.Abs(RequireNumeric(Eval("deriv (x -> 5*x + 2) 0", float64)) - 5.0), 0.0, 1e-10);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Deriv_KinematicsWithUnits_PreservesQuotientUnit(bool float64)
    {
        var res = Eval("deriv (t -> 0.5 * 9.8 m/s^2 * t^2) (3 s)", float64);
        Assert.Null(res.Error);
        Assert.Equal("m/s", res.Value!.Unit?.DisplayName);
        Assert.InRange(Math.Abs(RequireNumeric(res) - 29.4), 0.0, 1e-10);
        if (!float64)
        {
            Assert.Equal("29.4 m/s", res.Output);
        }
    }

    [Fact]
    public void Deriv_WithClosurePipelineAndUserFunction_Works()
    {
        var res = Eval("""
            let makePoly a b = (x -> a * x^2 + b * x)
            let p = makePoly 3 2
            4 |> deriv p
            """);
        Assert.InRange(Math.Abs(RequireNumeric(res) - 26.0), 0.0, 1e-10);

        var firstClass = Eval("let d = deriv; d (x -> x^2) 5");
        Assert.InRange(Math.Abs(RequireNumeric(firstClass) - 10.0), 0.0, 1e-10);
    }

    [Fact]
    public void Deriv_RejectsOffsetTemperatureAndInvalidArgs()
    {
        Assert.Equal(ErrorKind.UnitMismatch, Eval("deriv (t -> t) (20 degC)").Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("deriv (t -> t) (68 degF)").Error?.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("deriv sin").Error?.Kind);
        Assert.Equal(ErrorKind.Type, Eval("deriv 42 1").Error?.Kind);
        Assert.Equal(ErrorKind.Type, Eval("deriv sin [1, 2]").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("deriv sin NaN").Error?.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Deriv2_PolynomialAndTrig_AccurateAndUnitsDisplayCleanly(bool float64)
    {
        var accel = Eval("deriv2 (t -> 0.5 * 9.8 m/s^2 * t^2) (3 s)", float64);
        Assert.Null(accel.Error);
        Assert.Equal("m/s^2", accel.Value!.Unit?.DisplayName);
        Assert.InRange(Math.Abs(RequireNumeric(accel) - 9.8), 0.0, 1e-7);

        var sinD2 = Eval("deriv2 sin (pi / 2)", float64);
        Assert.InRange(Math.Abs(RequireNumeric(sinD2) - (-1.0)), 0.0, 1e-7);

        var cubicD2 = Eval("deriv2 (x -> x^3) 2", float64);
        Assert.InRange(Math.Abs(RequireNumeric(cubicD2) - 12.0), 0.0, 1e-7);
    }

    [Fact]
    public void Deriv2_RejectsOffsetTemperatureAndBadArity()
    {
        Assert.Equal(ErrorKind.UnitMismatch, Eval("deriv2 (t -> t) (25 degC)").Error?.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("deriv2 sin 1 2").Error?.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Grad_MultivariateScalarFunction_ComputesPartialDerivatives(bool float64)
    {
        // f(x, y) = x^2 * y + sin(y) => grad = [2*x*y, x^2 + cos(y)]
        // At [3, 0]: [0, 10]
        var res = Eval("grad (v -> v[0]^2 * v[1] + sin (v[1])) [3, 0]", float64);
        Assert.Null(res.Error);
        var vec = Assert.IsType<VectorValue>(res.Value);
        Assert.Equal(2, vec.Length);
        Assert.InRange(Math.Abs(ToDouble(vec.ElementAt(0)) - 0.0), 0.0, 1e-9);
        Assert.InRange(Math.Abs(ToDouble(vec.ElementAt(1)) - 10.0), 0.0, 1e-9);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Grad_WithUnits_PreservesQuotientUnit(bool float64)
    {
        // Potential energy U(x, y) = 0.5 * 100 N/m * (x^2 + y^2) => grad U = [100*x, 100*y] N
        var res = Eval("grad (p -> 0.5 * 100 N/m * (p[0]^2 + p[1]^2)) ([0.2, 0.3] m)", float64);
        Assert.Null(res.Error);
        var vec = Assert.IsType<VectorValue>(res.Value);
        Assert.Equal("N", vec.Unit?.DisplayName);
        Assert.Equal(2, vec.Length);
        Assert.InRange(Math.Abs(ToDouble(vec.ElementAt(0)) - 20.0), 0.0, 1e-9);
        Assert.InRange(Math.Abs(ToDouble(vec.ElementAt(1)) - 30.0), 0.0, 1e-9);
    }

    [Fact]
    public void Grad_RejectsEmptyVectorAndNonScalarOutput()
    {
        Assert.Equal(ErrorKind.EmptyCollection, Eval("grad (v -> 1) []").Error?.Kind);
        Assert.Equal(ErrorKind.Type, Eval("grad (v -> [v[0], v[1]]) [1, 2]").Error?.Kind);
        Assert.Equal(ErrorKind.Type, Eval("grad (v -> v) 5").Error?.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("grad (v -> v[0])").Error?.Kind);
    }

    // -------------------------------------------------------------------------
    // P7-002: Adaptive Integration (integrate) & Sampled Quadrature (trapz)
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Integrate_StandardAnalyticIntegrals_HighAccuracy(bool float64)
    {
        // int_0^pi sin(x) dx = 2
        Assert.InRange(Math.Abs(RequireNumeric(Eval("integrate sin 0 pi", float64)) - 2.0), 0.0, 1e-10);
        // int_0^1 x^2 dx = 1/3
        Assert.InRange(Math.Abs(RequireNumeric(Eval("integrate (x -> x^2) 0 1", float64)) - (1.0 / 3.0)), 0.0, 1e-10);
        // int_0^1 exp(x) dx = e - 1
        Assert.InRange(Math.Abs(RequireNumeric(Eval("integrate exp 0 1", float64)) - (Math.E - 1.0)), 0.0, 1e-10);
        // Reversed bounds: int_pi^0 sin(x) dx = -2
        Assert.InRange(Math.Abs(RequireNumeric(Eval("integrate sin pi 0", float64)) - (-2.0)), 0.0, 1e-10);
        // Zero-width interval: int_2^2 x^2 dx = 0
        Assert.Equal(0.0, RequireNumeric(Eval("integrate (x -> x^2) 2 2", float64)));
        // Sharp peak: int_-5^5 1/(1 + 25*x^2) dx = (2/5) * atan(25)
        var expectedPeak = 0.4 * Math.Atan(25.0);
        Assert.InRange(Math.Abs(RequireNumeric(Eval("integrate (x -> 1 / (1 + 25 * x^2)) (-5) 5", float64)) - expectedPeak), 0.0, 1e-9);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Integrate_SpringWorkAndCompatibleBounds_PreservesDerivedUnits(bool float64)
    {
        // Work done stretching a spring: int_0^0.5m (100 N/m * x) dx = 12.5 J
        var work = Eval("integrate (x -> 100 N/m * x) (0 m) (0.5 m)", float64);
        Assert.Null(work.Error);
        Assert.Equal("J", work.Value!.Unit?.DisplayName);
        Assert.InRange(Math.Abs(RequireNumeric(work) - 12.5), 0.0, 1e-10);
        Assert.Equal("12.5 J", work.Output);

        // Compatible bounds: 0 s to 1 min of constant 2 m/s => 120 m
        var dist = Eval("integrate (t -> 2 m/s) (0 s) (1 min)", float64);
        Assert.Null(dist.Error);
        Assert.Equal("m", dist.Value!.Unit?.DisplayName);
        Assert.InRange(Math.Abs(RequireNumeric(dist) - 120.0), 0.0, 1e-10);

        // Zero-width interval still preserves unit: 0.0 J
        var zeroWork = Eval("integrate (x -> 100 N/m * x) (0 m) (0 m)", float64);
        Assert.Null(zeroWork.Error);
        Assert.Equal("J", zeroWork.Value!.Unit?.DisplayName);
        Assert.Equal(0.0, RequireNumeric(zeroWork));
    }

    [Fact]
    public void Integrate_RejectsIncompatibleBoundsAndInvalidInputs()
    {
        Assert.Equal(ErrorKind.UnitMismatch, Eval("integrate (x -> x) (0 m) (1 s)").Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("integrate (t -> t) (0 degC) (10 degC)").Error?.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("integrate sin 0").Error?.Kind);
        Assert.Equal(ErrorKind.Type, Eval("integrate 123 0 1").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("integrate (x -> 1 / x^2) (-1) 1").Error?.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Trapz_SampledVectorsAndUnits_ComputesTrapezoidalArea(bool float64)
    {
        // Non-uniform x: [0, 1, 3], y: [0, 2, 2] => 0.5*(0+2)*1 + 0.5*(2+2)*2 = 1 + 4 = 5
        Assert.InRange(Math.Abs(RequireNumeric(Eval("trapz [0, 1, 3] [0, 2, 2]", float64)) - 5.0), 0.0, 1e-12);

        // Velocity (m/s) integrated over time (s) -> distance (m)
        var dist = Eval("trapz ([0, 1, 2] s) ([0, 5, 10] m/s)", float64);
        Assert.Null(dist.Error);
        Assert.Equal("m", dist.Value!.Unit?.DisplayName);
        Assert.InRange(Math.Abs(RequireNumeric(dist) - 10.0), 0.0, 1e-12);

        // NaN propagation
        var nanRes = Eval("trapz [0, 1, 2] [1, NaN, 3]", float64);
        Assert.Null(nanRes.Error);
        Assert.IsType<NaNValue>(nanRes.Value);
    }

    [Fact]
    public void Trapz_SadPaths_RaiseExpectedErrors()
    {
        Assert.Equal(ErrorKind.DimensionMismatch, Eval("trapz [0, 1, 2] [1, 2]").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("trapz [0] [1]").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("trapz [] []").Error?.Kind);
        Assert.Equal(ErrorKind.Type, Eval("trapz 1 [1, 2]").Error?.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("trapz [0, 1]").Error?.Kind);
    }
}
