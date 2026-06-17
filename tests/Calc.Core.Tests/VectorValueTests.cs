using System.Collections.Immutable;
using Calc.Core.Types;

namespace Calc.Core.Tests;

public class VectorValueTests
{
    [Fact]
    public void Equals_SameElements_AreStructurallyEqual()
    {
        var a = new VectorValue([new IntegerValue(1), new IntegerValue(2)]);
        var b = new VectorValue([new IntegerValue(1), new IntegerValue(2)]);
        Assert.Equal(a, b); // fails without the Equals override
    }

    [Fact]
    public void Equals_DifferentElements_AreNotEqual()
    {
        var a = new VectorValue([new IntegerValue(1), new IntegerValue(2)]);
        var b = new VectorValue([new IntegerValue(1), new IntegerValue(3)]);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Equals_DifferentLengths_AreNotEqual()
    {
        var a = new VectorValue([new IntegerValue(1)]);
        var b = new VectorValue([new IntegerValue(1), new IntegerValue(2)]);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void GetHashCode_SameElements_Match()
    {
        var a = new VectorValue([new IntegerValue(1), new IntegerValue(2)]);
        var b = new VectorValue([new IntegerValue(1), new IntegerValue(2)]);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void GetHashCode_DifferentElements_TypicallyDontMatch()
    {
        var a = new VectorValue([new IntegerValue(1)]);
        var b = new VectorValue([new IntegerValue(2)]);
        // Not guaranteed by contract, but true for simple values
        Assert.NotEqual(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Empty_HasNoElements()
    {
        Assert.True(new VectorValue(ImmutableArray<CalcValue>.Empty).Elements.IsEmpty);
    }

    [Fact]
    public void EmptyVectors_AreEqual()
    {
        var a = new VectorValue(ImmutableArray<CalcValue>.Empty);
        var b = new VectorValue(ImmutableArray<CalcValue>.Empty);
        Assert.Equal(a, b);
    }
}
