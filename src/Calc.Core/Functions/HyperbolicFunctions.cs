using System.Numerics;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Functions;

public static partial class BuiltinFunctions
{
    // -------------------------------------------------------------------------
    // P6-002: Hyperbolic, log2/logb, trunc/fract/mod
    // -------------------------------------------------------------------------

    private static CalcValue Sinh(CalcValue arg, SourceSpan span, bool useFloat64 = false) =>
        ApplyHyperbolicForward(arg, "sinh", Math.Sinh, Complex.Sinh, span, useFloat64);

    private static CalcValue Cosh(CalcValue arg, SourceSpan span, bool useFloat64 = false) =>
        ApplyHyperbolicForward(arg, "cosh", Math.Cosh, Complex.Cosh, span, useFloat64);

    private static CalcValue Tanh(CalcValue arg, SourceSpan span, bool useFloat64 = false) =>
        ApplyHyperbolicForward(arg, "tanh", Math.Tanh, Complex.Tanh, span, useFloat64);

    private static CalcValue ApplyHyperbolicForward(
        CalcValue arg,
        string name,
        Func<double, double> realOp,
        Func<Complex, Complex> complexOp,
        SourceSpan span,
        bool useFloat64)
    {
        if (arg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(arg, name, "argument", span);

        if (arg is Types.ComplexValue c)
        {
            var z = ToSystemComplex(c, useFloat64);
            var w = complexOp(z);
            return WrapComplexResult(w, span, useFloat64);
        }

        var x = useFloat64 ? ToBinary64(arg, span) : (double)ToDecimal(arg, span);
        var result = realOp(x);
        return useFloat64
            ? FromBinary64(result, span, tightenIntegral: true)
            : FromDoubleSafe(result, span);
    }

    private static CalcValue Asinh(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        if (arg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(arg, "asinh", "argument", span);

        if (arg is Types.ComplexValue c)
        {
            var w = ComplexAsinh(ToSystemComplex(c, useFloat64));
            return WrapComplexResult(w, span, useFloat64);
        }

        var x = useFloat64 ? ToBinary64(arg, span) : (double)ToDecimal(arg, span);
        var result = Math.Asinh(x);
        return useFloat64
            ? FromBinary64(result, span, tightenIntegral: true)
            : FromDoubleSafe(result, span);
    }

    private static CalcValue Acosh(
        CalcValue arg,
        SourceSpan span,
        bool complex = true,
        bool strict = false,
        bool useFloat64 = false)
    {
        if (arg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(arg, "acosh", "argument", span);

        if (arg is Types.ComplexValue c)
        {
            var w = ComplexAcosh(ToSystemComplex(c, useFloat64));
            return WrapComplexResult(w, span, useFloat64);
        }

        var x = useFloat64 ? ToBinary64(arg, span) : (double)ToDecimal(arg, span);
        if (x < 1d)
        {
            if (!complex || strict)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "acosh of a value less than 1 requires complex mode",
                    hint: "enable complex mode (--complex on) or omit --strict");
            }

            var w = ComplexAcosh(new Complex(x, 0d));
            return WrapComplexResult(w, span, useFloat64);
        }

        var result = Math.Acosh(x);
        return useFloat64
            ? FromBinary64(result, span, tightenIntegral: true)
            : FromDoubleSafe(result, span);
    }

    private static CalcValue Atanh(
        CalcValue arg,
        SourceSpan span,
        bool complex = true,
        bool strict = false,
        bool useFloat64 = false)
    {
        if (arg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(arg, "atanh", "argument", span);

        if (arg is Types.ComplexValue c)
        {
            var z = ToSystemComplex(c, useFloat64);
            if ((z.Real == 1d || z.Real == -1d) && z.Imaginary == 0d)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "atanh is undefined at -1 and 1 (pole)",
                    hint: "pass a value other than -1 or 1");
            }

            var w = ComplexAtanh(z);
            return WrapComplexResult(w, span, useFloat64);
        }

        var x = useFloat64 ? ToBinary64(arg, span) : (double)ToDecimal(arg, span);
        if (x == 1d || x == -1d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "atanh is undefined at -1 and 1 (pole)",
                hint: "pass a value in (-1, 1) in real mode");
        }

        if (Math.Abs(x) > 1d)
        {
            if (!complex || strict)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "atanh of a value with |x| > 1 requires complex mode",
                    hint: "enable complex mode (--complex on) or omit --strict");
            }

            var w = ComplexAtanh(new Complex(x, 0d));
            return WrapComplexResult(w, span, useFloat64);
        }

        var result = Math.Atanh(x);
        return useFloat64
            ? FromBinary64(result, span, tightenIntegral: true)
            : FromDoubleSafe(result, span);
    }

    private static CalcValue Log2(
        CalcValue arg,
        SourceSpan span,
        bool complex = true,
        bool strict = false,
        bool useFloat64 = false)
    {
        if (arg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(arg, "log2", "argument", span);

        if (arg is Types.ComplexValue c)
        {
            var z = ToSystemComplex(c, useFloat64);
            if (z == Complex.Zero)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "log2 is undefined at 0");
            }

            var w = Complex.Log(z) / Math.Log(2d);
            return WrapComplexResult(w, span, useFloat64);
        }

        var x = useFloat64 ? ToBinary64(arg, span) : (double)ToDecimal(arg, span);
        if (x == 0d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "log2 is undefined at 0");
        }

        if (x < 0d)
        {
            if (!complex || strict)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "log2 of a negative number requires complex mode",
                    hint: "enable complex mode (--complex on) or omit --strict");
            }

            var w = new Complex(Math.Log(-x), Math.PI) / Math.Log(2d);
            return WrapComplexResult(w, span, useFloat64);
        }

        var result = Math.Log2(x);
        return useFloat64
            ? FromBinary64(result, span, tightenIntegral: true)
            : FromDoubleSafe(result, span);
    }

    private static CalcValue Logb(
        CalcValue baseArg,
        CalcValue xArg,
        SourceSpan span,
        bool complex = true,
        bool strict = false,
        bool useFloat64 = false)
    {
        if (baseArg is NaNValue || xArg is NaNValue)
        {
            return new NaNValue();
        }

        RequireDimensionlessArgument(baseArg, "logb", "base", span);
        RequireDimensionlessArgument(xArg, "logb", "argument", span);

        if (baseArg is Types.ComplexValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                span,
                "logb requires a real positive base != 1");
        }

        var b = useFloat64 ? ToBinary64(baseArg, span) : (double)ToDecimal(baseArg, span);
        if (b <= 0d || b == 1d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "logb requires a positive base other than 1",
                hint: "base must satisfy base > 0 and base != 1");
        }

        var lnBase = Math.Log(b);

        if (xArg is Types.ComplexValue c)
        {
            var z = ToSystemComplex(c, useFloat64);
            if (z == Complex.Zero)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "logb is undefined at 0");
            }

            var w = Complex.Log(z) / lnBase;
            return WrapComplexResult(w, span, useFloat64);
        }

        var x = useFloat64 ? ToBinary64(xArg, span) : (double)ToDecimal(xArg, span);
        if (x == 0d)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "logb is undefined at 0");
        }

        if (x < 0d)
        {
            if (!complex || strict)
            {
                throw new CalcError(
                    ErrorKind.Domain,
                    span,
                    "logb of a negative number requires complex mode",
                    hint: "enable complex mode (--complex on) or omit --strict");
            }

            var w = new Complex(Math.Log(-x), Math.PI) / lnBase;
            return WrapComplexResult(w, span, useFloat64);
        }

        var result = Math.Log(x, b);
        return useFloat64
            ? FromBinary64(result, span, tightenIntegral: true)
            : FromDoubleSafe(result, span);
    }

    /// <summary>Truncate toward zero; preserves units and propagates NaN.</summary>
    private static CalcValue Trunc(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        if (arg is NaNValue)
        {
            return arg;
        }

        if (arg is IntegerValue)
        {
            return arg;
        }

        if (useFloat64)
        {
            var truncated = NormalizeNegZero(Math.Truncate(ToBinary64(arg, span)));
            var result = FromBinary64(truncated, span, tightenIntegral: true);
            return AttachOptionalUnit(result, arg.Unit);
        }

        var d = Math.Truncate(ToDecimal(arg, span));
        CalcValue res = d >= long.MinValue && d <= long.MaxValue
            ? new IntegerValue((long)d)
            : new ScalarValue(d, IsFloat: false);
        return AttachOptionalUnit(res, arg.Unit);
    }

    /// <summary>Fractional part <c>x - trunc(x)</c>; preserves units and propagates NaN.</summary>
    private static CalcValue Fract(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        if (arg is NaNValue)
        {
            return arg;
        }

        if (arg is IntegerValue)
        {
            return AttachOptionalUnit(new IntegerValue(0), arg.Unit);
        }

        if (useFloat64)
        {
            var x = ToBinary64(arg, span);
            var frac = NormalizeNegZero(x - Math.Truncate(x));
            var result = FromBinary64(frac, span, tightenIntegral: true);
            return AttachOptionalUnit(result, arg.Unit);
        }

        var d = ToDecimal(arg, span);
        var f = d - Math.Truncate(d);
        return AttachOptionalUnit(FromDecimal(f), arg.Unit);
    }

    /// <summary>
    /// Euclidean non-negative modulo: <c>a - |b| * floor(a / |b|)</c>, always in <c>[0, |b|)</c>.
    /// Raises <see cref="ErrorKind.DivisionByZero"/> when <paramref name="b"/> is zero.
    /// Reconciles compatible units like <c>rem</c> and propagates NaN.
    /// </summary>
    private static CalcValue Mod(CalcValue a, CalcValue b, SourceSpan span, bool useFloat64 = false)
    {
        if (a is NaNValue || b is NaNValue)
        {
            return new NaNValue { Unit = a.Unit ?? b.Unit };
        }

        var (unit, bFactor) = ReconcileCompatibleUnits(a, b, "mod", span);

        if (useFloat64)
        {
            var av = ToBinary64(a, span);
            var bv = ToBinary64(b, span) * (double)bFactor;
            if (bv == 0d)
            {
                throw new CalcError(
                    ErrorKind.DivisionByZero,
                    span,
                    "modulo by zero",
                    hint: "check that the divisor is non-zero");
            }

            var absB = Math.Abs(bv);
            var m = av % absB;
            var r = m < 0d ? m + absB : m;
            if (r >= absB)
            {
                r = 0d;
            }

            var result = FromBinary64(NormalizeNegZero(r), span, tightenIntegral: true);
            return AttachOptionalUnit(result, unit);
        }

        var da = ToDecimal(a, span);
        var db = ToDecimal(b, span) * bFactor;
        if (db == 0m)
        {
            throw new CalcError(
                ErrorKind.DivisionByZero,
                span,
                "modulo by zero",
                hint: "check that the divisor is non-zero");
        }

        var absDb = Math.Abs(db);
        var dm = da % absDb;
        var dr = dm < 0m ? dm + absDb : dm;
        CalcValue decResult = bFactor == 1m && a is IntegerValue && b is IntegerValue
            ? new IntegerValue((long)dr)
            : FromDecimal(dr);
        return AttachOptionalUnit(decResult, unit);
    }

    private static Complex ToSystemComplex(Types.ComplexValue c, bool useFloat64)
    {
        if (useFloat64)
        {
            var (re, im) = Float64ComplexComponents(c);
            return new Complex(re, im);
        }

        return new Complex((double)c.Real, (double)c.Imaginary);
    }

    private static CalcValue WrapComplexResult(Complex w, SourceSpan span, bool useFloat64)
    {
        if (useFloat64)
        {
            return FromBinary64Complex(
                SnapBinary64Component(w.Real),
                SnapBinary64Component(w.Imaginary),
                span);
        }

        return FromDoubleComplexSafe(w.Real, w.Imaginary, span, snapIntegers: true);
    }

    // Principal complex asinh(z) = ln(z + sqrt(z^2 + 1)), using odd symmetry
    // asinh(-z) = -asinh(z) when Re(z) < 0 to avoid catastrophic cancellation.
    private static Complex ComplexAsinh(Complex z)
    {
        if (z.Real < 0d)
        {
            return -ComplexAsinh(-z);
        }

        return Complex.Log(z + Complex.Sqrt(z * z + Complex.One));
    }

    // Principal complex acosh(z) = ln(z + sqrt(z - 1) * sqrt(z + 1)) with branch cut (-inf, 1].
    private static Complex ComplexAcosh(Complex z) =>
        Complex.Log(z + Complex.Sqrt(z - Complex.One) * Complex.Sqrt(z + Complex.One));

    // Principal complex atanh(z) = 0.5 * (ln(1 + z) - ln(1 - z)).
    private static Complex ComplexAtanh(Complex z) =>
        0.5 * (Complex.Log(Complex.One + z) - Complex.Log(Complex.One - z));
}
