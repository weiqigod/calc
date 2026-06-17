// P3-008: Golden tests for lambda-not-value spec examples (spec §8a).
// The #=> golden mechanism is success-only; these hand-written tests lock the
// documented error forms using TryRun + ErrorFormatter, identical to the CLI pipeline.
// No .tsv change is made here, keeping gen-golden.py --check green.

using Calc.Core;
using Calc.Core.Errors;
using Xunit;

namespace Calc.Golden.Tests;

public class LambdaGoldenTests
{
    [Theory]
    [InlineData("let f = (x -> x * 2)", "lambda-not-value", "cannot be assigned")]
    [InlineData("let make_adder n = (x -> x + n)", "lambda-not-value", "returned from functions")]
    public void SpecLambdaExample_RaisesDocumentedError(
        string input, string expectedKind, string messageFragment)
    {
        var result = Interpreter.TryRun(input);
        Assert.NotNull(result.Error);
        Assert.Equal(expectedKind, ErrorFormatter.KindToken(result.Error!.Kind));
        Assert.Contains(messageFragment, result.Error!.Message);
    }
}
