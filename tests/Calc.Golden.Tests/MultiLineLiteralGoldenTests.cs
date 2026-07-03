// P1-029: multi-line if/then/else and bracket literals must evaluate identically to
// their single-line equivalents (spec §16, engineering design §3.2).

using Calc.Core;
using Xunit;

namespace Calc.Golden.Tests;

public class MultiLineLiteralGoldenTests
{
    private static string Run(string source) => Interpreter.Run(source);

    [Fact]
    public void Golden_MultiLineVector_MatchesSingleLine() =>
        Assert.Equal(Run("[1, 2, 3]"), Run("[\n1,\n2,\n3\n]"));

    [Fact]
    public void Golden_MultiLineMatrix_MatchesSingleLine() =>
        Assert.Equal(Run("[1, 2; 3, 4]"), Run("[\n1, 2;\n3, 4\n]"));

    [Fact]
    public void Golden_MultiLineComprehension_MatchesSingleLine() =>
        Assert.Equal(Run("[x^2 for x in 1..3]"), Run("[x^2\nfor x in 1..3]"));

    [Fact]
    public void Golden_MultiLineIf_MatchesSingleLine() =>
        Assert.Equal(Run("if true then 1 else 2"), Run("if true then\n    1\nelse\n    2"));
}
