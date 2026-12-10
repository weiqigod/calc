using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

/// <summary>
/// Phase 11 (P11-002): Automatic Gaussian uncertainty propagation (<c>+-</c> / <c>±</c>,
/// <c>pm</c>, <c>nominal</c>, <c>uncertainty</c>, <c>relErr</c>). Covers lexing/parsing
/// precedence, arithmetic quadrature, nonlinear built-in propagation, physical units,
/// temperature conversions, JSON formatting, float64 parity, and sad paths.
/// </summary>
public sealed class Phase11UncertaintyTests
{
    private static Session CreateSession(
        AngleMode angle = AngleMode.Radians,
        bool useFloat64 = false,
        int precision = ValueFormatter.DefaultPrecision)
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with
        {
            AngleMode = angle,
            UseFloat64 = useFloat64,
            Precision = precision,
        });
        return session;
    }

    private static CalcValue EvalValue(
        string source,
        AngleMode angle = AngleMode.Radians,
        bool useFloat64 = false)
    {
        var units = new UnitRegistry();
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens, units).ParseProgram();
        var values = new Evaluator(units)
            .WithAngleMode(angle)
            .WithFloat64(useFloat64)
            .EvaluateProgram(program);
        Assert.NotEmpty(values);
        return values[^1];
    }

    private static string EvalOutput(
        string source,
        AngleMode angle = AngleMode.Radians,
        bool useFloat64 = false,
        int precision = ValueFormatter.DefaultPrecision)
    {
        var result = CreateSession(angle, useFloat64, precision).Evaluate(source);
        Assert.True(
            result.Error is null,
            $"'{source}' raised {result.Error?.Kind}: {result.Error?.Message}");
        return result.Output!;
    }

    private static CalcError EvalError(
        string source,
        AngleMode angle = AngleMode.Radians,
        bool useFloat64 = false)
    {
        var result = CreateSession(angle, useFloat64).Evaluate(source);
        Assert.True(
            result.Error is not null,
            $"'{source}' expected an error but succeeded with '{result.Output}'");
        return result.Error!;
    }

    // ── Lexing & Parsing ─────────────────────────────────────────────────────

    [Fact]
    public void Lexer_PlusMinusAndUnicodeSymbol_DistinguishedFromPlusSpaceMinus()
    {
        var t1 = new Lexer("10 +- 0.1").Tokenize();
        Assert.Equal(TokenKind.PlusMinus, t1[1].Kind);

        var t2 = new Lexer("10+-0.1").Tokenize();
        Assert.Equal(TokenKind.Integer, t2[0].Kind);
        Assert.Equal(TokenKind.PlusMinus, t2[1].Kind);
        Assert.Equal(TokenKind.Float, t2[2].Kind);

        var t3 = new Lexer("10 ± 0.1").Tokenize();
        Assert.Equal(TokenKind.PlusMinus, t3[1].Kind);

        // Space between '+' and '-' keeps binary addition + unary minus!
        var t4 = new Lexer("10 + -0.1").Tokenize();
        Assert.Equal(TokenKind.Plus, t4[1].Kind);
        Assert.Equal(TokenKind.Minus, t4[2].Kind);
        Assert.Equal("9.9", EvalOutput("10 + -0.1"));
    }

    [Fact]
    public void InputCompleteness_TrailingPlusMinus_ContinuesExpression()
    {
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("10 +-"));
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("10 ±"));
    }

    [Fact]
    public void Precedence_UnaryNegationAndDivisionAndUnitShorthand()
    {
        // -10 +- 0.1 -> (-10) ± 0.1
        Assert.Equal("-10 ± 0.1", EvalOutput("-10 +- 0.1"));
        Assert.Equal("-10 ± 0.1 m", EvalOutput("-10 +- 0.1 m"));

        // 10 +- 0.1 / 2 +- 0.05 -> (10 ± 0.1) / (2 ± 0.05)
        Assert.Equal("5 ± 0.1346", EvalOutput("10 +- 0.1 / 2 +- 0.05", precision: 4));

        // 10 +- 0.1 m -> (10 ± 0.1) m
        Assert.Equal("10 ± 0.1 m", EvalOutput("10 +- 0.1 m"));

        // 10 m +- 5 cm -> 10 ± 0.05 m
        Assert.Equal("10 ± 0.05 m", EvalOutput("10 m +- 5 cm"));

        // Unicode ± operator
        Assert.Equal("10 ± 0.1", EvalOutput("10 ± 0.1"));
    }

    // ── Core Gaussian Quadrature Propagation ─────────────────────────────────

    [Fact]
    public void Propagation_VelocityWithUnitsAndConversion()
    {
        // (10 +- 0.1) m / (2 +- 0.05) s -> 5 ± sqrt(0.05^2 + 0.125^2) = 5 ± 0.134629120178... m/s
        var u = Assert.IsType<UncertainValue>(EvalValue("(10 +- 0.1) m / (2 +- 0.05) s"));
        Assert.Equal(5m, u.Value);
        Assert.Equal("m/s", u.Unit?.DisplayName);
        Assert.True(Math.Abs((double)u.Error - Math.Sqrt(0.05 * 0.05 + 0.125 * 0.125)) < 1e-15);
        Assert.Equal("5 ± 0.1346 m/s", EvalOutput("(10 +- 0.1) m / (2 +- 0.05) s", precision: 4));

        // Unit conversion => km/h (scale factor 3.6)
        var kmh = Assert.IsType<UncertainValue>(EvalValue("((10 +- 0.1) m / (2 +- 0.05) s) => km/h"));
        Assert.Equal(18d, (double)kmh.Value, 12);
        Assert.Equal("km/h", kmh.Unit?.DisplayName);
        Assert.True(Math.Abs((double)kmh.Error - 3.6 * Math.Sqrt(0.05 * 0.05 + 0.125 * 0.125)) < 1e-14);
        Assert.Equal("18 ± 0.4847 km/h", EvalOutput("((10 +- 0.1) m / (2 +- 0.05) s) => km/h", precision: 4));
    }

    [Fact]
    public void Propagation_AddSubMulPow_QuadratureRules()
    {
        // Add: (3 +- 0.3) + (4 +- 0.4) -> 7 ± 0.5
        Assert.Equal("7 ± 0.5", EvalOutput("(3 +- 0.3) + (4 +- 0.4)"));

        // Sub: (10 +- 0.3) - (4 +- 0.4) -> 6 ± 0.5
        Assert.Equal("6 ± 0.5", EvalOutput("(10 +- 0.3) - (4 +- 0.4)"));

        // Compatible unit addition: (1 +- 0.03) m + (200 +- 4) cm -> 3 ± 0.05 m
        Assert.Equal("3 ± 0.05 m", EvalOutput("(1 +- 0.03) m + (200 +- 4) cm"));

        // Mul: (3 +- 0.1) * (4 +- 0.2) -> 12 ± sqrt(0.4^2 + 0.6^2) = 12 ± sqrt(0.52)
        var mul = Assert.IsType<UncertainValue>(EvalValue("(3 +- 0.1) * (4 +- 0.2)"));
        Assert.Equal(12m, mul.Value);
        Assert.True(Math.Abs((double)mul.Error - Math.Sqrt(0.52)) < 1e-15);

        // Pow with constant exponent: (10 +- 0.1)^2 -> 100 ± 2
        Assert.Equal("100 ± 2", EvalOutput("(10 +- 0.1)^2"));

        // Negative base integer power: (-3 +- 0.1)^3 -> -27 ± 2.7
        Assert.Equal("-27 ± 2.7", EvalOutput("(-3 +- 0.1)^3"));

        // Negation keeps error non-negative: -(10 +- 0.1 m) -> -10 ± 0.1 m
        Assert.Equal("-10 ± 0.1 m", EvalOutput("-(10 +- 0.1 m)"));
    }

    [Fact]
    public void Propagation_NonlinearBuiltins_SinSqrtExpLn()
    {
        // sqrt(9 +- 0.6 m^2) -> 3 ± 0.6 / (2 * 3) = 3 ± 0.1 m
        Assert.Equal("3 ± 0.1 m", EvalOutput("sqrt ((9 +- 0.6) m^2)"));

        // sin(0 +- 0.01) -> 0 ± 0.01
        Assert.Equal("0 ± 0.01", EvalOutput("sin (0 +- 0.01)"));

        // sin(1 +- 0.01) -> sin(1) ± |cos(1)| * 0.01
        var s = Assert.IsType<UncertainValue>(EvalValue("sin (1 +- 0.01)"));
        Assert.Equal(Math.Sin(1d), (double)s.Value, 12);
        Assert.Equal(Math.Abs(Math.Cos(1d)) * 0.01, (double)s.Error, 12);

        // exp(0 +- 0.05) -> 1 ± 0.05
        Assert.Equal("1 ± 0.05", EvalOutput("exp (0 +- 0.05)"));

        // ln(2 +- 0.02) -> ln(2) ± 0.01
        var l = Assert.IsType<UncertainValue>(EvalValue("ln (2 +- 0.02)"));
        Assert.Equal(Math.Log(2d), (double)l.Value, 12);
        Assert.Equal(0.01, (double)l.Error, 12);
    }

    // ── Temperature Conversions (CRITICAL: never add offset to error!) ───────

    [Fact]
    public void TemperatureConversion_NeverAddsOffsetToError()
    {
        // toK((20 +- 0.5) degC) -> 293.15 ± 0.5 K
        Assert.Equal("293.15 ± 0.5 K", EvalOutput("toK ((20 +- 0.5) degC)"));

        // toFahrenheit((20 +- 0.5) degC) -> 68 ± 0.9 degF
        Assert.Equal("68 ± 0.9 degF", EvalOutput("toFahrenheit ((20 +- 0.5) degC)"));

        // toCelsius((300 +- 0.5) K) -> 26.85 ± 0.5 degC
        Assert.Equal("26.85 ± 0.5 degC", EvalOutput("toCelsius ((300 +- 0.5) K)"));

        // deltaC => deltaF via =>
        Assert.Equal("18 ± 0.9 deltaF", EvalOutput("(10 +- 0.5) deltaC => deltaF"));

        // Cross-scale temperature subtraction: (20 +- 0.5) degC - (68 +- 0.9) degF -> 0 ± sqrt(0.5) deltaC
        var diff = Assert.IsType<UncertainValue>(EvalValue("(20 +- 0.5) degC - (68 +- 0.9) degF"));
        Assert.Equal(0m, diff.Value);
        Assert.Equal("deltaC", diff.Unit?.DisplayName);
        Assert.True(Math.Abs((double)diff.Error - Math.Sqrt(0.5)) < 1e-12);
    }

    // ── Built-ins: pm, nominal, uncertainty, relErr ──────────────────────────

    [Fact]
    public void UncertaintyBuiltins_PmNominalUncertaintyRelErr()
    {
        Assert.Equal("10 ± 0.1 m", EvalOutput("pm 10 (0.1 m)"));
        Assert.Equal("10 m", EvalOutput("nominal (10 +- 0.1 m)"));
        Assert.Equal("0.1 m", EvalOutput("uncertainty (10 +- 0.1 m)"));
        Assert.Equal("0.01", EvalOutput("relErr (10 +- 0.1 m)"));

        // Plain scalars work too
        Assert.Equal("5 m", EvalOutput("nominal (5 m)"));
        Assert.Equal("0 m", EvalOutput("uncertainty (5 m)"));
        Assert.Equal("0", EvalOutput("relErr (5 m)"));
    }

    // ── Equality, Ordering, TypeName, Float64 & JSON ─────────────────────────

    [Fact]
    public void Comparisons_TypeName_Float64_AndJsonFormatting()
    {
        Assert.Equal("true", EvalOutput("(10 +- 0.1) m == (1000 +- 10) cm"));
        Assert.Equal("false", EvalOutput("(10 +- 0.1) == (10 +- 0.2)"));
        Assert.Equal("true", EvalOutput("(10 +- 0.1) > (9 +- 0.5)"));
        Assert.Equal("uncertain", TypeName.Of(EvalValue("10 +- 0.1")));

        // Float64 parity
        var f64 = Assert.IsType<UncertainValue>(
            EvalValue("(10 +- 0.1) m / (2 +- 0.05) s", useFloat64: true));
        Assert.NotNull(f64.Binary64Value);
        Assert.NotNull(f64.Binary64Error);
        Assert.Equal(5d, f64.Binary64Value!.Value, 12);
        Assert.Equal(Math.Sqrt(0.05 * 0.05 + 0.125 * 0.125), f64.Binary64Error!.Value, 12);

        // JSON serialization
        var u = EvalValue("(10 +- 0.1) m");
        Assert.Equal("{\"value\":10,\"error\":0.1}", JsonValueFormatter.FormatValue(u));
        Assert.Equal("m", JsonValueFormatter.UnitOf(u));
    }

    // ── Sad paths ────────────────────────────────────────────────────────────

    [Fact]
    public void Uncertainty_SadPaths_RaiseModeledErrors()
    {
        Assert.Equal(ErrorKind.Domain, EvalError("10 +- (-0.1)").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("pm 10 (-1)").Kind);
        Assert.Equal(ErrorKind.UnitMismatch, EvalError("10 m +- 0.1 s").Kind);
        Assert.Equal(ErrorKind.UnitMismatch, EvalError("10 m +- 0.1").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("(10 +- 0.1) +- 0.2").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("(3+4i) +- 0.1").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("true +- 0.1").Kind);
        Assert.Equal(ErrorKind.DivisionByZero, EvalError("(10 +- 0.1) / (0 +- 0.1)").Kind);
        Assert.Equal(ErrorKind.DivisionByZero, EvalError("relErr (0 +- 0.1)").Kind);
        Assert.Equal(ErrorKind.UnitMismatch, EvalError("(20 +- 0.5) degC => K").Kind);
    }
}
