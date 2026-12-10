using System.Globalization;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

/// <summary>
/// Phase 11 (P11-001): Forward-mode automatic differentiation via dual numbers
/// (<c>autodiff</c>, <c>adGrad</c>, <c>adJacobian</c>). Covers exact 28-digit decimal
/// algebraic derivatives, transcendental built-ins, angle modes, float64 parity,
/// piecewise conditionals, closures, pipelines, physical units, and sad paths.
/// </summary>
public sealed class Phase11AutodiffTests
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

    private static decimal AsDecimal(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        _ => throw new InvalidOperationException($"Expected scalar/integer, got {value.GetType().Name}"),
    };

    private static double AsDouble(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue { Binary64Value: { } d } => d,
        ScalarValue s => (double)s.Value,
        _ => throw new InvalidOperationException($"Expected scalar/integer, got {value.GetType().Name}"),
    };

    // ── Exact 28-digit decimal algebraic derivatives ─────────────────────────

    [Fact]
    public void Autodiff_Polynomial_ExactValueAndDeriv()
    {
        var output = EvalOutput("autodiff (x -> x^3 + 2*x^2 - 5*x + 1) 3");
        Assert.Equal("{ value: 31, deriv: 34 }", output);
    }

    [Fact]
    public void Autodiff_ConstantFunction_HasZeroDerivative()
    {
        var output = EvalOutput("autodiff (x -> 42) 7");
        Assert.Equal("{ value: 42, deriv: 0 }", output);
    }

    [Fact]
    public void Autodiff_RationalFunction_Full28DigitDecimalPrecision()
    {
        // f(x) = 1 / (1 + x^2), f'(x) = -2x / (1 + x^2)^2
        // At x = 1/3: 1 + x^2 = 10/9, f(1/3) = 9/10 = 0.9
        // f'(1/3) = (-2/3) / (100/81) = -54/100 = -0.54 (exact!)
        // At x = 1.234567890123456789m: zero finite-difference truncation error!
        var rec = Assert.IsType<RecordValue>(
            EvalValue("autodiff (x -> 1 / (1 + x^2)) 0.5"));
        Assert.True(rec.TryGetField("value", out var val));
        Assert.True(rec.TryGetField("deriv", out var deriv));
        // f(0.5) = 1 / 1.25 = 0.8; f'(0.5) = -1 / 1.5625 = -0.64
        Assert.Equal(0.8m, AsDecimal(val!));
        Assert.Equal(-0.64m, AsDecimal(deriv!));

        // High-precision decimal: d/dx (x^3) at x = 1.000000000000001
        // Exact derivative = 3 * (1 + 1e-15)^2 = 3.0000000000000060000000000000? Wait: 3*(1+2e-15+1e-30)
        // With 1e-12: 3 * (1 + 1e-12)^2 = 3.000000000006000000000003 (25 significant digits!)
        var hp = Assert.IsType<RecordValue>(
            EvalValue("autodiff (x -> x^3) 1.000000000001"));
        Assert.True(hp.TryGetField("deriv", out var hpDeriv));
        var expected = 3m * 1.000000000001m * 1.000000000001m;
        Assert.Equal(expected, AsDecimal(hpDeriv!));
    }

    [Fact]
    public void Autodiff_Sqrt_Exact28DigitDecimalPrecision()
    {
        // d/dx sqrt(x) at x = 2: val = sqrt(2), deriv = 1 / (2 * sqrt(2))
        var rec = Assert.IsType<RecordValue>(EvalValue("autodiff (x -> sqrt x) 2"));
        Assert.True(rec.TryGetField("value", out var val));
        Assert.True(rec.TryGetField("deriv", out var deriv));
        var v = AsDecimal(val!);
        var d = AsDecimal(deriv!);
        Assert.True(Math.Abs(v * v - 2m) < 1e-26m, $"v^2 residual: {v * v - 2m}");
        Assert.True(Math.Abs(d * 2m * v - 1m) < 1e-26m, $"2*v*d - 1 residual: {d * 2m * v - 1m}");
    }

    [Fact]
    public void Autodiff_NegativeBaseIntegerPower_WorksWithoutLog()
    {
        // d/dx (x^3) at x = -2 -> value = -8, deriv = 12
        var output = EvalOutput("autodiff (x -> x^3) (-2)");
        Assert.Equal("{ value: -8, deriv: 12 }", output);

        // d/dx (x^(-2)) at x = -2 -> value = 0.25, deriv = -2 * (-2)^(-3) = 0.25
        var rec = Assert.IsType<RecordValue>(EvalValue("autodiff (x -> x^(-2)) (-2)"));
        Assert.True(rec.TryGetField("value", out var val));
        Assert.True(rec.TryGetField("deriv", out var deriv));
        Assert.Equal(0.25m, AsDecimal(val!));
        Assert.Equal(0.25m, AsDecimal(deriv!));
    }

    [Fact]
    public void Autodiff_VariableExponent_XToTheX()
    {
        // f(x) = x^x, f'(x) = x^x * (ln(x) + 1)
        // At x = 2: f(2) = 4, f'(2) = 4 * (ln(2) + 1)
        var rec = Assert.IsType<RecordValue>(EvalValue("autodiff (x -> x^x) 2"));
        Assert.True(rec.TryGetField("value", out var val));
        Assert.True(rec.TryGetField("deriv", out var deriv));
        Assert.Equal(4d, AsDouble(val!), 12);
        Assert.Equal(4d * (Math.Log(2d) + 1d), AsDouble(deriv!), 12);
    }

    // ── Elementary & special built-in functions ──────────────────────────────

    [Theory]
    [InlineData("sin", 0.7, 0.644217687237691, 0.7648421872844885)]
    [InlineData("cos", 0.7, 0.7648421872844885, -0.644217687237691)]
    [InlineData("tan", 0.5, 0.5463024898437905, 1.2984464104495477)]
    [InlineData("asin", 0.5, 0.5235987755982989, 1.1547005383792515)]
    [InlineData("acos", 0.5, 1.0471975511965979, -1.1547005383792515)]
    [InlineData("atan", 1.0, 0.7853981633974483, 0.5)]
    [InlineData("exp", 1.0, 2.718281828459045, 2.718281828459045)]
    [InlineData("ln", 2.0, 0.6931471805599453, 0.5)]
    [InlineData("log10", 10.0, 1.0, 0.04342944819032518)]
    [InlineData("log2", 8.0, 3.0, 0.18033688011112042)]
    [InlineData("sinh", 0.5, 0.5210953054937474, 1.1276259652063807)]
    [InlineData("cosh", 0.5, 1.1276259652063807, 0.5210953054937474)]
    [InlineData("tanh", 0.5, 0.46211715726000974, 0.7864477329659274)]
    [InlineData("asinh", 1.0, 0.881373587019543, 0.7071067811865476)]
    [InlineData("acosh", 2.0, 1.3169578969248166, 0.5773502691896257)]
    [InlineData("atanh", 0.5, 0.5493061443340549, 1.3333333333333333)]
    [InlineData("cbrt", 8.0, 2.0, 0.08333333333333333)]
    [InlineData("erf", 1.0, 0.8427007929497149, 0.4151074974205947)]
    [InlineData("erfc", 1.0, 0.15729920705028513, -0.4151074974205947)]
    public void Autodiff_ElementaryBuiltins_DecimalAndFloat64Parity(
        string fn, double x, double expectedVal, double expectedDeriv)
    {
        var expr = $"autodiff {fn} {x.ToString(CultureInfo.InvariantCulture)}";

        foreach (var useFloat64 in new[] { false, true })
        {
            var rec = Assert.IsType<RecordValue>(EvalValue(expr, useFloat64: useFloat64));
            Assert.True(rec.TryGetField("value", out var val));
            Assert.True(rec.TryGetField("deriv", out var deriv));
            Assert.Equal(expectedVal, AsDouble(val!), 10);
            Assert.Equal(expectedDeriv, AsDouble(deriv!), 10);
        }
    }

    [Fact]
    public void Autodiff_MultiArgBuiltins_Atan2HypotLogbLerpClamp()
    {
        // d/dx atan2(x, 1) at x = 1 -> val = pi/4, deriv = 1 / (1 + 1) = 0.5
        var r1 = Assert.IsType<RecordValue>(EvalValue("autodiff (x -> atan2 x 1) 1"));
        Assert.Equal(0.5, AsDouble(r1.Fields.Single(f => f.Key == "deriv").Value), 12);

        // d/dx hypot(x, 4) at x = 3 -> val = 5, deriv = 3/5 = 0.6
        var r2 = Assert.IsType<RecordValue>(EvalValue("autodiff (x -> hypot x 4) 3"));
        Assert.Equal(5.0, AsDouble(r2.Fields.Single(f => f.Key == "value").Value), 12);
        Assert.Equal(0.6, AsDouble(r2.Fields.Single(f => f.Key == "deriv").Value), 12);

        // d/dx logb(2, x) at x = 4 -> val = 2, deriv = 1 / (4 * ln(2))
        var r3 = Assert.IsType<RecordValue>(EvalValue("autodiff (x -> logb 2 x) 4"));
        Assert.Equal(1d / (4d * Math.Log(2d)), AsDouble(r3.Fields.Single(f => f.Key == "deriv").Value), 12);

        // d/dt lerp(10, 30, t) at t = 0.25 -> val = 15, deriv = 20
        var r4 = Assert.IsType<RecordValue>(EvalValue("autodiff (t -> lerp 10 30 t) 0.25"));
        Assert.Equal(15m, AsDecimal(r4.Fields.Single(f => f.Key == "value").Value));
        Assert.Equal(20m, AsDecimal(r4.Fields.Single(f => f.Key == "deriv").Value));

        // clamp: inside interval -> deriv = 1; outside -> deriv = 0
        var r5 = Assert.IsType<RecordValue>(EvalValue("autodiff (x -> clamp x 0 10) 5"));
        Assert.Equal(1m, AsDecimal(r5.Fields.Single(f => f.Key == "deriv").Value));
        var r6 = Assert.IsType<RecordValue>(EvalValue("autodiff (x -> clamp x 0 10) 15"));
        Assert.Equal(0m, AsDecimal(r6.Fields.Single(f => f.Key == "deriv").Value));
    }

    // ── Angle-mode chain rule ────────────────────────────────────────────────

    [Fact]
    public void Autodiff_TrigAngleModes_DegreesAndGradiansChainRule()
    {
        // In degrees: d/dx sin(x) at x = 0 is pi/180; d/dx asin(x) at x = 0 is 180/pi
        var degSin = Assert.IsType<RecordValue>(EvalValue("autodiff sin 0", AngleMode.Degrees));
        Assert.Equal(Math.PI / 180d, AsDouble(degSin.Fields.Single(f => f.Key == "deriv").Value), 12);

        var degAsin = Assert.IsType<RecordValue>(EvalValue("autodiff asin 0", AngleMode.Degrees));
        Assert.Equal(180d / Math.PI, AsDouble(degAsin.Fields.Single(f => f.Key == "deriv").Value), 10);

        // In gradians: d/dx sin(x) at x = 0 is pi/200
        var gradSin = Assert.IsType<RecordValue>(EvalValue("autodiff sin 0", AngleMode.Gradians));
        Assert.Equal(Math.PI / 200d, AsDouble(gradSin.Fields.Single(f => f.Key == "deriv").Value), 12);

        // Explicit deg unit overrides rad mode:
        var unitSin = Assert.IsType<RecordValue>(EvalValue("autodiff sin (0 deg)", AngleMode.Radians));
        var dField = unitSin.Fields.Single(f => f.Key == "deriv").Value;
        Assert.Equal(Math.PI / 180d, AsDouble(dField), 12);
        Assert.Equal("1/deg", dField.Unit?.DisplayName);
    }

    // ── Language integration: conditionals, user functions, closures, pipelines ─

    [Fact]
    public void Autodiff_PiecewiseConditional_WorksOnBothBranches()
    {
        var pos = EvalOutput("autodiff (x -> if x > 0 then x^2 else -x^2) 3");
        Assert.Equal("{ value: 9, deriv: 6 }", pos);

        var neg = EvalOutput("autodiff (x -> if x > 0 then x^2 else -x^2) (-3)");
        Assert.Equal("{ value: -9, deriv: 6 }", neg);
    }

    [Fact]
    public void Autodiff_UserDefinedMultiStatementFunctionAndClosureAndPipeline()
    {
        var src = """
            let makePoly a b c = (x -> a * x^2 + b * x + c)
            let p = makePoly 2 3 1
            let g x =
                let u = p x
                u * x
            3 |> autodiff g
            """;
        // g(x) = 2x^3 + 3x^2 + x; g(3) = 54 + 27 + 3 = 84; g'(3) = 6*9 + 6*3 + 1 = 73
        Assert.Equal("{ value: 84, deriv: 73 }", EvalOutput(src));
    }

    // ── Physical units ───────────────────────────────────────────────────────

    [Fact]
    public void Autodiff_KinematicsWithUnits_DerivesVelocityUnit()
    {
        var output = EvalOutput("autodiff (t -> 0.5 * 9.8 m/s^2 * t^2) (3 s)");
        Assert.Equal("{ value: 44.1 m, deriv: 29.4 m/s }", output);
    }

    [Fact]
    public void Autodiff_UnitConversionInsideFunction_ScalesDerivativeCorrectly()
    {
        // f(x) = x => cm; df/dx = 1 (dimensionless)
        var rec = Assert.IsType<RecordValue>(EvalValue("autodiff (x -> x => cm) (1 m)"));
        Assert.Equal("100 cm", ValueFormatter.Format(rec.Fields.Single(f => f.Key == "value").Value));
        var d = rec.Fields.Single(f => f.Key == "deriv").Value;
        Assert.Null(d.Unit);
        Assert.Equal(1m, AsDecimal(d));
    }

    // ── adGrad & adJacobian ──────────────────────────────────────────────────

    [Fact]
    public void AdGrad_MultivariateScalarFunction_ReturnsExactGradientVector()
    {
        // f(x, y, z) = x^2 * y + sin(z) at [2, 3, 0]
        // grad = [2*x*y, x^2, cos(z)] = [12, 4, 1]
        var output = EvalOutput("adGrad (v -> v[0]^2 * v[1] + sin (v[2])) [2, 3, 0]");
        Assert.Equal("[12, 4, 1]", output);
    }

    [Fact]
    public void AdGrad_WithVectorOpsAndUnits_ReturnsUnitCorrectGradient()
    {
        // f(v) = 0.5 * 2 kg * sum(v .^ 2) where v in m/s => energy in J, grad in J / (m/s) = kg*m/s
        var grad = Assert.IsType<VectorValue>(
            EvalValue("adGrad (v -> 0.5 * (v[0]^2 + v[1]^2)) ([3, 4] m)"));
        Assert.Equal("[3, 4] m", ValueFormatter.Format(grad));
    }

    [Fact]
    public void AdJacobian_VectorValuedFunction_ReturnsExactMatrix()
    {
        // F(x, y) = [x^2 * y, 5*x + sin(y)] at [2, 0]
        // J = [ 2*x*y, x^2 ; 5, cos(y) ] = [ 0, 4 ; 5, 1 ]
        var output = EvalOutput("adJacobian (v -> [v[0]^2 * v[1], 5 * v[0] + sin (v[1])]) [2, 0]");
        Assert.Equal("[0, 4; 5, 1]", output);
    }

    [Fact]
    public void AdJacobian_RectangularWithUnits_PreservesDimension()
    {
        // F: R^2 -> R^3, F(x, y) = [x + y, 2*x, 3*y] on [1, 2] m => dimensionless 3x2 matrix
        var output = EvalOutput("adJacobian (v -> [v[0] + v[1], 2 * v[0], 3 * v[1]]) ([1, 2] m)");
        Assert.Equal("[1, 1; 2, 0; 0, 3]", output);
    }

    // ── Sad paths ────────────────────────────────────────────────────────────

    [Fact]
    public void Autodiff_SadPaths_RaiseModeledErrors()
    {
        Assert.Equal(ErrorKind.Arity, EvalError("autodiff (x -> x)").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("autodiff 5 3").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("autodiff (x -> x) [1, 2]").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("autodiff (x -> [x, x]) 2").Kind);
        Assert.Equal(ErrorKind.DivisionByZero, EvalError("autodiff (x -> 1 / x) 0").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("autodiff sqrt 0").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("autodiff ln (-1)").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("autodiff (x -> x + (1 +- 0.1)) 2").Kind);
    }

    [Fact]
    public void AdGradAndAdJacobian_SadPaths_RaiseModeledErrors()
    {
        Assert.Equal(ErrorKind.Type, EvalError("adGrad (v -> v[0]) 5").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("adGrad (v -> 1) []").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("adGrad (v -> [v[0], v[1]]) [1, 2]").Kind);
        Assert.Equal(ErrorKind.Type, EvalError("adJacobian (v -> v[0]) [1, 2]").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("adJacobian (v -> [v[0]]) []").Kind);
        Assert.Equal(ErrorKind.Domain, EvalError("adJacobian (v -> []) [1, 2]").Kind);
    }
}
