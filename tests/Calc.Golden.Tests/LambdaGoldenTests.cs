// Phase 9 (P9-003): First-class lambdas and closures (replaces v1.0 inline-only lambda errors).
// No .tsv change is made here, keeping gen-golden.py --check green.

using Calc.Core;
using Xunit;

namespace Calc.Golden.Tests;

public class LambdaGoldenTests
{
    [Theory]
    [InlineData("let f = (x -> x * 2); f 5", "10")]
    [InlineData("let make_adder n = (x -> x + n); (make_adder 5) 3", "8")]
    [InlineData("let make_adder n = (x -> x + n); make_adder 5 3", "8")]
    public void FirstClassLambdaExample_EvaluatesCleanly(string input, string expected)
    {
        var result = Interpreter.TryRun(input);
        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }
}
