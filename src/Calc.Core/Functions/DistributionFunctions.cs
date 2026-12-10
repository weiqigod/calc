using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Functions;

public static partial class BuiltinFunctions
{
    // -------------------------------------------------------------------------
    // P6-006: Probability distributions
    //   normPdf, normCdf, normInv, binomPmf, poissonPmf, tCdf
    // All dimensionless only; propagate NaN.
    // -------------------------------------------------------------------------

    private static readonly double SqrtTwoPi = Math.Sqrt(2d * Math.PI);
    private static readonly double SqrtTwo = Math.Sqrt(2d);

    /// <summary>Normal probability density function <c>normPdf(x, mu, sigma)</c>. Requires <c>sigma &gt; 0</c>.</summary>
    private static CalcValue NormPdf(
        CalcValue xArg, CalcValue muArg, CalcValue sigmaArg, SourceSpan span, bool useFloat64 = false)
    {
        if (xArg is NaNValue || muArg is NaNValue || sigmaArg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(xArg, "normPdf", "x", span);
        RequireDimensionlessArgument(muArg, "normPdf", "mean", span);
        RequireDimensionlessArgument(sigmaArg, "normPdf", "standard deviation", span);

        var x = useFloat64 ? ToBinary64(xArg, span) : (double)ToDecimal(xArg, span);
        var mu = useFloat64 ? ToBinary64(muArg, span) : (double)ToDecimal(muArg, span);
        var sigma = useFloat64 ? ToBinary64(sigmaArg, span) : (double)ToDecimal(sigmaArg, span);

        if (sigma <= 0d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'normPdf' requires sigma > 0",
                hint: "standard deviation sigma must be strictly positive");
        }

        var z = (x - mu) / sigma;
        var pdf = Math.Exp(-0.5 * z * z) / (sigma * SqrtTwoPi);
        return useFloat64
            ? FromBinary64(pdf, span, tightenIntegral: true)
            : FromDoubleSafe(pdf, span);
    }

    /// <summary>
    /// Normal cumulative distribution function <c>normCdf(x, mu, sigma)</c>, computed as
    /// <c>0.5 * erfc(-(x - mu) / (sigma * sqrt(2)))</c> for full left-tail accuracy.
    /// </summary>
    private static CalcValue NormCdf(
        CalcValue xArg, CalcValue muArg, CalcValue sigmaArg, SourceSpan span, bool useFloat64 = false)
    {
        if (xArg is NaNValue || muArg is NaNValue || sigmaArg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(xArg, "normCdf", "x", span);
        RequireDimensionlessArgument(muArg, "normCdf", "mean", span);
        RequireDimensionlessArgument(sigmaArg, "normCdf", "standard deviation", span);

        var x = useFloat64 ? ToBinary64(xArg, span) : (double)ToDecimal(xArg, span);
        var mu = useFloat64 ? ToBinary64(muArg, span) : (double)ToDecimal(muArg, span);
        var sigma = useFloat64 ? ToBinary64(sigmaArg, span) : (double)ToDecimal(sigmaArg, span);

        if (sigma <= 0d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'normCdf' requires sigma > 0",
                hint: "standard deviation sigma must be strictly positive");
        }

        var z = (x - mu) / (sigma * SqrtTwo);
        var cdf = 0.5 * ErfcCore(-z);
        return useFloat64
            ? FromBinary64(cdf, span, tightenIntegral: true)
            : FromDoubleSafe(cdf, span);
    }

    /// <summary>
    /// Inverse normal CDF (probit) <c>normInv(p, mu, sigma)</c>, using Acklam's rational
    /// approximation refined with a Halley iteration for full double precision.
    /// Requires <c>0 &lt; p &lt; 1</c> and <c>sigma &gt; 0</c>.
    /// </summary>
    private static CalcValue NormInv(
        CalcValue pArg, CalcValue muArg, CalcValue sigmaArg, SourceSpan span, bool useFloat64 = false)
    {
        if (pArg is NaNValue || muArg is NaNValue || sigmaArg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(pArg, "normInv", "probability", span);
        RequireDimensionlessArgument(muArg, "normInv", "mean", span);
        RequireDimensionlessArgument(sigmaArg, "normInv", "standard deviation", span);

        var p = useFloat64 ? ToBinary64(pArg, span) : (double)ToDecimal(pArg, span);
        var mu = useFloat64 ? ToBinary64(muArg, span) : (double)ToDecimal(muArg, span);
        var sigma = useFloat64 ? ToBinary64(sigmaArg, span) : (double)ToDecimal(sigmaArg, span);

        if (sigma <= 0d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'normInv' requires sigma > 0",
                hint: "standard deviation sigma must be strictly positive");
        }

        if (p <= 0d || p >= 1d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'normInv' requires 0 < p < 1",
                hint: "probability p must lie strictly inside (0, 1)");
        }

        var z = StandardNormalQuantile(p);
        var result = mu + sigma * z;
        return useFloat64
            ? FromBinary64(result, span, tightenIntegral: true)
            : FromDoubleSafe(result, span);
    }

    /// <summary>
    /// Binomial probability mass function <c>binomPmf(k, n, p)</c>, computed in log-space via
    /// <c>lgamma</c> to avoid factorial overflow. Rejects non-integer <c>k</c>/<c>n</c>,
    /// <c>n &lt; 0</c>, or <c>p</c> outside <c>[0, 1]</c>; returns <c>0</c> for integer
    /// <c>k &lt; 0</c> or <c>k &gt; n</c>.
    /// </summary>
    private static CalcValue BinomPmf(
        CalcValue kArg, CalcValue nArg, CalcValue pArg, SourceSpan span, bool useFloat64 = false)
    {
        if (kArg is NaNValue || nArg is NaNValue || pArg is NaNValue)
        {
            return new NaNValue();
        }

        var k = ToInteger(kArg, span, "binomPmf");
        var n = ToInteger(nArg, span, "binomPmf");
        RequireDimensionlessArgument(pArg, "binomPmf", "probability", span);
        var p = useFloat64 ? ToBinary64(pArg, span) : (double)ToDecimal(pArg, span);

        if (n < 0L)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'binomPmf' requires n >= 0",
                hint: "number of trials n must be a non-negative integer");
        }

        if (p < 0d || p > 1d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'binomPmf' requires 0 <= p <= 1",
                hint: "success probability p must lie in [0, 1]");
        }

        if (k < 0L || k > n)
        {
            return new IntegerValue(0);
        }

        if (p == 0d)
        {
            return new IntegerValue(k == 0L ? 1 : 0);
        }

        if (p == 1d)
        {
            return new IntegerValue(k == n ? 1 : 0);
        }

        var logPmf = LgammaCore(n + 1d) - LgammaCore(k + 1d) - LgammaCore(n - k + 1d)
            + k * Math.Log(p) + (n - k) * Math.Log(1d - p);
        var pmf = Math.Exp(logPmf);
        return useFloat64
            ? FromBinary64(pmf, span, tightenIntegral: true)
            : FromDoubleSafe(pmf, span);
    }

    /// <summary>
    /// Poisson probability mass function <c>poissonPmf(k, lambda)</c>, computed in log-space via
    /// <c>lgamma</c>. Rejects non-integer <c>k</c> or <c>lambda &lt; 0</c>; returns <c>0</c>
    /// for negative integer <c>k</c>.
    /// </summary>
    private static CalcValue PoissonPmf(
        CalcValue kArg, CalcValue lambdaArg, SourceSpan span, bool useFloat64 = false)
    {
        if (kArg is NaNValue || lambdaArg is NaNValue)
        {
            return new NaNValue();
        }

        var k = ToInteger(kArg, span, "poissonPmf");
        RequireDimensionlessArgument(lambdaArg, "poissonPmf", "rate", span);
        var lambda = useFloat64 ? ToBinary64(lambdaArg, span) : (double)ToDecimal(lambdaArg, span);

        if (lambda < 0d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'poissonPmf' requires lambda >= 0",
                hint: "rate parameter lambda must be non-negative");
        }

        if (k < 0L)
        {
            return new IntegerValue(0);
        }

        if (lambda == 0d)
        {
            return new IntegerValue(k == 0L ? 1 : 0);
        }

        var logPmf = k * Math.Log(lambda) - lambda - LgammaCore(k + 1d);
        var pmf = Math.Exp(logPmf);
        return useFloat64
            ? FromBinary64(pmf, span, tightenIntegral: true)
            : FromDoubleSafe(pmf, span);
    }

    /// <summary>
    /// Student's t cumulative distribution function <c>tCdf(x, df)</c> for <c>df &gt; 0</c>,
    /// computed via the regularized incomplete beta function <c>I_u(df/2, 1/2)</c>.
    /// </summary>
    private static CalcValue TCdf(
        CalcValue xArg, CalcValue dfArg, SourceSpan span, bool useFloat64 = false)
    {
        if (xArg is NaNValue || dfArg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(xArg, "tCdf", "x", span);
        RequireDimensionlessArgument(dfArg, "tCdf", "degrees of freedom", span);

        var x = useFloat64 ? ToBinary64(xArg, span) : (double)ToDecimal(xArg, span);
        var df = useFloat64 ? ToBinary64(dfArg, span) : (double)ToDecimal(dfArg, span);

        if (df <= 0d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'tCdf' requires df > 0",
                hint: "degrees of freedom df must be strictly positive");
        }

        if (x == 0d)
        {
            return useFloat64
                ? FromBinary64(0.5d, span, tightenIntegral: true)
                : new ScalarValue(0.5m, IsFloat: true);
        }

        var x2 = x * x;
        var denom = df + x2;
        var u = df / denom;
        var oneMinusU = x2 / denom;
        var ib = RegularizedIncompleteBeta(u, oneMinusU, 0.5 * df, 0.5);
        var cdf = x > 0d ? 1d - 0.5 * ib : 0.5 * ib;
        return useFloat64
            ? FromBinary64(cdf, span, tightenIntegral: true)
            : FromDoubleSafe(cdf, span);
    }

    // -------------------------------------------------------------------------
    // Core numerical helpers
    // -------------------------------------------------------------------------

    // Acklam's rational approximation for standard normal quantile + 1 Halley step.
    private static double StandardNormalQuantile(double p)
    {
        if (p == 0.5d)
        {
            return 0d;
        }

        const double a1 = -3.969683028665376e+01;
        const double a2 = 2.209460984245205e+02;
        const double a3 = -2.759285104469687e+02;
        const double a4 = 1.383577518672690e+02;
        const double a5 = -3.066479806614716e+01;
        const double a6 = 2.506628277459239e+00;

        const double b1 = -5.447609879822406e+01;
        const double b2 = 1.615858368580409e+02;
        const double b3 = -1.556989798598866e+02;
        const double b4 = 6.680131188771972e+01;
        const double b5 = -1.328068155288572e+01;

        const double c1 = -7.784894002430293e-03;
        const double c2 = -3.223964580411365e-01;
        const double c3 = -2.400758277161838e+00;
        const double c4 = -2.549732539343734e+00;
        const double c5 = 4.374664141464968e+00;
        const double c6 = 2.938163982698783e+00;

        const double d1 = 7.784695709041462e-03;
        const double d2 = 3.224671290700398e-01;
        const double d3 = 2.445134137142996e+00;
        const double d4 = 3.754408661907416e+00;

        const double pLow = 0.02425;
        const double pHigh = 1d - pLow;

        double z;
        if (p < pLow)
        {
            var q = Math.Sqrt(-2d * Math.Log(p));
            z = (((((c1 * q + c2) * q + c3) * q + c4) * q + c5) * q + c6)
                / ((((d1 * q + d2) * q + d3) * q + d4) * q + 1d);
        }
        else if (p <= pHigh)
        {
            var q = p - 0.5;
            var r = q * q;
            z = (((((a1 * r + a2) * r + a3) * r + a4) * r + a5) * r + a6) * q
                / (((((b1 * r + b2) * r + b3) * r + b4) * r + b5) * r + 1d);
        }
        else
        {
            var q = Math.Sqrt(-2d * Math.Log(1d - p));
            z = -(((((c1 * q + c2) * q + c3) * q + c4) * q + c5) * q + c6)
                / ((((d1 * q + d2) * q + d3) * q + d4) * q + 1d);
        }

        // Halley refinement step for full ~15-16 digit accuracy.
        var err = 0.5 * ErfcCore(-z / SqrtTwo) - p;
        var u = err * SqrtTwoPi * Math.Exp(0.5 * z * z);
        z -= u / (1d + 0.5 * z * u);
        return z;
    }

    // Regularized incomplete beta I_x(a, b) taking both x and (1 - x) to prevent
    // cancellation when x is very close to 1 (e.g. tCdf with very large df).
    private static double RegularizedIncompleteBeta(double x, double oneMinusX, double a, double b)
    {
        if (x <= 0d)
        {
            return 0d;
        }

        if (oneMinusX <= 0d)
        {
            return 1d;
        }

        var bt = Math.Exp(
            LgammaCore(a + b) - LgammaCore(a) - LgammaCore(b)
            + a * Math.Log(x) + b * Math.Log(oneMinusX));

        if (x < (a + 1d) / (a + b + 2d))
        {
            return bt * BetaContinuedFraction(x, a, b) / a;
        }

        return 1d - bt * BetaContinuedFraction(oneMinusX, b, a) / b;
    }

    // Modified Lentz continued fraction for the incomplete beta function (DLMF 8.17.22).
    private static double BetaContinuedFraction(double x, double a, double b)
    {
        const double tiny = 1e-30;
        const double eps = 3e-15;

        var qab = a + b;
        var qap = a + 1d;
        var qam = a - 1d;

        var c = 1d;
        var d = 1d - qab * x / qap;
        if (Math.Abs(d) < tiny)
        {
            d = tiny;
        }

        d = 1d / d;
        var h = d;

        for (var m = 1; m <= 500; m++)
        {
            var m2 = 2 * m;

            // Even step
            var aa = m * (b - m) * x / ((qam + m2) * (a + m2));
            d = 1d + aa * d;
            if (Math.Abs(d) < tiny) d = tiny;
            c = 1d + aa / c;
            if (Math.Abs(c) < tiny) c = tiny;
            d = 1d / d;
            h *= d * c;

            // Odd step
            aa = -(a + m) * (qab + m) * x / ((a + m2) * (qap + m2));
            d = 1d + aa * d;
            if (Math.Abs(d) < tiny) d = tiny;
            c = 1d + aa / c;
            if (Math.Abs(c) < tiny) c = tiny;
            d = 1d / d;
            var del = d * c;
            h *= del;

            if (Math.Abs(del - 1d) < eps)
            {
                break;
            }
        }

        return h;
    }
}
