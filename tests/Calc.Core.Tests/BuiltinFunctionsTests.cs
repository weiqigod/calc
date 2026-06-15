using System.Globalization;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Functions;
using Calc.Core.Types;
using FsCheck.Xunit;

namespace Calc.Core.Tests;

public class BuiltinFunctionsTests
{
    [Theory]
    [InlineData("sqrt", 49L, "7")]
    [InlineData("cbrt", 27L, "3")]
    [InlineData("abs", -42L, "42")]
    [InlineData("sign", -5L, "-1")]
    [InlineData("sign", 0L, "0")]
    [InlineData("floor", 3L, "3")]
    [InlineData("ceil", 4L, "4")]
    public void Apply_UnaryBuiltin_OnInteger_ReturnsExpected(string name, long input, string expected)
    {
        var result = BuiltinFunctions.Apply(name, new IntegerValue(input), Span());
        Assert.Equal(expected, ValueFormatter.Format(result));
    }

    [Theory]
    [InlineData("floor", "3.7", "3")]
    [InlineData("floor", "-2.3", "-3")]
    [InlineData("ceil", "3.2", "4")]
    [InlineData("ceil", "-2.7", "-2")]
    [InlineData("abs", "-2.5", "2.5")]
    public void Apply_RoundingBuiltin_OnScalar_ReturnsExpected(string name, string input, string expected)
    {
        var arg = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);
        var result = BuiltinFunctions.Apply(name, arg, Span());
        Assert.Equal(expected, ValueFormatter.Format(result));
    }

    [Fact]
    public void Apply_SqrtNegative_ThrowsDomain()
    {
        var error = Assert.Throws<CalcError>(
            () => BuiltinFunctions.Apply("sqrt", new IntegerValue(-1), Span()));
        Assert.Equal(ErrorKind.Domain, error.Kind);
    }

    [Fact]
    public void Apply_SqrtNonPerfectSquare_ReturnsFloatScalar()
    {
        var result = BuiltinFunctions.Apply("sqrt", new IntegerValue(2), Span());
        var scalar = Assert.IsType<ScalarValue>(result);
        Assert.True(scalar.IsFloat);
        Assert.Equal("1.41421356237", ValueFormatter.Format(scalar));
    }

    [Fact]
    public void Apply_CbrtNonPerfectCube_ReturnsFloatScalar()
    {
        // cbrt(2) ≈ 1.25992104989 — not an integer, so FromRoot must return
        // a float ScalarValue, not an IntegerValue.
        var result = BuiltinFunctions.Apply("cbrt", new IntegerValue(2), Span());
        var scalar = Assert.IsType<ScalarValue>(result);
        Assert.True(scalar.IsFloat);
        Assert.Equal("1.25992104989", ValueFormatter.Format(scalar));
    }

    [Fact]
    public void Apply_UnknownFunction_ThrowsInvalidOperation()
    {
        Assert.Throws<InvalidOperationException>(
            () => BuiltinFunctions.Apply("frobnicate", new IntegerValue(1), Span()));
    }

    [Fact]
    public void IsBuiltin_KnownNames_ReturnsTrue()
    {
        foreach (var name in new[] { "sqrt", "cbrt", "abs", "sign", "floor", "ceil" })
        {
            Assert.True(BuiltinFunctions.IsBuiltin(name), $"Expected '{name}' to be a builtin");
        }
    }

    [Fact]
    public void IsBuiltin_UnknownName_ReturnsFalse()
    {
        Assert.False(BuiltinFunctions.IsBuiltin("frobnicate"));
    }

    [Theory]
    [InlineData("pi", "3.14159265359")]
    [InlineData("tau", "6.28318530718")]
    [InlineData("e", "2.71828182846")]
    [InlineData("phi", "1.61803398875")]
    public void Constants_Lookup_FormatsAtPrecision12(string name, string expected)
    {
        var value = Constants.Lookup(name);
        Assert.NotNull(value);
        Assert.Equal(expected, ValueFormatter.Format(value!));
    }

    [Fact]
    public void Constants_Lookup_UnknownName_ReturnsNull()
    {
        Assert.Null(Constants.Lookup("unknown"));
    }

    [Fact]
    public void Apply_Abs_OnLongMinValue_ThrowsOverflow()
    {
        // Math.Abs(long.MinValue) throws OverflowException because there is no
        // positive two's-complement counterpart. Must be a CalcError(Overflow),
        // not an unhandled OverflowException.
        var error = Assert.Throws<CalcError>(
            () => BuiltinFunctions.Apply("abs", new IntegerValue(long.MinValue), Span()));
        Assert.Equal(ErrorKind.Overflow, error.Kind);
    }

    [Theory]
    [InlineData("floor")]
    [InlineData("ceil")]
    public void Apply_FloorCeil_OnOutOfRangeScalar_ThrowsOverflow(string name)
    {
        // A scalar value larger than long.MaxValue must throw CalcError(Overflow),
        // not an unhandled OverflowException. This ensures the sad path ships a
        // proper CalcError rather than a bare runtime crash.
        var hugeValue = new ScalarValue(decimal.MaxValue, IsFloat: true);
        var error = Assert.Throws<CalcError>(
            () => BuiltinFunctions.Apply(name, hugeValue, Span()));
        Assert.Equal(ErrorKind.Overflow, error.Kind);
    }

    private static SourceSpan Span() => new(1, 1, 1);
}

/// <summary>
/// Property-based checks for the mathematical identities that must hold for the
/// built-in unary functions (CLAUDE.md §Testing, "arithmetic identities").
/// </summary>
public class BuiltinFunctionPropertyTests
{
    // abs(abs(x)) = abs(x)  — idempotent
    [Property]
    public bool Abs_IsIdempotent(int x)
    {
        var input = new IntegerValue(x);
        var once = BuiltinFunctions.Apply("abs", input, default);
        var twice = BuiltinFunctions.Apply("abs", once, default);
        return once == twice;
    }

    // abs(-x) = abs(x)  for integers (avoiding long.MinValue, which has no positive counterpart)
    [Property]
    public bool Abs_NegationEqualsAbs(int x)
    {
        // Skip long.MinValue: -long.MinValue overflows.
        if (x == int.MinValue) return true;

        var positive = BuiltinFunctions.Apply("abs", new IntegerValue(x), default);
        var negated = BuiltinFunctions.Apply("abs", new IntegerValue(-x), default);
        return positive == negated;
    }

    // sign(x) * abs(x) = x  for x ≠ 0  (absolute value reconstructs the original)
    [Property]
    public bool Sign_Times_Abs_Equals_X_ForNonZero(int x)
    {
        if (x == 0) return true; // 0 is a separate identity: sign(0)=0, abs(0)=0

        var input = new IntegerValue(x);
        var sign = (IntegerValue)BuiltinFunctions.Apply("sign", input, default);
        var abs = (IntegerValue)BuiltinFunctions.Apply("abs", input, default);
        return sign.Value * abs.Value == (long)x;
    }

    // floor(x) ≤ x &lt; floor(x)+1  for a representative decimal range
    [Property]
    public bool Floor_IsBetween_X_And_XPlus1(int whole, byte frac)
    {
        // Build a decimal with a fractional part (e.g. whole=3, frac=70 → 3.70).
        var fracPart = frac / 100m;
        var x = whole + fracPart;
        var arg = new ScalarValue(x, IsFloat: true);
        var f = (IntegerValue)BuiltinFunctions.Apply("floor", arg, default);
        return f.Value <= x && x < f.Value + 1;
    }
}
