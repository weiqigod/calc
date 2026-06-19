using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using Environment = Calc.Core.Evaluation.Environment;

namespace Calc.Core.Tests;

public class EnvironmentTests
{
    [Fact]
    public void Bind_ThenLookup_ReturnsValue()
    {
        var env = Environment.Empty.Bind("x", new IntegerValue(5));
        Assert.Equal(5L, Assert.IsType<IntegerValue>(env.Lookup("x", default)).Value);
    }

    [Fact]
    public void Bind_IsImmutable_OriginalUnchanged()
    {
        var original = Environment.Empty.Bind("x", new IntegerValue(1));
        var shadowed = original.Bind("x", new IntegerValue(100));
        Assert.Equal(1L, Assert.IsType<IntegerValue>(original.Lookup("x", default)).Value);
        Assert.Equal(100L, Assert.IsType<IntegerValue>(shadowed.Lookup("x", default)).Value);
    }

    [Fact]
    public void Lookup_Unbound_ThrowsUndefined()
    {
        var error = Assert.Throws<CalcError>(() => Environment.Empty.Lookup("y", default));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
        Assert.Contains("y", error.Message);
    }

    [Fact]
    public void Lookup_NearMiss_SuggestsClosestName()
    {
        var env = Environment.Empty.Bind("xs", new IntegerValue(1));
        var error = Assert.Throws<CalcError>(() => env.Lookup("x", default));
        Assert.Equal("xs", error.Suggestion);
    }

    [Fact]
    public void Lookup_EmptyEnv_NearMiss_HasNoSuggestion()
    {
        var error = Assert.Throws<CalcError>(() => Environment.Empty.Lookup("y", default));
        Assert.Null(error.Suggestion);
    }

    [Fact]
    public void Lookup_DistantName_HasNoSuggestion()
    {
        // "abc" is distance 3 from "xyz"; no suggestion when distance > 2
        var env = Environment.Empty.Bind("xyz", new IntegerValue(1));
        var error = Assert.Throws<CalcError>(() => env.Lookup("abc", default));
        Assert.Null(error.Suggestion);
    }

    [Fact]
    public void Lookup_NearMiss_MessageIncludesDidYouMean()
    {
        var env = Environment.Empty.Bind("xs", new IntegerValue(1));
        var error = Assert.Throws<CalcError>(() => env.Lookup("x", default));
        Assert.Equal("undefined variable 'x'; did you mean 'xs'?", error.Message);
        Assert.Equal("xs", error.Suggestion);
    }
}
