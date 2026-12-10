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
    [InlineData("deriv")]
    [InlineData("deriv2")]
    [InlineData("grad")]
    [InlineData("integrate")]
    [InlineData("root")]
    [InlineData("minimize")]
    [InlineData("fsolve")]
    [InlineData("rk4")]
    [InlineData("rk4Trace")]
    [InlineData("ode")]
    public void IsHigherOrder_KnownNames_ReturnsTrueAndHasMetadata(string name)
    {
        Assert.True(HigherOrderFunctions.IsHigherOrder(name));
        Assert.True(HigherOrderFunctions.TryGetInfo(name, out var info));
        Assert.False(string.IsNullOrWhiteSpace(info.Description));
        Assert.StartsWith(name + "(", HigherOrderFunctions.RenderSignature(name));
    }

    [Theory]
    [InlineData("sqrt")]
    [InlineData("Map")]
    [InlineData("trapz")]
    public void IsHigherOrder_UnknownName_ReturnsFalse(string name) =>
        Assert.False(HigherOrderFunctions.IsHigherOrder(name));

    [Fact]
    public void Names_ContainsAllHigherOrderBuiltins()
    {
        var names = HigherOrderFunctions.Names.ToHashSet();
        string[] expected =
        [
            "map", "filter", "reduce", "zipWith", "sortBy",
            "deriv", "deriv2", "grad", "integrate",
            "root", "minimize", "fsolve",
            "rk4", "rk4Trace", "ode",
        ];
        foreach (var name in expected)
        {
            Assert.Contains(name, names);
        }
    }
}
