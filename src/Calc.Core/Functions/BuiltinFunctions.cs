using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Functions;

/// <summary>
/// The registry of built-in unary functions (spec §8 "Core Math Functions").
/// Keyed by name; each entry takes the evaluated argument and the callee span
/// (for error anchoring) and returns a <see cref="CalcValue"/>. This type has
/// zero I/O dependencies (Calc.Core boundary).
/// </summary>
public static class BuiltinFunctions
{
    private static readonly IReadOnlyDictionary<string, Func<CalcValue, SourceSpan, CalcValue>> Table =
        new Dictionary<string, Func<CalcValue, SourceSpan, CalcValue>>
        {
            ["sqrt"] = Sqrt,
            ["cbrt"] = Cbrt,
            ["abs"] = Abs,
            ["sign"] = Sign,
            ["floor"] = Floor,
            ["ceil"] = Ceil,
        };

    /// <summary>The names of all built-in functions (for did-you-mean and tests).</summary>
    public static IEnumerable<string> Names => Table.Keys;

    /// <summary>Whether <paramref name="name"/> is a known built-in function.</summary>
    public static bool IsBuiltin(string name) => Table.ContainsKey(name);

    /// <summary>Applies a built-in to one argument.</summary>
    /// <exception cref="InvalidOperationException">The name is not a builtin
    /// (callers must check <see cref="IsBuiltin"/> first).</exception>
    public static CalcValue Apply(string name, CalcValue argument, SourceSpan calleeSpan) =>
        Table.TryGetValue(name, out var fn)
            ? fn(argument, calleeSpan)
            : throw new InvalidOperationException($"'{name}' is not a built-in function");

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

    // A root result that is integral and in long range stays an exact integer
    // (sqrt 49 -> 7); otherwise it is a float scalar (sqrt 2 -> 1.41421356237).
    private static CalcValue FromRoot(double result)
    {
        var asDecimal = (decimal)result;
        var rounded = Math.Round(asDecimal);
        return rounded == asDecimal && asDecimal >= long.MinValue && asDecimal <= long.MaxValue
            ? new IntegerValue((long)asDecimal)
            : new ScalarValue(asDecimal, IsFloat: true);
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
