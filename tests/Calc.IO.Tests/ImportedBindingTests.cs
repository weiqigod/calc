using System.Collections.Immutable;
using Calc.Core.Types;
using Calc.IO;

namespace Calc.IO.Tests;

public class ImportedBindingTests
{
    public static IEnumerable<object[]> Cases() => new[]
    {
        new object[] { new ScalarValue(9.81m, IsFloat: true), "scalar" },
        new object[] { new IntegerValue(3), "scalar" },                       // §11: number → scalar
        new object[] { new BooleanValue(true), "boolean" },
        new object[] { new ComplexValue(3, 4), "complex" },
        new object[] {
            new VectorValue(ImmutableArray.Create<CalcValue>(
                new IntegerValue(1), new IntegerValue(2), new IntegerValue(3), new IntegerValue(4))),
            "vector, 4 values"
        },
        new object[] {
            new MatrixValue(2, 2, ImmutableArray.Create<CalcValue>(
                new IntegerValue(1), new IntegerValue(0), new IntegerValue(0), new IntegerValue(1))),
            "matrix, 2×2"                                                     // U+00D7, not 'x'
        },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Descriptor_ForValue_Renders(CalcValue value, string expected) =>
        Assert.Equal(expected, new ImportedBinding("b", value).Descriptor);

    [Fact]
    public void Descriptor_MatrixUsesMultiplicationSign_NotLetterX()
    {
        // Explicitly assert the exact code point: U+00D7 (×), not U+0078 (x).
        var m = new MatrixValue(3, 4, ImmutableArray.Create<CalcValue>(
            new IntegerValue(0), new IntegerValue(0), new IntegerValue(0), new IntegerValue(0),
            new IntegerValue(0), new IntegerValue(0), new IntegerValue(0), new IntegerValue(0),
            new IntegerValue(0), new IntegerValue(0), new IntegerValue(0), new IntegerValue(0)));
        var binding = new ImportedBinding("t", m);
        Assert.Contains("×", binding.Descriptor);
        // The separator must be U+00D7 (×), not the ASCII letter 'x' (U+0078).
        // "matrix" itself contains 'x', so we extract just the separator and check its code point.
        var separatorIndex = binding.Descriptor.IndexOf('×');
        Assert.True(separatorIndex >= 0, "descriptor must contain U+00D7");
        Assert.Equal('×', binding.Descriptor[separatorIndex]);
        Assert.Equal("matrix, 3×4", binding.Descriptor);
    }
}
