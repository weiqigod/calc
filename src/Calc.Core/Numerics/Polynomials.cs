using System.Collections.Immutable;
using System.Numerics;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Numerics;

/// <summary>
/// Phase 8 slice P8-006: polynomial evaluation (<c>polyval</c>), differentiation
/// (<c>polyder</c>), integration (<c>polyint</c>), root-finding (<c>polyroots</c> via
/// Aberth–Ehrlich simultaneous iteration), and QR-backed least-squares curve fitting
/// (<c>polyfit</c>). Convention: descending powers <c>[c_n, ..., c_1, c_0]</c>.
/// Zero I/O, pure C#, NativeAOT-safe.
/// </summary>
public static class Polynomials
{
    /// <summary>
    /// Evaluates a polynomial <c>c_n x^n + ... + c_1 x + c_0</c> at scalar, complex, or
    /// vector <paramref name="xArg"/> via Horner's method. Empty <paramref name="coeffsArg"/>
    /// evaluates to <c>0</c>. Rejects unit-bearing <paramref name="xArg"/>; preserves
    /// <paramref name="coeffsArg"/>'s unit.
    /// </summary>
    /// <param name="coeffsArg">Descending-power polynomial coefficients vector.</param>
    /// <param name="xArg">Dimensionless scalar, complex, or vector evaluation point(s).</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <returns>The evaluated scalar, complex, or vector value.</returns>
    public static CalcValue Polyval(
        CalcValue coeffsArg,
        CalcValue xArg,
        SourceSpan span,
        bool useFloat64 = false)
    {
        if (coeffsArg is not VectorValue coeffs)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"polyval requires a coefficient vector as its first argument, not {NumericsHelpers.DescribeType(coeffsArg)}");
        }

        if (xArg.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch, span,
                $"polyval requires dimensionless evaluation point x, got unit '{xArg.Unit.Value.DisplayName}'",
                hint: "strip units from x before evaluating a polynomial");
        }

        if (xArg is VectorValue xs)
        {
            var builder = ImmutableArray.CreateBuilder<CalcValue>(xs.Length);
            for (var i = 0; i < xs.Length; i++)
            {
                builder.Add(EvalSingle(coeffs, xs.ElementAt(i), span, useFloat64));
            }

            return new VectorValue(builder.MoveToImmutable()) { Unit = coeffs.Unit };
        }

        return EvalSingle(coeffs, xArg, span, useFloat64) with { Unit = coeffs.Unit };
    }

    /// <summary>
    /// Computes the symbolic derivative of polynomial <c>[c_n, ..., c_1, c_0]</c>,
    /// returning <c>[n*c_n, ..., c_1]</c>. Constant or empty polynomials return <c>[0]</c>.
    /// Preserves <paramref name="coeffsArg"/>'s unit.
    /// </summary>
    /// <param name="coeffsArg">Descending-power coefficient vector.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <returns>Derivative coefficient vector.</returns>
    public static CalcValue Polyder(CalcValue coeffsArg, SourceSpan span, bool useFloat64 = false)
    {
        if (coeffsArg is not VectorValue coeffs)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"polyder requires a coefficient vector, not {NumericsHelpers.DescribeType(coeffsArg)}");
        }

        if (coeffs.Length <= 1)
        {
            // Still validate element type if length == 1
            if (coeffs.Length == 1)
            {
                _ = NumericsHelpers.ToComplex(coeffs.ElementAt(0), "polyder", span);
            }

            return new VectorValue([new IntegerValue(0)]) { Unit = coeffs.Unit };
        }

        var n = coeffs.Length - 1;
        var hasComplex = NumericsHelpers.HasComplex(coeffs);
        var builder = ImmutableArray.CreateBuilder<CalcValue>(n);

        if (hasComplex)
        {
            if (useFloat64)
            {
                for (var i = 0; i < n; i++)
                {
                    var c = NumericsHelpers.ToComplex(coeffs.ElementAt(i), "polyder", span);
                    builder.Add(NumericsHelpers.FromComplex(c * (n - i), span, useFloat64: true));
                }
            }
            else
            {
                for (var i = 0; i < n; i++)
                {
                    var deg = (decimal)(n - i);
                    var elem = coeffs.ElementAt(i);
                    if (elem is ComplexValue z)
                    {
                        var re = z.Real * deg;
                        var im = z.Imaginary * deg;
                        builder.Add(im == 0m ? NumericsHelpers.FromDecimal(re) : new ComplexValue(re, im));
                    }
                    else
                    {
                        builder.Add(NumericsHelpers.FromDecimal(NumericsHelpers.ToDecimal(elem, "polyder", span) * deg));
                    }
                }
            }
        }
        else if (useFloat64)
        {
            for (var i = 0; i < n; i++)
            {
                var elem = coeffs.ElementAt(i);
                var isFloat = elem is ScalarValue { IsFloat: true };
                var c = NumericsHelpers.ToDouble(elem, "polyder", span);
                builder.Add(NumericsHelpers.FromDouble(c * (n - i), span, useFloat64: true, isFloat: isFloat, tightenIntegral: !isFloat));
            }
        }
        else
        {
            for (var i = 0; i < n; i++)
            {
                var elem = coeffs.ElementAt(i);
                var isFloat = elem is ScalarValue { IsFloat: true };
                var c = NumericsHelpers.ToDecimal(elem, "polyder", span);
                builder.Add(NumericsHelpers.FromDecimal(c * (n - i), isFloat: isFloat, tightenIntegral: !isFloat));
            }
        }

        return new VectorValue(builder.MoveToImmutable()) { Unit = coeffs.Unit };
    }

    /// <summary>
    /// Computes the antiderivative of polynomial <c>[c_n, ..., c_0]</c> with zero
    /// integration constant, returning <c>[c_n/(n+1), ..., c_0, 0]</c>.
    /// Preserves <paramref name="coeffsArg"/>'s unit.
    /// </summary>
    /// <param name="coeffsArg">Descending-power coefficient vector.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <returns>Antiderivative coefficient vector.</returns>
    public static CalcValue Polyint(CalcValue coeffsArg, SourceSpan span, bool useFloat64 = false)
    {
        if (coeffsArg is not VectorValue coeffs)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"polyint requires a coefficient vector, not {NumericsHelpers.DescribeType(coeffsArg)}");
        }

        if (coeffs.Length == 0)
        {
            return new VectorValue([new IntegerValue(0)]) { Unit = coeffs.Unit };
        }

        var n = coeffs.Length;
        var hasComplex = NumericsHelpers.HasComplex(coeffs);
        var builder = ImmutableArray.CreateBuilder<CalcValue>(n + 1);

        if (hasComplex)
        {
            if (useFloat64)
            {
                for (var i = 0; i < n; i++)
                {
                    var c = NumericsHelpers.ToComplex(coeffs.ElementAt(i), "polyint", span);
                    builder.Add(NumericsHelpers.FromComplex(c / (n - i), span, useFloat64: true));
                }
            }
            else
            {
                for (var i = 0; i < n; i++)
                {
                    var power = (decimal)(n - i);
                    var elem = coeffs.ElementAt(i);
                    if (elem is ComplexValue z)
                    {
                        var re = z.Real / power;
                        var im = z.Imaginary / power;
                        builder.Add(im == 0m ? NumericsHelpers.FromDecimal(re) : new ComplexValue(re, im));
                    }
                    else
                    {
                        builder.Add(NumericsHelpers.FromDecimal(NumericsHelpers.ToDecimal(elem, "polyint", span) / power));
                    }
                }
            }
        }
        else if (useFloat64)
        {
            for (var i = 0; i < n; i++)
            {
                var c = NumericsHelpers.ToDouble(coeffs.ElementAt(i), "polyint", span);
                builder.Add(NumericsHelpers.FromDouble(c / (n - i), span, useFloat64: true, isFloat: true, tightenIntegral: true));
            }
        }
        else
        {
            for (var i = 0; i < n; i++)
            {
                var c = NumericsHelpers.ToDecimal(coeffs.ElementAt(i), "polyint", span);
                builder.Add(NumericsHelpers.FromDecimal(c / (n - i)));
            }
        }

        builder.Add(new IntegerValue(0));
        return new VectorValue(builder.MoveToImmutable()) { Unit = coeffs.Unit };
    }

    /// <summary>
    /// Computes all real and complex roots of polynomial <c>[c_n, ..., c_0]</c> using
    /// Aberth–Ehrlich simultaneous iteration with cubic convergence. Strips leading zeros,
    /// factors out zero roots, and returns a dimensionless <see cref="VectorValue"/>.
    /// Constant or zero polynomials return <c>[]</c>.
    /// </summary>
    /// <param name="coeffsArg">Descending-power coefficient vector.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>Vector of polynomial roots.</returns>
    public static CalcValue Polyroots(
        CalcValue coeffsArg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var raw = NumericsHelpers.RequireComplexVector(coeffsArg, "polyroots", span, out _);

        // Strip leading zeros
        var start = 0;
        while (start < raw.Length && Complex.Abs(raw[start]) == 0d)
        {
            start++;
        }

        var len = raw.Length - start;
        if (len <= 1)
        {
            return new VectorValue([]);
        }

        // Factor out trailing zero roots
        var end = raw.Length - 1;
        var zeroRoots = 0;
        while (end > start && Complex.Abs(raw[end]) == 0d)
        {
            zeroRoots++;
            end--;
        }

        var reducedLen = end - start + 1;
        var roots = new List<Complex>(len - 1);
        for (var i = 0; i < zeroRoots; i++)
        {
            roots.Add(Complex.Zero);
        }

        if (reducedLen >= 2)
        {
            // Normalize to monic polynomial: a[0] = 1, a[1..d]
            var d = reducedLen - 1;
            var lead = raw[start];
            var a = new Complex[d + 1];
            a[0] = Complex.One;
            var isRealPoly = Math.Abs(lead.Imaginary) == 0d;
            for (var i = 1; i <= d; i++)
            {
                a[i] = raw[start + i] / lead;
                if (Math.Abs(raw[start + i].Imaginary) > 0d)
                {
                    isRealPoly = false;
                }
            }

            if (d == 1)
            {
                roots.Add(-a[1]);
            }
            else if (d == 2)
            {
                var disc = Complex.Sqrt((a[1] * a[1]) - (4d * a[2]));
                roots.Add(0.5d * (-a[1] + disc));
                roots.Add(0.5d * (-a[1] - disc));
            }
            else
            {
                var solved = AberthEhrlich(a, cancellation);
                for (var i = 0; i < solved.Length; i++)
                {
                    var r = solved[i];
                    if (isRealPoly && Math.Abs(r.Imaginary) <= 1e-10 * Math.Max(1d, Math.Abs(r.Real)))
                    {
                        var realCand = new Complex(r.Real, 0d);
                        if (Complex.Abs(EvalPoly(a, realCand)) <= 10d * Complex.Abs(EvalPoly(a, r)) + 1e-12)
                        {
                            r = realCand;
                        }
                    }

                    roots.Add(r);
                }
            }
        }

        // Deterministic sort: descending |z|, then descending Re, then descending Im
        roots.Sort((x, y) =>
        {
            var magDiff = Complex.Abs(y) - Complex.Abs(x);
            if (Math.Abs(magDiff) > 1e-11)
            {
                return magDiff > 0d ? 1 : -1;
            }

            var reDiff = y.Real - x.Real;
            if (Math.Abs(reDiff) > 1e-11)
            {
                return reDiff > 0d ? 1 : -1;
            }

            return y.Imaginary.CompareTo(x.Imaginary);
        });

        var maxRoot = 0d;
        foreach (var r in roots)
        {
            var mag = Complex.Abs(r);
            if (mag > maxRoot)
            {
                maxRoot = mag;
            }
        }

        var snap = 1e-12 * Math.Max(1d, maxRoot);
        return NumericsHelpers.VectorFromComplexes(
            [.. roots], span, useFloat64,
            zeroSnapTol: snap,
            collapseReal: true,
            unit: null);
    }

    /// <summary>
    /// Computes the least-squares polynomial fit of degree <paramref name="degArg"/> to
    /// data points <c>(xs, ys)</c> via column-scaled Vandermonde matrix and Householder QR
    /// (<see cref="MatrixDecompositions.SolveLeastSquaresVector"/>). Returns descending-power
    /// coefficients of length <c>deg + 1</c> carrying <paramref name="ysArg"/>'s unit.
    /// </summary>
    /// <param name="xsArg">Dimensionless sample x-coordinates.</param>
    /// <param name="ysArg">Sample y-values (may carry a unit).</param>
    /// <param name="degArg">Polynomial degree (<c>0 &lt;= deg &lt; length(xs)</c>).</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>Descending-power coefficient vector of length <c>deg + 1</c>.</returns>
    public static CalcValue Polyfit(
        CalcValue xsArg,
        CalcValue ysArg,
        CalcValue degArg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var xs = NumericsHelpers.RequireRealVector(xsArg, "polyfit", span, out var xVec);
        var ys = NumericsHelpers.RequireRealVector(ysArg, "polyfit", span, out var yVec);
        var deg = NumericsHelpers.RequireInt(degArg, "polyfit", "deg", span);

        if (xVec.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch, span,
                $"polyfit requires dimensionless x-coordinates, got unit '{xVec.Unit.Value.DisplayName}'",
                hint: "strip units from xs before fitting a polynomial");
        }

        if (xs.Length != ys.Length)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"polyfit requires xs and ys of equal length, got {xs.Length} and {ys.Length}");
        }

        if (xs.Length == 0)
        {
            throw new CalcError(
                ErrorKind.EmptyCollection, span,
                "polyfit requires non-empty xs and ys vectors");
        }

        if (deg < 0 || deg >= xs.Length)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                $"polyfit degree {deg} must satisfy 0 <= deg < length(xs) ({xs.Length})");
        }

        var m = xs.Length;
        var cols = deg + 1;

        // Scale x by max(|x|) so Vandermonde columns stay well-conditioned
        var xScale = 0d;
        for (var i = 0; i < m; i++)
        {
            var abs = Math.Abs(xs[i]);
            if (abs > xScale)
            {
                xScale = abs;
            }
        }

        if (xScale == 0d)
        {
            xScale = 1d;
        }

        var vander = new double[m, cols];
        for (var i = 0; i < m; i++)
        {
            var u = xs[i] / xScale;
            var pow = 1d;
            for (var j = deg; j >= 0; j--)
            {
                vander[i, j] = pow;
                pow *= u;
            }
        }

        var scaledCoeffs = MatrixDecompositions.SolveLeastSquaresVector(vander, ys, cancellation);

        // Unscale: c[j] = scaledCoeffs[j] / xScale^(deg - j)
        var coeffs = new double[cols];
        var div = 1d;
        var maxCoeff = 0d;
        for (var j = deg; j >= 0; j--)
        {
            coeffs[j] = scaledCoeffs[j] / div;
            var abs = Math.Abs(coeffs[j]);
            if (abs > maxCoeff)
            {
                maxCoeff = abs;
            }

            div *= xScale;
        }

        return NumericsHelpers.VectorFromDoubles(
            coeffs, span, useFloat64,
            zeroSnapTol: 1e-12 * Math.Max(1d, maxCoeff),
            unit: yVec.Unit);
    }

    private static CalcValue EvalSingle(
        VectorValue coeffs, CalcValue x, SourceSpan span, bool useFloat64)
    {
        if (coeffs.Length == 0)
        {
            // Validate x is numeric
            _ = NumericsHelpers.ToComplex(x, "polyval", span);
            return new IntegerValue(0);
        }

        var hasComplex = x is ComplexValue || NumericsHelpers.HasComplex(coeffs);
        if (hasComplex)
        {
            if (useFloat64)
            {
                var xv = NumericsHelpers.ToComplex(x, "polyval", span);
                var acc = Complex.Zero;
                for (var i = 0; i < coeffs.Length; i++)
                {
                    acc = (acc * xv) + NumericsHelpers.ToComplex(coeffs.ElementAt(i), "polyval", span);
                }

                return NumericsHelpers.FromComplex(acc, span, useFloat64: true);
            }

            var (xr, xi) = x is ComplexValue zx
                ? (zx.Real, zx.Imaginary)
                : (NumericsHelpers.ToDecimal(x, "polyval", span), 0m);
            decimal ar = 0m;
            decimal ai = 0m;
            for (var i = 0; i < coeffs.Length; i++)
            {
                var (cr, ci) = coeffs.ElementAt(i) is ComplexValue zc
                    ? (zc.Real, zc.Imaginary)
                    : (NumericsHelpers.ToDecimal(coeffs.ElementAt(i), "polyval", span), 0m);
                var nr = (ar * xr) - (ai * xi) + cr;
                var ni = (ar * xi) + (ai * xr) + ci;
                ar = nr;
                ai = ni;
            }

            return ai == 0m ? NumericsHelpers.FromDecimal(ar) : new ComplexValue(ar, ai);
        }

        if (useFloat64)
        {
            var xv = NumericsHelpers.ToDouble(x, "polyval", span);
            var isFloat = x is ScalarValue { IsFloat: true };
            var acc = 0d;
            for (var i = 0; i < coeffs.Length; i++)
            {
                var cElem = coeffs.ElementAt(i);
                isFloat |= cElem is ScalarValue { IsFloat: true };
                acc = (acc * xv) + NumericsHelpers.ToDouble(cElem, "polyval", span);
            }

            return NumericsHelpers.FromDouble(acc, span, useFloat64: true, isFloat: isFloat, tightenIntegral: !isFloat);
        }

        var xd = NumericsHelpers.ToDecimal(x, "polyval", span);
        var anyFloat = x is ScalarValue { IsFloat: true };
        var dAcc = 0m;
        for (var i = 0; i < coeffs.Length; i++)
        {
            var cElem = coeffs.ElementAt(i);
            anyFloat |= cElem is ScalarValue { IsFloat: true };
            dAcc = (dAcc * xd) + NumericsHelpers.ToDecimal(cElem, "polyval", span);
        }

        return NumericsHelpers.FromDecimal(dAcc, isFloat: anyFloat, tightenIntegral: !anyFloat);
    }

    // Aberth–Ehrlich simultaneous iteration for monic polynomial a[0]*z^d + ... + a[d] (a[0] = 1).
    private static Complex[] AberthEhrlich(Complex[] a, CancellationToken cancellation)
    {
        var d = a.Length - 1;
        // Center at mean of roots -a[1]/d and initialize on asymmetric circle of Cauchy radius
        var center = -a[1] / d;
        var maxCoeff = 0d;
        for (var i = 1; i <= d; i++)
        {
            var mag = Complex.Abs(a[i]);
            if (mag > maxCoeff)
            {
                maxCoeff = mag;
            }
        }

        var radius = Math.Max(0.5d, Math.Pow(Complex.Abs(a[d]), 1d / d));
        radius = Math.Min(radius, 1d + maxCoeff);
        if (!double.IsFinite(radius) || radius == 0d)
        {
            radius = 1d;
        }

        var z = new Complex[d];
        for (var k = 0; k < d; k++)
        {
            var angle = (2d * Math.PI * k / d) + 0.123456789d;
            var r = radius * (1d + (0.013d * (k % 5)));
            z[k] = center + Complex.FromPolarCoordinates(r, angle);
        }

        const int maxIter = 500;
        for (var iter = 0; iter < maxIter; iter++)
        {
            cancellation.ThrowIfCancellationRequested();
            var maxStep = 0d;

            for (var k = 0; k < d; k++)
            {
                var zk = z[k];
                // Simultaneous Horner evaluation of P(zk) and P'(zk)
                var p = a[0];
                var dp = Complex.Zero;
                for (var i = 1; i <= d; i++)
                {
                    dp = (dp * zk) + p;
                    p = (p * zk) + a[i];
                }

                if (Complex.Abs(p) == 0d)
                {
                    continue;
                }

                Complex newton;
                if (Complex.Abs(dp) < 1e-30)
                {
                    newton = Complex.FromPolarCoordinates(1e-3 * Math.Max(1d, Complex.Abs(zk)), 0.7d * (k + 1));
                }
                else
                {
                    newton = p / dp;
                }

                var repulsion = Complex.Zero;
                for (var j = 0; j < d; j++)
                {
                    if (j == k)
                    {
                        continue;
                    }

                    var diff = zk - z[j];
                    if (Complex.Abs(diff) > 1e-30)
                    {
                        repulsion += Complex.One / diff;
                    }
                }

                var denom = Complex.One - (newton * repulsion);
                var delta = Complex.Abs(denom) > 1e-30 ? newton / denom : newton;
                z[k] -= delta;

                var relStep = Complex.Abs(delta) / Math.Max(1d, Complex.Abs(z[k]));
                if (relStep > maxStep)
                {
                    maxStep = relStep;
                }
            }

            if (maxStep <= 1e-14)
            {
                break;
            }
        }

        return z;
    }

    private static Complex EvalPoly(Complex[] a, Complex x)
    {
        var acc = a[0];
        for (var i = 1; i < a.Length; i++)
        {
            acc = (acc * x) + a[i];
        }

        return acc;
    }
}
