using System.Numerics;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Functions;

public static partial class BuiltinFunctions
{
    // -------------------------------------------------------------------------
    // P6-004: Bitwise & programmer math — bitAnd, bitOr, bitXor, bitNot,
    //         shl, shr, popcount
    // All integer-only (64-bit signed long), rejecting floats and unit-bearing
    // values via ToInteger (matching gcd/lcm).
    // -------------------------------------------------------------------------

    /// <summary>Bitwise AND of two 64-bit integers.</summary>
    private static CalcValue BitAnd(CalcValue a, CalcValue b, SourceSpan span) =>
        new IntegerValue(ToInteger(a, span, "bitAnd") & ToInteger(b, span, "bitAnd"));

    /// <summary>Bitwise OR of two 64-bit integers.</summary>
    private static CalcValue BitOr(CalcValue a, CalcValue b, SourceSpan span) =>
        new IntegerValue(ToInteger(a, span, "bitOr") | ToInteger(b, span, "bitOr"));

    /// <summary>Bitwise XOR of two 64-bit integers.</summary>
    private static CalcValue BitXor(CalcValue a, CalcValue b, SourceSpan span) =>
        new IntegerValue(ToInteger(a, span, "bitXor") ^ ToInteger(b, span, "bitXor"));

    /// <summary>Bitwise NOT (64-bit two's-complement inversion <c>~a</c>).</summary>
    private static CalcValue BitNot(CalcValue a, SourceSpan span) =>
        new IntegerValue(~ToInteger(a, span, "bitNot"));

    /// <summary>
    /// Left bit shift <c>a &lt;&lt; n</c> on 64-bit integers. Rejects shift counts
    /// outside <c>[0, 63]</c> with <see cref="ErrorKind.Domain"/>.
    /// </summary>
    private static CalcValue Shl(CalcValue a, CalcValue n, SourceSpan span)
    {
        var value = ToInteger(a, span, "shl");
        var shift = ToShiftCount(n, "shl", span);
        return new IntegerValue(value << shift);
    }

    /// <summary>
    /// Arithmetic right bit shift <c>a &gt;&gt; n</c> on 64-bit signed integers.
    /// Rejects shift counts outside <c>[0, 63]</c> with <see cref="ErrorKind.Domain"/>.
    /// </summary>
    private static CalcValue Shr(CalcValue a, CalcValue n, SourceSpan span)
    {
        var value = ToInteger(a, span, "shr");
        var shift = ToShiftCount(n, "shr", span);
        return new IntegerValue(value >> shift);
    }

    /// <summary>
    /// Population count (number of set 1-bits) of a non-negative integer.
    /// Rejects negative integers with <see cref="ErrorKind.Domain"/> (consistent with
    /// sign-then-magnitude radix formatting in <c>:base 2</c>).
    /// </summary>
    private static CalcValue Popcount(CalcValue a, SourceSpan span)
    {
        var value = ToInteger(a, span, "popcount");
        if (value < 0L)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                "popcount requires a non-negative integer",
                hint: "pass a non-negative integer, e.g. popcount 0b10110");
        }

        return new IntegerValue(BitOperations.PopCount((ulong)value));
    }

    private static int ToShiftCount(CalcValue n, string name, SourceSpan span)
    {
        var shift = ToInteger(n, span, name);
        if (shift < 0L || shift >= 64L)
        {
            throw new CalcError(
                ErrorKind.Domain,
                span,
                $"'{name}' shift count must be in [0, 63], got {shift}",
                hint: "64-bit integer shifts require 0 <= n <= 63");
        }

        return (int)shift;
    }
}
