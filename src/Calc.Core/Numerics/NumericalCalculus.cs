using System.Collections.Immutable;
using System.Threading;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Numerics;

/// <summary>
/// Pure, unit-aware numerical differentiation and quadrature engines
/// (<c>deriv</c>, <c>deriv2</c>, <c>grad</c>, <c>integrate</c>, <c>trapz</c>).
/// Decoupled from AST and evaluator state via callable delegates. Zero I/O.
/// </summary>
public static class NumericalCalculus
{
    private const double RelativeTolerance = 1e-10;
    private const double AbsoluteTolerance = 1e-12;
    private const decimal DecimalRelativeTolerance = 1e-10m;
    private const decimal DecimalAbsoluteTolerance = 1e-12m;
    private const int MaxSubdivisions = 10_000;
    private const int MaxDepth = 40;

    // Gauss-Kronrod G7/K15 positive abscissae and weights on [-1, 1] (verified to < 1e-30).
    // Indices 1, 3, 5, 7 are shared with the embedded 7-point Gauss rule; index 7 is x = 0.
    private static readonly decimal[] GkNodesDec =
    [
        0.9914553711208126392068546975m,
        0.9491079123427585245261896840m,
        0.8648644233597690727897127886m,
        0.7415311855993944398638647733m,
        0.5860872354676911302941448383m,
        0.4058451513773971669066064121m,
        0.2077849550078984676006894038m,
        0m,
    ];

    private static readonly decimal[] GkWeightsK15Dec =
    [
        0.0229353220105292249637320081m,
        0.0630920926299785532907006632m,
        0.1047900103222501838398763225m,
        0.1406532597155259187451895905m,
        0.1690047266392679028265834266m,
        0.1903505780647854099132564024m,
        0.2044329400752988924141619992m,
        0.2094821410847278280129991749m,
    ];

    private static readonly decimal[] GkWeightsG7Dec =
    [
        0.1294849661688696932706114327m,
        0.2797053914892766679014677714m,
        0.3818300505051189449503697755m,
        0.4179591836734693877551020408m,
    ];

    private static readonly double[] GkNodesDbl =
    [
        0.991455371120812639206854697526329,
        0.949107912342758524526189684047851,
        0.864864423359769072789712788640926,
        0.741531185599394439863864773280788,
        0.586087235467691130294144838258730,
        0.405845151377397166906606412076961,
        0.207784955007898467600689403773245,
        0.0,
    ];

    private static readonly double[] GkWeightsK15Dbl =
    [
        0.022935322010529224963732008058970,
        0.063092092629978553290700663189204,
        0.104790010322250183839876322541518,
        0.140653259715525918745189590510238,
        0.169004726639267902826583426598550,
        0.190350578064785409913256402421014,
        0.204432940075298892414161999234649,
        0.209482141084727828012999174891714,
    ];

    private static readonly double[] GkWeightsG7Dbl =
    [
        0.129484966168869693270611432679082,
        0.279705391489276667901467771423780,
        0.381830050505118944950369775488975,
        0.417959183673469387755102040816327,
    ];

    /// <summary>
    /// Computes the first derivative <c>f'(x)</c> via 2-level Richardson-extrapolated
    /// central differences with scale-adaptive step <c>h = max(|x|, 1) * 1e-4</c>.
    /// Preserves physical units (<c>U / V</c>).
    /// </summary>
    /// <param name="f">Scalar-to-scalar callable.</param>
    /// <param name="xArg">Evaluation point.</param>
    /// <param name="registry">Unit registry for derived-unit display normalization.</param>
    /// <param name="useFloat64">Whether the binary64 engine is active.</param>
    /// <param name="span">Call-site span for error anchoring.</param>
    /// <param name="cancellation">Cancellation token checked before evaluation.</param>
    /// <returns>The numerical derivative carrying unit <c>U / V</c>.</returns>
    public static CalcValue Deriv(
        Func<CalcValue, CalcValue> f,
        CalcValue xArg,
        UnitRegistry registry,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var x = NumericHelpers.ExtractReal(xArg, "deriv", "point x", span);
        var ux = x.Unit;

        if (!useFloat64 && !x.IsBinary64 && x.AsDecimal is { } xDec)
        {
            var h = Math.Max(Math.Abs(xDec), 1m) * 1e-4m;
            var h2 = h / 2m;

            var yPlusH = NumericHelpers.ExtractReal(
                f(NumericHelpers.MakeRealFromDecimal(xDec + h, ux)), "deriv", "f(x + h)", span);
            var uy = yPlusH.Unit;
            var yMinusH = NumericHelpers.AlignRealToUnit(
                f(NumericHelpers.MakeRealFromDecimal(xDec - h, ux)), uy, "deriv", "f(x - h)", span);
            var yPlusH2 = NumericHelpers.AlignRealToUnit(
                f(NumericHelpers.MakeRealFromDecimal(xDec + h2, ux)), uy, "deriv", "f(x + h/2)", span);
            var yMinusH2 = NumericHelpers.AlignRealToUnit(
                f(NumericHelpers.MakeRealFromDecimal(xDec - h2, ux)), uy, "deriv", "f(x - h/2)", span);

            var (resultUnit, scaleFixup) = UnitArithmetic.CombineMultiplicative(
                uy, ux, sign: -1, span, registry);

            if (!yPlusH.IsBinary64 && !yMinusH.IsBinary64 && !yPlusH2.IsBinary64 && !yMinusH2.IsBinary64
                && yPlusH.AsDecimal is { } yp1 && yMinusH.AsDecimal is { } ym1
                && yPlusH2.AsDecimal is { } yp2 && yMinusH2.AsDecimal is { } ym2)
            {
                try
                {
                    var d1 = (yp1 - ym1) / (2m * h);
                    var d2 = (yp2 - ym2) / h;
                    var richardson = ((4m * d2) - d1) / 3m * scaleFixup;
                    return NumericHelpers.MakeRealFromDecimal(richardson, resultUnit);
                }
                catch (OverflowException)
                {
                    // Fall through to double arithmetic for extreme magnitudes.
                }
            }

            var hd = (double)h;
            var d1d = (yPlusH.AsDouble - yMinusH.AsDouble) / (2.0 * hd);
            var d2d = (yPlusH2.AsDouble - yMinusH2.AsDouble) / hd;
            var richDbl = ((4.0 * d2d) - d1d) / 3.0 * (double)scaleFixup;
            return NumericHelpers.MakeRealFromDouble(richDbl, resultUnit, useFloat64: false, span);
        }

        // Binary64 path.
        var xd = x.AsDouble;
        var hDbl = Math.Max(Math.Abs(xd), 1.0) * 1e-4;
        var h2Dbl = hDbl * 0.5;

        var yp = NumericHelpers.ExtractReal(
            f(NumericHelpers.MakeRealFromDouble(xd + hDbl, ux, useFloat64: true, span)), "deriv", "f(x + h)", span);
        var uyD = yp.Unit;
        var ym = NumericHelpers.AlignRealToUnit(
            f(NumericHelpers.MakeRealFromDouble(xd - hDbl, ux, useFloat64: true, span)), uyD, "deriv", "f(x - h)", span);
        var ypHalf = NumericHelpers.AlignRealToUnit(
            f(NumericHelpers.MakeRealFromDouble(xd + h2Dbl, ux, useFloat64: true, span)), uyD, "deriv", "f(x + h/2)", span);
        var ymHalf = NumericHelpers.AlignRealToUnit(
            f(NumericHelpers.MakeRealFromDouble(xd - h2Dbl, ux, useFloat64: true, span)), uyD, "deriv", "f(x - h/2)", span);

        var (resUnit, fixup) = UnitArithmetic.CombineMultiplicative(uyD, ux, sign: -1, span, registry);
        var diff1 = (yp.AsDouble - ym.AsDouble) / (2.0 * hDbl);
        var diff2 = (ypHalf.AsDouble - ymHalf.AsDouble) / hDbl;
        var derivVal = ((4.0 * diff2) - diff1) / 3.0 * (double)fixup;
        return NumericHelpers.MakeRealFromDouble(derivVal, resUnit, useFloat64, span);
    }

    /// <summary>
    /// Computes the second derivative <c>f''(x)</c> via 2-level Richardson-extrapolated
    /// central second differences. Preserves physical units (<c>U / V^2</c>, normalized
    /// via <see cref="UnitArithmetic.CombinePower"/> so <c>m</c> / <c>s^2</c> renders as <c>m/s^2</c>).
    /// </summary>
    /// <param name="f">Scalar-to-scalar callable.</param>
    /// <param name="xArg">Evaluation point.</param>
    /// <param name="registry">Unit registry for derived-unit display normalization.</param>
    /// <param name="useFloat64">Whether the binary64 engine is active.</param>
    /// <param name="span">Call-site span for error anchoring.</param>
    /// <param name="cancellation">Cancellation token checked before evaluation.</param>
    /// <returns>The numerical second derivative carrying unit <c>U / V^2</c>.</returns>
    public static CalcValue Deriv2(
        Func<CalcValue, CalcValue> f,
        CalcValue xArg,
        UnitRegistry registry,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var x = NumericHelpers.ExtractReal(xArg, "deriv2", "point x", span);
        var ux = x.Unit;
        var ux2 = UnitArithmetic.CombinePower(ux, null, 2m, span);

        if (!useFloat64 && !x.IsBinary64 && x.AsDecimal is { } xDec)
        {
            var h = Math.Max(Math.Abs(xDec), 1m) * 1e-4m;
            var h2 = h / 2m;

            var y0 = NumericHelpers.ExtractReal(
                f(NumericHelpers.MakeRealFromDecimal(xDec, ux)), "deriv2", "f(x)", span);
            var uy = y0.Unit;
            var yp1 = NumericHelpers.AlignRealToUnit(
                f(NumericHelpers.MakeRealFromDecimal(xDec + h, ux)), uy, "deriv2", "f(x + h)", span);
            var ym1 = NumericHelpers.AlignRealToUnit(
                f(NumericHelpers.MakeRealFromDecimal(xDec - h, ux)), uy, "deriv2", "f(x - h)", span);
            var yp2 = NumericHelpers.AlignRealToUnit(
                f(NumericHelpers.MakeRealFromDecimal(xDec + h2, ux)), uy, "deriv2", "f(x + h/2)", span);
            var ym2 = NumericHelpers.AlignRealToUnit(
                f(NumericHelpers.MakeRealFromDecimal(xDec - h2, ux)), uy, "deriv2", "f(x - h/2)", span);

            var (resultUnit, scaleFixup) = UnitArithmetic.CombineMultiplicative(
                uy, ux2, sign: -1, span, registry);

            if (!y0.IsBinary64 && !yp1.IsBinary64 && !ym1.IsBinary64 && !yp2.IsBinary64 && !ym2.IsBinary64
                && y0.AsDecimal is { } f0 && yp1.AsDecimal is { } fp1 && ym1.AsDecimal is { } fm1
                && yp2.AsDecimal is { } fp2 && ym2.AsDecimal is { } fm2)
            {
                try
                {
                    var d1 = (fp1 - (2m * f0) + fm1) / (h * h);
                    var d2 = (fp2 - (2m * f0) + fm2) / (h2 * h2);
                    var richardson = ((4m * d2) - d1) / 3m * scaleFixup;
                    return NumericHelpers.MakeRealFromDecimal(richardson, resultUnit);
                }
                catch (OverflowException)
                {
                    // Fall through to double arithmetic.
                }
            }

            var hd = (double)h;
            var h2d = (double)h2;
            var d1d = (yp1.AsDouble - (2.0 * y0.AsDouble) + ym1.AsDouble) / (hd * hd);
            var d2d = (yp2.AsDouble - (2.0 * y0.AsDouble) + ym2.AsDouble) / (h2d * h2d);
            var richDbl = ((4.0 * d2d) - d1d) / 3.0 * (double)scaleFixup;
            return NumericHelpers.MakeRealFromDouble(richDbl, resultUnit, useFloat64: false, span);
        }

        // Binary64 path: h = max(|x|, 1) * 1e-3 balances O(h^4) truncation (~1e-12) against eps/h^2 (~2e-10).
        var xd = x.AsDouble;
        var hDbl = Math.Max(Math.Abs(xd), 1.0) * 1e-3;
        var h2Dbl = hDbl * 0.5;

        var f0D = NumericHelpers.ExtractReal(
            f(NumericHelpers.MakeRealFromDouble(xd, ux, useFloat64: true, span)), "deriv2", "f(x)", span);
        var uyD = f0D.Unit;
        var fp1D = NumericHelpers.AlignRealToUnit(
            f(NumericHelpers.MakeRealFromDouble(xd + hDbl, ux, useFloat64: true, span)), uyD, "deriv2", "f(x + h)", span);
        var fm1D = NumericHelpers.AlignRealToUnit(
            f(NumericHelpers.MakeRealFromDouble(xd - hDbl, ux, useFloat64: true, span)), uyD, "deriv2", "f(x - h)", span);
        var fp2D = NumericHelpers.AlignRealToUnit(
            f(NumericHelpers.MakeRealFromDouble(xd + h2Dbl, ux, useFloat64: true, span)), uyD, "deriv2", "f(x + h/2)", span);
        var fm2D = NumericHelpers.AlignRealToUnit(
            f(NumericHelpers.MakeRealFromDouble(xd - h2Dbl, ux, useFloat64: true, span)), uyD, "deriv2", "f(x - h/2)", span);

        var (resUnit, fixup) = UnitArithmetic.CombineMultiplicative(uyD, ux2, sign: -1, span, registry);
        var diff1 = (fp1D.AsDouble - (2.0 * f0D.AsDouble) + fm1D.AsDouble) / (hDbl * hDbl);
        var diff2 = (fp2D.AsDouble - (2.0 * f0D.AsDouble) + fm2D.AsDouble) / (h2Dbl * h2Dbl);
        var deriv2Val = ((4.0 * diff2) - diff1) / 3.0 * (double)fixup;
        return NumericHelpers.MakeRealFromDouble(deriv2Val, resUnit, useFloat64, span);
    }

    /// <summary>
    /// Computes the gradient vector <c>∇f(v0)</c> of a scalar-valued function of a vector
    /// via Richardson-extrapolated central differences along each coordinate.
    /// </summary>
    /// <param name="f">Vector-to-scalar callable.</param>
    /// <param name="v0Arg">Evaluation point vector.</param>
    /// <param name="registry">Unit registry for derived-unit display normalization.</param>
    /// <param name="useFloat64">Whether the binary64 engine is active.</param>
    /// <param name="span">Call-site span for error anchoring.</param>
    /// <param name="cancellation">Cancellation token checked on every coordinate.</param>
    /// <returns>The gradient <see cref="VectorValue"/> carrying unit <c>U / V</c>.</returns>
    public static CalcValue Grad(
        Func<CalcValue, CalcValue> f,
        CalcValue v0Arg,
        UnitRegistry registry,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation = default)
    {
        var v0 = NumericHelpers.ExtractRealVector(v0Arg, "grad", "point v0", span);
        var n = v0.Doubles.Length;
        var useDec = !useFloat64 && !v0.HasBinary64 && v0.Decimals is not null;

        UnitDimension? uy = null;
        var uyKnown = false;
        var partialsDbl = new double[n];
        var partialsDec = useDec ? new decimal[n] : null;
        var outUnits = new UnitDimension?[n];

        for (var i = 0; i < n; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var xiUnit = v0.ComponentUnits[i];

            if (useDec && partialsDec is not null && v0.Decimals is not null)
            {
                var xi = v0.Decimals[i];
                var h = Math.Max(Math.Abs(xi), 1m) * 1e-4m;
                var h2 = h / 2m;

                var yp1 = EvalGradPointDec(f, v0, i, xi + h, ref uy, ref uyKnown, span);
                var ym1 = EvalGradPointDec(f, v0, i, xi - h, ref uy, ref uyKnown, span);
                var yp2 = EvalGradPointDec(f, v0, i, xi + h2, ref uy, ref uyKnown, span);
                var ym2 = EvalGradPointDec(f, v0, i, xi - h2, ref uy, ref uyKnown, span);

                var (pu, fixup) = UnitArithmetic.CombineMultiplicative(uy, xiUnit, sign: -1, span, registry);
                outUnits[i] = pu;

                if (!yp1.IsBinary64 && !ym1.IsBinary64 && !yp2.IsBinary64 && !ym2.IsBinary64
                    && yp1.AsDecimal is { } fp1 && ym1.AsDecimal is { } fm1
                    && yp2.AsDecimal is { } fp2 && ym2.AsDecimal is { } fm2)
                {
                    try
                    {
                        var d1 = (fp1 - fm1) / (2m * h);
                        var d2 = (fp2 - fm2) / h;
                        var rich = ((4m * d2) - d1) / 3m * fixup;
                        partialsDec[i] = rich;
                        partialsDbl[i] = (double)rich;
                        continue;
                    }
                    catch (OverflowException)
                    {
                        useDec = false;
                    }
                }
                else
                {
                    useDec = false;
                }

                var hd = (double)h;
                var d1d = (yp1.AsDouble - ym1.AsDouble) / (2.0 * hd);
                var d2d = (yp2.AsDouble - ym2.AsDouble) / hd;
                partialsDbl[i] = ((4.0 * d2d) - d1d) / 3.0 * (double)fixup;
            }
            else
            {
                var xi = v0.Doubles[i];
                var h = Math.Max(Math.Abs(xi), 1.0) * 1e-4;
                var h2 = h * 0.5;

                var yp1 = EvalGradPointDbl(f, v0, i, xi + h, ref uy, ref uyKnown, useFloat64, span);
                var ym1 = EvalGradPointDbl(f, v0, i, xi - h, ref uy, ref uyKnown, useFloat64, span);
                var yp2 = EvalGradPointDbl(f, v0, i, xi + h2, ref uy, ref uyKnown, useFloat64, span);
                var ym2 = EvalGradPointDbl(f, v0, i, xi - h2, ref uy, ref uyKnown, useFloat64, span);

                var (pu, fixup) = UnitArithmetic.CombineMultiplicative(uy, xiUnit, sign: -1, span, registry);
                outUnits[i] = pu;

                var d1 = (yp1 - ym1) / (2.0 * h);
                var d2 = (yp2 - ym2) / h;
                partialsDbl[i] = ((4.0 * d2) - d1) / 3.0 * (double)fixup;
            }
        }

        if (useDec && partialsDec is not null)
        {
            return NumericHelpers.MakeVectorFromDecimals(
                partialsDec,
                v0.IsHeterogeneousUnits ? null : outUnits[0],
                outUnits,
                v0.IsHeterogeneousUnits);
        }

        return NumericHelpers.MakeVectorFromDoubles(
            partialsDbl,
            v0.IsHeterogeneousUnits ? null : outUnits[0],
            outUnits,
            v0.IsHeterogeneousUnits,
            useFloat64,
            span);
    }

    /// <summary>
    /// Computes the definite integral <c>∫_a^b f(x) dx</c> using global adaptive
    /// Gauss-Kronrod G7/K15 quadrature with subdivision and cancellation guards.
    /// Reconciles compatible units on <paramref name="aArg"/> and <paramref name="bArg"/>,
    /// and multiplies <c>f</c>'s output unit by the integration variable's unit.
    /// </summary>
    /// <param name="f">Integrand callable.</param>
    /// <param name="aArg">Lower bound.</param>
    /// <param name="bArg">Upper bound.</param>
    /// <param name="registry">Unit registry for derived-unit display normalization.</param>
    /// <param name="useFloat64">Whether the binary64 engine is active.</param>
    /// <param name="span">Call-site span for error anchoring.</param>
    /// <param name="cancellation">Cancellation token checked on every subdivision.</param>
    /// <returns>The definite integral carrying unit <c>U * V</c>.</returns>
    public static CalcValue Integrate(
        Func<CalcValue, CalcValue> f,
        CalcValue aArg,
        CalcValue bArg,
        UnitRegistry registry,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var (aDbl, bDbl, aDec, bDec, hasB64, ux) =
            NumericHelpers.ReconcileBounds(aArg, bArg, "integrate", span);

        // Zero-width interval: still evaluate f(a) once to validate type/domain and infer unit.
        if (aDbl == bDbl)
        {
            var probe = EvaluateIntegrand(
                f,
                !useFloat64 && !hasB64 && aDec is { } ad
                    ? NumericHelpers.MakeRealFromDecimal(ad, ux)
                    : NumericHelpers.MakeRealFromDouble(aDbl, ux, useFloat64, span),
                span);
            var (zeroUnit, _) = UnitArithmetic.CombineMultiplicative(
                probe.Unit, ux, sign: +1, span, registry);
            return useFloat64
                ? NumericHelpers.MakeRealFromDouble(0.0, zeroUnit, useFloat64: true, span)
                : NumericHelpers.MakeRealFromDecimal(0m, zeroUnit);
        }

        // Probe midpoint once to infer output unit and whether integrand yields Binary64Value.
        var flipped = aDbl > bDbl;
        var loDbl = flipped ? bDbl : aDbl;
        var hiDbl = flipped ? aDbl : bDbl;

        var useDec = !useFloat64 && !hasB64 && aDec is not null && bDec is not null;
        if (useDec)
        {
            var loDec = flipped ? bDec!.Value : aDec!.Value;
            var hiDec = flipped ? aDec!.Value : bDec!.Value;
            var midProbe = EvaluateIntegrand(
                f, NumericHelpers.MakeRealFromDecimal((loDec + hiDec) / 2m, ux), span);
            var uy = midProbe.Unit;

            if (!midProbe.IsBinary64 && midProbe.AsDecimal is { } midVal)
            {
                try
                {
                    var integralDec = IntegrateDecimal(
                        f, loDec, hiDec, midVal, ux, uy, span, cancellation);
                    if (flipped)
                    {
                        integralDec = -integralDec;
                    }

                    var (resUnit, fixup) = UnitArithmetic.CombineMultiplicative(
                        uy, ux, sign: +1, span, registry);
                    return NumericHelpers.MakeRealFromDecimal(integralDec * fixup, resUnit);
                }
                catch (OverflowException)
                {
                    // Fall back to binary64 path if decimal overflows on steep integrands.
                }
                catch (Binary64RequiredException)
                {
                    // Fall back to binary64 path if integrand yields a Binary64Value mid-quadrature.
                }
            }
        }

        // Binary64 adaptive G7/K15 path.
        var midProbeDbl = EvaluateIntegrand(
            f, NumericHelpers.MakeRealFromDouble(0.5 * (loDbl + hiDbl), ux, useFloat64: true, span), span);
        var uyDbl = midProbeDbl.Unit;
        var integralDbl = IntegrateDouble(
            f, loDbl, hiDbl, midProbeDbl.AsDouble, ux, uyDbl, useFloat64, span, cancellation);
        if (flipped)
        {
            integralDbl = -integralDbl;
        }

        var (unitDbl, fixupDbl) = UnitArithmetic.CombineMultiplicative(
            uyDbl, ux, sign: +1, span, registry);
        return NumericHelpers.MakeRealFromDouble(integralDbl * (double)fixupDbl, unitDbl, useFloat64, span);
    }

    /// <summary>
    /// Computes the composite trapezoidal integral of sampled data vectors <paramref name="xsArg"/>
    /// and <paramref name="ysArg"/>. Uses packed vector fast paths, propagates NaN, and
    /// multiplies <c>ys.Unit * xs.Unit</c>.
    /// </summary>
    /// <param name="xsArg">Sample abscissae vector (length &gt;= 2).</param>
    /// <param name="ysArg">Sample ordinates vector (same length as <paramref name="xsArg"/>).</param>
    /// <param name="registry">Unit registry for derived-unit display normalization.</param>
    /// <param name="useFloat64">Whether the binary64 engine is active.</param>
    /// <param name="span">Call-site span for error anchoring.</param>
    /// <returns>The trapezoidal integral carrying unit <c>ys.Unit * xs.Unit</c>.</returns>
    public static CalcValue Trapz(
        CalcValue xsArg,
        CalcValue ysArg,
        UnitRegistry registry,
        bool useFloat64,
        SourceSpan span)
    {
        if (xsArg is not VectorValue xs)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                $"'trapz' expects a vector for xs, got {TypeName.Of(xsArg)}");
        }

        if (ysArg is not VectorValue ys)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                $"'trapz' expects a vector for ys, got {TypeName.Of(ysArg)}");
        }

        if (xs.Length != ys.Length)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch,
                span,
                $"'trapz' requires equal-length vectors, got lengths {xs.Length} and {ys.Length}",
                hint: "xs and ys must have the same number of sample points");
        }

        if (xs.Length < 2)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "'trapz' requires at least 2 sample points",
                hint: "supply at least two (x, y) pairs to form a trapezoid");
        }

        NumericHelpers.RejectOffsetUnit(xs.Unit, "trapz", span);
        NumericHelpers.RejectOffsetUnit(ys.Unit, "trapz", span);

        var (resultUnit, fixup) = UnitArithmetic.CombineMultiplicative(
            ys.Unit, xs.Unit, sign: +1, span, registry);

        if (xs.HasNaN || ys.HasNaN)
        {
            return new NaNValue { Unit = resultUnit };
        }

        var n = xs.Length;

        // Packed fast paths for dense decimal/int64/float64 vectors.
        if (useFloat64 || xs.IsPackedFloat64 || ys.IsPackedFloat64)
        {
            var xd = ExtractDoublesFast(xs, "xs", span);
            var yd = ExtractDoublesFast(ys, "ys", span);
            var sum = 0.0;
            for (var i = 0; i < n - 1; i++)
            {
                sum += 0.5 * (yd[i] + yd[i + 1]) * (xd[i + 1] - xd[i]);
            }

            return NumericHelpers.MakeRealFromDouble(
                sum * (double)fixup, resultUnit, useFloat64, span, tightenIntegral: true);
        }

        if (TryExtractDecimalsFast(xs, "xs", span, out var xDec)
            && TryExtractDecimalsFast(ys, "ys", span, out var yDec))
        {
            try
            {
                var sum = 0m;
                for (var i = 0; i < n - 1; i++)
                {
                    sum += 0.5m * (yDec[i] + yDec[i + 1]) * (xDec[i + 1] - xDec[i]);
                }

                return NumericHelpers.MakeRealFromDecimal(sum * fixup, resultUnit, tightenIntegral: true);
            }
            catch (OverflowException)
            {
                // Fall back to double path on decimal overflow.
            }
        }

        var xFallback = ExtractDoublesFast(xs, "xs", span);
        var yFallback = ExtractDoublesFast(ys, "ys", span);
        var sumDbl = 0.0;
        for (var i = 0; i < n - 1; i++)
        {
            sumDbl += 0.5 * (yFallback[i] + yFallback[i + 1]) * (xFallback[i + 1] - xFallback[i]);
        }

        return NumericHelpers.MakeRealFromDouble(
            sumDbl * (double)fixup, resultUnit, useFloat64: false, span, tightenIntegral: true);
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    private sealed class Binary64RequiredException : Exception;

    private readonly record struct IntervalDec(decimal Lo, decimal Hi, decimal Val, decimal Err, int Depth);
    private readonly record struct IntervalDbl(double Lo, double Hi, double Val, double Err, int Depth);

    private static NumericHelpers.RealScalar EvaluateIntegrand(
        Func<CalcValue, CalcValue> f,
        CalcValue xVal,
        SourceSpan span)
    {
        try
        {
            return NumericHelpers.ExtractReal(f(xVal), "integrate", "f(x)", span);
        }
        catch (CalcError err) when (err.Kind is ErrorKind.DivisionByZero or ErrorKind.Overflow)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                $"integrate encountered a singularity or overflow ({err.Message})",
                hint: "ensure the integrand is finite and integrable over [a, b]");
        }
    }

    private static (double AsDouble, decimal? AsDecimal, bool IsBinary64) EvaluateIntegrandAligned(
        Func<CalcValue, CalcValue> f,
        CalcValue xVal,
        UnitDimension? expectedUnit,
        SourceSpan span)
    {
        try
        {
            return NumericHelpers.AlignRealToUnit(f(xVal), expectedUnit, "integrate", "f(x)", span);
        }
        catch (CalcError err) when (err.Kind is ErrorKind.DivisionByZero or ErrorKind.Overflow)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                $"integrate encountered a singularity or overflow ({err.Message})",
                hint: "ensure the integrand is finite and integrable over [a, b]");
        }
    }

    private static decimal IntegrateDecimal(
        Func<CalcValue, CalcValue> f,
        decimal lo,
        decimal hi,
        decimal initialMidVal,
        UnitDimension? ux,
        UnitDimension? uy,
        SourceSpan span,
        CancellationToken cancellation)
    {
        var (rootVal, rootErr) = EvalGk15Dec(f, lo, hi, initialMidVal, ux, uy, span);
        var tol0 = Math.Max(DecimalAbsoluteTolerance, DecimalRelativeTolerance * Math.Abs(rootVal));
        if (rootErr <= tol0)
        {
            return rootVal;
        }

        var pq = new PriorityQueue<IntervalDec, double>();
        pq.Enqueue(new IntervalDec(lo, hi, rootVal, rootErr, 0), -(double)rootErr);
        var totalVal = rootVal;
        var totalErr = rootErr;
        var subdivisions = 0;

        while (pq.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();

            var tol = Math.Max(DecimalAbsoluteTolerance, DecimalRelativeTolerance * Math.Abs(totalVal));
            if (totalErr <= tol)
            {
                return totalVal;
            }

            if (subdivisions >= MaxSubdivisions)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "integrate failed to converge within the subdivision limit (integrand may be singular or highly oscillatory)",
                    hint: "split the interval at discontinuities or check for non-integrable poles");
            }

            var cur = pq.Dequeue();
            if (cur.Depth >= MaxDepth || cur.Hi - cur.Lo <= 1e-26m * Math.Max(1m, Math.Abs(cur.Lo) + Math.Abs(cur.Hi)))
            {
                // Cannot subdivide further; if overall error is still large, report non-convergence.
                if (totalErr > 100m * tol)
                {
                    throw new CalcError(
                        ErrorKind.Domain,
                        span,
                        "integrate failed to converge (possible singularity in integrand)",
                        hint: "split the interval at discontinuities or check for poles");
                }

                return totalVal;
            }

            var mid = (cur.Lo + cur.Hi) / 2m;
            var (lVal, lErr) = EvalGk15Dec(f, cur.Lo, mid, null, ux, uy, span);
            var (rVal, rErr) = EvalGk15Dec(f, mid, cur.Hi, null, ux, uy, span);

            totalVal += (lVal + rVal) - cur.Val;
            totalErr += (lErr + rErr) - cur.Err;
            if (totalErr < 0m)
            {
                totalErr = 0m;
            }

            pq.Enqueue(new IntervalDec(cur.Lo, mid, lVal, lErr, cur.Depth + 1), -(double)lErr);
            pq.Enqueue(new IntervalDec(mid, cur.Hi, rVal, rErr, cur.Depth + 1), -(double)rErr);
            subdivisions++;
        }

        return totalVal;
    }

    private static (decimal Val, decimal Err) EvalGk15Dec(
        Func<CalcValue, CalcValue> f,
        decimal a,
        decimal b,
        decimal? knownMidVal,
        UnitDimension? ux,
        UnitDimension? uy,
        SourceSpan span)
    {
        var center = (a + b) / 2m;
        var halfLen = (b - a) / 2m;

        decimal fCenter;
        if (knownMidVal is { } km)
        {
            fCenter = km;
        }
        else
        {
            var fc = EvaluateIntegrandAligned(f, NumericHelpers.MakeRealFromDecimal(center, ux), uy, span);
            if (fc.IsBinary64 || fc.AsDecimal is null)
            {
                throw new Binary64RequiredException();
            }

            fCenter = fc.AsDecimal.Value;
        }

        var resK = fCenter * GkWeightsK15Dec[7];
        var resG = fCenter * GkWeightsG7Dec[3];

        var gIdx = 0;
        for (var i = 0; i < 7; i++)
        {
            var abscissa = halfLen * GkNodesDec[i];
            var fp = EvaluateIntegrandAligned(f, NumericHelpers.MakeRealFromDecimal(center + abscissa, ux), uy, span);
            var fm = EvaluateIntegrandAligned(f, NumericHelpers.MakeRealFromDecimal(center - abscissa, ux), uy, span);
            if (fp.IsBinary64 || fm.IsBinary64 || fp.AsDecimal is null || fm.AsDecimal is null)
            {
                throw new Binary64RequiredException();
            }

            var fSum = fp.AsDecimal.Value + fm.AsDecimal.Value;
            resK += GkWeightsK15Dec[i] * fSum;
            if ((i & 1) == 1)
            {
                resG += GkWeightsG7Dec[gIdx++] * fSum;
            }
        }

        var val = resK * halfLen;
        var err = Math.Abs((resK - resG) * halfLen);
        return (val, err);
    }

    private static double IntegrateDouble(
        Func<CalcValue, CalcValue> f,
        double lo,
        double hi,
        double initialMidVal,
        UnitDimension? ux,
        UnitDimension? uy,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation)
    {
        var (rootVal, rootErr) = EvalGk15Dbl(f, lo, hi, initialMidVal, ux, uy, useFloat64, span);
        var tol0 = Math.Max(AbsoluteTolerance, RelativeTolerance * Math.Abs(rootVal));
        if (rootErr <= tol0)
        {
            return rootVal;
        }

        var pq = new PriorityQueue<IntervalDbl, double>();
        pq.Enqueue(new IntervalDbl(lo, hi, rootVal, rootErr, 0), -rootErr);
        var totalVal = rootVal;
        var totalErr = rootErr;
        var subdivisions = 0;

        while (pq.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();

            var tol = Math.Max(AbsoluteTolerance, RelativeTolerance * Math.Abs(totalVal));
            if (totalErr <= tol)
            {
                return totalVal;
            }

            if (subdivisions >= MaxSubdivisions)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "integrate failed to converge within the subdivision limit (integrand may be singular or highly oscillatory)",
                    hint: "split the interval at discontinuities or check for non-integrable poles");
            }

            var cur = pq.Dequeue();
            if (cur.Depth >= MaxDepth || cur.Hi - cur.Lo <= 1e-14 * Math.Max(1.0, Math.Abs(cur.Lo) + Math.Abs(cur.Hi)))
            {
                if (totalErr > 100.0 * tol)
                {
                    throw new CalcError(
                        ErrorKind.Domain,
                        span,
                        "integrate failed to converge (possible singularity in integrand)",
                        hint: "split the interval at discontinuities or check for poles");
                }

                return totalVal;
            }

            var mid = 0.5 * (cur.Lo + cur.Hi);
            var (lVal, lErr) = EvalGk15Dbl(f, cur.Lo, mid, null, ux, uy, useFloat64, span);
            var (rVal, rErr) = EvalGk15Dbl(f, mid, cur.Hi, null, ux, uy, useFloat64, span);

            totalVal += (lVal + rVal) - cur.Val;
            totalErr += (lErr + rErr) - cur.Err;
            if (totalErr < 0.0)
            {
                totalErr = 0.0;
            }

            pq.Enqueue(new IntervalDbl(cur.Lo, mid, lVal, lErr, cur.Depth + 1), -lErr);
            pq.Enqueue(new IntervalDbl(mid, cur.Hi, rVal, rErr, cur.Depth + 1), -rErr);
            subdivisions++;
        }

        return totalVal;
    }

    private static (double Val, double Err) EvalGk15Dbl(
        Func<CalcValue, CalcValue> f,
        double a,
        double b,
        double? knownMidVal,
        UnitDimension? ux,
        UnitDimension? uy,
        bool useFloat64,
        SourceSpan span)
    {
        var center = 0.5 * (a + b);
        var halfLen = 0.5 * (b - a);

        var fCenter = knownMidVal ?? EvaluateIntegrandAligned(
            f, NumericHelpers.MakeRealFromDouble(center, ux, useFloat64, span), uy, span).AsDouble;

        var resK = fCenter * GkWeightsK15Dbl[7];
        var resG = fCenter * GkWeightsG7Dbl[3];

        var gIdx = 0;
        for (var i = 0; i < 7; i++)
        {
            var abscissa = halfLen * GkNodesDbl[i];
            var fp = EvaluateIntegrandAligned(
                f, NumericHelpers.MakeRealFromDouble(center + abscissa, ux, useFloat64, span), uy, span).AsDouble;
            var fm = EvaluateIntegrandAligned(
                f, NumericHelpers.MakeRealFromDouble(center - abscissa, ux, useFloat64, span), uy, span).AsDouble;

            var fSum = fp + fm;
            resK += GkWeightsK15Dbl[i] * fSum;
            if ((i & 1) == 1)
            {
                resG += GkWeightsG7Dbl[gIdx++] * fSum;
            }
        }

        var val = resK * halfLen;
        var err = Math.Abs((resK - resG) * halfLen);
        if (!double.IsFinite(val) || !double.IsFinite(err))
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "integrate encountered a non-finite integrand value");
        }

        return (val, err);
    }

    private static (double AsDouble, decimal? AsDecimal, bool IsBinary64) EvalGradPointDec(
        Func<CalcValue, CalcValue> f,
        NumericHelpers.RealVector v0,
        int index,
        decimal perturbedCoord,
        ref UnitDimension? uy,
        ref bool uyKnown,
        SourceSpan span)
    {
        var buf = new decimal[v0.Decimals!.Length];
        Array.Copy(v0.Decimals, buf, buf.Length);
        buf[index] = perturbedCoord;

        var arg = NumericHelpers.MakeVectorFromDecimals(
            buf, v0.SharedUnit, v0.ComponentUnits, v0.IsHeterogeneousUnits);
        var res = f(arg);

        if (!uyKnown)
        {
            var raw = NumericHelpers.ExtractReal(res, "grad", "f(v)", span);
            uy = raw.Unit;
            uyKnown = true;
            return (raw.AsDouble, raw.AsDecimal, raw.IsBinary64);
        }

        return NumericHelpers.AlignRealToUnit(res, uy, "grad", "f(v)", span);
    }

    private static double EvalGradPointDbl(
        Func<CalcValue, CalcValue> f,
        NumericHelpers.RealVector v0,
        int index,
        double perturbedCoord,
        ref UnitDimension? uy,
        ref bool uyKnown,
        bool useFloat64,
        SourceSpan span)
    {
        var buf = new double[v0.Doubles.Length];
        Array.Copy(v0.Doubles, buf, buf.Length);
        buf[index] = perturbedCoord;

        var arg = NumericHelpers.MakeVectorFromDoubles(
            buf, v0.SharedUnit, v0.ComponentUnits, v0.IsHeterogeneousUnits, useFloat64, span);
        var res = f(arg);

        if (!uyKnown)
        {
            var raw = NumericHelpers.ExtractReal(res, "grad", "f(v)", span);
            uy = raw.Unit;
            uyKnown = true;
            return raw.AsDouble;
        }

        return NumericHelpers.AlignRealToUnit(res, uy, "grad", "f(v)", span).AsDouble;
    }

    private static bool TryExtractDecimalsFast(
        VectorValue vec,
        string role,
        SourceSpan span,
        out decimal[] values)
    {
        var n = vec.Length;
        values = new decimal[n];

        if (vec.IsPackedDecimal)
        {
            vec.AsDecimalSpan().CopyTo(values);
            return true;
        }

        if (vec.IsPackedInt64)
        {
            var src = vec.AsInt64Span();
            for (var i = 0; i < n; i++)
            {
                values[i] = src[i];
            }

            return true;
        }

        if (vec.IsPackedFloat64)
        {
            return false;
        }

        for (var i = 0; i < n; i++)
        {
            var elem = vec.ElementAt(i);
            if (elem.Unit is not null)
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    $"'trapz' does not support heterogeneous element units in {role}",
                    hint: "attach a shared unit to the vector, e.g. ([0, 1, 2] s)");
            }

            var extracted = NumericHelpers.ExtractReal(elem, "trapz", $"{role}[{i}]", span);
            if (extracted.IsBinary64 || extracted.AsDecimal is null)
            {
                return false;
            }

            values[i] = extracted.AsDecimal.Value;
        }

        return true;
    }

    private static double[] ExtractDoublesFast(VectorValue vec, string role, SourceSpan span)
    {
        var n = vec.Length;
        var values = new double[n];

        if (vec.IsPackedFloat64)
        {
            vec.AsFloat64Span().CopyTo(values);
            return values;
        }

        if (vec.IsPackedDecimal)
        {
            var src = vec.AsDecimalSpan();
            for (var i = 0; i < n; i++)
            {
                values[i] = (double)src[i];
            }

            return values;
        }

        if (vec.IsPackedInt64)
        {
            var src = vec.AsInt64Span();
            for (var i = 0; i < n; i++)
            {
                values[i] = src[i];
            }

            return values;
        }

        for (var i = 0; i < n; i++)
        {
            var elem = vec.ElementAt(i);
            if (elem.Unit is not null)
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    $"'trapz' does not support heterogeneous element units in {role}",
                    hint: "attach a shared unit to the vector, e.g. ([0, 1, 2] s)");
            }

            values[i] = NumericHelpers.ExtractReal(elem, "trapz", $"{role}[{i}]", span).AsDouble;
        }

        return values;
    }
}
