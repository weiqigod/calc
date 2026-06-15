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
    [InlineData("2.5", "2.5")]
    [InlineData("2", "2")]
    [InlineData("0", "0")]
    public void Format_Scalar_TrimsTrailingZeros(string input, string expected)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture));

        Assert.Equal(expected, ValueFormatter.Format(value));
    }
}
