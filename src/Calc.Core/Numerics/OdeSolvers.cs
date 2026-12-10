using System.Collections.Immutable;
using System.Threading;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Numerics;

/// <summary>
/// Pure, unit-aware ordinary differential equation solvers for scalar and coupled
/// vector-state initial-value problems <c>y' = f(t, y)</c>:
/// fixed-step 4th-order Runge-Kutta (<c>rk4</c>, <c>rk4Trace</c>) and adaptive
/// embedded Dormand-Prince RK45 (<c>ode</c>).
/// Decoupled from AST and evaluator state via callable delegates. Zero I/O.
/// </summary>
public static class OdeSolvers
{
    private const int MaxFixedSteps = 1_000_000;
    private const int PerfStepWarningThreshold = 10_000;
    private const int MaxAdaptiveSteps = 100_000;
    private const double Rtol = 1e-7;
    private const double Atol = 1e-10;
    private const double MachineEps = 2.220446049250313e-16;

    // Dormand-Prince 5(4) (DOPRI5) Butcher tableau coefficients.
    private const double C2 = 1.0 / 5.0;
    private const double C3 = 3.0 / 10.0;
    private const double C4 = 4.0 / 5.0;
    private const double C5 = 8.0 / 9.0;

    private const double A21 = 1.0 / 5.0;

    private const double A31 = 3.0 / 40.0;
    private const double A32 = 9.0 / 40.0;

    private const double A41 = 44.0 / 45.0;
    private const double A42 = -56.0 / 15.0;
    private const double A43 = 32.0 / 9.0;

    private const double A51 = 19372.0 / 6561.0;
    private const double A52 = -25360.0 / 2187.0;
    private const double A53 = 64448.0 / 6561.0;
    private const double A54 = -212.0 / 729.0;

    private const double A61 = 9017.0 / 3168.0;
    private const double A62 = -355.0 / 33.0;
    private const double A63 = 46732.0 / 5247.0;
    private const double A64 = 49.0 / 176.0;
    private const double A65 = -5103.0 / 18656.0;

    // 5th-order solution weights (identical to stage 7 row -> FSAL).
    private const double B1 = 35.0 / 384.0;
    private const double B3 = 500.0 / 1113.0;
    private const double B4 = 125.0 / 192.0;
    private const double B5 = -2187.0 / 6784.0;
    private const double B6 = 11.0 / 84.0;

    // Embedded error coefficients e_i = b_i - b_hat_i (verified sum = 0).
    private const double E1 = 71.0 / 57600.0;
    private const double E3 = -71.0 / 16695.0;
    private const double E4 = 71.0 / 1920.0;
    private const double E5 = -17253.0 / 339200.0;
    private const double E6 = 22.0 / 525.0;
    private const double E7 = -1.0 / 40.0;

    /// <summary>
    /// Integrates <c>y' = f(t, y)</c> from <paramref name="t0Arg"/> to <paramref name="t1Arg"/>
    /// using <paramref name="stepsArg"/> uniform steps of classical 4th-order Runge-Kutta
    /// and returns the final state <c>y(t1)</c>.
    /// </summary>
    public static CalcValue Rk4(
        Func<CalcValue, CalcValue, CalcValue> f,
        CalcValue t0Arg,
        CalcValue y0Arg,
        CalcValue t1Arg,
        CalcValue stepsArg,
        UnitRegistry registry,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation = default,
        Action<CalcWarning>? onWarning = null)
    {
        var steps = ParseSteps(stepsArg, "rk4", span, onWarning);
        var (t0, t1, _, _, _, ut) = NumericHelpers.ReconcileBounds(t0Arg, t1Arg, "rk4", span);
        var state = ExtractInitialState(y0Arg, ut, "rk4", registry, span);

        var h = (t1 - t0) / steps;
        var y = (double[])state.Values.Clone();
        var yTmp = new double[state.Dimension];

        for (var step = 0; step < steps; step++)
        {
            cancellation.ThrowIfCancellationRequested();
            var t = t0 + (step * h);
            var tHalf = t + (0.5 * h);
            var tNext = step == steps - 1 ? t1 : t0 + ((step + 1) * h);

            var k1 = EvalRhs(f, t, y, ut, state, "rk4", useFloat64, span);
            LinComb(y, k1, 0.5 * h, yTmp);
            var k2 = EvalRhs(f, tHalf, yTmp, ut, state, "rk4", useFloat64, span);
            LinComb(y, k2, 0.5 * h, yTmp);
            var k3 = EvalRhs(f, tHalf, yTmp, ut, state, "rk4", useFloat64, span);
            LinComb(y, k3, h, yTmp);
            var k4 = EvalRhs(f, tNext, yTmp, ut, state, "rk4", useFloat64, span);

            var h6 = h / 6.0;
            for (var i = 0; i < state.Dimension; i++)
            {
                y[i] += h6 * (k1[i] + (2.0 * k2[i]) + (2.0 * k3[i]) + k4[i]);
                if (!double.IsFinite(y[i]))
                {
                    throw new CalcError(
                        ErrorKind.Overflow,
                        span,
                        "rk4 solution diverged to non-finite values",
                        hint: "use more steps or try the adaptive 'ode' solver");
                }
            }
        }

        return PackState(y, state, useFloat64, span);
    }

    /// <summary>
    /// Integrates <c>y' = f(t, y)</c> from <paramref name="t0Arg"/> to <paramref name="t1Arg"/>
    /// using <paramref name="stepsArg"/> uniform RK4 steps and returns the full trajectory
    /// record <c>{ t: VectorValue, y: VectorValue }</c> with <c>steps + 1</c> points.
    /// </summary>
    public static CalcValue Rk4Trace(
        Func<CalcValue, CalcValue, CalcValue> f,
        CalcValue t0Arg,
        CalcValue y0Arg,
        CalcValue t1Arg,
        CalcValue stepsArg,
        UnitRegistry registry,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation = default,
        Action<CalcWarning>? onWarning = null)
    {
        var steps = ParseSteps(stepsArg, "rk4Trace", span, onWarning);
        var (t0, t1, _, _, _, ut) = NumericHelpers.ReconcileBounds(t0Arg, t1Arg, "rk4Trace", span);
        var state = ExtractInitialState(y0Arg, ut, "rk4Trace", registry, span);

        var count = steps + 1;
        var ts = new double[count];
        var scalarYs = state.IsScalar ? new double[count] : null;
        var vectorYs = state.IsScalar ? null : ImmutableArray.CreateBuilder<CalcValue>(count);

        var y = (double[])state.Values.Clone();
        var yTmp = new double[state.Dimension];
        ts[0] = t0;
        if (scalarYs is not null)
        {
            scalarYs[0] = y[0];
        }
        else
        {
            vectorYs!.Add(PackState(y, state, useFloat64, span));
        }

        var h = (t1 - t0) / steps;
        for (var step = 0; step < steps; step++)
        {
            cancellation.ThrowIfCancellationRequested();
            var t = t0 + (step * h);
            var tHalf = t + (0.5 * h);
            var tNext = step == steps - 1 ? t1 : t0 + ((step + 1) * h);

            var k1 = EvalRhs(f, t, y, ut, state, "rk4Trace", useFloat64, span);
            LinComb(y, k1, 0.5 * h, yTmp);
            var k2 = EvalRhs(f, tHalf, yTmp, ut, state, "rk4Trace", useFloat64, span);
            LinComb(y, k2, 0.5 * h, yTmp);
            var k3 = EvalRhs(f, tHalf, yTmp, ut, state, "rk4Trace", useFloat64, span);
            LinComb(y, k3, h, yTmp);
            var k4 = EvalRhs(f, tNext, yTmp, ut, state, "rk4Trace", useFloat64, span);

            var h6 = h / 6.0;
            for (var i = 0; i < state.Dimension; i++)
            {
                y[i] += h6 * (k1[i] + (2.0 * k2[i]) + (2.0 * k3[i]) + k4[i]);
                if (!double.IsFinite(y[i]))
                {
                    throw new CalcError(
                        ErrorKind.Overflow,
                        span,
                        "rk4Trace solution diverged to non-finite values",
                        hint: "use more steps or try the adaptive 'ode' solver");
                }
            }

            ts[step + 1] = tNext;
            if (scalarYs is not null)
            {
                scalarYs[step + 1] = y[0];
            }
            else
            {
                vectorYs!.Add(PackState(y, state, useFloat64, span));
            }
        }

        return BuildTraceRecord(ts, scalarYs, vectorYs, ut, state, useFloat64, span);
    }

    /// <summary>
    /// Integrates <c>y' = f(t, y)</c> from <paramref name="t0Arg"/> to <paramref name="t1Arg"/>
    /// using the adaptive embedded Dormand-Prince RK45 solver (with FSAL, step-size control,
    /// max-step and min-step guards, and cancellation checks), returning
    /// <c>{ t: VectorValue, y: VectorValue }</c>.
    /// </summary>
    public static CalcValue Ode(
        Func<CalcValue, CalcValue, CalcValue> f,
        CalcValue t0Arg,
        CalcValue y0Arg,
        CalcValue t1Arg,
        UnitRegistry registry,
        bool useFloat64,
        SourceSpan span,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var (t0, t1, _, _, _, ut) = NumericHelpers.ReconcileBounds(t0Arg, t1Arg, "ode", span);
        var state = ExtractInitialState(y0Arg, ut, "ode", registry, span);
        var n = state.Dimension;

        var y = (double[])state.Values.Clone();
        // Always evaluate f(t0, y0) once to validate units/types and seed FSAL k1.
        var k1 = EvalRhs(f, t0, y, ut, state, "ode", useFloat64, span);

        var tList = new List<double> { t0 };
        var scalarYList = state.IsScalar ? new List<double> { y[0] } : null;
        var vectorYList = state.IsScalar ? null : ImmutableArray.CreateBuilder<CalcValue>();
        if (vectorYList is not null)
        {
            vectorYList.Add(PackState(y, state, useFloat64, span));
        }

        // Trivial interval t0 == t1.
        if (t0 == t1)
        {
            return BuildTraceRecord(
                [.. tList],
                scalarYList?.ToArray(),
                vectorYList,
                ut,
                state,
                useFloat64,
                span);
        }

        var direction = Math.Sign(t1 - t0);
        var spanLen = Math.Abs(t1 - t0);

        // Hairer-Norsett-Wanner initial step size heuristic.
        var d0 = ScaledRmsNorm(y, y, n);
        var d1 = ScaledRmsNorm(k1, y, n);
        var hMag = (d0 < 1e-5 || d1 < 1e-5) ? 1e-6 : 0.01 * (d0 / d1);
        hMag = Math.Min(hMag, spanLen);
        var minStepBase = 10.0 * MachineEps * Math.Max(1.0, Math.Max(Math.Abs(t0), Math.Abs(t1)));
        if (hMag < minStepBase)
        {
            hMag = Math.Min(spanLen, 1e-6 * spanLen);
        }

        var h = direction * hMag;
        var t = t0;
        var yStage = new double[n];
        var yNext = new double[n];
        var errVec = new double[n];
        var totalAttempts = 0;
        var prevRejected = false;

        while (direction * (t1 - t) > 0.0)
        {
            cancellation.ThrowIfCancellationRequested();

            if (totalAttempts >= MaxAdaptiveSteps)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    $"ode exceeded maximum step limit ({MaxAdaptiveSteps}); problem may be stiff or singular",
                    hint: "check for singularities or integrate over a shorter interval");
            }

            totalAttempts++;

            var minStep = 10.0 * MachineEps * Math.Max(Math.Abs(t), spanLen);
            if (Math.Abs(h) < minStep)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "ode step size underflowed; problem may be stiff or have a finite-time singularity",
                    hint: "check for blow-up or discontinuities on [t0, t1]");
            }

            var isFinalStep = false;
            if (direction * (t + h - t1) >= 0.0)
            {
                h = t1 - t;
                isFinalStep = true;
            }

            var tNext = isFinalStep ? t1 : t + h;

            double[] k2, k3, k4, k5, k6, k7;
            var stageOverflowed = false;
            try
            {
                // Stage 2
                for (var i = 0; i < n; i++)
                {
                    yStage[i] = y[i] + (h * A21 * k1[i]);
                }

                k2 = EvalRhs(f, t + (C2 * h), yStage, ut, state, "ode", useFloat64, span);

                // Stage 3
                for (var i = 0; i < n; i++)
                {
                    yStage[i] = y[i] + (h * ((A31 * k1[i]) + (A32 * k2[i])));
                }

                k3 = EvalRhs(f, t + (C3 * h), yStage, ut, state, "ode", useFloat64, span);

                // Stage 4
                for (var i = 0; i < n; i++)
                {
                    yStage[i] = y[i] + (h * ((A41 * k1[i]) + (A42 * k2[i]) + (A43 * k3[i])));
                }

                k4 = EvalRhs(f, t + (C4 * h), yStage, ut, state, "ode", useFloat64, span);

                // Stage 5
                for (var i = 0; i < n; i++)
                {
                    yStage[i] = y[i] + (h * ((A51 * k1[i]) + (A52 * k2[i]) + (A53 * k3[i]) + (A54 * k4[i])));
                }

                k5 = EvalRhs(f, t + (C5 * h), yStage, ut, state, "ode", useFloat64, span);

                // Stage 6
                for (var i = 0; i < n; i++)
                {
                    yStage[i] = y[i] + (h * ((A61 * k1[i]) + (A62 * k2[i]) + (A63 * k3[i]) + (A64 * k4[i]) + (A65 * k5[i])));
                }

                k6 = EvalRhs(f, tNext, yStage, ut, state, "ode", useFloat64, span);

                // 5th-order candidate yNext
                for (var i = 0; i < n; i++)
                {
                    yNext[i] = y[i] + (h * ((B1 * k1[i]) + (B3 * k3[i]) + (B4 * k4[i]) + (B5 * k5[i]) + (B6 * k6[i])));
                    if (!double.IsFinite(yNext[i]))
                    {
                        stageOverflowed = true;
                        break;
                    }
                }

                if (stageOverflowed)
                {
                    k7 = Array.Empty<double>();
                }
                else
                {
                    // Stage 7 (FSAL: becomes k1 for the next accepted step)
                    k7 = EvalRhs(f, tNext, yNext, ut, state, "ode", useFloat64, span);
                }
            }
            catch (CalcError err) when (err.Kind is ErrorKind.Overflow or ErrorKind.Domain or ErrorKind.DivisionByZero)
            {
                // Trial step overshot into overflow or blow-up; shrink step size and retry.
                stageOverflowed = true;
                k2 = k3 = k4 = k5 = k6 = k7 = Array.Empty<double>();
            }

            if (stageOverflowed)
            {
                h *= 0.25;
                prevRejected = true;
                continue;
            }

            // Embedded error estimate (5th - 4th order).
            var errSqSum = 0.0;
            for (var i = 0; i < n; i++)
            {
                errVec[i] = h * ((E1 * k1[i]) + (E3 * k3[i]) + (E4 * k4[i]) + (E5 * k5[i]) + (E6 * k6[i]) + (E7 * k7[i]));
                var sc = Atol + (Rtol * Math.Max(Math.Abs(y[i]), Math.Abs(yNext[i])));
                var ratio = errVec[i] / sc;
                errSqSum += ratio * ratio;
            }

            var errNorm = Math.Sqrt(errSqSum / n);
            if (!double.IsFinite(errNorm))
            {
                h *= 0.25;
                prevRejected = true;
                continue;
            }

            if (errNorm <= 1.0)
            {
                // Accept step!
                t = tNext;
                Array.Copy(yNext, y, n);
                k1 = k7; // FSAL

                tList.Add(t);
                if (scalarYList is not null)
                {
                    scalarYList.Add(y[0]);
                }
                else
                {
                    vectorYList!.Add(PackState(y, state, useFloat64, span));
                }

                if (isFinalStep)
                {
                    break;
                }

                var factor = errNorm == 0.0
                    ? 5.0
                    : Math.Clamp(0.9 * Math.Pow(errNorm, -0.2), 0.2, 5.0);
                if (prevRejected)
                {
                    factor = Math.Min(factor, 1.0);
                }

                h *= factor;
                prevRejected = false;
            }
            else
            {
                // Reject step and shrink h.
                var factor = Math.Max(0.1, 0.9 * Math.Pow(errNorm, -0.25));
                h *= factor;
                prevRejected = true;
            }
        }

        return BuildTraceRecord(
            [.. tList],
            scalarYList?.ToArray(),
            vectorYList,
            ut,
            state,
            useFloat64,
            span);
    }

    // -------------------------------------------------------------------------
    // Internal state representation & helpers
    // -------------------------------------------------------------------------

    private readonly record struct OdeStateSpec(
        bool IsScalar,
        int Dimension,
        double[] Values,
        UnitDimension? SharedUnit,
        UnitDimension?[] ComponentUnits,
        bool IsHeterogeneousUnits,
        UnitDimension?[] ExpectedRateUnits,
        double[] RateDivisors);

    private static int ParseSteps(
        CalcValue stepsArg,
        string opName,
        SourceSpan span,
        Action<CalcWarning>? onWarning)
    {
        if (stepsArg.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{opName}' requires a dimensionless integer for steps");
        }

        var raw = NumericHelpers.ExtractReal(stepsArg, opName, "steps", span);
        if (raw.AsDouble != Math.Truncate(raw.AsDouble)
            || raw.AsDouble < 1.0
            || raw.AsDouble > MaxFixedSteps)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                $"'{opName}' requires steps to be an integer in [1, {MaxFixedSteps}]",
                hint: "pass a positive integer step count, e.g. 100");
        }

        var steps = (int)raw.AsDouble;
        if (steps > PerfStepWarningThreshold)
        {
            onWarning?.Invoke(new CalcWarning(
                "performance",
                $"'{opName}' step count ({steps}) exceeds {PerfStepWarningThreshold}; consider using adaptive 'ode' for large spans"));
        }

        return steps;
    }

    private static OdeStateSpec ExtractInitialState(
        CalcValue y0Arg,
        UnitDimension? ut,
        string opName,
        UnitRegistry registry,
        SourceSpan span)
    {
        if (y0Arg is VectorValue)
        {
            var vec = NumericHelpers.ExtractRealVector(y0Arg, opName, "initial state y0", span);
            var n = vec.Doubles.Length;
            var expectedRates = new UnitDimension?[n];
            var divisors = new double[n];
            for (var i = 0; i < n; i++)
            {
                var (ru, fixup) = UnitArithmetic.CombineMultiplicative(
                    vec.ComponentUnits[i], ut, sign: -1, span, registry);
                expectedRates[i] = ru;
                divisors[i] = (double)fixup;
            }

            return new OdeStateSpec(
                IsScalar: false,
                Dimension: n,
                Values: vec.Doubles,
                SharedUnit: vec.SharedUnit,
                ComponentUnits: vec.ComponentUnits,
                IsHeterogeneousUnits: vec.IsHeterogeneousUnits,
                ExpectedRateUnits: expectedRates,
                RateDivisors: divisors);
        }

        if (y0Arg is IntegerValue or ScalarValue or NaNValue)
        {
            var s = NumericHelpers.ExtractReal(y0Arg, opName, "initial state y0", span);
            var (ru, fixup) = UnitArithmetic.CombineMultiplicative(
                s.Unit, ut, sign: -1, span, registry);
            return new OdeStateSpec(
                IsScalar: true,
                Dimension: 1,
                Values: [s.AsDouble],
                SharedUnit: s.Unit,
                ComponentUnits: [s.Unit],
                IsHeterogeneousUnits: false,
                ExpectedRateUnits: [ru],
                RateDivisors: [(double)fixup]);
        }

        throw new CalcError(
            ErrorKind.Type,
            span,
            $"'{opName}' expects a real number or vector for initial state y0, got {TypeName.Of(y0Arg)}");
    }

    private static double[] EvalRhs(
        Func<CalcValue, CalcValue, CalcValue> f,
        double t,
        double[] y,
        UnitDimension? ut,
        OdeStateSpec spec,
        string opName,
        bool useFloat64,
        SourceSpan span)
    {
        var tVal = NumericHelpers.MakeRealFromDouble(t, ut, useFloat64, span);
        var yVal = PackState(y, spec, useFloat64, span);
        var dyVal = f(tVal, yVal);

        if (spec.IsScalar)
        {
            var aligned = NumericHelpers.AlignRealToUnit(
                dyVal, spec.ExpectedRateUnits[0], opName, "f(t, y)", span);
            return [aligned.AsDouble / spec.RateDivisors[0]];
        }

        if (dyVal is not VectorValue vec)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                $"'{opName}' expects f(t, y) to return a vector of length {spec.Dimension}, got {TypeName.Of(dyVal)}");
        }

        if (vec.Length != spec.Dimension)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch,
                span,
                $"'{opName}' expects f(t, y) to have length {spec.Dimension} matching y0, got {vec.Length}");
        }

        NumericHelpers.RejectOffsetUnit(vec.Unit, opName, span);
        var rates = new double[spec.Dimension];
        for (var i = 0; i < spec.Dimension; i++)
        {
            var elem = vec.Unit is { } su ? vec.ElementAt(i) with { Unit = su } : vec.ElementAt(i);
            var aligned = NumericHelpers.AlignRealToUnit(
                elem, spec.ExpectedRateUnits[i], opName, $"f(t, y)[{i}]", span);
            rates[i] = aligned.AsDouble / spec.RateDivisors[i];
        }

        return rates;
    }

    private static CalcValue PackState(
        double[] y,
        OdeStateSpec spec,
        bool useFloat64,
        SourceSpan span)
    {
        if (spec.IsScalar)
        {
            return NumericHelpers.MakeRealFromDouble(y[0], spec.SharedUnit, useFloat64, span);
        }

        return NumericHelpers.MakeVectorFromDoubles(
            y, spec.SharedUnit, spec.ComponentUnits, spec.IsHeterogeneousUnits, useFloat64, span);
    }

    private static RecordValue BuildTraceRecord(
        double[] ts,
        double[]? scalarYs,
        ImmutableArray<CalcValue>.Builder? vectorYs,
        UnitDimension? ut,
        OdeStateSpec spec,
        bool useFloat64,
        SourceSpan span)
    {
        var tVec = NumericHelpers.MakeVectorFromDoubles(
            ts, ut, componentUnits: null, isHeterogeneous: false, useFloat64, span);
        var yVec = scalarYs is not null
            ? NumericHelpers.MakeVectorFromDoubles(
                scalarYs, spec.SharedUnit, componentUnits: null, isHeterogeneous: false, useFloat64, span)
            : new VectorValue(vectorYs!.ToImmutable());

        return new RecordValue(
        [
            ("t", tVec),
            ("y", yVec),
        ]);
    }

    private static void LinComb(double[] y, double[] k, double scale, double[] dst)
    {
        for (var i = 0; i < y.Length; i++)
        {
            dst[i] = y[i] + (scale * k[i]);
        }
    }

    private static double ScaledRmsNorm(double[] v, double[] scaleRef, int n)
    {
        var sum = 0.0;
        for (var i = 0; i < n; i++)
        {
            var sc = Atol + (Rtol * Math.Abs(scaleRef[i]));
            var r = v[i] / sc;
            sum += r * r;
        }

        return Math.Sqrt(sum / n);
    }
}
