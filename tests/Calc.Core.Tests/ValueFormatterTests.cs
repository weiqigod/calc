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
    // IsFloat = true: division results — must retain a decimal point at all magnitudes.
    [InlineData("2.5", "2.5")]   // fractional digits kept
    [InlineData("2.50", "2.5")]  // redundant trailing zero trimmed
    [InlineData("2", "2.0")]     // whole-number float keeps a decimal point (spec: 7/1 -> 7.0)
    [InlineData("7", "7.0")]
    [InlineData("0", "0")]       // zero-valued scalar stays bare
    public void Format_FloatScalar_KeepsDecimalPoint(string input, string expected)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);

        Assert.Equal(expected, ValueFormatter.Format(value));
    }

    [Theory]
    // IsFloat = false: oversized integer literals and integer-arithmetic overflow
    // results — printed bare like integers (no ".0" appended).
    [InlineData("99999999999999999999999999", "99999999999999999999999999")]
    [InlineData("100000000000", "100000000000")]
    public void Format_IntegerOriginScalar_PrintsBare(string input, string expected)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: false);

        Assert.Equal(expected, ValueFormatter.Format(value));
    }

    [Theory]
    // Division results with ≥ 12 integer digits must keep their decimal point.
    // At magnitude ≥ precision the "F0" format produces no "." in the string,
    // so the .0-retention must not rely on Contains('.') alone (Finding 1).
    [InlineData("100000000000", "100000000000.0")]   // 12 digits (magnitude 11 = precision-1; boundary)
    [InlineData("1000000000000", "1000000000000.0")] // 13 digits (magnitude 12 ≥ precision)
    [InlineData("999999999999", "999999999999.0")]   // 12 digits (all nines)
    public void Format_LargeWholeFloat_KeepsDecimalPoint(string input, string expected)
    {
        var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);

        Assert.Equal(expected, ValueFormatter.Format(value));
    }
}
