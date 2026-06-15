using System.Globalization;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Functions;
using Calc.Core.Types;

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

    private static SourceSpan Span() => new(1, 1, 1);
}
