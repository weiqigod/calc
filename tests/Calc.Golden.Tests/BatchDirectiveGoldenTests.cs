using Calc.Core.Evaluation;

namespace Calc.Golden.Tests;

/// <summary>Golden coverage for the spec Quick Start batch script directives.</summary>
public class BatchDirectiveGoldenTests
{
    private const string QuickStartScript = """
        :precision 8
        :angle deg

        let g = 9.80665 m/s^2
        let h t = 0.5 * g * t^2
        h (2 s)
        (g * 2.5 s) => km/h
        """;

    [Fact]
    public void QuickStartScript_Verbatim_ProducesDocumentedValues()
    {
        var result = new Session().EvaluateScript(QuickStartScript);

        Assert.Empty(result.Errors);
        Assert.Equal(new[] { "19.6133 m", "88.25985 km/h" }, result.Outputs.ToArray());
    }
}
