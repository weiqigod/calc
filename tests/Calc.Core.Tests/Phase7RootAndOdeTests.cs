using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

public sealed class Phase7RootAndOdeTests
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
    // P7-003: 1D Root Finding (root) & Minimization (minimize)
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Root_BrentMethod_FindsRootsAccurately(bool float64)
    {
        // sqrt(2) from x^2 - 2 = 0 on [1, 2]
        Assert.InRange(Math.Abs(RequireNumeric(Eval("root (x -> x^2 - 2) 1 2", float64)) - Math.Sqrt(2.0)), 0.0, 1e-11);
        // cos(x) = x => Dottie number ~0.7390851332151607
        Assert.InRange(Math.Abs(RequireNumeric(Eval("root (x -> (cos x) - x) 0 1", float64)) - 0.7390851332151607), 0.0, 1e-11);
        // Exact endpoint root
        Assert.Equal(2.0, RequireNumeric(Eval("root (x -> x - 2) 2 5", float64)));
        Assert.Equal(5.0, RequireNumeric(Eval("root (x -> x - 5) 2 5", float64)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Root_WithUnits_PreservesBoundUnitAndReconcilesCompatibleUnits(bool float64)
    {
        // Projectile landing time: h(t) = 20 m - 0.5 * 9.8 m/s^2 * t^2 = 0 => t = sqrt(40/9.8) s
        var res = Eval("root (t -> 20 m - 0.5 * 9.8 m/s^2 * t^2) (0 s) (1 min)", float64);
        Assert.Null(res.Error);
        Assert.Equal("s", res.Value!.Unit?.DisplayName);
        Assert.InRange(Math.Abs(RequireNumeric(res) - Math.Sqrt(40.0 / 9.8)), 0.0, 1e-11);
    }

    [Fact]
    public void Root_SadPaths_RaiseExpectedErrors()
    {
        // Same sign at endpoints -> Domain error
        Assert.Equal(ErrorKind.Domain, Eval("root (x -> x^2 + 1) (-1) 1").Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("root (x -> x) (0 m) (1 s)").Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("root (t -> t) (0 degC) (10 degC)").Error?.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("root sin 0").Error?.Kind);
        Assert.Equal(ErrorKind.Type, Eval("root 123 0 1").Error?.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Minimize_Brent1D_FindsMinimizerWithUnits(bool float64)
    {
        // Minimum of (x - 3)^2 + 1 on [0, 10] is x = 3
        Assert.InRange(Math.Abs(RequireNumeric(Eval("minimize (x -> (x - 3)^2 + 1) 0 10", float64)) - 3.0), 0.0, 1e-7);

        // Minimum of cos(x) on [2, 4] is pi
        Assert.InRange(Math.Abs(RequireNumeric(Eval("minimize cos 2 4", float64)) - Math.PI), 0.0, 1e-7);

        // With units: minimum of (x - 2.5 m)^2 on [0 m, 500 cm] -> 2.5 m
        var res = Eval("minimize (x -> (x - 2.5 m)^2) (0 m) (500 cm)", float64);
        Assert.Null(res.Error);
        Assert.Equal("m", res.Value!.Unit?.DisplayName);
        Assert.InRange(Math.Abs(RequireNumeric(res) - 2.5), 0.0, 1e-7);

        // Degenerate interval a == b
        var eq = Eval("minimize (x -> x^2) (3 m) (300 cm)", float64);
        Assert.Null(eq.Error);
        Assert.Equal("m", eq.Value!.Unit?.DisplayName);
        Assert.Equal(3.0, RequireNumeric(eq));
    }

    [Fact]
    public void Minimize_SadPaths_RaiseExpectedErrors()
    {
        Assert.Equal(ErrorKind.Domain, Eval("minimize (x -> x^2) 5 1").Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("minimize (x -> x) (0 m) (1 s)").Error?.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("minimize (x -> x^2) 0").Error?.Kind);
    }

    // -------------------------------------------------------------------------
    // P7-004: Nonlinear Systems Solver (fsolve)
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fsolve_ScalarAndVectorSystems_ConvergeAccurately(bool float64)
    {
        // Scalar with units: t^2 - 9 s^2 = 0 starting from 2 s => 3 s
        var sRes = Eval("fsolve (t -> t^2 - 9 s^2) (2 s)", float64);
        Assert.Null(sRes.Error);
        Assert.Equal("s", sRes.Value!.Unit?.DisplayName);
        Assert.InRange(Math.Abs(RequireNumeric(sRes) - 3.0), 0.0, 1e-10);

        // 2D nonlinear system: x^2 + y^2 - 5 = 0, x - y - 1 = 0 => (2, 1)
        var vRes = Eval("fsolve (v -> [v[0]^2 + v[1]^2 - 5, v[0] - v[1] - 1]) [1.5, 0.5]", float64);
        Assert.Null(vRes.Error);
        var vec = Assert.IsType<VectorValue>(vRes.Value);
        Assert.Equal(2, vec.Length);
        Assert.InRange(Math.Abs(ToDouble(vec.ElementAt(0)) - 2.0), 0.0, 1e-10);
        Assert.InRange(Math.Abs(ToDouble(vec.ElementAt(1)) - 1.0), 0.0, 1e-10);
    }

    [Fact]
    public void Fsolve_SadPaths_RaiseExpectedErrors()
    {
        // Singular / no real root: x^2 + 1 = 0
        Assert.Equal(ErrorKind.Domain, Eval("fsolve (x -> x^2 + 1) 1").Error?.Kind);
        // Zero derivative at starting point: x^2 - 1 at x0 = 0
        Assert.Equal(ErrorKind.Domain, Eval("fsolve (x -> x^2 - 1) 0").Error?.Kind);
        // Singular 2D Jacobian
        Assert.Equal(ErrorKind.Domain, Eval("fsolve (v -> [v[0] + v[1] - 1, 2*v[0] + 2*v[1] - 5]) [0, 0]").Error?.Kind);
        // Dimension mismatch between x0 and F(x0)
        Assert.Equal(ErrorKind.DimensionMismatch, Eval("fsolve (v -> [v[0]]) [1, 2]").Error?.Kind);
        Assert.Equal(ErrorKind.EmptyCollection, Eval("fsolve (v -> v) []").Error?.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("fsolve (x -> x)").Error?.Kind);
    }

    // -------------------------------------------------------------------------
    // P7-005: Fixed-Step ODE Solver (rk4, rk4Trace)
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rk4_ScalarAndCoupledVector_MatchesExactSolutions(bool float64)
    {
        // Exponential decay: y' = -y, y(0) = 1 => y(2) = exp(-2)
        var decay = Eval("rk4 (t y -> -y) 0 1 2 200", float64);
        Assert.InRange(Math.Abs(RequireNumeric(decay) - Math.Exp(-2.0)), 0.0, 1e-8);

        // Simple harmonic oscillator: [x', v'] = [v, -x], y(0) = [1, 0], t1 = 2*pi => [1, 0]
        var sho = Eval("rk4 (t y -> [y[1], -y[0]]) 0 [1, 0] (2 * pi) 400", float64);
        Assert.Null(sho.Error);
        var vec = Assert.IsType<VectorValue>(sho.Value);
        Assert.Equal(2, vec.Length);
        Assert.InRange(Math.Abs(ToDouble(vec.ElementAt(0)) - 1.0), 0.0, 1e-7);
        Assert.InRange(Math.Abs(ToDouble(vec.ElementAt(1)) - 0.0), 0.0, 1e-7);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rk4_WithPhysicalUnits_PreservesUnits(bool float64)
    {
        // Radioactive decay with time in s: y' = -0.5 Hz * y, y(0 s) = 100 kg => y(2 s) = 100*exp(-1) kg
        var res = Eval("rk4 (t y -> -0.5 Hz * y) (0 s) (100 kg) (2 s) 200", float64);
        Assert.Null(res.Error);
        Assert.Equal("kg", res.Value!.Unit?.DisplayName);
        Assert.InRange(Math.Abs(RequireNumeric(res) - 100.0 * Math.Exp(-1.0)), 0.0, 1e-6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rk4Trace_ReturnsRecordWithTimeAndStateVectors(bool float64)
    {
        var res = Eval("""
            let tr = rk4Trace (t y -> -y / (1 s)) (0 s) (10 m) (1 s) 10
            { nT: length tr.t, nY: length tr.y, endT: last tr.t, endY: last tr.y }
            """, float64);
        Assert.Null(res.Error);
        var rec = Assert.IsType<RecordValue>(res.Value);
        Assert.True(rec.TryGetField("nT", out var nT) && ToDouble(nT) == 11.0);
        Assert.True(rec.TryGetField("nY", out var nY) && ToDouble(nY) == 11.0);
        Assert.True(rec.TryGetField("endT", out var endT));
        Assert.Equal("s", endT.Unit?.DisplayName);
        Assert.Equal(1.0, ToDouble(endT));
        Assert.True(rec.TryGetField("endY", out var endY));
        Assert.Equal("m", endY.Unit?.DisplayName);
        Assert.InRange(Math.Abs(ToDouble(endY) - 10.0 * Math.Exp(-1.0)), 0.0, 1e-5);
    }

    [Fact]
    public void Rk4_SadPaths_RaiseExpectedErrors()
    {
        Assert.Equal(ErrorKind.Domain, Eval("rk4 (t y -> -y) 0 1 1 0").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("rk4 (t y -> -y) 0 1 1 (-5)").Error?.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("rk4 (t y -> -y) 0 1 1 2.5").Error?.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("rk4 (t y -> -y) (0 s) 1 (1 s) 10").Error?.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("rk4 (t y -> -y) 0 1 1").Error?.Kind);
    }

    // -------------------------------------------------------------------------
    // P7-006: Adaptive ODE Solver (ode — Dormand-Prince RK45)
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ode_DormandPrinceRK45_ScalarVectorForwardBackwardAndPipeline(bool float64)
    {
        // Exponential decay: y' = -y, y(0) = 1 => y(3) = exp(-3)
        var scalar = Eval("let sol = ode (t y -> -y) 0 1 3; sol.y |> last", float64);
        Assert.InRange(Math.Abs(RequireNumeric(scalar) - Math.Exp(-3.0)), 0.0, 1e-6);

        // Backward integration: y' = y, y(2) = e^2 => y(0) = 1
        var backward = Eval("let sol = ode (t y -> y) 2 (exp 2) 0; [last sol.t, last sol.y]", float64);
        Assert.Null(backward.Error);
        var bVec = Assert.IsType<VectorValue>(backward.Value);
        Assert.Equal(0.0, ToDouble(bVec.ElementAt(0)));
        Assert.InRange(Math.Abs(ToDouble(bVec.ElementAt(1)) - 1.0), 0.0, 1e-5);

        // Harmonic oscillator over 2*pi: energy E = x^2 + v^2 conserved to < 1e-5
        var sho = Eval("let sol = ode (t y -> [y[1], -y[0]]) 0 [1, 0] (2 * pi); sol.y |> last", float64);
        Assert.Null(sho.Error);
        var finalState = Assert.IsType<VectorValue>(sho.Value);
        var xEnd = ToDouble(finalState.ElementAt(0));
        var vEnd = ToDouble(finalState.ElementAt(1));
        Assert.InRange(Math.Abs(xEnd - 1.0), 0.0, 1e-5);
        Assert.InRange(Math.Abs(vEnd - 0.0), 0.0, 1e-5);
        Assert.InRange(Math.Abs((xEnd * xEnd + vEnd * vEnd) - 1.0), 0.0, 1e-5);

        // Damped nonlinear pendulum: [theta', omega'] = [omega, -0.2*omega - sin(theta)]
        var pend = Eval("let sol = ode (t y -> [y[1], -0.2 * y[1] - sin (y[0])]) 0 [1.0, 0.0] 5; sol.y |> last", float64);
        Assert.Null(pend.Error);
        var pEnd = Assert.IsType<VectorValue>(pend.Value);
        Assert.True(Math.Abs(ToDouble(pEnd.ElementAt(0))) < 1.0); // damped amplitude

        // Lorenz system: verifies 3D coupled nonlinear vector ODE runs smoothly
        var lorenz = Eval("""
            let f t s = [10 * (s[1] - s[0]), s[0] * (28 - s[2]) - s[1], s[0] * s[1] - (8 / 3) * s[2]]
            let sol = ode f 0 [1, 1, 1] 1
            sol.y |> last
            """, float64);
        Assert.Null(lorenz.Error);
        var lEnd = Assert.IsType<VectorValue>(lorenz.Value);
        Assert.Equal(3, lEnd.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ode_WithUnitsAndTrivialInterval_PreservesUnits(bool float64)
    {
        // RC circuit: dV/dt = -V / (R*C) with tau = 2 s, V(0 s) = 10 V => V(2 s) = 10/e V
        var rc = Eval("let sol = ode (t v -> -v / (2 s)) (0 s) (10 V) (2 s); { t: last sol.t, v: last sol.y }", float64);
        Assert.Null(rc.Error);
        var rec = Assert.IsType<RecordValue>(rc.Value);
        Assert.True(rec.TryGetField("t", out var rcT));
        Assert.Equal("s", rcT.Unit?.DisplayName);
        Assert.Equal(2.0, ToDouble(rcT));
        Assert.True(rec.TryGetField("v", out var rcV));
        Assert.Equal("V", rcV.Unit?.DisplayName);
        Assert.InRange(Math.Abs(ToDouble(rcV) - 10.0 * Math.Exp(-1.0)), 0.0, 1e-5);

        // Trivial t0 == t1
        var trivial = Eval("let sol = ode (t y -> -y / (1 s)) (5 s) (3 m) (5 s); { n: length sol.t, y0: first sol.y }", float64);
        Assert.Null(trivial.Error);
        var trivRec = Assert.IsType<RecordValue>(trivial.Value);
        Assert.True(trivRec.TryGetField("n", out var trivN) && ToDouble(trivN) == 1.0);
        Assert.True(trivRec.TryGetField("y0", out var trivY));
        Assert.Equal("m", trivY.Unit?.DisplayName);
        Assert.Equal(3.0, ToDouble(trivY));
    }

    [Fact]
    public void Ode_FiniteTimeBlowup_RaisesDomainErrorInsteadOfHanging()
    {
        // y' = y^2, y(0) = 1 blows up at t = 1; integrating to t = 2 must fail cleanly.
        var res = Eval("ode (t y -> y^2) 0 1 2");
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.Domain, res.Error.Kind);
    }

    [Fact]
    public void Phase7_CancelledToken_RaisesTimeoutPromptly()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var err1 = Assert.Throws<CalcError>(() => Interpreter.Run("integrate sin 0 1", cancellation: cts.Token));
        Assert.Equal(ErrorKind.Timeout, err1.Kind);

        var err2 = Assert.Throws<CalcError>(() => Interpreter.Run("ode (t y -> -y) 0 1 10", cancellation: cts.Token));
        Assert.Equal(ErrorKind.Timeout, err2.Kind);

        var err3 = Assert.Throws<CalcError>(() => Interpreter.Run("rk4 (t y -> -y) 0 1 10 1000", cancellation: cts.Token));
        Assert.Equal(ErrorKind.Timeout, err3.Kind);

        var err4 = Assert.Throws<CalcError>(() => Interpreter.Run("root (x -> x^2 - 2) 1 2", cancellation: cts.Token));
        Assert.Equal(ErrorKind.Timeout, err4.Kind);
    }

    [Fact]
    public void Phase7_MidSolverCancellation_InterruptsInsideInnerLoops()
    {
        var units = new UnitRegistry();
        var span = Ast.SourceSpan.None;

        using (var cts = new CancellationTokenSource())
        {
            var calls = 0;
            Assert.Throws<OperationCanceledException>(() =>
                Numerics.NumericalCalculus.Integrate(
                    x =>
                    {
                        if (++calls >= 20)
                        {
                            cts.Cancel();
                        }

                        var d = ToDouble(x);
                        return new ScalarValue((decimal)Math.Sin(100.0 * d), IsFloat: true);
                    },
                    new IntegerValue(0),
                    new IntegerValue(10),
                    units,
                    useFloat64: false,
                    span,
                    cts.Token));
        }

        using (var cts = new CancellationTokenSource())
        {
            var calls = 0;
            Assert.Throws<OperationCanceledException>(() =>
                Numerics.OdeSolvers.Ode(
                    (t, y) =>
                    {
                        if (++calls >= 15)
                        {
                            cts.Cancel();
                        }

                        return new ScalarValue(-((ScalarValue)y).Value, IsFloat: true);
                    },
                    new IntegerValue(0),
                    new IntegerValue(1),
                    new IntegerValue(100),
                    units,
                    useFloat64: false,
                    span,
                    cts.Token));
        }

        using (var cts = new CancellationTokenSource())
        {
            var calls = 0;
            Assert.Throws<OperationCanceledException>(() =>
                Numerics.OdeSolvers.Rk4(
                    (t, y) =>
                    {
                        if (++calls >= 10)
                        {
                            cts.Cancel();
                        }

                        return new ScalarValue(-((ScalarValue)y).Value, IsFloat: true);
                    },
                    new IntegerValue(0),
                    new IntegerValue(1),
                    new IntegerValue(10),
                    new IntegerValue(500),
                    units,
                    useFloat64: false,
                    span,
                    cts.Token));
        }
    }

    [Fact]
    public void Phase7_CoupledVectorOdeWithUnitsAndRecordFieldCallables_WorkCleanly()
    {
        // Shared-unit 2D harmonic oscillator: [x, v_scaled] in m, time in s
        var res = Eval("""
            let model = { rhs: (t y -> [y[1] / (1 s), -y[0] / (1 s)]) }
            let sol = ode model.rhs (0 s) ([1, 0] m) (2 * pi * 1 s)
            sol.y |> last
            """);
        Assert.Null(res.Error);
        var vec = Assert.IsType<VectorValue>(res.Value);
        Assert.Equal("m", vec.Unit?.DisplayName);
        Assert.InRange(Math.Abs(ToDouble(vec.ElementAt(0)) - 1.0), 0.0, 1e-5);
        Assert.InRange(Math.Abs(ToDouble(vec.ElementAt(1)) - 0.0), 0.0, 1e-5);

        // First-class higher-order references in a record + pipeline
        var pipeRes = Eval("""
            let tools = { ig: integrate, rt: root }
            1 |> tools.ig (x -> 3 * x^2) 0
            """);
        Assert.InRange(Math.Abs(RequireNumeric(pipeRes) - 1.0), 0.0, 1e-10);
    }

    [Fact]
    public void Rk4_LargeStepCount_EmitsPerformanceWarning()
    {
        var session = new Session();
        var result = session.Evaluate("rk4 (t y -> -y) 0 1 1 10001");
        Assert.Null(result.Error);
        Assert.Contains(result.SafeWarnings, w => w.Kind == "performance");
    }
}
