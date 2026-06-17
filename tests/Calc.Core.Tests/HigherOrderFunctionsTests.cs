using Calc.Core.Functions;
using Xunit;

namespace Calc.Core.Tests;

public class HigherOrderFunctionsTests
{
    [Theory]
    [InlineData("map")]
    [InlineData("filter")]
    public void IsHigherOrder_KnownNames_ReturnsTrue(string name) =>
        Assert.True(HigherOrderFunctions.IsHigherOrder(name));

    [Theory]
    [InlineData("sqrt")]
    [InlineData("reduce")]
    [InlineData("Map")]
    public void IsHigherOrder_UnknownName_ReturnsFalse(string name) =>
        Assert.False(HigherOrderFunctions.IsHigherOrder(name));

    [Fact]
    public void Names_ContainsMapAndFilter()
    {
        var names = HigherOrderFunctions.Names.ToHashSet();
        Assert.Contains("map", names);
        Assert.Contains("filter", names);
    }
}
