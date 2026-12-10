using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

/// <summary>
/// TDD tests for Phase 6 slices P6-003 (special functions: gamma, lgamma, erf, erfc, beta)
/// and P6-004 (bitwise &amp; programmer math: bitAnd, bitOr, bitXor, bitNot, shl, shr, popcount).
/// </summary>
public sealed class Phase6SpecialAndBitwiseTests
{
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
    // P6-003: gamma, lgamma, erf, erfc, beta
    // =========================================================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Gamma_PositiveIntegersHalfIntegersAndNegativeNonIntegers(bool useFloat64)
    {
        Assert.Equal("1", Eval("gamma 1", useFloat64: useFloat64).Output);
        Assert.Equal("1", Eval("gamma 2", useFloat64: useFloat64).Output);
        Assert.Equal("24", Eval("gamma 5", useFloat64: useFloat64).Output);
        Assert.Equal("120", Eval("gamma 6", useFloat64: useFloat64).Output);

        // gamma(0.5) = sqrt(pi)
        Assert.Equal(Math.Sqrt(Math.PI), AsDouble(Eval("gamma 0.5", useFloat64: useFloat64).Value!), 12);

        // gamma(1.5) = 0.5 * sqrt(pi)
        Assert.Equal(0.5 * Math.Sqrt(Math.PI), AsDouble(Eval("gamma 1.5", useFloat64: useFloat64).Value!), 12);

        // Reflection: gamma(-0.5) = -2 * sqrt(pi)
        Assert.Equal(-2d * Math.Sqrt(Math.PI), AsDouble(Eval("gamma (-0.5)", useFloat64: useFloat64).Value!), 11);

        // Domain errors at poles (0, -1, -2, ...)
        Assert.Equal(ErrorKind.Domain, Eval("gamma 0", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("gamma (-1)", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("gamma (-5)", useFloat64: useFloat64).Error?.Kind);

        // Unit rejected
        Assert.Equal(ErrorKind.UnitMismatch, Eval("gamma (5 m)", useFloat64: useFloat64).Error?.Kind);

        // NaN propagation
        Assert.IsType<NaNValue>(Eval("gamma NaN", useFloat64: useFloat64).Value);
    }

    [Fact]
    public void Gamma_OverflowInDecimal_SucceedsInFloat64()
    {
        Assert.Equal(ErrorKind.Overflow, Eval("gamma 35", useFloat64: false).Error?.Kind);
        var f64 = Eval("gamma 35", useFloat64: true);
        Assert.Null(f64.Error);
        // 34! ≈ 2.9523279903960414e38
        Assert.InRange(AsDouble(f64.Value!), 2.95232799e38, 2.95232800e38);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lgamma_SmallAndLargeValuesAndPoles(bool useFloat64)
    {
        Assert.Equal("0", Eval("lgamma 1", useFloat64: useFloat64).Output);
        Assert.Equal("0", Eval("lgamma 2", useFloat64: useFloat64).Output);
        Assert.Equal(Math.Log(24d), AsDouble(Eval("lgamma 5", useFloat64: useFloat64).Value!), 12);

        // Large x without overflowing gamma(x): ln(999!) ≈ 5905.220423209181
        var lg1000 = Eval("lgamma 1000", useFloat64: useFloat64);
        Assert.Null(lg1000.Error);
        Assert.Equal(5905.220423209181, AsDouble(lg1000.Value!), 8);

        // Negative non-integer: lgamma(-0.5) = ln(2 * sqrt(pi))
        Assert.Equal(Math.Log(2d * Math.Sqrt(Math.PI)), AsDouble(Eval("lgamma (-0.5)", useFloat64: useFloat64).Value!), 11);

        // Poles
        Assert.Equal(ErrorKind.Domain, Eval("lgamma 0", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("lgamma (-2)", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("lgamma (5 m)", useFloat64: useFloat64).Error?.Kind);
        Assert.IsType<NaNValue>(Eval("lgamma NaN", useFloat64: useFloat64).Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ErfAndErfc_AccuracySymmetryAndTail(bool useFloat64)
    {
        Assert.Equal("0", Eval("erf 0", useFloat64: useFloat64).Output);
        Assert.Equal("1", Eval("erfc 0", useFloat64: useFloat64).Output);

        // erf(1) ≈ 0.84270079294971486934
        Assert.Equal(0.8427007929497149, AsDouble(Eval("erf 1", useFloat64: useFloat64).Value!), 12);
        Assert.Equal(-0.8427007929497149, AsDouble(Eval("erf (-1)", useFloat64: useFloat64).Value!), 12);

        // erfc(1) ≈ 0.15729920705028513066
        Assert.Equal(0.15729920705028513, AsDouble(Eval("erfc 1", useFloat64: useFloat64).Value!), 12);
        // erfc(-1) = 2 - erfc(1)
        Assert.Equal(1.8427007929497149, AsDouble(Eval("erfc (-1)", useFloat64: useFloat64).Value!), 12);

        // Tail accuracy: erfc(4) ≈ 1.5417257900280019e-8 (no catastrophic cancellation!)
        Assert.Equal(1.5417257900280019e-8, AsDouble(Eval("erfc 4", useFloat64: useFloat64).Value!), 14);

        // Identity: erf(x) + erfc(x) = 1
        var sum = Eval("erf 2.3 + erfc 2.3", useFloat64: useFloat64);
        Assert.Equal(1d, AsDouble(sum.Value!), 12);

        Assert.Equal(ErrorKind.UnitMismatch, Eval("erf (1 m)", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("erfc (1 m)", useFloat64: useFloat64).Error?.Kind);
        Assert.IsType<NaNValue>(Eval("erf NaN", useFloat64: useFloat64).Value);
        Assert.IsType<NaNValue>(Eval("erfc NaN", useFloat64: useFloat64).Value);
    }

    [Fact]
    public void Erfc_DeepTailInFloat64_NoCancellation()
    {
        // erfc(10) ≈ 2.088487583762545e-45
        var r = Eval("erfc 10", useFloat64: true);
        Assert.Null(r.Error);
        var v = AsDouble(r.Value!);
        Assert.InRange(v, 2.08848758e-45, 2.08848759e-45);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Beta_IdentitiesLargeArgsAndDomainErrors(bool useFloat64)
    {
        // B(1, 1) = 1
        Assert.Equal("1", Eval("beta 1 1", useFloat64: useFloat64).Output);
        // B(2, 3) = 1/12
        Assert.Equal(1d / 12d, AsDouble(Eval("beta 2 3", useFloat64: useFloat64).Value!), 12);
        // Symmetry: B(3, 2) == B(2, 3)
        Assert.Equal(1d / 12d, AsDouble(Eval("beta 3 2", useFloat64: useFloat64).Value!), 12);
        // B(0.5, 0.5) = pi
        Assert.Equal(Math.PI, AsDouble(Eval("beta 0.5 0.5", useFloat64: useFloat64).Value!), 12);

        // Domain errors for non-positive integers
        Assert.Equal(ErrorKind.Domain, Eval("beta 0 2", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("beta 2 (-1)", useFloat64: useFloat64).Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("beta (2 m) 3", useFloat64: useFloat64).Error?.Kind);
        Assert.IsType<NaNValue>(Eval("beta NaN 2", useFloat64: useFloat64).Value);
    }

    // =========================================================================
    // P6-004: bitAnd, bitOr, bitXor, bitNot, shl, shr, popcount
    // =========================================================================

    [Fact]
    public void Bitwise_OperationsWithHexBinaryOctalAndBaseFormatting()
    {
        Assert.Equal("15", Eval("bitAnd 0xFF 0x0F").Output);
        Assert.Equal("255", Eval("bitOr 0xF0 0x0F").Output);
        Assert.Equal("240", Eval("bitXor 0xFF 0x0F").Output);
        Assert.Equal("-1", Eval("bitNot 0").Output);
        Assert.Equal("0", Eval("bitNot (-1)").Output);
        Assert.Equal("240", Eval("bitAnd (bitNot 0x0F) 0xFF").Output);
        Assert.Equal("16", Eval("shl 1 4").Output);
        Assert.Equal("4", Eval("shr 16 2").Output);
        Assert.Equal("-4", Eval("shr (-16) 2").Output);
        Assert.Equal("0", Eval("popcount 0").Output);
        Assert.Equal("3", Eval("popcount 0b10110").Output);
        Assert.Equal("8", Eval("popcount 0xFF").Output);

        var session = new Session();
        session.SetIntegerBase(16);
        Assert.Equal("0xf0", session.Evaluate("bitAnd 0xFF 0xF0").Output);
    }

    [Fact]
    public void Bitwise_SadPaths_RejectFloatsUnitsNegativeShiftsAndNegativePopcount()
    {
        // Fractional floats rejected
        Assert.Equal(ErrorKind.Domain, Eval("bitAnd 3.5 1").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("bitOr 1 2.5").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("bitXor 1.2 3").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("bitNot 1.5").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("shl 1 2.5").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("shr 8 1.5").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("popcount 3.5").Error?.Kind);

        // Units rejected
        Assert.Equal(ErrorKind.UnitMismatch, Eval("bitAnd (5 m) 3").Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("bitNot (5 m)").Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("shl (1 m) 2").Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("popcount (5 m)").Error?.Kind);

        // Shift count bounds
        Assert.Equal(ErrorKind.Domain, Eval("shl 1 (-1)").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("shr 1 (-1)").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("shl 1 64").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("shr 1 64").Error?.Kind);

        // Negative popcount
        Assert.Equal(ErrorKind.Domain, Eval("popcount (-1)").Error?.Kind);

        // Wrong type
        Assert.Equal(ErrorKind.Type, Eval("bitAnd true 1").Error?.Kind);
    }
}
