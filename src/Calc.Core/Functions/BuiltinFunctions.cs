using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Functions;

/// <summary>
/// The registry of built-in functions (spec §8 "Core Math Functions").
/// Keyed by name; each entry accepts the evaluated argument list and the callee
/// span (for error anchoring) and returns a <see cref="CalcValue"/>. The registry
/// owns arity validation — variadic functions (e.g. <c>round</c>) validate their
/// own argument count and raise <see cref="ErrorKind.Arity"/> on mismatch. Unary
/// functions are wrapped via <see cref="Unary"/> which enforces exactly 1 argument.
/// This type has zero I/O dependencies (Calc.Core boundary).
/// </summary>
public static class BuiltinFunctions
{
    private static readonly IReadOnlyDictionary<string, Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue>> Table =
        new Dictionary<string, Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue>>
        {
            // P1-009: core math unary functions
            ["sqrt"] = Unary("sqrt", Sqrt),
            ["cbrt"] = Unary("cbrt", Cbrt),
            ["abs"] = Unary("abs", Abs),
            ["sign"] = Unary("sign", Sign),
            ["floor"] = Unary("floor", Floor),
            ["ceil"] = Unary("ceil", Ceil),
            // P1-010: trig family (radians by default; angle-mode flag is a P5 concern)
            ["sin"] = Unary("sin", Sin),
            ["cos"] = Unary("cos", Cos),
            ["tan"] = Unary("tan", Tan),
            ["asin"] = Unary("asin", Asin),
            ["acos"] = Unary("acos", Acos),
            ["atan"] = Unary("atan", Atan),
            // P1-010: exponential and logarithm family
            ["exp"] = Unary("exp", Exp),
            ["ln"] = Unary("ln", Ln),
            ["log"] = Unary("log", (arg, span) => Log10(arg, span, "log")),    // log is base-10 (spec §8)
            ["log10"] = Unary("log10", (arg, span) => Log10(arg, span, "log10")),
            // P1-010: round — variadic: 1 or 2 args
            ["round"] = Round,
        };

    /// <summary>The names of all built-in functions (for did-you-mean and tests).</summary>
    public static IEnumerable<string> Names => Table.Keys;

    /// <summary>Whether <paramref name="name"/> is a known built-in function.</summary>
    public static bool IsBuiltin(string name) => Table.ContainsKey(name);

    /// <summary>
    /// Applies a built-in to its evaluated argument list. The registry validates
    /// arity and raises <see cref="CalcError"/> with <see cref="ErrorKind.Arity"/>
    /// on a bad count.
    /// </summary>
    /// <exception cref="InvalidOperationException">The name is not a builtin
    /// (callers must check <see cref="IsBuiltin"/> first).</exception>
    public static CalcValue Apply(string name, ImmutableArray<CalcValue> args, SourceSpan calleeSpan) =>
        Table.TryGetValue(name, out var fn)
            ? fn(args, calleeSpan)
            : throw new InvalidOperationException($"'{name}' is not a built-in function");

    // Adapt a 1-arg implementation into the variadic table shape, enforcing arity 1.
    private static Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue> Unary(
        string name, Func<CalcValue, SourceSpan, CalcValue> fn) =>
        (args, span) =>
        {
            if (args.Length != 1)
            {
                throw ArityError(name, expected: "1 argument", got: args.Length, span);
            }

            return fn(args[0], span);
        };

    private static CalcError ArityError(string name, string expected, int got, SourceSpan span) =>
        new(ErrorKind.Arity, span, $"'{name}' requires {expected}, got {got}");

    // -------------------------------------------------------------------------
    // P1-009: sqrt/cbrt/abs/sign/floor/ceil
    // -------------------------------------------------------------------------

    // sqrt/cbrt: double-backed root; re-tighten to an exact integer when integral.
    private static CalcValue Sqrt(CalcValue arg, SourceSpan span)
    {
        var x = ToDecimal(arg, span);
        if (x < 0m)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                "sqrt of a negative number is not real",
                hint: "complex results arrive in a later release");
        }

        return FromRoot(Math.Sqrt((double)x));
    }

    private static CalcValue Cbrt(CalcValue arg, SourceSpan span) =>
        FromRoot(Math.Cbrt((double)ToDecimal(arg, span)));

    private static CalcValue Abs(CalcValue arg, SourceSpan span) => arg switch
    {
        IntegerValue i => AbsInteger(i, span),
        ScalarValue s => new ScalarValue(Math.Abs(s.Value), s.IsFloat),
        _ => throw DomainOrType(arg, span),
    };

    private static IntegerValue AbsInteger(IntegerValue i, SourceSpan span)
    {
        try
        {
            return new IntegerValue(checked(Math.Abs(i.Value)));
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                "abs of the minimum integer has no representable result",
                hint: "long.MinValue has no positive two's-complement counterpart");
        }
    }

    private static CalcValue Sign(CalcValue arg, SourceSpan span) =>
        new IntegerValue(Math.Sign(ToDecimal(arg, span)));

    private static CalcValue Floor(CalcValue arg, SourceSpan span)
    {
        var floored = Math.Floor(ToDecimal(arg, span));
        try
        {
            return new IntegerValue(checked((long)floored));
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                "result of floor() is too large to represent as an integer",
                hint: "the value exceeds the 64-bit integer range");
        }
    }

    private static CalcValue Ceil(CalcValue arg, SourceSpan span)
    {
        var ceiled = Math.Ceiling(ToDecimal(arg, span));
        try
        {
            return new IntegerValue(checked((long)ceiled));
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                "result of ceil() is too large to represent as an integer",
                hint: "the value exceeds the 64-bit integer range");
        }
    }

    // -------------------------------------------------------------------------
    // P1-010: trig family — radians by default (angle-mode flag is a P5 concern)
    // double-backed, then integer-retightened so exact-integer results print bare.
    // -------------------------------------------------------------------------

    /// <summary>Returns sin(x) in radians.</summary>
    private static CalcValue Sin(CalcValue arg, SourceSpan span) =>
        FromDouble(Math.Sin((double)ToDecimal(arg, span)));

    /// <summary>Returns cos(x) in radians.</summary>
    private static CalcValue Cos(CalcValue arg, SourceSpan span) =>
        FromDouble(Math.Cos((double)ToDecimal(arg, span)));

    /// <summary>Returns tan(x) in radians.</summary>
    private static CalcValue Tan(CalcValue arg, SourceSpan span) =>
        FromDouble(Math.Tan((double)ToDecimal(arg, span)));

    /// <summary>Returns asin(x) in radians; domain is [-1, 1].</summary>
    private static CalcValue Asin(CalcValue arg, SourceSpan span)
    {
        var x = ToDecimal(arg, span);
        if (x < -1m || x > 1m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "asin is defined only for arguments in [-1, 1]");
        }

        return FromDouble(Math.Asin((double)x));
    }

    /// <summary>Returns acos(x) in radians; domain is [-1, 1].</summary>
    private static CalcValue Acos(CalcValue arg, SourceSpan span)
    {
        var x = ToDecimal(arg, span);
        if (x < -1m || x > 1m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "acos is defined only for arguments in [-1, 1]");
        }

        return FromDouble(Math.Acos((double)x));
    }

    /// <summary>Returns atan(x) in radians.</summary>
    private static CalcValue Atan(CalcValue arg, SourceSpan span) =>
        FromDouble(Math.Atan((double)ToDecimal(arg, span)));

    // -------------------------------------------------------------------------
    // P1-010: exp/ln/log family
    // -------------------------------------------------------------------------

    /// <summary>Returns e raised to the power x.</summary>
    private static CalcValue Exp(CalcValue arg, SourceSpan span) =>
        FromDouble(Math.Exp((double)ToDecimal(arg, span)));

    /// <summary>Returns the natural logarithm of x; domain is x &gt; 0.</summary>
    private static CalcValue Ln(CalcValue arg, SourceSpan span)
    {
        var x = ToDecimal(arg, span);
        if (x <= 0m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "ln is defined only for positive arguments");
        }

        return FromDouble(Math.Log((double)x));
    }

    /// <summary>Returns log base-10 of x; domain is x &gt; 0.
    /// Used for both <c>log</c> and <c>log10</c> (spec §8: log == base-10).
    /// The <paramref name="name"/> parameter is included in the domain-error message
    /// so that <c>log10 -1</c> names "log10", not "log".</summary>
    private static CalcValue Log10(CalcValue arg, SourceSpan span, string name)
    {
        var x = ToDecimal(arg, span);
        if (x <= 0m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"{name} is defined only for positive arguments");
        }

        return FromDouble(Math.Log10((double)x));
    }

    // -------------------------------------------------------------------------
    // P1-010: round — variadic (1 or 2 args), round-half-even (banker's rounding)
    // -------------------------------------------------------------------------

    /// <summary>
    /// <c>round x</c> — nearest integer, round-half-even ("banker's rounding").<br/>
    /// <c>round x n</c> — to n decimal places, round-half-even. n must be a whole
    /// number in [0, 28] (the range supported by <see cref="decimal"/>).
    /// </summary>
    private static CalcValue Round(ImmutableArray<CalcValue> args, SourceSpan span)
    {
        if (args.Length is < 1 or > 2)
        {
            throw ArityError("round", expected: "1 or 2 arguments", got: args.Length, span);
        }

        var x = ToDecimal(args[0], span);

        if (args.Length == 1)
        {
            // Nearest integer; result is an exact IntegerValue when it fits long.
            var rounded = Math.Round(x, MidpointRounding.ToEven);
            return rounded >= long.MinValue && rounded <= long.MaxValue
                ? new IntegerValue((long)rounded)
                : new ScalarValue(rounded, IsFloat: true);
        }

        // 2-arg: round to n decimal places. n must be a non-negative integer in
        // decimal's supported range (0..28).
        var places = ToDecimal(args[1], span);
        if (places != Math.Truncate(places) || places < 0m || places > 28m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "round's second argument must be a whole number of decimal places in [0, 28]");
        }

        var result = Math.Round(x, (int)places, MidpointRounding.ToEven);

        // When places == 0 the result is a whole number — return IntegerValue so
        // it formats identically to the 1-arg form (e.g. "4", not "4.0").
        if (places == 0m && result >= long.MinValue && result <= long.MaxValue)
        {
            return new IntegerValue((long)result);
        }

        return new ScalarValue(result, IsFloat: true);
    }

    // -------------------------------------------------------------------------
    // Shared helpers
    // -------------------------------------------------------------------------

    // A double-backed transcendental result. An integral result in long range
    // becomes an exact IntegerValue (log 1000 → 3); otherwise a float scalar
    // that renders with a decimal point (exp 1 → 2.71828182846). Same semantics
    // as FromRoot; named separately so trig/log call sites read clearly.
    private static CalcValue FromDouble(double result) => FromRoot(result);

    // A root/transcendental result that is *exactly* integer-valued in double
    // stays an IntegerValue (sqrt 49 → 7, log 1000 → 3). Otherwise float scalar.
    //
    // Two-stage check:
    //  1. The double must be an exact integer (d == Math.Truncate(d)). This
    //     guards against doubles that are very close to but not equal to an
    //     integer (e.g. 3.0000000000000018 from ln(exp(3)) via decimal round-trip
    //     — the decimal cast happens to be 3m, but the double is not exact).
    //     NOTE: this alone would reject ln(exp 3) since its double is NOT exact.
    //  2. Additionally, if the double is not exactly integer but the decimal cast
    //     has scale 0 (no fractional digits stored), it is treated as an integer.
    //     This handles results like ln(exp 3) where double ≈ 3.0000000000000018
    //     but (decimal)≈3m (scale 0). See the scale via Decimal.GetBits()[3]>>16.
    //
    // Cases that must NOT re-tighten:
    //  - tan(pi/4): double = 0.9999999999999999, (decimal) = 1.0 with scale 1
    //    → scale > 0 means the decimal knows it has fractional storage → float.
    //  - sin(pi/6): double ≈ 0.49999…, decimal ≈ 0.5 with scale 1 → float.
    //
    // Cases that MUST re-tighten:
    //  - log(1000): double = 3.0 exactly → double check passes → integer.
    //  - ln(exp 3): double = 3.000...018 (not exact), but decimal = 3m scale 0
    //    → scale check passes → integer.
    //  - sqrt(49): double = 7.0 exactly → double check passes → integer.
    private static CalcValue FromRoot(double result)
    {
        var asDecimal = (decimal)result;

        // Check 1: double is exactly integer.
        bool doubleIsInteger = result == Math.Truncate(result);

        // Check 2: decimal has scale 0 (no fractional digits) and is numerically
        // a whole number — i.e. the decimal representation is a bare integer.
        int scale = (Decimal.GetBits(asDecimal)[3] >> 16) & 0xFF;
        bool decimalIsWholeNumberWithScaleZero = scale == 0 && asDecimal == Math.Truncate(asDecimal);

        if ((doubleIsInteger || decimalIsWholeNumberWithScaleZero)
            && asDecimal >= long.MinValue && asDecimal <= long.MaxValue)
        {
            return new IntegerValue((long)asDecimal);
        }

        return new ScalarValue(asDecimal, IsFloat: true);
    }

    private static decimal ToDecimal(CalcValue value, SourceSpan span) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        _ => throw DomainOrType(value, span),
    };

    // A non-numeric argument (e.g. a boolean) is a type error anchored at the callee.
    private static CalcError DomainOrType(CalcValue value, SourceSpan span) => new(
        ErrorKind.Type, span,
        $"this function expects a number, not a {value.GetType().Name}");
}
