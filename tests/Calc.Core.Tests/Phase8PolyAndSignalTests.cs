using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

/// <summary>
/// Unit tests for Phase 8 polynomial & signal processing slices (P8-006 and P8-007):
/// polyval, polyder, polyint, polyroots, polyfit, fft, ifft, fftfreq, convolve, hann, hamming.
/// </summary>
public sealed class Phase8PolyAndSignalTests
{
    private sealed record EvalOutcome(CalcValue? Value, CalcError? Error);

    private static EvalOutcome Eval(string source, bool float64 = false)
    {
        try
        {
            var units = new UnitRegistry();
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens, units).ParseProgram();
            var values = new Evaluator(units).WithFloat64(float64).EvaluateProgram(program);
            return new EvalOutcome(values.Length > 0 ? values[^1] : null, null);
        }
        catch (CalcError err)
        {
            return new EvalOutcome(null, err);
        }
    }

    private static double AsDouble(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue { Binary64Value: { } b } => b,
        ScalarValue s => (double)s.Value,
        ComplexValue { Binary64Real: { } re, Binary64Imaginary: { } im } when Math.Abs(im) < 1e-12 => re,
        ComplexValue c when Math.Abs((double)c.Imaginary) < 1e-12 => (double)c.Real,
        _ => throw new InvalidOperationException($"Expected real numeric value, got {value}"),
    };

    private static System.Numerics.Complex AsComplex(CalcValue value) => value switch
    {
        IntegerValue i => new System.Numerics.Complex(i.Value, 0),
        ScalarValue { Binary64Value: { } b } => new System.Numerics.Complex(b, 0),
        ScalarValue s => new System.Numerics.Complex((double)s.Value, 0),
        ComplexValue { Binary64Real: { } re, Binary64Imaginary: { } im } => new System.Numerics.Complex(re, im),
        ComplexValue c => new System.Numerics.Complex((double)c.Real, (double)c.Imaginary),
        _ => throw new InvalidOperationException($"Expected numeric value, got {value}"),
    };

    // -------------------------------------------------------------------------
    // P8-006: Polynomials & Curve Fitting
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Polyval_ScalarComplexVectorAndEmpty_EvaluatesHornerAccurately(bool float64)
    {
        // P(x) = 2x^2 - 3x + 5 -> P(4) = 32 - 12 + 5 = 25
        var scalar = Eval("polyval [2, -3, 5] 4", float64);
        Assert.Null(scalar.Error);
        Assert.Equal(25d, AsDouble(scalar.Value!), 12);

        // Complex x: (1+1i)^2 + 1 = 2i + 1
        var complex = Eval("polyval [1, 0, 1] (1+1i)", float64);
        Assert.Null(complex.Error);
        var z = AsComplex(complex.Value!);
        Assert.Equal(1d, z.Real, 12);
        Assert.Equal(2d, z.Imaginary, 12);

        // Vector x: elementwise with unit on coefficients
        var vec = Eval("polyval ([1, 0, 1] V) [0, 1, 2, 3]", float64);
        Assert.Null(vec.Error);
        var v = Assert.IsType<VectorValue>(vec.Value);
        Assert.Equal("V", v.Unit?.DisplayName);
        Assert.Equal([1d, 2d, 5d, 10d], v.Elements.Select(AsDouble).ToArray());

        // Empty coefficients -> 0
        var empty = Eval("polyval [] 5", float64);
        Assert.Null(empty.Error);
        Assert.Equal(0d, AsDouble(empty.Value!), 12);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PolyderAndPolyint_RoundTripAndEdgeCases(bool float64)
    {
        // d/dx (3x^3 + 2x^2 + x + 7) = 9x^2 + 4x + 1
        var der = Eval("polyder [3, 2, 1, 7]", float64);
        Assert.Null(der.Error);
        var dv = Assert.IsType<VectorValue>(der.Value);
        Assert.Equal([9d, 4d, 1d], dv.Elements.Select(AsDouble).ToArray());

        // Constant or empty -> [0]
        Assert.Equal([0d], Assert.IsType<VectorValue>(Eval("polyder [5]", float64).Value).Elements.Select(AsDouble).ToArray());
        Assert.Equal([0d], Assert.IsType<VectorValue>(Eval("polyder []", float64).Value).Elements.Select(AsDouble).ToArray());

        // int (9x^2 + 4x + 1) = 3x^3 + 2x^2 + x + 0
        var integ = Eval("polyint [9, 4, 1]", float64);
        Assert.Null(integ.Error);
        var iv = Assert.IsType<VectorValue>(integ.Value);
        Assert.Equal([3d, 2d, 1d, 0d], iv.Elements.Select(AsDouble).ToArray());

        // polyder (polyint c) == c
        var rt = Eval("polyder (polyint [4, -2, 6])", float64);
        Assert.Null(rt.Error);
        Assert.Equal([4d, -2d, 6d], Assert.IsType<VectorValue>(rt.Value).Elements.Select(AsDouble).ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Polyroots_RealComplexZeroAndLeadingZeros_SatisfiesPolyvalZero(bool float64)
    {
        // Real roots: (x - 1)(x - 2)(x - 3) = x^3 - 6x^2 + 11x - 6
        var real = Eval("polyroots [1, -6, 11, -6]", float64);
        Assert.Null(real.Error);
        var rv = Assert.IsType<VectorValue>(real.Value);
        Assert.Equal(3, rv.Length);
        var sorted = rv.Elements.Select(AsDouble).OrderBy(x => x).ToArray();
        Assert.Equal(1d, sorted[0], 10);
        Assert.Equal(2d, sorted[1], 10);
        Assert.Equal(3d, sorted[2], 10);

        // Complex roots: x^2 + 1 = 0 -> +i, -i
        var imag = Eval("polyroots [1, 0, 1]", float64);
        Assert.Null(imag.Error);
        var iv = Assert.IsType<VectorValue>(imag.Value);
        Assert.Equal(2, iv.Length);
        var ic = iv.Elements.Select(AsComplex).OrderByDescending(z => z.Imaginary).ToArray();
        Assert.Equal(0d, ic[0].Real, 10);
        Assert.Equal(1d, ic[0].Imaginary, 10);
        Assert.Equal(0d, ic[1].Real, 10);
        Assert.Equal(-1d, ic[1].Imaginary, 10);

        // Degree 4 with zero root and leading zero: 0*x^5 + x^4 - x^2 = x^2*(x-1)*(x+1)
        var mixed = Eval("polyroots [0, 1, 0, -1, 0, 0]", float64);
        Assert.Null(mixed.Error);
        var mv = Assert.IsType<VectorValue>(mixed.Value);
        Assert.Equal(4, mv.Length);
        // Verify polyval(c, r) == 0 for every root
        var evalCheck = Eval("polyval [0, 1, 0, -1, 0, 0] (polyroots [0, 1, 0, -1, 0, 0])", float64);
        Assert.Null(evalCheck.Error);
        foreach (var e in Assert.IsType<VectorValue>(evalCheck.Value).Elements)
        {
            Assert.True(System.Numerics.Complex.Abs(AsComplex(e)) < 1e-9);
        }

        // Wilkinson-style degree 5: (x-1)(x-2)(x-3)(x-4)(x-5) = x^5 - 15x^4 + 85x^3 - 225x^2 + 274x - 120
        var deg5 = Eval("polyroots [1, -15, 85, -225, 274, -120]", float64);
        Assert.Null(deg5.Error);
        var d5 = Assert.IsType<VectorValue>(deg5.Value).Elements.Select(AsDouble).OrderBy(x => x).ToArray();
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(i + 1d, d5[i], 8);
        }

        // Constant polynomial -> empty vector
        Assert.Empty(Assert.IsType<VectorValue>(Eval("polyroots [7]", float64).Value).Elements);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Polyfit_ExactQuadraticAndErrors(bool float64)
    {
        // Fit y = 2x^2 - 3x + 5 over x = [0, 1, 2, 3, 4]
        var fit = Eval("""
            let xs = [0, 1, 2, 3, 4]
            let ys = [5, 4, 7, 14, 25] m
            polyfit xs ys 2
            """, float64);
        Assert.Null(fit.Error);
        var coeffs = Assert.IsType<VectorValue>(fit.Value);
        Assert.Equal("m", coeffs.Unit?.DisplayName);
        Assert.Equal(3, coeffs.Length);
        Assert.Equal(2d, AsDouble(coeffs.ElementAt(0)), 9);
        Assert.Equal(-3d, AsDouble(coeffs.ElementAt(1)), 9);
        Assert.Equal(5d, AsDouble(coeffs.ElementAt(2)), 9);

        // Sad paths
        Assert.Equal(ErrorKind.Domain, Eval("polyfit [1, 2] [3, 4] 2", float64).Error!.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("polyfit [1, 2] [3, 4] (-1)", float64).Error!.Kind);
        Assert.Equal(ErrorKind.DimensionMismatch, Eval("polyfit [1, 2, 3] [3, 4] 1", float64).Error!.Kind);
    }

    // -------------------------------------------------------------------------
    // P8-007: FFT & Spectral Signal Processing
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FftAndIfft_PowerOfTwoAndPrimeLengths_RoundTripAccurately(bool float64)
    {
        // Power-of-2: fft [1, 2, 3, 4] -> [10, -2+2i, -2, -2-2i]
        var f4 = Eval("fft ([1, 2, 3, 4] V)", float64);
        Assert.Null(f4.Error);
        var fv4 = Assert.IsType<VectorValue>(f4.Value);
        Assert.Equal("V", fv4.Unit?.DisplayName);
        Assert.Equal(4, fv4.Length);
        Assert.True(System.Numerics.Complex.Abs(AsComplex(fv4.ElementAt(0)) - new System.Numerics.Complex(10, 0)) < 1e-9);
        Assert.True(System.Numerics.Complex.Abs(AsComplex(fv4.ElementAt(1)) - new System.Numerics.Complex(-2, 2)) < 1e-9);
        Assert.True(System.Numerics.Complex.Abs(AsComplex(fv4.ElementAt(2)) - new System.Numerics.Complex(-2, 0)) < 1e-9);
        Assert.True(System.Numerics.Complex.Abs(AsComplex(fv4.ElementAt(3)) - new System.Numerics.Complex(-2, -2)) < 1e-9);

        // Round trip power-of-2
        var rt4 = Eval("ifft (fft ([1, 2, 3, 4] V))", float64);
        Assert.Null(rt4.Error);
        var rtv4 = Assert.IsType<VectorValue>(rt4.Value);
        Assert.Equal("V", rtv4.Unit?.DisplayName);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(i + 1d, AsDouble(rtv4.ElementAt(i)), 9);
        }

        // Prime length N = 7 (Bluestein chirp-z transform!)
        var rt7 = Eval("ifft (fft [3, -1, 4, 1, 5, -9, 2])", float64);
        Assert.Null(rt7.Error);
        var expected7 = new[] { 3d, -1d, 4d, 1d, 5d, -9d, 2d };
        var rtv7 = Assert.IsType<VectorValue>(rt7.Value);
        Assert.Equal(7, rtv7.Length);
        for (var i = 0; i < 7; i++)
        {
            Assert.Equal(expected7[i], AsDouble(rtv7.ElementAt(i)), 9);
        }

        // Empty vector
        Assert.Empty(Assert.IsType<VectorValue>(Eval("fft []", float64).Value).Elements);
        Assert.Empty(Assert.IsType<VectorValue>(Eval("ifft []", float64).Value).Elements);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fftfreq_ProducesStandardFrequenciesInHz(bool float64)
    {
        var even = Eval("fftfreq 8 (0.001 s)", float64);
        Assert.Null(even.Error);
        var ev = Assert.IsType<VectorValue>(even.Value);
        Assert.Equal("Hz", ev.Unit?.DisplayName);
        var expected = new[] { 0d, 125d, 250d, 375d, -500d, -375d, -250d, -125d };
        Assert.Equal(expected.Length, ev.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], AsDouble(ev.ElementAt(i)), 9);
        }

        var odd = Eval("fftfreq 5 (1 s)", float64);
        Assert.Null(odd.Error);
        var ov = Assert.IsType<VectorValue>(odd.Value);
        Assert.Equal("Hz", ov.Unit?.DisplayName);
        var expectedOdd = new[] { 0d, 0.2, 0.4, -0.4, -0.2 };
        for (var i = 0; i < expectedOdd.Length; i++)
        {
            Assert.Equal(expectedOdd[i], AsDouble(ov.ElementAt(i)), 9);
        }

        Assert.Equal(ErrorKind.Domain, Eval("fftfreq 0 (1 s)", float64).Error!.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("fftfreq 8 (-1 s)", float64).Error!.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MultiToneSignal_HannFftAndFftfreq_PeaksAtExactFrequencyInHz(bool float64)
    {
        // Sample rate Fs = 128 Hz (dt = 1/128 s), N = 128 samples -> bin spacing = 1 Hz!
        // Signal = sin(2*pi*10*t) + 0.5*cos(2*pi*25*t)
        // With Hann window, peak bin in [0..63] is at index 10 (10 Hz) and second peak at 25 (25 Hz).
        var res = Eval("""
            let N = 128
            let dt = (1 / 128) s
            let freqs = fftfreq N dt
            let w = hann N
            let sig = [sin (2 * pi * 10 * k / N) + 0.5 * cos (2 * pi * 25 * k / N) for k in 0..127]
            let spec = fft (sig .* w)
            let mags = map abs spec
            { f10: freqs[10], f25: freqs[25], m10: mags[10], m25: mags[25], m5: mags[5] }
            """, float64);
        Assert.Null(res.Error);
        var rec = Assert.IsType<RecordValue>(res.Value);
        rec.TryGetField("f10", out var f10);
        rec.TryGetField("f25", out var f25);
        rec.TryGetField("m10", out var m10);
        rec.TryGetField("m25", out var m25);
        rec.TryGetField("m5", out var m5);

        Assert.Equal("Hz", f10.Unit?.DisplayName);
        Assert.Equal(10d, AsDouble(f10), 9);
        Assert.Equal("Hz", f25.Unit?.DisplayName);
        Assert.Equal(25d, AsDouble(f25), 9);
        // Peak at 10 Hz (~32) >> peak at 25 Hz (~16) >> sidelobe floor at 5 Hz (< 0.1)
        Assert.True(AsDouble(m10) > 30d);
        Assert.True(AsDouble(m25) > 14d);
        Assert.True(AsDouble(m5) < 0.1d);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Convolve_SmallAndLarge_ComputesExactConvolutionAndMultipliesUnits(bool float64)
    {
        // Small direct convolution with units: [1, 2, 3] * [0, 1, 0.5] = [0, 1, 2.5, 4, 1.5]
        var small = Eval("convolve ([1, 2, 3] V) ([0, 1, 0.5] A)", float64);
        Assert.Null(small.Error);
        var sv = Assert.IsType<VectorValue>(small.Value);
        Assert.Equal("W", sv.Unit?.DisplayName);
        var expSmall = new[] { 0d, 1d, 2.5, 4d, 1.5 };
        Assert.Equal(expSmall.Length, sv.Length);
        for (var i = 0; i < expSmall.Length; i++)
        {
            Assert.Equal(expSmall[i], AsDouble(sv.ElementAt(i)), 9);
        }

        // Large FFT-accelerated convolution: convolve(ones 100, ones 100) -> triangle peaking at 100 at index 99
        var large = Eval("convolve (ones 100) (ones 100)", float64);
        Assert.Null(large.Error);
        var lv = Assert.IsType<VectorValue>(large.Value);
        Assert.Equal(199, lv.Length);
        Assert.Equal(1d, AsDouble(lv.ElementAt(0)), 8);
        Assert.Equal(100d, AsDouble(lv.ElementAt(99)), 8);
        Assert.Equal(1d, AsDouble(lv.ElementAt(198)), 8);

        Assert.Equal(ErrorKind.EmptyCollection, Eval("convolve [] [1, 2]", float64).Error!.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HannAndHamming_WindowValuesAndEdgeCases(bool float64)
    {
        var h5 = Eval("hann 5", float64);
        Assert.Null(h5.Error);
        var hv = Assert.IsType<VectorValue>(h5.Value);
        Assert.Equal(5, hv.Length);
        Assert.Equal(0d, AsDouble(hv.ElementAt(0)), 12);
        Assert.Equal(0.5, AsDouble(hv.ElementAt(1)), 12);
        Assert.Equal(1d, AsDouble(hv.ElementAt(2)), 12);
        Assert.Equal(0.5, AsDouble(hv.ElementAt(3)), 12);
        Assert.Equal(0d, AsDouble(hv.ElementAt(4)), 12);

        var ham5 = Eval("hamming 5", float64);
        Assert.Null(ham5.Error);
        var hamv = Assert.IsType<VectorValue>(ham5.Value);
        Assert.Equal(5, hamv.Length);
        Assert.Equal(0.08, AsDouble(hamv.ElementAt(0)), 12);
        Assert.Equal(0.54, AsDouble(hamv.ElementAt(1)), 12);
        Assert.Equal(1d, AsDouble(hamv.ElementAt(2)), 12);
        Assert.Equal(0.54, AsDouble(hamv.ElementAt(3)), 12);
        Assert.Equal(0.08, AsDouble(hamv.ElementAt(4)), 12);

        // Edge cases: n = 0 -> [], n = 1 -> [1], n < 0 -> Domain
        Assert.Empty(Assert.IsType<VectorValue>(Eval("hann 0", float64).Value).Elements);
        Assert.Equal([1d], Assert.IsType<VectorValue>(Eval("hann 1", float64).Value).Elements.Select(AsDouble).ToArray());
        Assert.Empty(Assert.IsType<VectorValue>(Eval("hamming 0", float64).Value).Elements);
        Assert.Equal([1d], Assert.IsType<VectorValue>(Eval("hamming 1", float64).Value).Elements.Select(AsDouble).ToArray());
        Assert.Equal(ErrorKind.Domain, Eval("hann (-1)", float64).Error!.Kind);
        Assert.Equal(ErrorKind.Domain, Eval("hamming (-1)", float64).Error!.Kind);
    }

    [Fact]
    public void Phase8PolyAndSignal_EdgeCasesCancellationAndSadPaths()
    {
        // Composite non-power-of-2 length (N = 15) Bluestein round trip on complex input
        var c15 = Eval("""
            let v = [1+2i, 3-1i, 0, 4i, -2, 5+1i, 7, -3i, 2, 1-1i, 0, 6, -4+2i, 3, 1]
            ifft (fft v)
            """);
        Assert.Null(c15.Error);
        var orig15 = Assert.IsType<VectorValue>(Eval("[1+2i, 3-1i, 0, 4i, -2, 5+1i, 7, -3i, 2, 1-1i, 0, 6, -4+2i, 3, 1]").Value);
        var out15 = Assert.IsType<VectorValue>(c15.Value);
        Assert.Equal(15, out15.Length);
        for (var i = 0; i < 15; i++)
        {
            Assert.True(System.Numerics.Complex.Abs(AsComplex(orig15.ElementAt(i)) - AsComplex(out15.ElementAt(i))) < 1e-8);
        }

        // Single-element FFT
        var fft1 = Eval("fft [42]");
        Assert.Null(fft1.Error);
        Assert.Equal(42d, AsDouble(Assert.IsType<VectorValue>(fft1.Value).ElementAt(0)), 12);

        // Repeated polynomial root: (x - 2)^2 = x^2 - 4x + 4
        var rep = Eval("polyroots [1, -4, 4]");
        Assert.Null(rep.Error);
        var repRoots = Assert.IsType<VectorValue>(rep.Value);
        Assert.Equal(2, repRoots.Length);
        Assert.Equal(2d, AsDouble(repRoots.ElementAt(0)), 6);
        Assert.Equal(2d, AsDouble(repRoots.ElementAt(1)), 6);

        // Type & arity sad paths
        Assert.Equal(ErrorKind.Type, Eval("polyval 5 2").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("polyder 5").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("polyint 5").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("polyroots 5").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("fft 5").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("ifft 5").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("convolve 5 [1, 2]").Error!.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("polyfit [1, 2] [3, 4]").Error!.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("fftfreq 8").Error!.Kind);

        // Cancellation honored by FFT
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var units = new UnitRegistry();
        var tokens = new Lexer("fft [1, 2, 3, 4]").Tokenize();
        var program = new Parser(tokens, units).ParseProgram();
        Assert.Throws<OperationCanceledException>(
            () => new Evaluator(units).WithCancellation(cts.Token).EvaluateProgram(program));
    }
}
