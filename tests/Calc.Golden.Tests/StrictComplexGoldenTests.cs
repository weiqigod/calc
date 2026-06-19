using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Golden.Tests;

/// <summary>
/// Golden tests for P5-007: complex-off and strict-mode domain errors, and the
/// default complex-promotion baseline. Locks spec §12 §1559 §1560 behaviour.
/// </summary>
public class StrictComplexGoldenTests
{
    [Fact]
    public void Sqrt_DefaultMode_PromotesToComplex()
    {
        // spec §12: sqrt(-1) → 0+1i in the default mode (complex on, strict off).
        Assert.Equal("0+1i", CalcRunner.EvaluateWithSettings("sqrt(-1)", CalcSettings.Default));
    }

    [Fact]
    public void Sqrt_ComplexOff_RaisesDomain()
    {
        // spec §12, §1559: --complex off → sqrt(-1) is a domain error, not complex promotion.
        var r = CalcRunner.EvaluateResultWithSettings(
            "sqrt(-1)", CalcSettings.Default with { Complex = false });
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
        Assert.Contains("requires complex mode", r.Error!.Message);
    }

    [Fact]
    public void Sqrt_StrictMode_RaisesDomain()
    {
        // spec §12, §1559: --strict → no implicit complex promotion → sqrt(-1) is a domain error.
        var r = CalcRunner.EvaluateResultWithSettings(
            "sqrt(-1)", CalcSettings.Default with { Strict = true });
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
    }

    [Fact]
    public void Sqrt_BothComplexOffAndStrict_RaisesDomain()
    {
        // Both flags together: domain error with the same message.
        var r = CalcRunner.EvaluateResultWithSettings(
            "sqrt(-1)", CalcSettings.Default with { Complex = false, Strict = true });
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
    }

    [Fact]
    public void Sqrt_ComplexArgument_AlwaysAllowed()
    {
        // An explicitly complex input is not implicit promotion — allowed in all modes.
        var settings = CalcSettings.Default with { Complex = false, Strict = true };
        var r = CalcRunner.EvaluateResultWithSettings("sqrt(0 + (-1) * 1i)", settings);
        // sqrt(0-1i) ≈ 0.7071-0.7071i — should succeed without error.
        Assert.Null(r.Error);
    }

    // --- P5-007: Power operator negative-base fractional-exponent gate ---

    [Fact]
    public void Power_DefaultMode_PromotesToComplex()
    {
        // spec §1500: (-1) ^ 0.5 → 0+1i in the default mode (complex on, strict off).
        var r = CalcRunner.EvaluateResultWithSettings("(-1) ^ 0.5", CalcSettings.Default);
        Assert.Null(r.Error);
        Assert.Contains("i", r.Output ?? "");
    }

    [Fact]
    public void Power_ComplexOff_RaisesDomain()
    {
        // spec §1500: --complex off → (-1) ^ 0.5 is a domain error, not complex promotion.
        var r = CalcRunner.EvaluateResultWithSettings(
            "(-1) ^ 0.5", CalcSettings.Default with { Complex = false });
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
        Assert.Contains("requires complex mode", r.Error!.Message);
    }

    [Fact]
    public void Power_StrictMode_RaisesDomain()
    {
        // spec §1500: --strict → no implicit complex promotion → (-1) ^ 0.5 is a domain error.
        var r = CalcRunner.EvaluateResultWithSettings(
            "(-1) ^ 0.5", CalcSettings.Default with { Strict = true });
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
    }

    [Fact]
    public void Power_BothComplexOffAndStrict_RaisesDomain()
    {
        // Both flags together: domain error.
        var r = CalcRunner.EvaluateResultWithSettings(
            "(-1) ^ 0.5", CalcSettings.Default with { Complex = false, Strict = true });
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
    }
}
