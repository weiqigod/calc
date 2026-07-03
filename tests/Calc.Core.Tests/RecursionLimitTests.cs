using Calc.Core.Errors;

namespace Calc.Core.Tests;

/// <summary>
/// P5-012: a hard cap on user-function call depth (spec §17: 1,000 calls), tracked
/// BEFORE argument evaluation so argument-position recursion (<c>f (f (f (...))))</c>)
/// trips the guard instead of overflowing the real .NET call stack uncatchably.
/// </summary>
public class RecursionLimitTests
{
    [Fact]
    public void KindToken_RecursionLimit_IsKebabCase() =>
        Assert.Equal("recursion-limit", ErrorFormatter.KindToken(ErrorKind.RecursionLimit));
}
