using System.Collections.Immutable;
using System.Threading;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Numerics;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Plotting;

/// <summary>
/// Pure plotting samplers and constructors for Phase 10 (<c>plot</c>, <c>plotXY</c>,
/// <c>hist</c>, <c>plotMulti</c>, <c>semilogx</c>, <c>loglog</c>, and <c>bode</c>).
/// Lives entirely inside <c>Calc.Core</c> with zero I/O dependencies.
/// </summary>
internal static class PlotFunctions
{
    private const int DefaultSampleCount = 240;
    private const int MaxHistogramBins = 200;

    /// <summary>Samples a scalar function <paramref name="fn"/> linearly across <c>[a, b]</c>.</summary>
    public static PlotValue Plot(
        Func<CalcValue, CalcValue> fn,
        CalcValue aVal,
        CalcValue bVal,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation) =>
        SampleFunctionPlot(fn, aVal, bVal, PlotScaleMode.Linear, "plot", useFloat64, span, cancellation);

    /// <summary>Samples a scalar function <paramref name="fn"/> logarithmically across <c>[a, b]</c>.</summary>
    public static PlotValue SemilogX(
        Func<CalcValue, CalcValue> fn,
        CalcValue aVal,
        CalcValue bVal,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation) =>
        SampleFunctionPlot(fn, aVal, bVal, PlotScaleMode.SemilogX, "semilogx", useFloat64, span, cancellation);

    /// <summary>Samples a positive scalar function <paramref name="fn"/> on log-log axes across <c>[a, b]</c>.</summary>
    public static PlotValue LogLog(
        Func<CalcValue, CalcValue> fn,
        CalcValue aVal,
        CalcValue bVal,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation) =>
        SampleFunctionPlot(fn, aVal, bVal, PlotScaleMode.LogLog, "loglog", useFloat64, span, cancellation);

    /// <summary>
    /// Evaluates a transfer function <c>H(f)</c> across logarithmically spaced frequencies
    /// <c>[fMin, fMax]</c> and returns a 2-panel Bode plot (Magnitude in dB + unwrapped Phase in deg).
    /// </summary>
    public static PlotValue Bode(
        Func<CalcValue, CalcValue> fn,
        CalcValue fMinVal,
        CalcValue fMaxVal,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation)
    {
        var (fMin, fMax, fUnit) = ExtractInterval(fMinVal, fMaxVal, "bode", requirePositive: true, span);

        var logMin = Math.Log10(fMin);
        var logMax = Math.Log10(fMax);

        var fs = ImmutableArray.CreateBuilder<double>(DefaultSampleCount);
        var magsDb = ImmutableArray.CreateBuilder<double>(DefaultSampleCount);
        var phasesDeg = ImmutableArray.CreateBuilder<double>(DefaultSampleCount);

        var finiteCount = 0;
        var hasPrevPhase = false;
        var prevUnwrapped = 0.0;

        for (var i = 0; i < DefaultSampleCount; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var t = (double)i / (DefaultSampleCount - 1);
            var f = Math.Pow(10.0, logMin + t * (logMax - logMin));
            fs.Add(f);

            var arg = MakeScalar(f, fUnit, useFloat64, span);
            if (!TrySampleTransferValue(fn, arg, span, out var re, out var im))
            {
                magsDb.Add(double.NaN);
                phasesDeg.Add(double.NaN);
                continue;
            }

            var mag = double.Hypot(re, im);
            var magDb = mag > 0.0 ? 20.0 * Math.Log10(mag) : double.NaN;
            var phase = Math.Atan2(im, re) * (180.0 / Math.PI);

            if (double.IsFinite(magDb) && double.IsFinite(phase))
            {
                if (hasPrevPhase)
                {
                    var delta = phase - prevUnwrapped;
                    while (delta > 180.0)
                    {
                        phase -= 360.0;
                        delta -= 360.0;
                    }

                    while (delta < -180.0)
                    {
                        phase += 360.0;
                        delta += 360.0;
                    }
                }

                prevUnwrapped = phase;
                hasPrevPhase = true;
                finiteCount++;
            }

            magsDb.Add(magDb);
            phasesDeg.Add(phase);
        }

        if (finiteCount < 2)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                "bode could not obtain at least 2 finite frequency response samples",
                hint: "ensure H(f) returns a finite non-zero real or complex value across [fMin, fMax]");
        }

        var fArr = fs.MoveToImmutable();
        var magPanel = new PlotPanel(
            Title: "Magnitude",
            XUnit: fUnit?.DisplayName,
            YUnit: "dB",
            ScaleMode: PlotScaleMode.Bode,
            Series: [new PlotSeries("|H| (dB)", fArr, magsDb.MoveToImmutable())]);
        var phasePanel = new PlotPanel(
            Title: "Phase",
            XUnit: fUnit?.DisplayName,
            YUnit: "deg",
            ScaleMode: PlotScaleMode.Bode,
            Series: [new PlotSeries("∠H (deg)", fArr, phasesDeg.MoveToImmutable())]);

        return new PlotValue([magPanel, phasePanel], Title: "Bode Plot");
    }

    /// <summary>Builds a 2D line plot from equal-length sampled vectors <paramref name="xsVal"/> and <paramref name="ysVal"/>.</summary>
    public static PlotValue PlotXY(CalcValue xsVal, CalcValue ysVal, SourceSpan span)
    {
        if (xsVal is not VectorValue xVec)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"plotXY requires a vector for xs, got {NumericsHelpers.DescribeType(xsVal)}");
        }

        if (ysVal is not VectorValue yVec)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"plotXY requires a vector for ys, got {NumericsHelpers.DescribeType(ysVal)}");
        }

        if (xVec.Length != yVec.Length)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"plotXY requires equal-length vectors, got lengths {xVec.Length} and {yVec.Length}");
        }

        if (xVec.Length < 2)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                $"plotXY requires at least 2 points, got {xVec.Length}");
        }

        var xs = ExtractRealVector(xVec, "plotXY", span);
        var ys = ExtractRealVector(yVec, "plotXY", span);

        var finitePairs = 0;
        for (var i = 0; i < xs.Length; i++)
        {
            if (double.IsFinite(xs[i]) && double.IsFinite(ys[i]))
            {
                finitePairs++;
            }
        }

        if (finitePairs < 2)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                "plotXY requires at least 2 finite (x, y) data points");
        }

        var panel = new PlotPanel(
            Title: null,
            XUnit: xVec.Unit?.DisplayName,
            YUnit: yVec.Unit?.DisplayName,
            ScaleMode: PlotScaleMode.Linear,
            Series: [new PlotSeries("y(x)", xs, ys)]);

        return new PlotValue([panel]);
    }

    /// <summary>Builds a histogram of <paramref name="vecVal"/> into <paramref name="binsVal"/> buckets.</summary>
    public static PlotValue Hist(CalcValue vecVal, CalcValue binsVal, SourceSpan span)
    {
        if (vecVal is not VectorValue vec)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"hist requires a vector, got {NumericsHelpers.DescribeType(vecVal)}");
        }

        if (vec.Length == 0)
        {
            throw new CalcError(
                ErrorKind.EmptyCollection, span,
                "hist requires a non-empty vector");
        }

        var binCount = ExtractBinCount(binsVal, span);
        var raw = ExtractRealVector(vec, "hist", span);

        var finite = new List<double>(raw.Length);
        foreach (var v in raw)
        {
            if (double.IsFinite(v))
            {
                finite.Add(v);
            }
        }

        if (finite.Count == 0)
        {
            throw new CalcError(
                ErrorKind.EmptyCollection, span,
                "hist requires at least one finite value");
        }

        var vMin = finite.Min();
        var vMax = finite.Max();
        if (vMax <= vMin)
        {
            vMin -= 0.5;
            vMax += 0.5;
        }

        var width = (vMax - vMin) / binCount;
        var counts = new int[binCount];
        foreach (var x in finite)
        {
            var idx = Math.Clamp((int)Math.Floor((x - vMin) / width), 0, binCount - 1);
            counts[idx]++;
        }

        var bins = ImmutableArray.CreateBuilder<(double Left, double Right, int Count)>(binCount);
        for (var i = 0; i < binCount; i++)
        {
            bins.Add((vMin + i * width, vMin + (i + 1) * width, counts[i]));
        }

        var panel = new PlotPanel(
            Title: null,
            XUnit: vec.Unit?.DisplayName,
            YUnit: "count",
            ScaleMode: PlotScaleMode.Histogram,
            Series: ImmutableArray<PlotSeries>.Empty,
            IsHistogram: true,
            Bins: bins.MoveToImmutable());

        return new PlotValue([panel]);
    }

    /// <summary>
    /// Overlays multiple Y series against a shared X vector. Accepts either a vector of Y vectors
    /// (<c>[y1, y2, ...]</c>) or a record of named Y vectors (<c>{ exact: y1, rk4: y2 }</c>).
    /// </summary>
    public static PlotValue PlotMulti(CalcValue xsVal, CalcValue ysCollection, SourceSpan span)
    {
        if (xsVal is not VectorValue xVec)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"plotMulti requires a vector for xs, got {NumericsHelpers.DescribeType(xsVal)}");
        }

        if (xVec.Length < 2)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                $"plotMulti requires at least 2 x points, got {xVec.Length}");
        }

        var xs = ExtractRealVector(xVec, "plotMulti", span);
        var namedVectors = new List<(string Label, VectorValue Vec)>();

        switch (ysCollection)
        {
            case VectorValue outerVec:
                if (outerVec.Length == 0)
                {
                    throw new CalcError(
                        ErrorKind.EmptyCollection, span,
                        "plotMulti requires at least one y series");
                }

                for (var i = 0; i < outerVec.Length; i++)
                {
                    var elem = outerVec.ElementAt(i);
                    if (elem is not VectorValue innerVec)
                    {
                        throw new CalcError(
                            ErrorKind.Type, span,
                            $"plotMulti expects a vector of vectors (or record of vectors), but element {i} is {NumericsHelpers.DescribeType(elem)}");
                    }

                    namedVectors.Add(($"S{i + 1}", innerVec));
                }

                break;

            case RecordValue rec:
                if (rec.Fields.IsEmpty)
                {
                    throw new CalcError(
                        ErrorKind.EmptyCollection, span,
                        "plotMulti requires a non-empty record of y vectors");
                }

                foreach (var (key, val) in rec.Fields)
                {
                    if (val is not VectorValue innerVec)
                    {
                        throw new CalcError(
                            ErrorKind.Type, span,
                            $"plotMulti record field '{key}' must be a vector, got {NumericsHelpers.DescribeType(val)}");
                    }

                    namedVectors.Add((key, innerVec));
                }

                break;

            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"plotMulti second argument must be a vector of vectors or a record of vectors, got {NumericsHelpers.DescribeType(ysCollection)}");
        }

        UnitDimension? commonYUnit = null;
        var seriesBuilder = ImmutableArray.CreateBuilder<PlotSeries>(namedVectors.Count);

        for (var i = 0; i < namedVectors.Count; i++)
        {
            var (label, yVec) = namedVectors[i];
            if (yVec.Length != xVec.Length)
            {
                throw new CalcError(
                    ErrorKind.DimensionMismatch, span,
                    $"plotMulti series '{label}' has length {yVec.Length}, expected {xVec.Length} to match xs");
            }

            var rawYs = ExtractRealVector(yVec, "plotMulti", span);
            if (i == 0)
            {
                commonYUnit = yVec.Unit;
                seriesBuilder.Add(new PlotSeries(label, xs, rawYs));
            }
            else
            {
                var scale = ReconcileUnitScale(yVec.Unit, commonYUnit, "plotMulti", span);
                if (scale == 1.0)
                {
                    seriesBuilder.Add(new PlotSeries(label, xs, rawYs));
                }
                else
                {
                    var scaled = ImmutableArray.CreateBuilder<double>(rawYs.Length);
                    foreach (var y in rawYs)
                    {
                        scaled.Add(y * scale);
                    }

                    seriesBuilder.Add(new PlotSeries(label, xs, scaled.MoveToImmutable()));
                }
            }
        }

        var panel = new PlotPanel(
            Title: null,
            XUnit: xVec.Unit?.DisplayName,
            YUnit: commonYUnit?.DisplayName,
            ScaleMode: PlotScaleMode.Linear,
            Series: seriesBuilder.MoveToImmutable());

        return new PlotValue([panel]);
    }

    // ── Shared sampling & validation helpers ─────────────────────────────────

    private static PlotValue SampleFunctionPlot(
        Func<CalcValue, CalcValue> fn,
        CalcValue aVal,
        CalcValue bVal,
        PlotScaleMode mode,
        string fnName,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation)
    {
        var logX = mode is PlotScaleMode.SemilogX or PlotScaleMode.LogLog;
        var logY = mode is PlotScaleMode.LogLog;

        var (a, b, xUnit) = ExtractInterval(aVal, bVal, fnName, requirePositive: logX, span);

        var xs = ImmutableArray.CreateBuilder<double>(DefaultSampleCount);
        var ys = ImmutableArray.CreateBuilder<double>(DefaultSampleCount);
        UnitDimension? yUnit = null;
        var hasYUnit = false;
        var validCount = 0;

        var logA = logX ? Math.Log10(a) : 0.0;
        var logB = logX ? Math.Log10(b) : 0.0;

        for (var i = 0; i < DefaultSampleCount; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var t = (double)i / (DefaultSampleCount - 1);
            var x = logX
                ? Math.Pow(10.0, logA + t * (logB - logA))
                : a + t * (b - a);
            xs.Add(x);

            var xArg = MakeScalar(x, xUnit, useFloat64, span);
            if (!TrySampleRealValue(fn, xArg, fnName, span, out var y, out var sampleUnit))
            {
                ys.Add(double.NaN);
                continue;
            }

            if (!hasYUnit)
            {
                yUnit = sampleUnit;
                hasYUnit = true;
            }
            else
            {
                var scale = ReconcileUnitScale(sampleUnit, yUnit, fnName, span);
                y *= scale;
            }

            if (logY && y <= 0.0)
            {
                ys.Add(double.NaN);
                continue;
            }

            if (double.IsFinite(y))
            {
                validCount++;
            }

            ys.Add(y);
        }

        if (validCount < 2)
        {
            var reason = logY
                ? $"{fnName} requires at least 2 positive finite samples on [{a}, {b}]"
                : $"{fnName} could not obtain at least 2 finite samples on [{a}, {b}]";
            throw new CalcError(ErrorKind.Domain, span, reason);
        }

        var panel = new PlotPanel(
            Title: null,
            XUnit: xUnit?.DisplayName,
            YUnit: yUnit?.DisplayName,
            ScaleMode: mode,
            Series: [new PlotSeries("f(x)", xs.MoveToImmutable(), ys.MoveToImmutable())]);

        return new PlotValue([panel]);
    }

    private static (double A, double B, UnitDimension? Unit) ExtractInterval(
        CalcValue aVal,
        CalcValue bVal,
        string fnName,
        bool requirePositive,
        SourceSpan span)
    {
        var a = ExtractFiniteReal(aVal, fnName, "lower bound", span);
        var b = ExtractFiniteReal(bVal, fnName, "upper bound", span);

        var scale = ReconcileUnitScale(bVal.Unit, aVal.Unit, fnName, span);
        b *= scale;

        if (requirePositive && a <= 0.0)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                $"{fnName} requires a strictly positive lower bound (a > 0)");
        }

        if (b <= a)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                $"{fnName} requires lower bound a < upper bound b");
        }

        return (a, b, aVal.Unit);
    }

    private static double ExtractFiniteReal(CalcValue val, string fnName, string role, SourceSpan span) =>
        val switch
        {
            IntegerValue i => i.Value,
            ScalarValue { Binary64Value: { } d } => double.IsFinite(d)
                ? d
                : throw new CalcError(ErrorKind.Domain, span, $"{fnName} {role} must be finite"),
            ScalarValue s => (double)s.Value,
            NaNValue => throw new CalcError(ErrorKind.Domain, span, $"{fnName} {role} cannot be NaN"),
            _ => throw new CalcError(
                ErrorKind.Type, span,
                $"{fnName} {role} must be a real number, got {NumericsHelpers.DescribeType(val)}"),
        };

    private static int ExtractBinCount(CalcValue binsVal, SourceSpan span)
    {
        if (binsVal.Unit is { } binUnit)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch, span,
                $"hist bin count must be dimensionless, got unit '{binUnit.DisplayName}'");
        }

        long count = binsVal switch
        {
            IntegerValue i => i.Value,
            ScalarValue { Binary64Value: { } d } when double.IsFinite(d) && d == Math.Truncate(d) && d >= int.MinValue && d <= int.MaxValue => (long)d,
            ScalarValue { Binary64Value: null } s when s.Value == Math.Truncate(s.Value) && s.Value >= int.MinValue && s.Value <= int.MaxValue => (long)s.Value,
            _ => throw new CalcError(
                ErrorKind.Type, span,
                $"hist bin count must be an integer, got {NumericsHelpers.DescribeType(binsVal)}"),
        };

        if (count < 1 || count > MaxHistogramBins)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                $"hist bin count must be between 1 and {MaxHistogramBins}, got {count}");
        }

        return (int)count;
    }

    private static ImmutableArray<double> ExtractRealVector(VectorValue vec, string fnName, SourceSpan span)
    {
        var builder = ImmutableArray.CreateBuilder<double>(vec.Length);
        for (var i = 0; i < vec.Length; i++)
        {
            var elem = vec.ElementAt(i);
            switch (elem)
            {
                case IntegerValue iv:
                    builder.Add(iv.Value);
                    break;
                case ScalarValue { Binary64Value: { } d }:
                    builder.Add(d);
                    break;
                case ScalarValue sv:
                    builder.Add((double)sv.Value);
                    break;
                case NaNValue:
                    builder.Add(double.NaN);
                    break;
                default:
                    throw new CalcError(
                        ErrorKind.Type, span,
                        $"{fnName} vector elements must be real numbers, got {NumericsHelpers.DescribeType(elem)} at index {i}");
            }
        }

        return builder.MoveToImmutable();
    }

    private static CalcValue MakeScalar(double x, UnitDimension? unit, bool useFloat64, SourceSpan span)
    {
        if (useFloat64)
        {
            return new ScalarValue(0m, IsFloat: true, Binary64Value: x) { Unit = unit };
        }

        try
        {
            return new ScalarValue((decimal)x, IsFloat: true) { Unit = unit };
        }
        catch (OverflowException)
        {
            throw new CalcError(ErrorKind.Overflow, span, "plot sample coordinate overflowed decimal range");
        }
    }

    private static bool TrySampleRealValue(
        Func<CalcValue, CalcValue> fn,
        CalcValue xArg,
        string fnName,
        SourceSpan span,
        out double y,
        out UnitDimension? unit)
    {
        CalcValue result;
        try
        {
            result = fn(xArg);
        }
        catch (CalcError err) when (err.Kind is ErrorKind.Domain or ErrorKind.DivisionByZero or ErrorKind.Overflow)
        {
            y = double.NaN;
            unit = null;
            return false;
        }

        switch (result)
        {
            case IntegerValue iv:
                y = iv.Value;
                unit = iv.Unit;
                return true;
            case ScalarValue { Binary64Value: { } d } sv:
                y = d;
                unit = sv.Unit;
                return double.IsFinite(d);
            case ScalarValue sv:
                y = (double)sv.Value;
                unit = sv.Unit;
                return true;
            case ComplexValue cv:
                var im = cv.Binary64Imaginary ?? (double)cv.Imaginary;
                if (Math.Abs(im) <= 1e-12)
                {
                    y = cv.Binary64Real ?? (double)cv.Real;
                    unit = cv.Unit;
                    return double.IsFinite(y);
                }

                y = double.NaN;
                unit = null;
                return false;
            case NaNValue:
                y = double.NaN;
                unit = null;
                return false;
            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"{fnName} callback must return a real number, got {NumericsHelpers.DescribeType(result)}");
        }
    }

    private static bool TrySampleTransferValue(
        Func<CalcValue, CalcValue> fn,
        CalcValue fArg,
        SourceSpan span,
        out double re,
        out double im)
    {
        CalcValue result;
        try
        {
            result = fn(fArg);
        }
        catch (CalcError err) when (err.Kind is ErrorKind.Domain or ErrorKind.DivisionByZero or ErrorKind.Overflow)
        {
            re = double.NaN;
            im = double.NaN;
            return false;
        }

        switch (result)
        {
            case ComplexValue cv:
                re = cv.Binary64Real ?? (double)cv.Real;
                im = cv.Binary64Imaginary ?? (double)cv.Imaginary;
                return double.IsFinite(re) && double.IsFinite(im);
            case IntegerValue iv:
                re = iv.Value;
                im = 0.0;
                return true;
            case ScalarValue { Binary64Value: { } d }:
                re = d;
                im = 0.0;
                return double.IsFinite(d);
            case ScalarValue sv:
                re = (double)sv.Value;
                im = 0.0;
                return true;
            case NaNValue:
                re = double.NaN;
                im = double.NaN;
                return false;
            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"bode transfer function H(f) must return a real or complex number, got {NumericsHelpers.DescribeType(result)}");
        }
    }

    private static double ReconcileUnitScale(
        UnitDimension? source,
        UnitDimension? target,
        string fnName,
        SourceSpan span)
    {
        if (source is null && target is null)
        {
            return 1.0;
        }

        if (source is not { } src || target is not { } tgt)
        {
            var present = source ?? target!.Value;
            throw new CalcError(
                ErrorKind.UnitMismatch, span,
                $"{fnName} cannot mix dimensioned unit '{present.DisplayName}' with dimensionless values");
        }

        if (!SameDimension(src, tgt))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch, span,
                $"{fnName} received incompatible units '{src.DisplayName}' and '{tgt.DisplayName}'");
        }

        if (src.Offset != 0m || tgt.Offset != 0m)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch, span,
                $"{fnName} does not support offset temperature scales '{src.DisplayName}' / '{tgt.DisplayName}'; convert with toK first");
        }

        return (double)(src.Scale / tgt.Scale);
    }

    private static bool SameDimension(in UnitDimension a, in UnitDimension b) =>
        a.Length == b.Length
        && a.Mass == b.Mass
        && a.Time == b.Time
        && a.Current == b.Current
        && a.Temperature == b.Temperature
        && a.Amount == b.Amount
        && a.Luminosity == b.Luminosity
        && a.Angle == b.Angle
        && a.Data == b.Data;
}
