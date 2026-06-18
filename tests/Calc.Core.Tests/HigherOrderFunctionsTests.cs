using Calc.Core.Functions;
using Xunit;

namespace Calc.Core.Tests;

public class HigherOrderFunctionsTests
{
    [Theory]
    [InlineData("map")]
    [InlineData("filter")]
    [InlineData("reduce")]
    [InlineData("zipWith")]
    [InlineData("sortBy")]
    public void IsHigherOrder_KnownNames_ReturnsTrue(string name) =>
        Assert.True(HigherOrderFunctions.IsHigherOrder(name));

    [Theory]
    [InlineData("sqrt")]
    [InlineData("Map")]
    public void IsHigherOrder_UnknownName_ReturnsFalse(string name) =>
        Assert.False(HigherOrderFunctions.IsHigherOrder(name));

    [Fact]
    public void Names_ContainsAllHigherOrderBuiltins()
    {
        var names = HigherOrderFunctions.Names.ToHashSet();
        Assert.Contains("map", names);
        Assert.Contains("filter", names);
        Assert.Contains("reduce", names);
        Assert.Contains("zipWith", names);
        Assert.Contains("sortBy", names);
    }
}
