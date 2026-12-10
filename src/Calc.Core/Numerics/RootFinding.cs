using System.Threading;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Numerics;

/// <summary>
/// Pure, unit-aware root-finding and optimization engines:
/// Brent's bracketed root finder (<c>root</c>), Brent's 1D minimizer (<c>minimize</c>),
/// and damped Newton nonlinear solver (<c>fsolve</c>) for scalar and vector systems.
/// Decoupled from AST and evaluator state via callable delegates. Zero I/O.
/// </summary>
public static class RootFinding
{
    private const double MachineEps = 2.220446049250313e-16;
    private const double RootTolerance = 1e-12;
    private const int MaxBrentRootIterations = 200;
    private const int MaxBrentMinIterations = 500;
    private const int MaxNewtonIterations = 200;
    private const double FsolveResidualTol = 1e-11;
    private const double FsolveStepTol = 1e-12;

    /// <summary>
    /// Finds a root of <c>f(x) = 0</c> on bracket <c>[a, b]</c> using Brent's method
    /// (inverse quadratic interpolation, secant, and bisection fallback).
    /// Reconciles compatible units on <paramref name="aArg"/> and <paramref name="bArg"/>
    /// and returns the root carrying <paramref name="aArg"/>'s unit.
    /// </summary>
    /// <param name="f">Scalar-to-scalar callable.</param>
    /// <param name="aArg">First bracket endpoint.</param>
    /// <param name="bArg">Second bracket endpoint (compatible unit with <paramref name="aArg"/>).</param>
    /// <param name="useFloat64">Whether the binary64 engine is active.</param>
    /// <param name="span">Call-site span for error anchoring.</param>
    /// <param name="cancellation">Cancellation token checked on every iteration.</param>
    /// <returns>The root <c>x</c> with <paramref name="aArg"/>'s unit.</returns>
    public static CalcValue Root(
        Func<CalcValue, CalcValue> f,
        CalcValue aArg,
        CalcValue bArg,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var (a, b, _, _, _, ux) = NumericHelpers.ReconcileBounds(aArg, bArg, "root", span);

        var faRaw = NumericHelpers.ExtractReal(
            f(NumericHelpers.MakeRealFromDouble(a, ux, useFloat64, span)), "root", "f(a)", span);
        var uy = faRaw.Unit;
        var fa = faRaw.AsDouble;

        if (fa == 0.0)
        {
            return NumericHelpers.MakeRealFromDouble(a, ux, useFloat64, span);
        }

        var fb = NumericHelpers.AlignRealToUnit(
            f(NumericHelpers.MakeRealFromDouble(b, ux, useFloat64, span)), uy, "root", "f(b)", span).AsDouble;

        if (fb == 0.0)
        {
            return NumericHelpers.MakeRealFromDouble(b, ux, useFloat64, span);
        }

        if ((fa > 0.0 && fb > 0.0) || (fa < 0.0 && fb < 0.0))
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                $"root requires f(a) and f(b) to have opposite signs (got f(a) = {fa:G6} and f(b) = {fb:G6})",
                hint: "choose a bracket [a, b] where f changes sign");
        }

        var c = b;
        var fc = fb;
        var d = b - a;
        var e = d;

        for (var iter = 0; iter < MaxBrentRootIterations; iter++)
        {
            cancellation.ThrowIfCancellationRequested();

            if ((fb > 0.0 && fc > 0.0) || (fb < 0.0 && fc < 0.0))
            {
                c = a;
                fc = fa;
                d = b - a;
                e = d;
            }

            if (Math.Abs(fc) < Math.Abs(fb))
            {
                a = b;
                b = c;
                c = a;
                fa = fb;
                fb = fc;
                fc = fa;
            }

            var tol1 = (2.0 * MachineEps * Math.Abs(b)) + (0.5 * RootTolerance);
            var xm = 0.5 * (c - b);

            if (Math.Abs(xm) <= tol1 || fb == 0.0)
            {
                return NumericHelpers.MakeRealFromDouble(b, ux, useFloat64, span);
            }

            if (Math.Abs(e) >= tol1 && Math.Abs(fa) > Math.Abs(fb))
            {
                var s = fb / fa;
                double p;
                double q;

                if (a == c)
                {
                    // Secant method.
                    p = 2.0 * xm * s;
                    q = 1.0 - s;
                }
                else
                {
                    // Inverse quadratic interpolation.
                    q = fa / fc;
                    var r = fb / fc;
                    p = s * ((2.0 * xm * q * (q - r)) - ((b - a) * (r - 1.0)));
                    q = (q - 1.0) * (r - 1.0) * (s - 1.0);
                }

                if (p > 0.0)
                {
                    q = -q;
                }

                p = Math.Abs(p);
                var min1 = (3.0 * xm * q) - Math.Abs(tol1 * q);
                var min2 = Math.Abs(e * q);
                if (2.0 * p < (min1 < min2 ? min1 : min2))
                {
                    e = d;
                    d = p / q;
                }
                else
                {
                    d = xm;
                    e = d;
                }
            }
            else
            {
                d = xm;
                e = d;
            }

            a = b;
            fa = fb;

            if (Math.Abs(d) > tol1)
            {
                b += d;
            }
            else
            {
                b += Math.CopySign(tol1, xm);
            }

            fb = NumericHelpers.AlignRealToUnit(
                f(NumericHelpers.MakeRealFromDouble(b, ux, useFloat64, span)), uy, "root", "f(x)", span).AsDouble;
        }

        throw new CalcError(
            ErrorKind.Domain,
            span,
            $"root failed to converge within {MaxBrentRootIterations} iterations",
            hint: "narrow the bracket [a, b] or verify f is continuous on the interval");
    }

    /// <summary>
    /// Finds a local minimizer of <c>f(x)</c> on <c>[a, b]</c> using Brent's 1D minimization
    /// (golden-section search with parabolic interpolation). Reconciles compatible units on
    /// <paramref name="aArg"/> and <paramref name="bArg"/> and returns the scalar minimizer
    /// carrying <paramref name="aArg"/>'s unit.
    /// </summary>
    /// <param name="f">Scalar-to-scalar objective callable.</param>
    /// <param name="aArg">Lower bound.</param>
    /// <param name="bArg">Upper bound (must satisfy <c>a &lt;= b</c>).</param>
    /// <param name="useFloat64">Whether the binary64 engine is active.</param>
    /// <param name="span">Call-site span for error anchoring.</param>
    /// <param name="cancellation">Cancellation token checked on every iteration.</param>
    /// <returns>The minimizer <c>x*</c> carrying <paramref name="aArg"/>'s unit.</returns>
    public static CalcValue Minimize(
        Func<CalcValue, CalcValue> f,
        CalcValue aArg,
        CalcValue bArg,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var (a, b, _, _, _, ux) = NumericHelpers.ReconcileBounds(aArg, bArg, "minimize", span);

        if (a > b)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "minimize requires lower bound a <= upper bound b",
                hint: "pass bounds in ascending order: minimize f a b");
        }

        if (a == b)
        {
            // Validate f(a) is a finite real scalar.
            _ = NumericHelpers.ExtractReal(
                f(NumericHelpers.MakeRealFromDouble(a, ux, useFloat64, span)), "minimize", "f(a)", span);
            return NumericHelpers.MakeRealFromDouble(a, ux, useFloat64, span);
        }

        var golden = 0.5 * (3.0 - Math.Sqrt(5.0));
        var sqrtEps = Math.Sqrt(MachineEps);

        var x = a + (golden * (b - a));
        var w = x;
        var v = x;

        var fxRaw = NumericHelpers.ExtractReal(
            f(NumericHelpers.MakeRealFromDouble(x, ux, useFloat64, span)), "minimize", "f(x)", span);
        var uy = fxRaw.Unit;
        var fx = fxRaw.AsDouble;
        var fw = fx;
        var fv = fx;

        var d = 0.0;
        var e = 0.0;

        for (var iter = 0; iter < MaxBrentMinIterations; iter++)
        {
            cancellation.ThrowIfCancellationRequested();

            var xm = 0.5 * (a + b);
            var tol1 = (sqrtEps * Math.Abs(x)) + 1e-10;
            var tol2 = 2.0 * tol1;

            if (Math.Abs(x - xm) <= tol2 - (0.5 * (b - a)))
            {
                return NumericHelpers.MakeRealFromDouble(x, ux, useFloat64, span);
            }

            var useGolden = true;
            if (Math.Abs(e) > tol1)
            {
                var r = (x - w) * (fx - fv);
                var q = (x - v) * (fx - fw);
                var p = ((x - v) * q) - ((x - w) * r);
                q = 2.0 * (q - r);
                if (q > 0.0)
                {
                    p = -p;
                }
                else
                {
                    q = -q;
                }

                var eTemp = e;
                e = d;

                if (Math.Abs(p) < Math.Abs(0.5 * q * eTemp)
                    && p > q * (a - x)
                    && p < q * (b - x))
                {
                    d = p / q;
                    var uTrial = x + d;
                    if ((uTrial - a) < tol2 || (b - uTrial) < tol2)
                    {
                        d = x < xm ? tol1 : -tol1;
                    }

                    useGolden = false;
                }
            }

            if (useGolden)
            {
                e = (x >= xm ? a : b) - x;
                d = golden * e;
            }

            var u = Math.Abs(d) >= tol1 ? x + d : x + Math.CopySign(tol1, d);
            var fu = NumericHelpers.AlignRealToUnit(
                f(NumericHelpers.MakeRealFromDouble(u, ux, useFloat64, span)), uy, "minimize", "f(x)", span).AsDouble;

            if (fu <= fx)
            {
                if (u >= x)
                {
                    a = x;
                }
                else
                {
                    b = x;
                }

                v = w;
                fv = fw;
                w = x;
                fw = fx;
                x = u;
                fx = fu;
            }
            else
            {
                if (u < x)
                {
                    a = u;
                }
                else
                {
                    b = u;
                }

                if (fu <= fw || w == x)
                {
                    v = w;
                    fv = fw;
                    w = u;
                    fw = fu;
                }
                else if (fu <= fv || v == x || v == w)
                {
                    v = u;
                    fv = fu;
                }
            }
        }

        return NumericHelpers.MakeRealFromDouble(x, ux, useFloat64, span);
    }

    /// <summary>
    /// Solves a scalar nonlinear equation <c>f(x) = 0</c> or an <c>n</c>-dimensional
    /// nonlinear system <c>F(x) = 0</c> starting from initial guess <paramref name="x0Arg"/>
    /// using damped Newton iteration with central finite-difference Jacobians and Armijo
    /// backtracking line search. Preserves input units.
    /// </summary>
    /// <param name="f">Scalar-to-scalar or vector-to-vector residual callable.</param>
    /// <param name="x0Arg">Initial scalar or vector guess.</param>
    /// <param name="useFloat64">Whether the binary64 engine is active.</param>
    /// <param name="span">Call-site span for error anchoring.</param>
    /// <param name="cancellation">Cancellation token checked on every iteration.</param>
    /// <returns>The converged root scalar or vector carrying <paramref name="x0Arg"/>'s unit(s).</returns>
    public static CalcValue Fsolve(
        Func<CalcValue, CalcValue> f,
        CalcValue x0Arg,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();

        if (x0Arg is VectorValue)
        {
            return FsolveVector(f, x0Arg, useFloat64, span, cancellation);
        }

        if (x0Arg is IntegerValue or ScalarValue or NaNValue)
        {
            return FsolveScalar(f, x0Arg, useFloat64, span, cancellation);
        }

        throw new CalcError(
            ErrorKind.Type,
            span,
            $"'fsolve' expects a real number or vector for initial guess x0, got {TypeName.Of(x0Arg)}");
    }

    // -------------------------------------------------------------------------
    // Scalar & vector damped Newton internals
    // -------------------------------------------------------------------------

    private static CalcValue FsolveScalar(
        Func<CalcValue, CalcValue> f,
        CalcValue x0Arg,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation)
    {
        var x0 = NumericHelpers.ExtractReal(x0Arg, "fsolve", "initial guess x0", span);
        var ux = x0.Unit;
        var x = x0.AsDouble;

        var f0 = NumericHelpers.ExtractReal(
            f(NumericHelpers.MakeRealFromDouble(x, ux, useFloat64, span)), "fsolve", "f(x)", span);
        var uy = f0.Unit;
        var fx = f0.AsDouble;

        if (Math.Abs(fx) <= FsolveResidualTol)
        {
            return NumericHelpers.MakeRealFromDouble(x, ux, useFloat64, span);
        }

        for (var iter = 0; iter < MaxNewtonIterations; iter++)
        {
            cancellation.ThrowIfCancellationRequested();

            var h = Math.Max(Math.Abs(x), 1.0) * 1e-7;
            var fp = NumericHelpers.AlignRealToUnit(
                f(NumericHelpers.MakeRealFromDouble(x + h, ux, useFloat64, span)), uy, "fsolve", "f(x)", span).AsDouble;
            var fm = NumericHelpers.AlignRealToUnit(
                f(NumericHelpers.MakeRealFromDouble(x - h, ux, useFloat64, span)), uy, "fsolve", "f(x)", span).AsDouble;
            var df = (fp - fm) / (2.0 * h);

            if (!double.IsFinite(df) || Math.Abs(df) <= 1e-15 * Math.Max(1.0, Math.Abs(fx)))
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "fsolve encountered a zero derivative (singular Jacobian)",
                    hint: "try a different initial guess x0");
            }

            var dx = -fx / df;
            var alpha = 1.0;
            var absFx = Math.Abs(fx);
            var accepted = false;
            var nextX = x;
            var nextFx = fx;

            for (var ls = 0; ls < 25; ls++)
            {
                var candidateX = x + (alpha * dx);
                try
                {
                    var candidateFx = NumericHelpers.AlignRealToUnit(
                        f(NumericHelpers.MakeRealFromDouble(candidateX, ux, useFloat64, span)),
                        uy, "fsolve", "f(x)", span).AsDouble;

                    if (double.IsFinite(candidateFx)
                        && (Math.Abs(candidateFx) < (1.0 - (1e-4 * alpha)) * absFx
                            || Math.Abs(alpha * dx) <= FsolveStepTol * Math.Max(1.0, Math.Abs(x))))
                    {
                        nextX = candidateX;
                        nextFx = candidateFx;
                        accepted = true;
                        break;
                    }
                }
                catch (CalcError err) when (err.Kind is ErrorKind.Domain or ErrorKind.DivisionByZero)
                {
                    // Overshot domain boundary — pull back step length.
                }

                alpha *= 0.5;
            }

            if (!accepted)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "fsolve failed to converge (line search could not reduce residual)",
                    hint: "verify a real root exists near x0 or try a closer initial guess");
            }

            var stepSize = Math.Abs(nextX - x);
            x = nextX;
            fx = nextFx;

            if (Math.Abs(fx) <= FsolveResidualTol)
            {
                return NumericHelpers.MakeRealFromDouble(x, ux, useFloat64, span);
            }

            if (stepSize <= FsolveStepTol * Math.Max(1.0, Math.Abs(x)))
            {
                if (Math.Abs(fx) <= 1e-8)
                {
                    return NumericHelpers.MakeRealFromDouble(x, ux, useFloat64, span);
                }

                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    $"fsolve stalled at non-zero residual |f(x)| = {Math.Abs(fx):G6}",
                    hint: "verify a real root exists near x0 or try a different initial guess");
            }
        }

        throw new CalcError(
            ErrorKind.Domain,
            span,
            $"fsolve failed to converge within {MaxNewtonIterations} iterations",
            hint: "try a closer initial guess x0");
    }

    private static CalcValue FsolveVector(
        Func<CalcValue, CalcValue> f,
        CalcValue x0Arg,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation)
    {
        var x0 = NumericHelpers.ExtractRealVector(x0Arg, "fsolve", "initial guess x0", span);
        var n = x0.Doubles.Length;
        var x = (double[])x0.Doubles.Clone();

        var f0Vec = EvalResidualVector(f, x, x0, expectedUnits: null, n, useFloat64, span, out var fyUnits);
        var fx = f0Vec;
        var norm2 = L2Norm(fx);

        if (MaxNorm(fx) <= FsolveResidualTol)
        {
            return NumericHelpers.MakeVectorFromDoubles(
                x, x0.SharedUnit, x0.ComponentUnits, x0.IsHeterogeneousUnits, useFloat64, span);
        }

        var jac = new double[n, n];
        var rhs = new double[n];
        var perturbed = new double[n];
        var candidate = new double[n];

        for (var iter = 0; iter < MaxNewtonIterations; iter++)
        {
            cancellation.ThrowIfCancellationRequested();

            // Build finite-difference Jacobian column-by-column using central differences.
            Array.Copy(x, perturbed, n);
            for (var j = 0; j < n; j++)
            {
                var h = Math.Max(Math.Abs(x[j]), 1.0) * 1e-7;
                perturbed[j] = x[j] + h;
                var fp = EvalResidualVector(f, perturbed, x0, fyUnits, n, useFloat64, span, out _);
                perturbed[j] = x[j] - h;
                var fm = EvalResidualVector(f, perturbed, x0, fyUnits, n, useFloat64, span, out _);
                perturbed[j] = x[j];

                var inv2h = 0.5 / h;
                for (var i = 0; i < n; i++)
                {
                    jac[i, j] = (fp[i] - fm[i]) * inv2h;
                }
            }

            for (var i = 0; i < n; i++)
            {
                rhs[i] = -fx[i];
            }

            var dx = SolveLinearSystem(jac, rhs, n, span);

            // Armijo backtracking line search on ||F(x)||_2.
            var alpha = 1.0;
            var accepted = false;
            double[]? nextFx = null;
            var nextNorm2 = norm2;

            for (var ls = 0; ls < 25; ls++)
            {
                for (var i = 0; i < n; i++)
                {
                    candidate[i] = x[i] + (alpha * dx[i]);
                }

                try
                {
                    var candFx = EvalResidualVector(f, candidate, x0, fyUnits, n, useFloat64, span, out _);
                    var candNorm2 = L2Norm(candFx);

                    if (double.IsFinite(candNorm2)
                        && (candNorm2 < (1.0 - (1e-4 * alpha)) * norm2
                            || alpha * MaxNorm(dx) <= FsolveStepTol * Math.Max(1.0, MaxNorm(x))))
                    {
                        nextFx = candFx;
                        nextNorm2 = candNorm2;
                        accepted = true;
                        break;
                    }
                }
                catch (CalcError err) when (err.Kind is ErrorKind.Domain or ErrorKind.DivisionByZero)
                {
                    // Overshot domain boundary — pull back step length.
                }

                alpha *= 0.5;
            }

            if (!accepted || nextFx is null)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "fsolve failed to converge (line search could not reduce residual)",
                    hint: "verify a real solution exists near x0 or try a closer initial guess");
            }

            var stepMax = alpha * MaxNorm(dx);
            Array.Copy(candidate, x, n);
            fx = nextFx;
            norm2 = nextNorm2;

            if (MaxNorm(fx) <= FsolveResidualTol)
            {
                return NumericHelpers.MakeVectorFromDoubles(
                    x, x0.SharedUnit, x0.ComponentUnits, x0.IsHeterogeneousUnits, useFloat64, span);
            }

            if (stepMax <= FsolveStepTol * Math.Max(1.0, MaxNorm(x)))
            {
                if (MaxNorm(fx) <= 1e-8)
                {
                    return NumericHelpers.MakeVectorFromDoubles(
                        x, x0.SharedUnit, x0.ComponentUnits, x0.IsHeterogeneousUnits, useFloat64, span);
                }

                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    $"fsolve stalled at non-zero residual ||F(x)||_inf = {MaxNorm(fx):G6}",
                    hint: "verify a solution exists near x0 or try a different initial guess");
            }
        }

        throw new CalcError(
            ErrorKind.Domain,
            span,
            $"fsolve failed to converge within {MaxNewtonIterations} iterations",
            hint: "try a closer initial guess x0");
    }

    private static double[] EvalResidualVector(
        Func<CalcValue, CalcValue> f,
        double[] x,
        NumericHelpers.RealVector template,
        UnitDimension?[]? expectedUnits,
        int expectedLength,
        bool useFloat64,
        SourceSpan span,
        out UnitDimension?[] units)
    {
        var xVal = NumericHelpers.MakeVectorFromDoubles(
            x, template.SharedUnit, template.ComponentUnits, template.IsHeterogeneousUnits, useFloat64, span);
        var res = f(xVal);
        if (res is not VectorValue vec)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                $"'fsolve' requires a vector-valued function for vector x0, got {TypeName.Of(res)}");
        }

        if (vec.Length != expectedLength)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch,
                span,
                $"'fsolve' expects F(x) to have length {expectedLength} matching x0, got {vec.Length}",
                hint: "fsolve solves square systems where len(F(x)) == len(x0)");
        }

        NumericHelpers.RejectOffsetUnit(vec.Unit, "fsolve", span);

        var values = new double[expectedLength];
        units = expectedUnits ?? new UnitDimension?[expectedLength];

        for (var i = 0; i < expectedLength; i++)
        {
            var elem = vec.Unit is { } su ? vec.ElementAt(i) with { Unit = su } : vec.ElementAt(i);
            if (expectedUnits is null)
            {
                var raw = NumericHelpers.ExtractReal(elem, "fsolve", $"F(x)[{i}]", span);
                units[i] = raw.Unit;
                values[i] = raw.AsDouble;
            }
            else
            {
                values[i] = NumericHelpers.AlignRealToUnit(elem, expectedUnits[i], "fsolve", $"F(x)[{i}]", span).AsDouble;
            }
        }

        return values;
    }

    // Gaussian elimination with scaled partial pivoting for J * dx = b.
    private static double[] SolveLinearSystem(double[,] matrix, double[] rhs, int n, SourceSpan span)
    {
        var a = (double[,])matrix.Clone();
        var b = (double[])rhs.Clone();
        var rowScale = new double[n];

        for (var i = 0; i < n; i++)
        {
            var maxVal = 0.0;
            for (var j = 0; j < n; j++)
            {
                var v = Math.Abs(a[i, j]);
                if (v > maxVal)
                {
                    maxVal = v;
                }
            }

            if (!double.IsFinite(maxVal) || maxVal == 0.0)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "fsolve encountered a singular Jacobian matrix",
                    hint: "try a different initial guess x0");
            }

            rowScale[i] = maxVal;
        }

        for (var col = 0; col < n; col++)
        {
            var pivotRow = col;
            var bestScore = 0.0;
            for (var row = col; row < n; row++)
            {
                var score = Math.Abs(a[row, col]) / rowScale[row];
                if (score > bestScore)
                {
                    bestScore = score;
                    pivotRow = row;
                }
            }

            if (!double.IsFinite(bestScore) || bestScore < 1e-14)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "fsolve encountered a singular or near-singular Jacobian matrix",
                    hint: "try a different initial guess x0");
            }

            if (pivotRow != col)
            {
                for (var j = col; j < n; j++)
                {
                    (a[col, j], a[pivotRow, j]) = (a[pivotRow, j], a[col, j]);
                }

                (b[col], b[pivotRow]) = (b[pivotRow], b[col]);
                (rowScale[col], rowScale[pivotRow]) = (rowScale[pivotRow], rowScale[col]);
            }

            var pivot = a[col, col];
            for (var row = col + 1; row < n; row++)
            {
                var factor = a[row, col] / pivot;
                a[row, col] = 0.0;
                for (var j = col + 1; j < n; j++)
                {
                    a[row, j] -= factor * a[col, j];
                }

                b[row] -= factor * b[col];
            }
        }

        var sol = new double[n];
        for (var i = n - 1; i >= 0; i--)
        {
            var sum = b[i];
            for (var j = i + 1; j < n; j++)
            {
                sum -= a[i, j] * sol[j];
            }

            var xi = sum / a[i, i];
            if (!double.IsFinite(xi))
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "fsolve encountered a singular Jacobian matrix",
                    hint: "try a different initial guess x0");
            }

            sol[i] = xi;
        }

        return sol;
    }

    private static double L2Norm(double[] v)
    {
        var sum = 0.0;
        for (var i = 0; i < v.Length; i++)
        {
            sum += v[i] * v[i];
        }

        return Math.Sqrt(sum);
    }

    private static double MaxNorm(double[] v)
    {
        var max = 0.0;
        for (var i = 0; i < v.Length; i++)
        {
            var a = Math.Abs(v[i]);
            if (a > max)
            {
                max = a;
            }
        }

        return max;
    }
}
