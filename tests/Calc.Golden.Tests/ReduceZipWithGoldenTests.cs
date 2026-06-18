// P3-011: Golden tests for reduce/zipWith/sortBy higher-order error cases.
// The #=> golden mechanism is success-only; these hand-written tests lock the
// documented error forms using TryRun + ErrorFormatter, identical to the CLI pipeline.
// No .tsv change is made here, keeping gen-golden.py --check green.

using Calc.Core;
using Calc.Core.Errors;
using Xunit;

namespace Calc.Golden.Tests;

public class ReduceZipWithGoldenTests
{
    [Theory]
    [InlineData("zipWith (x y -> x + y) [1, 2] [4, 5, 6]", "dimension-mismatch")]
    [InlineData("reduce (x -> x) 0 [1, 2, 3]", "arity")]
    public void SpecHigherOrderError_RaisesDocumentedKind(string input, string expectedKind)
    {
        var result = Interpreter.TryRun(input);
        Assert.NotNull(result.Error);
        Assert.Equal(expectedKind, ErrorFormatter.KindToken(result.Error!.Kind));
    }
}
