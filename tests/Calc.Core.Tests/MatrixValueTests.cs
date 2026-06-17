using System.Collections.Immutable;
using Calc.Core.Types;

namespace Calc.Core.Tests;

/// <summary>
/// Unit tests for <see cref="MatrixValue"/> structural equality, hash code, and At().
/// </summary>
public class MatrixValueTests
{
    private static MatrixValue M2x2(long a, long b, long c, long d) =>
        new(2, 2, [new IntegerValue(a), new IntegerValue(b), new IntegerValue(c), new IntegerValue(d)]);

    [Fact]
    public void Equals_SameElements_AreStructurallyEqual() =>
        Assert.Equal(M2x2(1, 2, 3, 4), M2x2(1, 2, 3, 4));

    [Fact]
    public void Equals_DifferentShape_AreNotEqual() =>
        Assert.NotEqual(M2x2(1, 2, 3, 4),
            new MatrixValue(1, 4, [new IntegerValue(1), new IntegerValue(2), new IntegerValue(3), new IntegerValue(4)]));

    [Fact]
    public void GetHashCode_SameElements_Match() =>
        Assert.Equal(M2x2(1, 2, 3, 4).GetHashCode(), M2x2(1, 2, 3, 4).GetHashCode());

    [Fact]
    public void At_ReturnsRowMajorElement() =>
        Assert.Equal(new IntegerValue(2), M2x2(1, 2, 3, 4).At(0, 1));

    [Fact]
    public void At_Row1Col0_ReturnsCorrectElement() =>
        Assert.Equal(new IntegerValue(3), M2x2(1, 2, 3, 4).At(1, 0));
}
