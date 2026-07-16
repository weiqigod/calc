using Calc.Core.Evaluation;
using Calc.IO;
using Calc.TestSupport;

namespace Calc.Golden.Tests;

/// <summary>Golden coverage for the spec section 14 nested module example.</summary>
public class NestedCalcLoadGoldenTests
{
    [Fact]
    public void Modules_LoadConstantsThenEvaluateAnalysis_PrintsExpectedResult()
    {
        var files = new InMemoryFiles();
        files.Add("/project/constants.calc", "let g = 9.8\n");
        files.Add("/project/analysis.calc", "load \"constants.calc\"\ng * 2\n");
        var session = new Session();

        var result = new ScriptLoader(files).Load("/project/analysis.calc", session);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal("19.6", session.Evaluate("g * 2").Output);
    }
}
