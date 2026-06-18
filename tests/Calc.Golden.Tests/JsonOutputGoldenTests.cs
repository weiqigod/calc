// P3-020: Golden tests for the spec §10 JSON vector/matrix output examples.
// Hand-written (the #=> corpus is text-only and ignores ```json fences), mirroring
// LambdaGoldenTests. No .tsv change is made here, keeping gen-golden.py --check green.

namespace Calc.Golden.Tests;

/// <summary>
/// Locks the spec §10 JSON vector/matrix shapes. These are fragment-level assertions
/// (using <c>Assert.Contains</c>) so they stay green even when the overall envelope
/// gains new fields in future phases — only the named shape fragment is locked.
/// </summary>
public class JsonOutputGoldenTests
{
    [Theory]
    [InlineData("[1, 2, 3]",      "\"expr\":\"[1, 2, 3]\",\"value\":[1,2,3]")]
    [InlineData("[60, 85, 120] km/h", "\"value\":[60,85,120],\"unit\":\"km/h\"")]
    [InlineData("[1,2; 3,4]",     "\"value\":[[1,2],[3,4]]")]
    [InlineData("[1,2; 3,4] m",   "\"value\":[[1,2],[3,4]],\"unit\":\"m\"")]
    [InlineData("[]",             "\"value\":[]")]
    public void SpecJsonExample_SerialisesAsDocumented(string input, string expectedFragment)
        => Assert.Contains(expectedFragment, CalcRunner.EvaluateJson(input));
}
