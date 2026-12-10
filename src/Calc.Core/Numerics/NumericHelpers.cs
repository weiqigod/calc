using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Numerics;

/// <summary>
/// Shared scalar, vector, and unit-reconciliation helpers for numerical algorithms
/// in <see cref="Calc.Core.Numerics"/>. Zero I/O, NativeAOT-safe.
/// </summary>
internal static class NumericHelpers
{
    /// <summary>Extracted real scalar with both binary64 and optional exact decimal views.</summary>
    internal readonly record struct RealScalar(
        double AsDouble,
        decimal? AsDecimal,
        bool IsBinary64,
        UnitDimension? Unit);

    /// <summary>Extracted real vector preserving either a shared unit or per-component units.</summary>
    internal readonly record struct RealVector(
        double[] Doubles,
        decimal[]? Decimals,
        bool HasBinary64,
        UnitDimension? SharedUnit,
        UnitDimension?[] ComponentUnits,
        bool IsHeterogeneousUnits);

    /// <summary>
    /// Rejects offset temperature units (<c>degC</c>, <c>degF</c>) that cannot participate
    /// directly in calculus, root-finding, or ODE stepping without first converting to an
    /// absolute or difference scale.
    /// </summary>
    internal static void RejectOffsetUnit(UnitDimension? unit, string opName, SourceSpan span)
    {
        if (unit is { Offset: not 0m } u)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"'{opName}' does not support offset temperature unit '{u.DisplayName}'",
                hint: "convert to kelvin (toK) or a temperature difference unit (deltaC/deltaF) first");
        }
    }

    /// <summary>Extracts a finite real scalar (rejecting NaN, non-real types, and offset units).</summary>
    internal static RealScalar ExtractReal(
        CalcValue value,
        string opName,
        string role,
        SourceSpan span)
    {
        RejectOffsetUnit(value.Unit, opName, span);

        switch (value)
        {
            case NaNValue:
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    $"'{opName}' received NaN for {role}",
                    hint: "ensure the function and bounds evaluate to finite real numbers");

            case IntegerValue integer:
                return new RealScalar(integer.Value, integer.Value, IsBinary64: false, value.Unit);

            case ScalarValue { Binary64Value: { } b64 }:
                if (!double.IsFinite(b64))
                {
                    throw new CalcError(
                        ErrorKind.Overflow,
                        span,
                        $"'{opName}' received a non-finite number for {role}");
                }

                decimal? maybeDec = TryToDecimal(b64);
                return new RealScalar(b64, maybeDec, IsBinary64: true, value.Unit);

            case ScalarValue scalar:
                return new RealScalar((double)scalar.Value, scalar.Value, IsBinary64: false, value.Unit);

            default:
                throw new CalcError(
                    ErrorKind.Type,
                    span,
                    $"'{opName}' expects a real number for {role}, got {TypeName.Of(value)}");
        }
    }

    /// <summary>
    /// Extracts a finite real scalar and converts its magnitude into <paramref name="expectedUnit"/>,
    /// raising <see cref="ErrorKind.UnitMismatch"/> when dimensions are incompatible.
    /// </summary>
    internal static (double AsDouble, decimal? AsDecimal, bool IsBinary64) AlignRealToUnit(
        CalcValue value,
        UnitDimension? expectedUnit,
        string opName,
        string role,
        SourceSpan span)
    {
        var raw = ExtractReal(value, opName, role, span);
        var (_, scaleFactor) = UnitArithmetic.CombineAdditive(
            expectedUnit, raw.Unit, isAdd: false, span);

        var dbl = raw.AsDouble * (double)scaleFactor;
        if (!double.IsFinite(dbl))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                $"'{opName}' overflowed while converting units for {role}");
        }

        decimal? dec = null;
        if (raw.AsDecimal is { } d)
        {
            try
            {
                dec = scaleFactor == 1m ? d : d * scaleFactor;
            }
            catch (OverflowException)
            {
                dec = null;
            }
        }

        return (dbl, dec, raw.IsBinary64 || dec is null);
    }

    /// <summary>
    /// Reconciles two scalar bounds <paramref name="aArg"/> and <paramref name="bArg"/>
    /// into <paramref name="aArg"/>'s unit, rejecting offset units and incompatible dimensions.
    /// </summary>
    internal static (
        double ADouble,
        double BDouble,
        decimal? ADecimal,
        decimal? BDecimal,
        bool HasBinary64,
        UnitDimension? Unit) ReconcileBounds(
        CalcValue aArg,
        CalcValue bArg,
        string opName,
        SourceSpan span)
    {
        var a = ExtractReal(aArg, opName, "lower bound", span);
        var (bDbl, bDec, bIsB64) = AlignRealToUnit(bArg, a.Unit, opName, "upper bound", span);
        var hasB64 = a.IsBinary64 || bIsB64 || a.AsDecimal is null || bDec is null;
        return (a.AsDouble, bDbl, a.AsDecimal, bDec, hasB64, a.Unit);
    }

    /// <summary>
    /// Extracts a non-empty real vector, preserving either a shared container unit or
    /// per-element heterogeneous units (e.g. physical ODE state vectors <c>[1 m, 0 m/s]</c>).
    /// </summary>
    internal static RealVector ExtractRealVector(
        CalcValue value,
        string opName,
        string role,
        SourceSpan span)
    {
        if (value is not VectorValue vec)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                $"'{opName}' expects a vector for {role}, got {TypeName.Of(value)}");
        }

        if (vec.Length == 0)
        {
            throw new CalcError(
                ErrorKind.EmptyCollection,
                span,
                $"'{opName}' requires a non-empty vector for {role}",
                hint: ErrorHints.EmptyCollection);
        }

        RejectOffsetUnit(vec.Unit, opName, span);

        var n = vec.Length;
        var doubles = new double[n];
        var decimals = new decimal[n];
        var canUseDecimals = true;
        var hasBinary64 = false;
        var compUnits = new UnitDimension?[n];

        if (vec.Unit is { } sharedUnit)
        {
            // Fast path when the container carries a shared unit.
            for (var i = 0; i < n; i++)
            {
                var elem = ExtractReal(vec.ElementAt(i), opName, $"{role}[{i}]", span);
                doubles[i] = elem.AsDouble;
                compUnits[i] = sharedUnit;
                hasBinary64 |= elem.IsBinary64;
                if (elem.AsDecimal is { } d)
                {
                    decimals[i] = d;
                }
                else
                {
                    canUseDecimals = false;
                }
            }

            return new RealVector(
                doubles,
                canUseDecimals ? decimals : null,
                hasBinary64 || !canUseDecimals,
                sharedUnit,
                compUnits,
                IsHeterogeneousUnits: false);
        }

        // General path: elements may be dimensionless, share an identical unit, or carry heterogeneous units.
        var allSame = true;
        UnitDimension? firstUnit = null;
        for (var i = 0; i < n; i++)
        {
            var elem = ExtractReal(vec.ElementAt(i), opName, $"{role}[{i}]", span);
            doubles[i] = elem.AsDouble;
            compUnits[i] = elem.Unit;
            hasBinary64 |= elem.IsBinary64;
            if (elem.AsDecimal is { } d)
            {
                decimals[i] = d;
            }
            else
            {
                canUseDecimals = false;
            }

            if (i == 0)
            {
                firstUnit = elem.Unit;
            }
            else if (!Equals(elem.Unit, firstUnit))
            {
                allSame = false;
            }
        }

        return new RealVector(
            doubles,
            canUseDecimals ? decimals : null,
            hasBinary64 || !canUseDecimals,
            allSame ? firstUnit : null,
            compUnits,
            IsHeterogeneousUnits: !allSame);
    }

    /// <summary>Creates a real <see cref="CalcValue"/> from a <see cref="double"/>.</summary>
    internal static CalcValue MakeRealFromDouble(
        double value,
        UnitDimension? unit,
        bool useFloat64,
        SourceSpan span,
        bool tightenIntegral = false)
    {
        if (!double.IsFinite(value))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                "numerical result is not finite (NaN or Infinity)");
        }

        if (useFloat64)
        {
            if (tightenIntegral && value >= long.MinValue && value <= long.MaxValue && value == Math.Truncate(value))
            {
                var iv = new IntegerValue((long)value);
                return unit is { } iu ? iv with { Unit = iu } : iv;
            }

            var shadow = TryToDecimal(value) ?? decimal.Zero;
            var sv = new ScalarValue(shadow, IsFloat: true, Binary64Value: value);
            return unit is { } su ? sv with { Unit = su } : sv;
        }

        // Default decimal mode: convert to decimal if representable without underflow/overflow;
        // preserve Binary64Value for extreme physics magnitudes (e.g. phys.h ~ 6.6e-34).
        if (value == 0d)
        {
            var zero = tightenIntegral ? (CalcValue)new IntegerValue(0) : new ScalarValue(0m, IsFloat: true);
            return unit is { } zu ? zero with { Unit = zu } : zero;
        }

        var abs = Math.Abs(value);
        if (abs <= (double)decimal.MaxValue && abs >= 1e-27 && TryToDecimal(value) is { } dec)
        {
            return MakeRealFromDecimal(dec, unit, tightenIntegral);
        }

        var b64Shadow = TryToDecimal(value) ?? decimal.Zero;
        var b64Val = new ScalarValue(b64Shadow, IsFloat: true, Binary64Value: value);
        return unit is { } bu ? b64Val with { Unit = bu } : b64Val;
    }

    /// <summary>Creates a real <see cref="CalcValue"/> from a <see cref="decimal"/>.</summary>
    internal static CalcValue MakeRealFromDecimal(
        decimal value,
        UnitDimension? unit,
        bool tightenIntegral = false)
    {
        CalcValue scalar = tightenIntegral
            && value == Math.Truncate(value)
            && value >= long.MinValue
            && value <= long.MaxValue
            ? new IntegerValue((long)value)
            : new ScalarValue(value, IsFloat: true);
        return unit is { } u ? scalar with { Unit = u } : scalar;
    }

    /// <summary>Builds an immutable <see cref="VectorValue"/> from doubles with shared or per-component units.</summary>
    internal static VectorValue MakeVectorFromDoubles(
        double[] values,
        UnitDimension? sharedUnit,
        UnitDimension?[]? componentUnits,
        bool isHeterogeneous,
        bool useFloat64,
        SourceSpan span)
    {
        if (isHeterogeneous && componentUnits is not null)
        {
            var builder = ImmutableArray.CreateBuilder<CalcValue>(values.Length);
            for (var i = 0; i < values.Length; i++)
            {
                builder.Add(MakeRealFromDouble(values[i], componentUnits[i], useFloat64, span));
            }

            return new VectorValue(builder.MoveToImmutable());
        }

        if (useFloat64)
        {
            for (var i = 0; i < values.Length; i++)
            {
                if (!double.IsFinite(values[i]))
                {
                    throw new CalcError(
                        ErrorKind.Overflow,
                        span,
                        "numerical result contains a non-finite value");
                }
            }

            var copy = new double[values.Length];
            Array.Copy(values, copy, values.Length);
            var packed = VectorValue.WrapFloat64s(copy, isFloat: true);
            return sharedUnit is { } u ? packed with { Unit = u } : packed;
        }

        // Try packed decimal fast path in default mode.
        var decs = new decimal[values.Length];
        var allFitDecimal = true;
        for (var i = 0; i < values.Length; i++)
        {
            var v = values[i];
            if (!double.IsFinite(v))
            {
                throw new CalcError(
                    ErrorKind.Overflow,
                    span,
                    "numerical result contains a non-finite value");
            }

            var abs = Math.Abs(v);
            if (v == 0d)
            {
                decs[i] = 0m;
            }
            else if (abs <= (double)decimal.MaxValue && abs >= 1e-27 && TryToDecimal(v) is { } d)
            {
                decs[i] = d;
            }
            else
            {
                allFitDecimal = false;
                break;
            }
        }

        if (allFitDecimal)
        {
            var packedDec = VectorValue.WrapDecimals(decs, isFloat: true);
            return sharedUnit is { } du ? packedDec with { Unit = du } : packedDec;
        }

        var fallback = ImmutableArray.CreateBuilder<CalcValue>(values.Length);
        for (var i = 0; i < values.Length; i++)
        {
            fallback.Add(MakeRealFromDouble(values[i], unit: null, useFloat64: false, span));
        }

        var vec = new VectorValue(fallback.MoveToImmutable());
        return sharedUnit is { } fu ? vec with { Unit = fu } : vec;
    }

    /// <summary>Builds an immutable <see cref="VectorValue"/> from exact decimals.</summary>
    internal static VectorValue MakeVectorFromDecimals(
        decimal[] values,
        UnitDimension? sharedUnit,
        UnitDimension?[]? componentUnits,
        bool isHeterogeneous)
    {
        if (isHeterogeneous && componentUnits is not null)
        {
            var builder = ImmutableArray.CreateBuilder<CalcValue>(values.Length);
            for (var i = 0; i < values.Length; i++)
            {
                builder.Add(MakeRealFromDecimal(values[i], componentUnits[i]));
            }

            return new VectorValue(builder.MoveToImmutable());
        }

        var copy = new decimal[values.Length];
        Array.Copy(values, copy, values.Length);
        var packed = VectorValue.WrapDecimals(copy, isFloat: true);
        return sharedUnit is { } u ? packed with { Unit = u } : packed;
    }

    /// <summary>Converts a <see cref="double"/> to <see cref="decimal"/> if within range, else null.</summary>
    internal static decimal? TryToDecimal(double value)
    {
        if (!double.IsFinite(value))
        {
            return null;
        }

        try
        {
            return (decimal)value;
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}
