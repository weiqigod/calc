using Calc.Core.Types;

namespace Calc.Core.Tests;

/// <summary>Unit tests for the <see cref="ComplexValue"/> runtime type.</summary>
public class ComplexValueTests
{
    [Fact]
    public void ComplexValue_RecordEquality_ComparesComponents()
    {
        Assert.Equal(new ComplexValue(3m, 4m), new ComplexValue(3m, 4m));
        Assert.NotEqual(new ComplexValue(3m, 4m), new ComplexValue(3m, -4m));
    }

    [Fact]
    public void ComplexValue_IsCalcValue()
    {
        var c = new ComplexValue(1m, 2m);
        Assert.IsAssignableFrom<CalcValue>(c);
    }

    [Fact]
    public void ComplexValue_ZeroImaginary_IsValid()
    {
        var c = new ComplexValue(5m, 0m);
        Assert.Equal(5m, c.Real);
        Assert.Equal(0m, c.Imaginary);
    }
}
