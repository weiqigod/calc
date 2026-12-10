using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Functions;

public static partial class BuiltinFunctions
{
    // -------------------------------------------------------------------------
    // P6-005: Extended descriptive & bivariate stats
    //   percentile, quantile, iqr, cov, corr, cumsum, diff, weightedMean
    // -------------------------------------------------------------------------

    /// <summary>
    /// <c>percentile p v</c> — linear-interpolated percentile (NumPy/R type-7) for
    /// <c>p</c> in <c>[0, 100]</c>. Preserves unit of <c>v</c> and propagates NaN.
    /// </summary>
    private static CalcValue Percentile(
        CalcValue pArg, CalcValue vArg, SourceSpan span, bool useFloat64 = false) =>
        QuantileCore(pArg, vArg, "percentile", maxBound: 100m, span, useFloat64);

    /// <summary>
    /// <c>quantile q v</c> — linear-interpolated quantile (NumPy/R type-7) for
    /// <c>q</c> in <c>[0, 1]</c>. Preserves unit of <c>v</c> and propagates NaN.
    /// </summary>
    private static CalcValue Quantile(
        CalcValue qArg, CalcValue vArg, SourceSpan span, bool useFloat64 = false) =>
        QuantileCore(qArg, vArg, "quantile", maxBound: 1m, span, useFloat64);

    private static CalcValue QuantileCore(
        CalcValue paramArg,
        CalcValue vecArg,
        string name,
        decimal maxBound,
        SourceSpan span,
        bool useFloat64)
    {
        var v = RequireVector(vecArg, name, span);
        RequireDimensionlessArgument(paramArg, name, name, span);

        if (paramArg is NaNValue)
        {
            return new NaNValue { Unit = v.Unit };
        }

        var fraction = useFloat64
            ? ValidateQuantileFractionDouble(ToBinary64(paramArg, span), (double)maxBound, name, span)
            : 0d;
        var decFraction = !useFloat64
            ? ValidateQuantileFractionDecimal(ToDecimal(paramArg, span), maxBound, name, span)
            : 0m;

        if (v.Length == 0)
        {
            throw new CalcError(
                ErrorKind.EmptyCollection,
                span,
                $"'{name}' requires a non-empty vector",
                hint: ErrorHints.EmptyCollection);
        }

        if (ContainsNaN(v))
        {
            return new NaNValue { Unit = v.Unit };
        }

        if (useFloat64)
        {
            var sorted = ExtractSortedDoubles(v, span);
            var val = InterpolateSortedDouble(sorted, fraction);
            var raw = FromBinary64(val, span, tightenIntegral: true);
            return ReattachAggregateUnit(v, raw, tightenIntegral: true);
        }

        var sortedDec = ExtractSortedDecimals(v, span);
        var decVal = InterpolateSortedDecimal(sortedDec, decFraction);
        return ReattachAggregateUnit(v, FromDecimal(decVal), tightenIntegral: true);
    }

    /// <summary>
    /// <c>iqr v</c> — interquartile range <c>quantile 0.75 v - quantile 0.25 v</c>.
    /// Preserves unit of <c>v</c> and propagates NaN.
    /// </summary>
    private static CalcValue Iqr(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        var v = RequireVector(arg, "iqr", span);
        if (v.Length == 0)
        {
            throw new CalcError(
                ErrorKind.EmptyCollection,
                span,
                "'iqr' requires a non-empty vector",
                hint: ErrorHints.EmptyCollection);
        }

        if (ContainsNaN(v))
        {
            return new NaNValue { Unit = v.Unit };
        }

        if (useFloat64)
        {
            var sorted = ExtractSortedDoubles(v, span);
            var iqr = InterpolateSortedDouble(sorted, 0.75d) - InterpolateSortedDouble(sorted, 0.25d);
            var raw = FromBinary64(iqr, span, tightenIntegral: true);
            return ReattachAggregateUnit(v, raw, tightenIntegral: true);
        }

        var sortedDec = ExtractSortedDecimals(v, span);
        var decIqr = InterpolateSortedDecimal(sortedDec, 0.75m) - InterpolateSortedDecimal(sortedDec, 0.25m);
        return ReattachAggregateUnit(v, FromDecimal(decIqr), tightenIntegral: true);
    }

    /// <summary>
    /// <c>cov x y</c> — sample covariance (divisor <c>n - 1</c>, consistent with <c>variance</c>).
    /// Multiplies units (<c>m</c> and <c>s</c> → <c>m*s</c>) and propagates NaN.
    /// </summary>
    private static CalcValue Cov(
        CalcValue xArg, CalcValue yArg, SourceSpan span, bool useFloat64 = false)
    {
        var x = RequireVector(xArg, "cov", span);
        var y = RequireVector(yArg, "cov", span);
        ValidateBivariateLengths(x, y, "cov", span);

        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(
            x.Unit, y.Unit, sign: +1, span, Registry);

        if (ContainsNaN(x) || ContainsNaN(y))
        {
            return new NaNValue { Unit = unit };
        }

        if (x.Length < 2)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'cov' requires at least 2 elements for sample covariance",
                hint: "sample covariance divides by n-1, which is 0 for a single element");
        }

        var n = x.Length;
        if (useFloat64)
        {
            var xs = ExtractDoubles(x, span);
            var ys = ExtractDoubles(y, span);
            double mx = 0d, my = 0d;
            for (var i = 0; i < n; i++)
            {
                mx += xs[i];
                my += ys[i];
            }

            mx /= n;
            my /= n;

            double sumProd = 0d;
            for (var i = 0; i < n; i++)
            {
                sumProd += (xs[i] - mx) * (ys[i] - my);
            }

            var cov = (sumProd / (n - 1)) * (double)fixup;
            var raw = FromBinary64(cov, span, isFloat: true, tightenIntegral: false);
            return ReattachAggregateUnit(unit, raw, tightenIntegral: true);
        }

        var dxs = ExtractDecimals(x, span);
        var dys = ExtractDecimals(y, span);
        decimal dmx = 0m, dmy = 0m;
        for (var i = 0; i < n; i++)
        {
            dmx += dxs[i];
            dmy += dys[i];
        }

        dmx /= n;
        dmy /= n;

        decimal dSumProd = 0m;
        for (var i = 0; i < n; i++)
        {
            dSumProd += (dxs[i] - dmx) * (dys[i] - dmy);
        }

        var decCov = (dSumProd / (n - 1)) * fixup;
        var decRaw = new ScalarValue(decCov, IsFloat: true);
        return ReattachAggregateUnit(unit, decRaw, tightenIntegral: true);
    }

    /// <summary>
    /// <c>corr x y</c> — Pearson sample correlation coefficient <c>cov(x, y) / (stdev(x) * stdev(y))</c>.
    /// Dimensionless and scale-invariant; propagates NaN; raises <see cref="ErrorKind.Domain"/>
    /// on zero variance or fewer than 2 elements.
    /// </summary>
    private static CalcValue Corr(
        CalcValue xArg, CalcValue yArg, SourceSpan span, bool useFloat64 = false)
    {
        var x = RequireVector(xArg, "corr", span);
        var y = RequireVector(yArg, "corr", span);
        ValidateBivariateLengths(x, y, "corr", span);

        if (ContainsNaN(x) || ContainsNaN(y))
        {
            return new NaNValue();
        }

        if (x.Length < 2)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'corr' requires at least 2 elements",
                hint: "correlation requires at least 2 paired observations");
        }

        var n = x.Length;
        double sumXX = 0d, sumYY = 0d, sumXY = 0d;

        if (useFloat64)
        {
            var xs = ExtractDoubles(x, span);
            var ys = ExtractDoubles(y, span);
            double mx = 0d, my = 0d;
            for (var i = 0; i < n; i++)
            {
                mx += xs[i];
                my += ys[i];
            }

            mx /= n;
            my /= n;

            for (var i = 0; i < n; i++)
            {
                var dx = xs[i] - mx;
                var dy = ys[i] - my;
                sumXX += dx * dx;
                sumYY += dy * dy;
                sumXY += dx * dy;
            }
        }
        else
        {
            var dxs = ExtractDecimals(x, span);
            var dys = ExtractDecimals(y, span);
            decimal dmx = 0m, dmy = 0m;
            for (var i = 0; i < n; i++)
            {
                dmx += dxs[i];
                dmy += dys[i];
            }

            dmx /= n;
            dmy /= n;

            decimal dXX = 0m, dYY = 0m, dXY = 0m;
            for (var i = 0; i < n; i++)
            {
                var dx = dxs[i] - dmx;
                var dy = dys[i] - dmy;
                dXX += dx * dx;
                dYY += dy * dy;
                dXY += dx * dy;
            }

            sumXX = (double)dXX;
            sumYY = (double)dYY;
            sumXY = (double)dXY;
        }

        if (sumXX == 0d || sumYY == 0d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'corr' is undefined when either vector has zero variance",
                hint: "both vectors must contain at least two distinct values");
        }

        var r = sumXY / Math.Sqrt(sumXX * sumYY);
        r = Math.Clamp(r, -1d, 1d);
        return useFloat64
            ? FromBinary64(r, span, tightenIntegral: true)
            : FromDoubleSafe(r, span);
    }

    /// <summary>
    /// <c>cumsum v</c> — cumulative sum vector of the same length. Preserves unit and packed
    /// storage; propagates NaN from the first NaN element onward.
    /// </summary>
    private static CalcValue Cumsum(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        var v = RequireVector(arg, "cumsum", span);
        var n = v.Length;
        if (n == 0)
        {
            return new VectorValue([]) { Unit = v.Unit };
        }

        if (useFloat64 || v.IsPackedFloat64)
        {
            return CumsumFloat64(v, span);
        }

        if (v.IsPackedInt64)
        {
            return CumsumPackedInt64(v, span);
        }

        if (v.IsPackedDecimal)
        {
            return CumsumPackedDecimal(v, span);
        }

        return CumsumGeneral(v, span);
    }

    /// <summary>
    /// <c>diff v</c> — first-difference vector <c>[v[1]-v[0], ..., v[n-1]-v[n-2]]</c> of length
    /// <c>max(0, n - 1)</c>. Preserves unit and packed storage; propagates NaN from either endpoint.
    /// </summary>
    private static CalcValue Diff(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        var v = RequireVector(arg, "diff", span);
        var n = v.Length;
        if (n <= 1)
        {
            return new VectorValue([]) { Unit = v.Unit };
        }

        if (useFloat64 || v.IsPackedFloat64)
        {
            return DiffFloat64(v, span);
        }

        if (v.IsPackedInt64)
        {
            return DiffPackedInt64(v, span);
        }

        if (v.IsPackedDecimal)
        {
            return DiffPackedDecimal(v, span);
        }

        return DiffGeneral(v, span);
    }

    /// <summary>
    /// <c>weightedMean w v</c> — weighted arithmetic mean <c>sum(w_i * v_i) / sum(w_i)</c>.
    /// Requires equal non-empty lengths, non-negative weights, and positive total weight.
    /// Preserves unit of <c>v</c> (cancels any non-offset unit on <c>w</c>) and propagates NaN.
    /// </summary>
    private static CalcValue WeightedMean(
        CalcValue wArg, CalcValue vArg, SourceSpan span, bool useFloat64 = false)
    {
        var w = RequireVector(wArg, "weightedMean", span);
        var v = RequireVector(vArg, "weightedMean", span);
        ValidateBivariateLengths(w, v, "weightedMean", span);

        if (w.Unit is { Offset: not 0m } wu)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'weightedMean' does not support offset temperature weights ({wu.DisplayName})",
                hint: "convert weights to kelvin with toK or pass dimensionless weights");
        }

        if (ContainsNaN(w) || ContainsNaN(v))
        {
            return new NaNValue { Unit = v.Unit };
        }

        var n = v.Length;
        if (useFloat64)
        {
            var ws = ExtractDoubles(w, span);
            var vs = ExtractDoubles(v, span);
            double sumW = 0d, sumWV = 0d;
            for (var i = 0; i < n; i++)
            {
                if (ws[i] < 0d)
                {
                    throw new CalcError(
                        ErrorKind.Domain,
                        span,
                        "'weightedMean' requires non-negative weights",
                        hint: "all weights must satisfy w >= 0");
                }

                sumW += ws[i];
                sumWV += ws[i] * vs[i];
            }

            if (sumW == 0d)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "'weightedMean' requires a positive total weight",
                    hint: "at least one weight must be strictly positive");
            }

            var raw = FromBinary64(sumWV / sumW, span, isFloat: true, tightenIntegral: false);
            return ReattachAggregateUnit(v, raw, tightenIntegral: true);
        }

        var dws = ExtractDecimals(w, span);
        var dvs = ExtractDecimals(v, span);
        decimal dSumW = 0m, dSumWV = 0m;
        for (var i = 0; i < n; i++)
        {
            if (dws[i] < 0m)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "'weightedMean' requires non-negative weights",
                    hint: "all weights must satisfy w >= 0");
            }

            dSumW += dws[i];
            dSumWV += dws[i] * dvs[i];
        }

        if (dSumW == 0m)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'weightedMean' requires a positive total weight",
                hint: "at least one weight must be strictly positive");
        }

        var decRaw = new ScalarValue(dSumWV / dSumW, IsFloat: true);
        return ReattachAggregateUnit(v, decRaw, tightenIntegral: true);
    }

    // -------------------------------------------------------------------------
    // Helpers for ExtendedStatsFunctions
    // -------------------------------------------------------------------------

    private static double ValidateQuantileFractionDouble(
        double value, double maxBound, string name, SourceSpan span)
    {
        if (value < 0d || value > maxBound)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                $"'{name}' requires a value in [0, {maxBound}], got {value}");
        }

        return value / maxBound;
    }

    private static decimal ValidateQuantileFractionDecimal(
        decimal value, decimal maxBound, string name, SourceSpan span)
    {
        if (value < 0m || value > maxBound)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                $"'{name}' requires a value in [0, {Render(maxBound)}], got {Render(value)}");
        }

        return value / maxBound;
    }

    private static void ValidateBivariateLengths(
        VectorValue x, VectorValue y, string name, SourceSpan span)
    {
        if (x.Length != y.Length)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch,
                span,
                $"'{name}' requires equal-length vectors, got lengths {x.Length} and {y.Length}");
        }

        if (x.Length == 0)
        {
            throw new CalcError(
                ErrorKind.EmptyCollection,
                span,
                $"'{name}' requires non-empty vectors",
                hint: ErrorHints.EmptyCollection);
        }
    }

    private static decimal[] ExtractDecimals(VectorValue v, SourceSpan span)
    {
        var n = v.Length;
        var dst = new decimal[n];
        if (v.IsPackedInt64)
        {
            var src = v.AsInt64Span();
            for (var i = 0; i < n; i++) dst[i] = src[i];
        }
        else if (v.IsPackedDecimal)
        {
            v.AsDecimalSpan().CopyTo(dst);
        }
        else if (v.IsPackedFloat64)
        {
            var src = v.AsFloat64Span();
            for (var i = 0; i < n; i++) dst[i] = (decimal)src[i];
        }
        else
        {
            var elems = v.Elements;
            for (var i = 0; i < n; i++) dst[i] = ToDecimal(elems[i], span);
        }

        return dst;
    }

    private static double[] ExtractDoubles(VectorValue v, SourceSpan span)
    {
        var n = v.Length;
        var dst = new double[n];
        if (v.IsPackedInt64)
        {
            var src = v.AsInt64Span();
            for (var i = 0; i < n; i++) dst[i] = src[i];
        }
        else if (v.IsPackedDecimal)
        {
            var src = v.AsDecimalSpan();
            for (var i = 0; i < n; i++) dst[i] = (double)src[i];
        }
        else if (v.IsPackedFloat64)
        {
            v.AsFloat64Span().CopyTo(dst);
        }
        else
        {
            var elems = v.Elements;
            for (var i = 0; i < n; i++) dst[i] = ToBinary64(elems[i], span);
        }

        return dst;
    }

    private static decimal[] ExtractSortedDecimals(VectorValue v, SourceSpan span)
    {
        var arr = ExtractDecimals(v, span);
        Array.Sort(arr);
        return arr;
    }

    private static double[] ExtractSortedDoubles(VectorValue v, SourceSpan span)
    {
        var arr = ExtractDoubles(v, span);
        Array.Sort(arr);
        return arr;
    }

    private static decimal InterpolateSortedDecimal(decimal[] sorted, decimal fraction)
    {
        var n = sorted.Length;
        if (n == 1)
        {
            return sorted[0];
        }

        var pos = fraction * (n - 1);
        var lo = (int)Math.Floor(pos);
        var hi = Math.Min(n - 1, lo + 1);
        if (lo == hi)
        {
            return sorted[lo];
        }

        var weight = pos - lo;
        return sorted[lo] + weight * (sorted[hi] - sorted[lo]);
    }

    private static double InterpolateSortedDouble(double[] sorted, double fraction)
    {
        var n = sorted.Length;
        if (n == 1)
        {
            return sorted[0];
        }

        var pos = fraction * (n - 1);
        var lo = (int)Math.Floor(pos);
        var hi = Math.Min(n - 1, lo + 1);
        if (lo == hi)
        {
            return sorted[lo];
        }

        var weight = pos - lo;
        return sorted[lo] + weight * (sorted[hi] - sorted[lo]);
    }

    private static CalcValue CumsumPackedInt64(VectorValue v, SourceSpan span)
    {
        var src = v.AsInt64Span();
        var n = src.Length;
        var hasNaN = v.HasNaN;
        var dst = new long[n];
        ulong[]? nanBits = hasNaN ? new ulong[(n + 63) >> 6] : null;
        var nanCount = 0;
        var seenNaN = false;
        long acc = 0L;

        try
        {
            for (var i = 0; i < n; i++)
            {
                if (seenNaN || (hasNaN && v.IsNaNAt(i)))
                {
                    seenNaN = true;
                    nanBits![i >> 6] |= 1UL << (i & 63);
                    nanCount++;
                }
                else
                {
                    acc = checked(acc + src[i]);
                    dst[i] = acc;
                }
            }

            var result = VectorValue.WrapInt64s(dst, nanBits, nanCount);
            return AttachOptionalUnit(result, v.Unit);
        }
        catch (OverflowException)
        {
            return CumsumToPackedDecimalFromInt64(v, span);
        }
    }

    private static CalcValue CumsumToPackedDecimalFromInt64(VectorValue v, SourceSpan span)
    {
        var src = v.AsInt64Span();
        var n = src.Length;
        var hasNaN = v.HasNaN;
        var dst = new decimal[n];
        ulong[]? nanBits = hasNaN ? new ulong[(n + 63) >> 6] : null;
        var nanCount = 0;
        var seenNaN = false;
        decimal acc = 0m;

        try
        {
            for (var i = 0; i < n; i++)
            {
                if (seenNaN || (hasNaN && v.IsNaNAt(i)))
                {
                    seenNaN = true;
                    nanBits![i >> 6] |= 1UL << (i & 63);
                    nanCount++;
                }
                else
                {
                    acc += src[i];
                    dst[i] = acc;
                }
            }
        }
        catch (OverflowException)
        {
            throw OverflowFor("cumsum", span);
        }

        var result = VectorValue.WrapDecimals(dst, isFloat: false, nanBits, nanCount);
        return AttachOptionalUnit(result, v.Unit);
    }

    private static CalcValue CumsumPackedDecimal(VectorValue v, SourceSpan span)
    {
        var src = v.AsDecimalSpan();
        var n = src.Length;
        var hasNaN = v.HasNaN;
        var dst = new decimal[n];
        ulong[]? nanBits = hasNaN ? new ulong[(n + 63) >> 6] : null;
        var nanCount = 0;
        var seenNaN = false;
        decimal acc = 0m;

        try
        {
            for (var i = 0; i < n; i++)
            {
                if (seenNaN || (hasNaN && v.IsNaNAt(i)))
                {
                    seenNaN = true;
                    nanBits![i >> 6] |= 1UL << (i & 63);
                    nanCount++;
                }
                else
                {
                    acc += src[i];
                    dst[i] = acc;
                }
            }
        }
        catch (OverflowException)
        {
            throw OverflowFor("cumsum", span);
        }

        var result = VectorValue.WrapDecimals(dst, v.PackedIsFloat, nanBits, nanCount);
        return AttachOptionalUnit(result, v.Unit);
    }

    private static CalcValue CumsumFloat64(VectorValue v, SourceSpan span)
    {
        var n = v.Length;
        var dst = new double[n];
        var seenNaN = false;
        var acc = 0d;

        if (v.IsPackedFloat64)
        {
            var src = v.AsFloat64Span();
            for (var i = 0; i < n; i++)
            {
                if (seenNaN || double.IsNaN(src[i]))
                {
                    seenNaN = true;
                    dst[i] = double.NaN;
                }
                else
                {
                    acc += src[i];
                    if (!double.IsFinite(acc))
                    {
                        throw OverflowFor("cumsum", span);
                    }

                    dst[i] = acc;
                }
            }

            var packed = VectorValue.WrapFloat64s(dst, v.PackedIsFloat);
            return AttachOptionalUnit(packed, v.Unit);
        }

        var allIntegral = true;
        for (var i = 0; i < n; i++)
        {
            var el = v.ElementAt(i);
            if (seenNaN || el is NaNValue)
            {
                seenNaN = true;
                dst[i] = double.NaN;
            }
            else
            {
                if (el is ScalarValue { IsFloat: true })
                {
                    allIntegral = false;
                }

                acc += ToBinary64(el, span);
                if (!double.IsFinite(acc))
                {
                    throw OverflowFor("cumsum", span);
                }

                if (!IsBinary64Long(acc))
                {
                    allIntegral = false;
                }

                dst[i] = acc;
            }
        }

        var vec = VectorValue.WrapFloat64s(dst, isFloat: !allIntegral);
        return AttachOptionalUnit(vec, v.Unit);
    }

    private static CalcValue CumsumGeneral(VectorValue v, SourceSpan span)
    {
        var elems = v.Elements;
        var builder = ImmutableArray.CreateBuilder<CalcValue>(elems.Length);
        var seenNaN = false;
        var hasFloat = false;
        decimal acc = 0m;

        try
        {
            foreach (var e in elems)
            {
                if (seenNaN || e is NaNValue)
                {
                    seenNaN = true;
                    builder.Add(new NaNValue());
                }
                else
                {
                    if (e is ScalarValue { IsFloat: true })
                    {
                        hasFloat = true;
                    }

                    acc += ToDecimal(e, span);
                    builder.Add(hasFloat ? new ScalarValue(acc, IsFloat: true) : FromDecimal(acc));
                }
            }
        }
        catch (OverflowException)
        {
            throw OverflowFor("cumsum", span);
        }

        return new VectorValue(builder.MoveToImmutable()) { Unit = v.Unit };
    }

    private static CalcValue DiffPackedInt64(VectorValue v, SourceSpan span)
    {
        var src = v.AsInt64Span();
        var outLen = src.Length - 1;
        var hasNaN = v.HasNaN;
        var dst = new long[outLen];
        ulong[]? nanBits = hasNaN ? new ulong[(outLen + 63) >> 6] : null;
        var nanCount = 0;

        try
        {
            for (var i = 0; i < outLen; i++)
            {
                if (hasNaN && (v.IsNaNAt(i) || v.IsNaNAt(i + 1)))
                {
                    nanBits![i >> 6] |= 1UL << (i & 63);
                    nanCount++;
                }
                else
                {
                    dst[i] = checked(src[i + 1] - src[i]);
                }
            }

            var result = VectorValue.WrapInt64s(dst, nanBits, nanCount);
            return AttachOptionalUnit(result, v.Unit);
        }
        catch (OverflowException)
        {
            return DiffToPackedDecimalFromInt64(v, span);
        }
    }

    private static CalcValue DiffToPackedDecimalFromInt64(VectorValue v, SourceSpan span)
    {
        var src = v.AsInt64Span();
        var outLen = src.Length - 1;
        var hasNaN = v.HasNaN;
        var dst = new decimal[outLen];
        ulong[]? nanBits = hasNaN ? new ulong[(outLen + 63) >> 6] : null;
        var nanCount = 0;

        try
        {
            for (var i = 0; i < outLen; i++)
            {
                if (hasNaN && (v.IsNaNAt(i) || v.IsNaNAt(i + 1)))
                {
                    nanBits![i >> 6] |= 1UL << (i & 63);
                    nanCount++;
                }
                else
                {
                    dst[i] = (decimal)src[i + 1] - src[i];
                }
            }
        }
        catch (OverflowException)
        {
            throw OverflowFor("diff", span);
        }

        var result = VectorValue.WrapDecimals(dst, isFloat: false, nanBits, nanCount);
        return AttachOptionalUnit(result, v.Unit);
    }

    private static CalcValue DiffPackedDecimal(VectorValue v, SourceSpan span)
    {
        var src = v.AsDecimalSpan();
        var outLen = src.Length - 1;
        var hasNaN = v.HasNaN;
        var dst = new decimal[outLen];
        ulong[]? nanBits = hasNaN ? new ulong[(outLen + 63) >> 6] : null;
        var nanCount = 0;

        try
        {
            for (var i = 0; i < outLen; i++)
            {
                if (hasNaN && (v.IsNaNAt(i) || v.IsNaNAt(i + 1)))
                {
                    nanBits![i >> 6] |= 1UL << (i & 63);
                    nanCount++;
                }
                else
                {
                    dst[i] = src[i + 1] - src[i];
                }
            }
        }
        catch (OverflowException)
        {
            throw OverflowFor("diff", span);
        }

        var result = VectorValue.WrapDecimals(dst, v.PackedIsFloat, nanBits, nanCount);
        return AttachOptionalUnit(result, v.Unit);
    }

    private static CalcValue DiffFloat64(VectorValue v, SourceSpan span)
    {
        var outLen = v.Length - 1;
        var dst = new double[outLen];

        if (v.IsPackedFloat64)
        {
            var src = v.AsFloat64Span();
            for (var i = 0; i < outLen; i++)
            {
                if (double.IsNaN(src[i]) || double.IsNaN(src[i + 1]))
                {
                    dst[i] = double.NaN;
                }
                else
                {
                    var d = src[i + 1] - src[i];
                    if (!double.IsFinite(d))
                    {
                        throw OverflowFor("diff", span);
                    }

                    dst[i] = d;
                }
            }

            var packed = VectorValue.WrapFloat64s(dst, v.PackedIsFloat);
            return AttachOptionalUnit(packed, v.Unit);
        }

        var allIntegral = true;
        for (var i = 0; i < outLen; i++)
        {
            var prev = v.ElementAt(i);
            var next = v.ElementAt(i + 1);
            if (prev is NaNValue || next is NaNValue)
            {
                dst[i] = double.NaN;
            }
            else
            {
                if (prev is ScalarValue { IsFloat: true } || next is ScalarValue { IsFloat: true })
                {
                    allIntegral = false;
                }

                var d = ToBinary64(next, span) - ToBinary64(prev, span);
                if (!double.IsFinite(d))
                {
                    throw OverflowFor("diff", span);
                }

                if (!IsBinary64Long(d))
                {
                    allIntegral = false;
                }

                dst[i] = d;
            }
        }

        var vec = VectorValue.WrapFloat64s(dst, isFloat: !allIntegral);
        return AttachOptionalUnit(vec, v.Unit);
    }

    private static CalcValue DiffGeneral(VectorValue v, SourceSpan span)
    {
        var elems = v.Elements;
        var outLen = elems.Length - 1;
        var builder = ImmutableArray.CreateBuilder<CalcValue>(outLen);

        try
        {
            for (var i = 0; i < outLen; i++)
            {
                var prev = elems[i];
                var next = elems[i + 1];
                if (prev is NaNValue || next is NaNValue)
                {
                    builder.Add(new NaNValue());
                }
                else
                {
                    var hasFloat = prev is ScalarValue { IsFloat: true } || next is ScalarValue { IsFloat: true };
                    var d = ToDecimal(next, span) - ToDecimal(prev, span);
                    builder.Add(hasFloat ? new ScalarValue(d, IsFloat: true) : FromDecimal(d));
                }
            }
        }
        catch (OverflowException)
        {
            throw OverflowFor("diff", span);
        }

        return new VectorValue(builder.MoveToImmutable()) { Unit = v.Unit };
    }
}
