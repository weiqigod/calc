using System.Globalization;
using Calc.Core.Evaluation;
using Calc.Core.Types;

namespace Calc.Core.Tests;

public class ValueFormatterTests
{
    [Theory]
    [InlineData(5L, "5")]
    [InlineData(14L, "14")]
    [InlineData(20L, "20")]
    [InlineData(0L, "0")]
    public void Format_Integer_Bare(long value, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(new IntegerValue(value)));
    }

    [Theory]
    [InlineData("2.5", "2.5")]   // fractional digits kept
    [InlineData("2.50", "2.5")]  // redundant trailing zero trimmed
    [InlineData("2", "2.0")]     // whole-number float keeps a decimal point (spec: 7/1 -> 7.0)
    [InlineData("7", "7.0")]
    [InlineData("0", "0")]       // zero-valued scalar stays bare (no zero-division semantics this slice)
    public void Format_Scalar_KeepsFloatPoint(string input, string expected)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture));

        Assert.Equal(expected, ValueFormatter.Format(value));
    }
}
