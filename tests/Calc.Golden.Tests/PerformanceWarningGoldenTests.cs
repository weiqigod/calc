using Calc.Core.Evaluation;

namespace Calc.Golden.Tests;

/// <summary>
/// Golden tests for P5-011: performance warning emission (spec §17).
/// Locks the exact warning text for oversized collections and confirms that
/// below-threshold inputs produce no performance warning. Warning text goes to
/// <see cref="SessionResult.SafeWarnings"/>; stdout output is unaffected.
/// </summary>
public class PerformanceWarningGoldenTests
{
    [Fact]
    public void Golden_OversizedVector_WarningText()
    {
        // zeros(20000) → exactly one "performance" warning with the observable's exact text.
        var r = CalcRunner.EvaluateResultWithSettings("zeros(20000)", CalcSettings.Default);
        Assert.Null(r.Error);
        var w = Assert.Single(r.SafeWarnings, w => w.Kind == "performance");
        Assert.Equal(
            "vector has 20000 elements (over 10000); operations may be slow",
            w.Message);
    }

    [Fact]
    public void Golden_BelowThreshold_NoWarning()
    {
        // zeros(5000) → no performance warning; output unaffected.
        var r = CalcRunner.EvaluateResultWithSettings("zeros(5000)", CalcSettings.Default);
        Assert.Null(r.Error);
        Assert.DoesNotContain(r.SafeWarnings, w => w.Kind == "performance");
        // Output is still the formatted vector (5000 zeros)
        Assert.NotNull(r.Output);
        Assert.True(r.Output.Length > 0);
    }

    [Fact]
    public void Golden_SumOfOversizedVector_OutputUnaffected()
    {
        // sum(zeros(20000)) → result is "0"; performance warning present but does not
        // corrupt stdout or change exit behaviour (behaviour 5 of P5-011).
        var r = CalcRunner.EvaluateResultWithSettings("sum(zeros(20000))", CalcSettings.Default);
        Assert.Null(r.Error);
        Assert.Equal("0", r.Output);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "performance");
    }
}
