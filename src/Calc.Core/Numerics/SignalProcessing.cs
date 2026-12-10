using System.Collections.Immutable;
using System.Numerics;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Numerics;

/// <summary>
/// Phase 8 slice P8-007: Discrete Fourier Transform (<c>fft</c>, <c>ifft</c>) via
/// Cooley–Tukey radix-2 FFT and Bluestein chirp-z transform for arbitrary lengths <c>N</c>
/// (<c>O(N log N)</c>), DFT frequency grid (<c>fftfreq</c> with <c>1/dt</c> → <c>Hz</c>
/// unit normalization), linear convolution (<c>convolve</c>), and window functions
/// (<c>hann</c>, <c>hamming</c>). Zero I/O, pure C#, NativeAOT-safe.
/// </summary>
public static class SignalProcessing
{
    private const long DirectConvolutionThreshold = 4_096;

    /// <summary>
    /// Computes the forward Discrete Fourier Transform of a real or complex vector of any
    /// length <c>N &gt;= 0</c> in <c>O(N log N)</c> time (Cooley–Tukey radix-2 for powers of 2,
    /// Bluestein chirp-z transform for arbitrary lengths). Preserves the vector's unit.
    /// </summary>
    /// <param name="arg">Input signal vector (real or complex).</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>The complex DFT spectrum vector carrying <paramref name="arg"/>'s unit.</returns>
    public static CalcValue Fft(
        CalcValue arg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var input = NumericsHelpers.RequireComplexVector(arg, "fft", span, out var vector);
        if (input.Length == 0)
        {
            return new VectorValue([]) { Unit = vector.Unit };
        }

        var spectrum = ComputeDft(input, inverse: false, cancellation);
        var snap = 1e-13 * MaxMagnitude(spectrum);
        return NumericsHelpers.VectorFromComplexes(
            spectrum, span, useFloat64,
            zeroSnapTol: snap,
            collapseReal: true,
            unit: vector.Unit);
    }

    /// <summary>
    /// Computes the inverse Discrete Fourier Transform (<c>1/N</c> normalized) of a real or
    /// complex vector of any length <c>N &gt;= 0</c>, satisfying <c>ifft (fft v) ≈ v</c>.
    /// Preserves the vector's unit.
    /// </summary>
    /// <param name="arg">Input frequency-domain vector.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>The reconstructed time-domain vector carrying <paramref name="arg"/>'s unit.</returns>
    public static CalcValue Ifft(
        CalcValue arg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var input = NumericsHelpers.RequireComplexVector(arg, "ifft", span, out var vector);
        if (input.Length == 0)
        {
            return new VectorValue([]) { Unit = vector.Unit };
        }

        var timeDomain = ComputeDft(input, inverse: true, cancellation);
        var snap = 1e-13 * MaxMagnitude(timeDomain);
        return NumericsHelpers.VectorFromComplexes(
            timeDomain, span, useFloat64,
            zeroSnapTol: snap,
            collapseReal: true,
            unit: vector.Unit);
    }

    /// <summary>
    /// Returns the Discrete Fourier Transform sample frequencies
    /// <c>[0, 1, ..., floor((n-1)/2), -floor(n/2), ..., -1] / (n * dt)</c>.
    /// Carries unit <c>1 / dt.Unit</c> (normalized to <c>Hz</c> when <paramref name="dtArg"/> is in <c>s</c>).
    /// </summary>
    /// <param name="nArg">Number of samples (<c>n &gt;= 1</c>, dimensionless integer).</param>
    /// <param name="dtArg">Sample spacing (<c>dt &gt; 0</c>, real scalar, optionally unit-bearing).</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="registry">Unit registry used to normalize <c>1/s</c> → <c>Hz</c>.</param>
    /// <returns>Frequency bin vector carrying <c>1 / dt.Unit</c>.</returns>
    public static CalcValue Fftfreq(
        CalcValue nArg,
        CalcValue dtArg,
        SourceSpan span,
        bool useFloat64 = false,
        UnitRegistry? registry = null)
    {
        var n = NumericsHelpers.RequireInt(nArg, "fftfreq", "n", span);
        if (n <= 0)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                $"fftfreq requires a positive integer n >= 1, got {n}");
        }

        NumericsHelpers.ValidateVectorLength(n, "fftfreq", span);

        var dt = NumericsHelpers.ToDouble(dtArg, "fftfreq", span);
        if (dt <= 0d)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                "fftfreq requires a positive sample spacing dt > 0");
        }

        var (freqUnit, fixup) = UnitArithmetic.CombineMultiplicative(
            left: null, dtArg.Unit, sign: -1, span, registry);

        var posCount = ((n - 1) / 2) + 1;
        var builder = ImmutableArray.CreateBuilder<CalcValue>(n);

        if (useFloat64)
        {
            var scale = 1d / (n * dt);
            for (var k = 0; k < n; k++)
            {
                var bin = k < posCount ? k : k - n;
                builder.Add(NumericsHelpers.FromDouble(bin * scale, span, useFloat64: true, isFloat: true, tightenIntegral: true));
            }
        }
        else
        {
            var dtDec = NumericsHelpers.ToDecimal(dtArg, "fftfreq", span);
            var denom = n * dtDec;
            for (var k = 0; k < n; k++)
            {
                var bin = k < posCount ? k : k - n;
                builder.Add(NumericsHelpers.FromDecimal(bin / denom));
            }
        }

        var result = new VectorValue(builder.MoveToImmutable());
        return NumericsHelpers.AttachUnit(result, freqUnit, fixup, span);
    }

    /// <summary>
    /// Computes the full linear convolution of vectors <paramref name="aArg"/> and
    /// <paramref name="bArg"/> (output length <c>len(a) + len(b) - 1</c>), using exact
    /// direct summation for small inputs and FFT-accelerated convolution for large inputs.
    /// Multiplies units <c>a.Unit * b.Unit</c>.
    /// </summary>
    /// <param name="aArg">First non-empty signal vector.</param>
    /// <param name="bArg">Second non-empty signal vector.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <param name="registry">Unit registry for derived-unit normalization.</param>
    /// <returns>The convolved <see cref="VectorValue"/>.</returns>
    public static CalcValue Convolve(
        CalcValue aArg,
        CalcValue bArg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default,
        UnitRegistry? registry = null)
    {
        if (aArg is not VectorValue va)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"convolve requires two vectors, got {NumericsHelpers.DescribeType(aArg)} as first argument");
        }

        if (bArg is not VectorValue vb)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"convolve requires two vectors, got {NumericsHelpers.DescribeType(bArg)} as second argument");
        }

        if (va.Length == 0 || vb.Length == 0)
        {
            throw new CalcError(
                ErrorKind.EmptyCollection, span,
                "convolve requires non-empty vectors");
        }

        var m = va.Length;
        var n = vb.Length;
        var outLen = m + n - 1;
        NumericsHelpers.ValidateVectorLength(outLen, "convolve", span);

        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(
            va.Unit, vb.Unit, sign: +1, span, registry);

        var hasComplex = NumericsHelpers.HasComplex(va) || NumericsHelpers.HasComplex(vb);

        // Exact direct path for small real decimal inputs
        if (!hasComplex && !useFloat64 && (long)m * n <= DirectConvolutionThreshold)
        {
            var aDec = new decimal[m];
            var bDec = new decimal[n];
            for (var i = 0; i < m; i++)
            {
                aDec[i] = NumericsHelpers.ToDecimal(va.ElementAt(i), "convolve", span);
            }

            for (var j = 0; j < n; j++)
            {
                bDec[j] = NumericsHelpers.ToDecimal(vb.ElementAt(j), "convolve", span);
            }

            var outDec = new decimal[outLen];
            for (var i = 0; i < m; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (var j = 0; j < n; j++)
                {
                    outDec[i + j] += aDec[i] * bDec[j];
                }
            }

            var builder = ImmutableArray.CreateBuilder<CalcValue>(outLen);
            for (var i = 0; i < outLen; i++)
            {
                builder.Add(NumericsHelpers.FromDecimal(outDec[i]));
            }

            return NumericsHelpers.AttachUnit(new VectorValue(builder.MoveToImmutable()), unit, fixup, span);
        }

        // Direct or FFT-accelerated path in double / Complex
        if ((long)m * n <= DirectConvolutionThreshold)
        {
            if (hasComplex)
            {
                var a = NumericsHelpers.RequireComplexVector(aArg, "convolve", span, out _);
                var b = NumericsHelpers.RequireComplexVector(bArg, "convolve", span, out _);
                var result = new Complex[outLen];
                for (var i = 0; i < m; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    for (var j = 0; j < n; j++)
                    {
                        result[i + j] += a[i] * b[j];
                    }
                }

                var snap = 1e-13 * MaxMagnitude(result);
                var vec = NumericsHelpers.VectorFromComplexes(result, span, useFloat64, zeroSnapTol: snap, collapseReal: true);
                return NumericsHelpers.AttachUnit(vec, unit, fixup, span);
            }
            else
            {
                var a = NumericsHelpers.RequireRealVector(aArg, "convolve", span, out _);
                var b = NumericsHelpers.RequireRealVector(bArg, "convolve", span, out _);
                var result = new double[outLen];
                for (var i = 0; i < m; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    for (var j = 0; j < n; j++)
                    {
                        result[i + j] += a[i] * b[j];
                    }
                }

                var vec = NumericsHelpers.VectorFromDoubles(result, span, useFloat64);
                return NumericsHelpers.AttachUnit(vec, unit, fixup, span);
            }
        }
        else
        {
            // FFT-accelerated linear convolution via zero-padded power-of-2 radix-2 FFT
            var fftSize = NextPowerOfTwo(outLen);
            var aBuf = new Complex[fftSize];
            var bBuf = new Complex[fftSize];
            for (var i = 0; i < m; i++)
            {
                aBuf[i] = NumericsHelpers.ToComplex(va.ElementAt(i), "convolve", span);
            }

            for (var j = 0; j < n; j++)
            {
                bBuf[j] = NumericsHelpers.ToComplex(vb.ElementAt(j), "convolve", span);
            }

            Radix2FftInPlace(aBuf, inverse: false, cancellation);
            Radix2FftInPlace(bBuf, inverse: false, cancellation);
            for (var i = 0; i < fftSize; i++)
            {
                aBuf[i] *= bBuf[i];
            }

            Radix2FftInPlace(aBuf, inverse: true, cancellation);

            var trimmed = new Complex[outLen];
            Array.Copy(aBuf, trimmed, outLen);
            var snap = 1e-12 * MaxMagnitude(trimmed);

            if (!hasComplex)
            {
                var realOut = new double[outLen];
                for (var i = 0; i < outLen; i++)
                {
                    realOut[i] = trimmed[i].Real;
                }

                var vec = NumericsHelpers.VectorFromDoubles(realOut, span, useFloat64, zeroSnapTol: snap);
                return NumericsHelpers.AttachUnit(vec, unit, fixup, span);
            }

            var cVec = NumericsHelpers.VectorFromComplexes(trimmed, span, useFloat64, zeroSnapTol: snap, collapseReal: true);
            return NumericsHelpers.AttachUnit(cVec, unit, fixup, span);
        }
    }

    /// <summary>
    /// Generates a symmetric Hann window of length <paramref name="nArg"/>:
    /// <c>w[k] = 0.5 * (1 - cos(2*pi*k / (n - 1)))</c> for <c>n &gt; 1</c>,
    /// <c>[1]</c> for <c>n = 1</c>, and <c>[]</c> for <c>n = 0</c>.
    /// </summary>
    /// <param name="nArg">Window length (dimensionless non-negative integer).</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <returns>Dimensionless Hann window vector.</returns>
    public static CalcValue Hann(CalcValue nArg, SourceSpan span, bool useFloat64 = false) =>
        ComputeCosineWindow(nArg, "hann", a0: 0.5d, a1: 0.5d, span, useFloat64);

    /// <summary>
    /// Generates a symmetric Hamming window of length <paramref name="nArg"/>:
    /// <c>w[k] = 0.54 - 0.46 * cos(2*pi*k / (n - 1))</c> for <c>n &gt; 1</c>,
    /// <c>[1]</c> for <c>n = 1</c>, and <c>[]</c> for <c>n = 0</c>.
    /// </summary>
    /// <param name="nArg">Window length (dimensionless non-negative integer).</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <returns>Dimensionless Hamming window vector.</returns>
    public static CalcValue Hamming(CalcValue nArg, SourceSpan span, bool useFloat64 = false) =>
        ComputeCosineWindow(nArg, "hamming", a0: 0.54d, a1: 0.46d, span, useFloat64);

    private static CalcValue ComputeCosineWindow(
        CalcValue nArg, string fn, double a0, double a1, SourceSpan span, bool useFloat64)
    {
        var n = NumericsHelpers.RequireInt(nArg, fn, "n", span);
        if (n < 0)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                $"{fn} requires a non-negative integer length n >= 0, got {n}");
        }

        NumericsHelpers.ValidateVectorLength(n, fn, span);

        if (n == 0)
        {
            return new VectorValue([]);
        }

        if (n == 1)
        {
            return new VectorValue([new IntegerValue(1)]);
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(n);
        var step = 2d * Math.PI / (n - 1);
        for (var k = 0; k < n; k++)
        {
            var val = a0 - (a1 * Math.Cos(step * k));
            builder.Add(NumericsHelpers.FromDouble(val, span, useFloat64, isFloat: true, tightenIntegral: true, zeroSnapTol: 1e-15));
        }

        return new VectorValue(builder.MoveToImmutable());
    }

    // -------------------------------------------------------------------------
    // Core O(N log N) FFT Engine: Cooley–Tukey Radix-2 + Bluestein Chirp-Z
    // -------------------------------------------------------------------------

    private static Complex[] ComputeDft(Complex[] input, bool inverse, CancellationToken cancellation)
    {
        var n = input.Length;
        if (n <= 1)
        {
            return (Complex[])input.Clone();
        }

        if (IsPowerOfTwo(n))
        {
            var buf = (Complex[])input.Clone();
            Radix2FftInPlace(buf, inverse, cancellation);
            return buf;
        }

        return BluesteinFft(input, inverse, cancellation);
    }

    private static void Radix2FftInPlace(Complex[] data, bool inverse, CancellationToken cancellation)
    {
        var n = data.Length;

        // Bit-reversal permutation
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (data[i], data[j]) = (data[j], data[i]);
            }
        }

        var sign = inverse ? 1d : -1d;
        for (var len = 2; len <= n; len <<= 1)
        {
            cancellation.ThrowIfCancellationRequested();
            var half = len >> 1;
            var angleStep = sign * 2d * Math.PI / len;

            for (var i = 0; i < n; i += len)
            {
                for (var j = 0; j < half; j++)
                {
                    var theta = angleStep * j;
                    var w = new Complex(Math.Cos(theta), Math.Sin(theta));
                    var u = data[i + j];
                    var v = data[i + j + half] * w;
                    data[i + j] = u + v;
                    data[i + j + half] = u - v;
                }
            }
        }

        if (inverse)
        {
            var invN = 1d / n;
            for (var i = 0; i < n; i++)
            {
                data[i] *= invN;
            }
        }
    }

    // Bluestein's chirp-z transform: computes exact arbitrary-length DFT in O(N log N)
    // by reducing to a power-of-2 cyclic convolution of size M >= 2*N - 1.
    private static Complex[] BluesteinFft(Complex[] input, bool inverse, CancellationToken cancellation)
    {
        var n = input.Length;
        var m = NextPowerOfTwo((2 * n) - 1);
        var sign = inverse ? 1d : -1d;
        var twoN = 2L * n;

        var chirp = new Complex[n];
        for (var k = 0; k < n; k++)
        {
            var modSq = ((long)k * k) % twoN;
            var angle = sign * Math.PI * modSq / n;
            chirp[k] = new Complex(Math.Cos(angle), Math.Sin(angle));
        }

        var a = new Complex[m];
        var b = new Complex[m];
        b[0] = Complex.One;
        for (var k = 0; k < n; k++)
        {
            a[k] = input[k] * chirp[k];
            if (k > 0)
            {
                var conjChirp = Complex.Conjugate(chirp[k]);
                b[k] = conjChirp;
                b[m - k] = conjChirp;
            }
        }

        Radix2FftInPlace(a, inverse: false, cancellation);
        Radix2FftInPlace(b, inverse: false, cancellation);
        for (var i = 0; i < m; i++)
        {
            a[i] *= b[i];
        }

        Radix2FftInPlace(a, inverse: true, cancellation);

        var output = new Complex[n];
        var scale = inverse ? 1d / n : 1d;
        for (var k = 0; k < n; k++)
        {
            output[k] = a[k] * chirp[k] * scale;
        }

        return output;
    }

    private static bool IsPowerOfTwo(int n) => n > 0 && (n & (n - 1)) == 0;

    private static int NextPowerOfTwo(int n)
    {
        var p = 1;
        while (p < n)
        {
            p <<= 1;
        }

        return p;
    }

    private static double MaxMagnitude(Complex[] data)
    {
        var max = 0d;
        for (var i = 0; i < data.Length; i++)
        {
            var mag = Complex.Abs(data[i]);
            if (mag > max)
            {
                max = mag;
            }
        }

        return max;
    }
}
