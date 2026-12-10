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
/// TDD tests for Phase 6 slices P6-001 (complex dissection &amp; polar forms)
/// and P6-002 (hyperbolic, log, rounding, and Euclidean modulo functions).
/// Covers default decimal mode, <c>--float64</c> mode, angle modes, complex/strict
/// promotion rules, unit preservation/rejection, NaN propagation, and error paths.
/// </summary>
public sealed class Phase6ComplexAndHyperbolicTests
{
    private static readonly SourceSpan Span = new(1, 1, 1);

    private sealed record EvalOutcome(string Output, CalcValue? Value, CalcError? Error);

    private static EvalOutcome Eval(
        string source,
        AngleMode angle = AngleMode.Radians,
        bool complex = true,
        bool strict = false,
        bool useFloat64 = false)
    {
        try
        {
            var units = new UnitRegistry();
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens, units).ParseProgram();
            var evaluator = new Evaluator(
                units, null, null, default, angle, complex, strict, unitsEnabled: true, useFloat64: useFloat64);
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

    private static (double Re, double Im) AsComplex(CalcValue value) => value switch
    {
        ComplexValue { Binary64Real: { } r, Binary64Imaginary: { } im } => (r, im),
        ComplexValue c => ((double)c.Real, (double)c.Imaginary),
        _ => throw new Xunit.Sdk.XunitException($"Expected ComplexValue, got {value.GetType().Name}"),
    };

    // =========================================================================
    // P6-001: re, im, conj, arg, polar
    // =========================================================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReImConj_ComplexAndRealValues_ReturnExpectedPartsWithUnits(bool useFloat64)
    {
        var r1 = Eval("re (3+4i)", useFloat64: useFloat64);
        Assert.Null(r1.Error);
        Assert.Equal("3", r1.Output);

        var r2 = Eval("im (3+4i)", useFloat64: useFloat64);
        Assert.Null(r2.Error);
        Assert.Equal("4", r2.Output);

        var r3 = Eval("conj (3+4i)", useFloat64: useFloat64);
        Assert.Null(r3.Error);
        Assert.Equal("3-4i", r3.Output);

        var r4 = Eval("re ((3+4i) Ohm)", useFloat64: useFloat64);
        Assert.Null(r4.Error);
        Assert.Equal("3 Ohm", r4.Output);

        var r5 = Eval("im ((3+4i) Ohm)", useFloat64: useFloat64);
        Assert.Null(r5.Error);
        Assert.Equal("4 Ohm", r5.Output);

        var r6 = Eval("conj ((3+4i) Ohm)", useFloat64: useFloat64);
        Assert.Null(r6.Error);
        Assert.Equal("(3-4i) Ohm", r6.Output);

        var r7 = Eval("re (5 m)", useFloat64: useFloat64);
        Assert.Null(r7.Error);
        Assert.Equal("5 m", r7.Output);

        var r8 = Eval("im (5 m)", useFloat64: useFloat64);
        Assert.Null(r8.Error);
        Assert.Equal("0 m", r8.Output);

        var r9 = Eval("conj (5 m)", useFloat64: useFloat64);
        Assert.Null(r9.Error);
        Assert.Equal("5 m", r9.Output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReImConjArg_NaN_PropagatesNaN(bool useFloat64)
    {
        foreach (var fn in new[] { "re", "im", "conj", "arg" })
        {
            var r = Eval($"{fn} NaN", useFloat64: useFloat64);
            Assert.Null(r.Error);
            Assert.IsType<NaNValue>(r.Value);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Arg_RespectsAngleModeAndRealComplexInputs(bool useFloat64)
    {
        var rPos = Eval("arg 5", useFloat64: useFloat64);
        Assert.Null(rPos.Error);
        Assert.Equal(0d, AsDouble(rPos.Value!), 12);

        var rZero = Eval("arg 0", useFloat64: useFloat64);
        Assert.Null(rZero.Error);
        Assert.Equal(0d, AsDouble(rZero.Value!), 12);

        var rNegRad = Eval("arg (-5)", AngleMode.Radians, useFloat64: useFloat64);
        Assert.Null(rNegRad.Error);
        Assert.Equal(Math.PI, AsDouble(rNegRad.Value!), 12);

        var rNegDeg = Eval("arg (-5)", AngleMode.Degrees, useFloat64: useFloat64);
        Assert.Null(rNegDeg.Error);
        Assert.Equal("180", rNegDeg.Output);

        var rNegGrad = Eval("arg (-5)", AngleMode.Gradians, useFloat64: useFloat64);
        Assert.Null(rNegGrad.Error);
        Assert.Equal("200", rNegGrad.Output);

        var rImagDeg = Eval("arg (0+1i)", AngleMode.Degrees, useFloat64: useFloat64);
        Assert.Null(rImagDeg.Error);
        Assert.Equal("90", rImagDeg.Output);

        var rUnit = Eval("arg ((1+1i) Ohm)", AngleMode.Degrees, useFloat64: useFloat64);
        Assert.Null(rUnit.Error);
        Assert.Equal("45", rUnit.Output);
        Assert.Null(rUnit.Value!.Unit);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Polar_ConstructsComplex_RespectsAngleModeAndUnits(bool useFloat64)
    {
        var r1 = Eval("polar (5 Ohm) (90 deg)", useFloat64: useFloat64);
        Assert.Null(r1.Error);
        var (re1, im1) = AsComplex(r1.Value!);
        Assert.Equal(0d, re1, 12);
        Assert.Equal(5d, im1, 12);
        Assert.Equal("Ohm", r1.Value!.Unit?.DisplayName);

        var r2 = Eval("polar 5 90", AngleMode.Degrees, useFloat64: useFloat64);
        Assert.Null(r2.Error);
        var (re2, im2) = AsComplex(r2.Value!);
        Assert.Equal(0d, re2, 12);
        Assert.Equal(5d, im2, 12);

        var r3 = Eval("polar 2 (pi / 3)", AngleMode.Radians, useFloat64: useFloat64);
        Assert.Null(r3.Error);
        var (re3, im3) = AsComplex(r3.Value!);
        Assert.Equal(1d, re3, 12);
        Assert.Equal(Math.Sqrt(3d), im3, 12);

        var rSmall = Eval("polar 1e-12 0", AngleMode.Radians, useFloat64: useFloat64);
        Assert.Null(rSmall.Error);
        var (reS, imS) = AsComplex(rSmall.Value!);
        Assert.True(Math.Abs(reS - 1e-12) < 1e-24, $"Expected 1e-12, got {reS}");
        Assert.Equal(0d, imS, 15);

        var rNaN = Eval("polar NaN 1", useFloat64: useFloat64);
        Assert.Null(rNaN.Error);
        Assert.IsType<NaNValue>(rNaN.Value);
    }

    [Fact]
    public void Polar_ComplexOrBadUnitArgs_RaisesModeledError()
    {
        var e1 = Eval("polar (1+2i) 0");
        Assert.NotNull(e1.Error);
        Assert.Equal(ErrorKind.Type, e1.Error.Kind);

        var e2 = Eval("polar 5 (1+2i)");
        Assert.NotNull(e2.Error);
        Assert.Equal(ErrorKind.Type, e2.Error.Kind);

        var e3 = Eval("polar 5 (1 m)");
        Assert.NotNull(e3.Error);
        Assert.Equal(ErrorKind.UnitMismatch, e3.Error.Kind);
    }

    // =========================================================================
    // P6-002: Hyperbolic, log2/logb, trunc/fract/mod
    // =========================================================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hyperbolic_RealValues_MatchMathDefinitions(bool useFloat64)
    {
        Assert.Equal(0d, AsDouble(Eval("sinh 0", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(1d, AsDouble(Eval("cosh 0", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(0d, AsDouble(Eval("tanh 0", useFloat64: useFloat64).Value!), 12);

        Assert.Equal(Math.Sinh(1.5), AsDouble(Eval("sinh 1.5", useFloat64: useFloat64).Value!), 11);
        Assert.Equal(Math.Cosh(1.5), AsDouble(Eval("cosh 1.5", useFloat64: useFloat64).Value!), 11);
        Assert.Equal(Math.Tanh(1.5), AsDouble(Eval("tanh 1.5", useFloat64: useFloat64).Value!), 11);

        Assert.Equal(Math.Asinh(2.5), AsDouble(Eval("asinh 2.5", useFloat64: useFloat64).Value!), 11);
        Assert.Equal(Math.Asinh(-2.5), AsDouble(Eval("asinh (-2.5)", useFloat64: useFloat64).Value!), 11);
        Assert.Equal(Math.Acosh(2.5), AsDouble(Eval("acosh 2.5", useFloat64: useFloat64).Value!), 11);
        Assert.Equal(0d, AsDouble(Eval("acosh 1", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(Math.Atanh(0.5), AsDouble(Eval("atanh 0.5", useFloat64: useFloat64).Value!), 11);
        Assert.Equal(0d, AsDouble(Eval("atanh 0", useFloat64: useFloat64).Value!), 12);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hyperbolic_ComplexAndDomainPromotion_MatchPolicy(bool useFloat64)
    {
        // sinh(i * pi / 2) = i
        var s = Eval("sinh (0+1i * pi / 2)", useFloat64: useFloat64);
        Assert.Null(s.Error);
        var (sRe, sIm) = AsComplex(s.Value!);
        Assert.Equal(0d, sRe, 10);
        Assert.Equal(1d, sIm, 10);

        // cosh(i * pi) = -1
        var c = Eval("cosh (0+1i * pi)", useFloat64: useFloat64);
        Assert.Null(c.Error);
        var (cRe, cIm) = AsComplex(c.Value!);
        Assert.Equal(-1d, cRe, 10);
        Assert.Equal(0d, cIm, 10);

        // tanh(1+2i)
        var t = Eval("tanh (1+2i)", useFloat64: useFloat64);
        Assert.Null(t.Error);
        var expectedTanh = System.Numerics.Complex.Tanh(new System.Numerics.Complex(1, 2));
        var (tRe, tIm) = AsComplex(t.Value!);
        Assert.Equal(expectedTanh.Real, tRe, 10);
        Assert.Equal(expectedTanh.Imaginary, tIm, 10);

        // acosh(0) promotes to i*pi/2 in complex mode
        var ac = Eval("acosh 0", complex: true, strict: false, useFloat64: useFloat64);
        Assert.Null(ac.Error);
        var (acRe, acIm) = AsComplex(ac.Value!);
        Assert.Equal(0d, acRe, 10);
        Assert.Equal(Math.PI / 2d, acIm, 10);

        // acosh(0) raises Domain when --complex off or --strict
        Assert.Equal(ErrorKind.Domain, Eval("acosh 0", complex: false, useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("acosh 0", strict: true, useFloat64: useFloat64).Error?.Kind);

        // atanh(2) promotes to complex in complex mode
        var at = Eval("atanh 2", complex: true, strict: false, useFloat64: useFloat64);
        Assert.Null(at.Error);
        var (atRe, atIm) = AsComplex(at.Value!);
        Assert.Equal(0.5 * Math.Log(3d), atRe, 10);
        Assert.Equal(-Math.PI / 2d, atIm, 10);

        // atanh(2) raises Domain when --complex off or --strict
        Assert.Equal(ErrorKind.Domain, Eval("atanh 2", complex: false, useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("atanh 2", strict: true, useFloat64: useFloat64).Error?.Kind);

        // Poles at +/- 1 are always Domain errors
        Assert.Equal(ErrorKind.Domain, Eval("atanh 1", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("atanh (-1)", useFloat64: useFloat64).Error?.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Log2AndLogb_RealComplexAndDomainErrors(bool useFloat64)
    {
        Assert.Equal("3", Eval("log2 8", useFloat64: useFloat64).Output);
        Assert.Equal("0", Eval("log2 1", useFloat64: useFloat64).Output);
        Assert.Equal("3", Eval("logb 2 8", useFloat64: useFloat64).Output);
        Assert.Equal("2", Eval("logb 5 25", useFloat64: useFloat64).Output);
        Assert.Equal(Math.Log(10, 3), AsDouble(Eval("logb 3 10", useFloat64: useFloat64).Value!), 11);

        // Negative x promotes to complex in complex mode
        var negLog2 = Eval("log2 (-1)", complex: true, strict: false, useFloat64: useFloat64);
        Assert.Null(negLog2.Error);
        var (l2Re, l2Im) = AsComplex(negLog2.Value!);
        Assert.Equal(0d, l2Re, 10);
        Assert.Equal(Math.PI / Math.Log(2d), l2Im, 10);

        // Domain errors when complex off / strict, or at 0 / invalid base
        Assert.Equal(ErrorKind.Domain, Eval("log2 (-1)", complex: false, useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("log2 (-1)", strict: true, useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("log2 0", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("logb 1 10", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("logb 0 10", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("logb (-2) 8", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("logb 2 0", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("logb 2 (-8)", complex: false, useFloat64: useFloat64).Error?.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TruncFractMod_BehaviorUnitsAndErrors(bool useFloat64)
    {
        Assert.Equal("3", Eval("trunc 3.7", useFloat64: useFloat64).Output);
        Assert.Equal("-3", Eval("trunc (-3.7)", useFloat64: useFloat64).Output);
        Assert.Equal("5", Eval("trunc 5", useFloat64: useFloat64).Output);
        Assert.Equal("3 m", Eval("trunc (3.7 m)", useFloat64: useFloat64).Output);

        Assert.Equal(0.7, AsDouble(Eval("fract 3.7", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(-0.7, AsDouble(Eval("fract (-3.7)", useFloat64: useFloat64).Value!), 12);
        Assert.Equal("0", Eval("fract 5", useFloat64: useFloat64).Output);
        var fractUnit = Eval("fract (3.7 m)", useFloat64: useFloat64);
        Assert.Null(fractUnit.Error);
        Assert.Equal("m", fractUnit.Value!.Unit?.DisplayName);
        Assert.Equal(0.7, AsDouble(fractUnit.Value!), 12);

        Assert.Equal("4", Eval("mod (-1) 5", useFloat64: useFloat64).Output);
        Assert.Equal("2", Eval("mod (-7) 3", useFloat64: useFloat64).Output);
        Assert.Equal("1", Eval("mod 7 3", useFloat64: useFloat64).Output);
        Assert.Equal("1", Eval("mod 7 (-3)", useFloat64: useFloat64).Output);
        Assert.Equal("2", Eval("mod (-7) (-3)", useFloat64: useFloat64).Output);
        Assert.Equal("2 m", Eval("mod (-1 m) (300 cm)", useFloat64: useFloat64).Output);

        Assert.Equal(ErrorKind.DivisionByZero, Eval("mod 5 0", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("mod (5 m) (2 s)", useFloat64: useFloat64).Error?.Kind);
    }

    [Fact]
    public void Float64_Binary64Payload_UsedForHyperbolicAndRounding()
    {
        var large = new ScalarValue(0m, IsFloat: true, Binary64Value: 1e200);
        var res = BuiltinFunctions.Apply(
            "trunc", ImmutableArray.Create<CalcValue>(large), Span, useFloat64: true);
        var scalar = Assert.IsType<ScalarValue>(res);
        Assert.Equal(1e200, scalar.Binary64Value);
    }
}
