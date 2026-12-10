using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Functions;

public static partial class BuiltinFunctions
{
    // -------------------------------------------------------------------------
    // P6-003: Special functions — gamma, lgamma, erf, erfc, beta
    // -------------------------------------------------------------------------

    // Paul Godfrey's Lanczos coefficients for g = 7, n = 9 (~15.5 significant digits).
    private static readonly double[] LanczosCoefs =
    [
        0.99999999999980993227684700473478,
        676.520368121885098567009190444019,
        -1259.13921672240287047156078755283,
        771.3234287776530788486528258894,
        -176.61502916214059906584551354,
        12.507343278686904814458936853,
        -0.13857109526572011689554707,
        9.984369578019570859563e-6,
        1.50563273514931155834e-7,
    ];

    private const double HalfLogTwoPi = 0.91893853320467274178032973640562;
    private static readonly double TwoOverSqrtPi = 2d / Math.Sqrt(Math.PI);
    private static readonly double OneOverSqrtPi = 1d / Math.Sqrt(Math.PI);

    /// <summary>
    /// Euler's Gamma function <c>Γ(x)</c>. Exact on positive integers within decimal range;
    /// uses Lanczos approximation with Euler reflection otherwise. Dimensionless only.
    /// </summary>
    private static CalcValue Gamma(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        if (arg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(arg, "gamma", "argument", span);

        if (!useFloat64)
        {
            var dx = ToDecimal(arg, span);
            if (dx <= 0m && dx == Math.Truncate(dx))
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "gamma is undefined at zero and negative integers",
                    hint: "gamma has poles at 0, -1, -2, ...");
            }

            // Exact integer factorial path: gamma(n) = (n - 1)! for 1 <= n <= 28.
            if (dx >= 1m && dx == Math.Truncate(dx))
            {
                if (dx > 28m)
                {
                    throw new CalcError(
                        ErrorKind.Overflow,
                        span,
                        "gamma result exceeds the decimal range",
                        hint: "use lgamma for large arguments or --float64");
                }

                var n = (int)dx;
                decimal fact = 1m;
                for (var k = 2; k < n; k++)
                {
                    fact *= k;
                }

                return FromCountingResult(fact);
            }

            var val = GammaCore((double)dx);
            return FromDoubleSafe(val, span);
        }

        var x = ToBinary64(arg, span);
        if (x <= 0d && x == Math.Truncate(x))
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "gamma is undefined at zero and negative integers",
                hint: "gamma has poles at 0, -1, -2, ...");
        }

        // Exact small-integer factorial path for double precision.
        if (x >= 1d && x <= 23d && x == Math.Truncate(x))
        {
            var n = (int)x;
            double fact = 1d;
            for (var k = 2; k < n; k++)
            {
                fact *= k;
            }

            return FromBinary64(fact, span, tightenIntegral: true);
        }

        return FromBinary64(GammaCore(x), span, tightenIntegral: true);
    }

    /// <summary>
    /// Natural logarithm of <c>|Γ(x)|</c>. Handles large positive arguments without overflowing
    /// <c>gamma(x)</c>. Domain error at zero and negative integers. Dimensionless only.
    /// </summary>
    private static CalcValue Lgamma(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        if (arg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(arg, "lgamma", "argument", span);

        var x = useFloat64 ? ToBinary64(arg, span) : (double)ToDecimal(arg, span);
        if (x <= 0d && x == Math.Truncate(x))
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "lgamma is undefined at zero and negative integers",
                hint: "lgamma has poles at 0, -1, -2, ...");
        }

        if (x == 1d || x == 2d)
        {
            return new IntegerValue(0);
        }

        var result = LgammaCore(x);
        return useFloat64
            ? FromBinary64(result, span, tightenIntegral: true)
            : FromDoubleSafe(result, span);
    }

    /// <summary>Gauss error function <c>erf(x)</c>. Dimensionless only.</summary>
    private static CalcValue Erf(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        if (arg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(arg, "erf", "argument", span);

        var x = useFloat64 ? ToBinary64(arg, span) : (double)ToDecimal(arg, span);
        var result = ErfCore(x);
        return useFloat64
            ? FromBinary64(result, span, tightenIntegral: true)
            : FromDoubleSafe(result, span);
    }

    /// <summary>Complementary error function <c>erfc(x) = 1 - erf(x)</c> without tail cancellation. Dimensionless only.</summary>
    private static CalcValue Erfc(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        if (arg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(arg, "erfc", "argument", span);

        var x = useFloat64 ? ToBinary64(arg, span) : (double)ToDecimal(arg, span);
        var result = ErfcCore(x);
        return useFloat64
            ? FromBinary64(result, span, tightenIntegral: true)
            : FromDoubleSafe(result, span);
    }

    /// <summary>
    /// Euler Beta function <c>B(a, b) = Γ(a)Γ(b)/Γ(a + b)</c>, computed via <c>lgamma</c> to
    /// avoid intermediate overflow. Dimensionless only.
    /// </summary>
    private static CalcValue Beta(CalcValue aArg, CalcValue bArg, SourceSpan span, bool useFloat64 = false)
    {
        if (aArg is NaNValue || bArg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(aArg, "beta", "first argument", span);
        RequireDimensionlessArgument(bArg, "beta", "second argument", span);

        var a = useFloat64 ? ToBinary64(aArg, span) : (double)ToDecimal(aArg, span);
        var b = useFloat64 ? ToBinary64(bArg, span) : (double)ToDecimal(bArg, span);

        if ((a <= 0d && a == Math.Truncate(a)) || (b <= 0d && b == Math.Truncate(b)))
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "beta is undefined when either argument is zero or a negative integer");
        }

        var ab = a + b;
        if (ab <= 0d && ab == Math.Truncate(ab))
        {
            // Pole in denominator Γ(a+b) with finite numerator => 0.
            return new IntegerValue(0);
        }

        if (a == 1d && b == 1d)
        {
            return new IntegerValue(1);
        }

        var sign = GammaSign(a) * GammaSign(b) * GammaSign(ab);
        var val = sign * Math.Exp(LgammaCore(a) + LgammaCore(b) - LgammaCore(ab));
        return useFloat64
            ? FromBinary64(val, span, tightenIntegral: true)
            : FromDoubleSafe(val, span);
    }

    // -------------------------------------------------------------------------
    // Core numerical kernels (shared with DistributionFunctions)
    // -------------------------------------------------------------------------

    internal static double LgammaCore(double x)
    {
        if (x < 0.5)
        {
            // Reflection formula: ln|Γ(x)| = ln(π) - ln|sin(πx)| - ln|Γ(1-x)|
            var frac = x - Math.Floor(x);
            var sinPiX = Math.Sin(Math.PI * frac);
            return Math.Log(Math.PI / Math.Abs(sinPiX)) - LgammaCore(1d - x);
        }

        var z = x - 1d;
        var sum = LanczosCoefs[0];
        for (var i = 1; i < LanczosCoefs.Length; i++)
        {
            sum += LanczosCoefs[i] / (z + i);
        }

        var t = z + 7.5;
        return HalfLogTwoPi + (z + 0.5) * Math.Log(t) - t + Math.Log(sum);
    }

    internal static double GammaCore(double x)
    {
        if (x < 0.5)
        {
            var frac = x - Math.Floor(x);
            var sinPiX = Math.Sin(Math.PI * frac);
            var sign = GammaSign(x);
            return sign * Math.PI / (Math.Abs(sinPiX) * Math.Exp(LgammaCore(1d - x)));
        }

        return Math.Exp(LgammaCore(x));
    }

    private static double GammaSign(double x)
    {
        if (x > 0d)
        {
            return 1d;
        }

        // On (-1, 0): floor = -1 (odd) => negative; on (-2, -1): floor = -2 (even) => positive.
        var floor = (long)Math.Floor(x);
        return (floor & 1L) == 0L ? 1d : -1d;
    }

    /// <summary>
    /// Full double-precision <c>erf(x)</c>. Uses positive-term Kummer series for <c>|x| &lt; 1.2</c>
    /// and Laplace continued fraction for <c>erfc(|x|)</c> otherwise.
    /// </summary>
    internal static double ErfCore(double x)
    {
        if (x == 0d)
        {
            return 0d;
        }

        var sign = x < 0d ? -1d : 1d;
        var ax = Math.Abs(x);
        if (ax >= 6d)
        {
            return sign;
        }

        if (ax < 1.2)
        {
            return sign * ErfKummerSeries(ax);
        }

        return sign * (1d - ErfcLaplaceCf(ax));
    }

    /// <summary>
    /// Full double-precision <c>erfc(x)</c> without catastrophic tail cancellation.
    /// </summary>
    internal static double ErfcCore(double x)
    {
        if (x == 0d)
        {
            return 1d;
        }

        if (x < 0d)
        {
            return 2d - ErfcCore(-x);
        }

        if (x >= 27.3)
        {
            return 0d;
        }

        if (x < 1.2)
        {
            return 1d - ErfKummerSeries(x);
        }

        return ErfcLaplaceCf(x);
    }

    // erf(x) = (2/sqrt(pi)) * exp(-x^2) * sum_{n=0..inf} (2^n * x^(2n+1)) / (2n+1)!!
    // All terms are strictly positive for x > 0 (zero alternating-sign cancellation).
    private static double ErfKummerSeries(double x)
    {
        var twoX2 = 2d * x * x;
        var term = x;
        var sum = term;
        for (var n = 1; n <= 100; n++)
        {
            term *= twoX2 / (2 * n + 1);
            sum += term;
            if (term <= sum * 1e-16)
            {
                break;
            }
        }

        return TwoOverSqrtPi * Math.Exp(-x * x) * sum;
    }

    // Laplace continued fraction for erfc(x), x >= 1.2:
    // erfc(x) = (exp(-x^2) / sqrt(pi)) / (x + 0.5/(x + 1.0/(x + 1.5/(x + ...))))
    // Evaluated via Modified Lentz's method.
    private static double ErfcLaplaceCf(double x)
    {
        const double tiny = 1e-30;
        var f = x;
        var c = f;
        var d = 0d;
        for (var k = 1; k <= 200; k++)
        {
            var a = k * 0.5;
            d = x + a * d;
            if (Math.Abs(d) < tiny)
            {
                d = tiny;
            }

            c = x + a / c;
            if (Math.Abs(c) < tiny)
            {
                c = tiny;
            }

            d = 1d / d;
            var delta = c * d;
            f *= delta;
            if (Math.Abs(delta - 1d) < 1e-15)
            {
                break;
            }
        }

        return Math.Exp(-x * x) * OneOverSqrtPi / f;
    }
}
