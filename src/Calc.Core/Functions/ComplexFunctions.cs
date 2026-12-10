using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Types;

namespace Calc.Core.Functions;

public static partial class BuiltinFunctions
{
    // -------------------------------------------------------------------------
    // P6-001: Complex dissection & polar forms — re, im, conj, arg, polar
    // -------------------------------------------------------------------------

    /// <summary>Real part of a complex or real number; preserves units and propagates NaN.</summary>
    private static CalcValue Re(CalcValue arg, SourceSpan span, bool useFloat64 = false) => arg switch
    {
        NaNValue => arg,
        IntegerValue => arg,
        ScalarValue => arg,
        Types.ComplexValue c when useFloat64 =>
            AttachOptionalUnit(
                FromBinary64(Float64ComplexComponents(c).Real, span, tightenIntegral: true),
                c.Unit),
        Types.ComplexValue c =>
            AttachOptionalUnit(FromDecimal(c.Real), c.Unit),
        _ => throw DomainOrType(arg, span),
    };

    /// <summary>Imaginary part of a complex or real number; preserves units and propagates NaN.</summary>
    private static CalcValue Im(CalcValue arg, SourceSpan span, bool useFloat64 = false) => arg switch
    {
        NaNValue => arg,
        IntegerValue or ScalarValue => AttachOptionalUnit(new IntegerValue(0), arg.Unit),
        Types.ComplexValue c when useFloat64 =>
            AttachOptionalUnit(
                FromBinary64(Float64ComplexComponents(c).Imaginary, span, tightenIntegral: true),
                c.Unit),
        Types.ComplexValue c =>
            AttachOptionalUnit(FromDecimal(c.Imaginary), c.Unit),
        _ => throw DomainOrType(arg, span),
    };

    /// <summary>Complex conjugate; real scalars are returned unchanged; preserves units and propagates NaN.</summary>
    private static CalcValue Conj(CalcValue arg, SourceSpan span, bool useFloat64 = false) => arg switch
    {
        NaNValue => arg,
        IntegerValue or ScalarValue => arg,
        Types.ComplexValue c when useFloat64 =>
            AttachOptionalUnit(
                FromBinary64Complex(
                    Float64ComplexComponents(c).Real,
                    NormalizeNegZero(-Float64ComplexComponents(c).Imaginary),
                    span),
                c.Unit),
        Types.ComplexValue c =>
            AttachOptionalUnit(new Types.ComplexValue(c.Real, -c.Imaginary), c.Unit),
        _ => throw DomainOrType(arg, span),
    };

    /// <summary>
    /// Phase angle (principal argument) of a complex or real number in the active angle mode
    /// (<c>rad</c>/<c>deg</c>/<c>grad</c>). Returns <c>0</c> for <c>0</c> (consistent with
    /// <c>atan2 0 0</c>). Result is dimensionless (units cancel in <c>im/re</c>); propagates NaN.
    /// </summary>
    private static CalcValue Arg(
        CalcValue arg, SourceSpan span, AngleMode angle = AngleMode.Radians, bool useFloat64 = false)
    {
        if (arg is NaNValue)
        {
            return new NaNValue();
        }

        double radians;
        switch (arg)
        {
            case Types.ComplexValue c when useFloat64:
                {
                    var (real, imag) = Float64ComplexComponents(c);
                    radians = real == 0d && imag == 0d ? 0d : Math.Atan2(imag, real);
                    break;
                }

            case Types.ComplexValue c:
                radians = c.Real == 0m && c.Imaginary == 0m
                    ? 0d
                    : Math.Atan2((double)c.Imaginary, (double)c.Real);
                break;

            case IntegerValue or ScalarValue when useFloat64:
                {
                    var x = ToBinary64(arg, span);
                    radians = x < 0d ? Math.PI : 0d;
                    break;
                }

            case IntegerValue or ScalarValue:
                {
                    var x = ToDecimal(arg, span);
                    radians = x < 0m ? Math.PI : 0d;
                    break;
                }

            default:
                throw DomainOrType(arg, span);
        }

        var converted = FromRadians(radians, angle);
        return useFloat64
            ? FromBinary64(converted, span, tightenIntegral: true)
            : FromDoubleSafe(converted, span);
    }

    /// <summary>
    /// Constructs a complex number from polar coordinates <c>r * (cos(theta) + i * sin(theta))</c>.
    /// Respects <paramref name="angle"/> and explicit angle units (<c>rad</c>/<c>deg</c>/<c>grad</c>)
    /// on <paramref name="thetaArg"/>. Preserves the unit of <paramref name="rArg"/>.
    /// </summary>
    private static CalcValue Polar(
        CalcValue rArg,
        CalcValue thetaArg,
        SourceSpan span,
        AngleMode angle = AngleMode.Radians,
        bool useFloat64 = false)
    {
        if (rArg is Types.ComplexValue || thetaArg is Types.ComplexValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                "polar requires real magnitude and angle arguments",
                hint: "pass real numbers for r and theta, e.g. polar 5 (90 deg)");
        }

        if (thetaArg.Unit is { } thetaUnit && !IsPureAngle(thetaUnit))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"polar requires a dimensionless or angle unit for theta, got {Units.UnitNaming.CategoryName(thetaUnit)}",
                hint: "pass a plain number or an angle unit (rad, deg, grad)");
        }

        if (rArg is NaNValue || thetaArg is NaNValue)
        {
            return new NaNValue { Unit = rArg.Unit };
        }

        var r = useFloat64 ? ToBinary64(rArg, span) : (double)ToDecimal(rArg, span);
        var rad = useFloat64
            ? Float64RadiansArg(thetaArg, angle, span)
            : ToRadiansArg(thetaArg, angle, span);

        var cos = SnapUnitTrig(Math.Cos(rad));
        var sin = SnapUnitTrig(Math.Sin(rad));
        var re = NormalizeNegZero(r * cos);
        var im = NormalizeNegZero(r * sin);

        if (useFloat64)
        {
            var complex = FromBinary64Complex(re, im, span);
            return AttachOptionalUnit(complex, rArg.Unit);
        }

        var decComplex = FromDoubleComplexSafe(re, im, span, snapIntegers: false);
        return AttachOptionalUnit(decComplex, rArg.Unit);
    }

    /// <summary>
    /// Snaps <c>cos</c>/<c>sin</c> values within 1e-15 of -1, 0, or 1 to the exact value so
    /// <c>polar 5 (90 deg)</c> produces exact <c>0+5i</c> without destroying tiny magnitudes
    /// like <c>polar 1e-12 0</c>.
    /// </summary>
    private static double SnapUnitTrig(double value)
    {
        if (Math.Abs(value) <= 1e-15)
        {
            return 0d;
        }

        if (Math.Abs(value - 1d) <= 1e-15)
        {
            return 1d;
        }

        if (Math.Abs(value + 1d) <= 1e-15)
        {
            return -1d;
        }

        return value;
    }

    private static double NormalizeNegZero(double value) => value == 0d ? 0d : value;

    private static CalcValue AttachOptionalUnit(CalcValue value, Units.UnitDimension? unit) =>
        unit is { } u ? value with { Unit = u } : value;

    /// <summary>
    /// Converts a finite double result to a decimal-engine <see cref="CalcValue"/>, raising
    /// <see cref="ErrorKind.Overflow"/> when the value is non-finite or outside decimal range.
    /// </summary>
    private static CalcValue FromDoubleSafe(double value, SourceSpan span)
    {
        if (double.IsNaN(value))
        {
            return new NaNValue();
        }

        if (!double.IsFinite(value))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                "result exceeds representable range",
                hint: "reduce the input magnitude or use --float64");
        }

        try
        {
            return FromDouble(NormalizeNegZero(value));
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                "result exceeds the decimal range",
                hint: "reduce the input magnitude or use --float64");
        }
    }

    /// <summary>
    /// Converts double complex components to a decimal-engine <see cref="Types.ComplexValue"/>,
    /// raising <see cref="ErrorKind.Overflow"/> on non-finite or decimal-overflow components.
    /// </summary>
    private static Types.ComplexValue FromDoubleComplexSafe(
        double real, double imag, SourceSpan span, bool snapIntegers = true)
    {
        if (!double.IsFinite(real) || !double.IsFinite(imag))
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                "complex result exceeds representable range",
                hint: "reduce the input magnitude");
        }

        try
        {
            var re = snapIntegers ? SnapToInteger(real) : (decimal)NormalizeNegZero(real);
            var im = snapIntegers ? SnapToInteger(imag) : (decimal)NormalizeNegZero(imag);
            return new Types.ComplexValue(re, im);
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow,
                span,
                "complex result exceeds the decimal range",
                hint: "reduce the input magnitude or use --float64");
        }
    }
}
