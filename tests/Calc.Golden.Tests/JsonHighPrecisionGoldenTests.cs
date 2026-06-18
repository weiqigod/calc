namespace Calc.Golden.Tests;

/// <summary>
/// Locks the spec §10 high-precision dual-emission example: a decimal exceeding ~15
/// significant digits emits a lossless "repr" string alongside the machine "value".
/// Hand-written (the spec example is in a ```json fence, which gen-golden.py ignores),
/// mirroring <see cref="JsonOutputGoldenTests"/>. The machine value is the real .NET
/// double round-trip (<c>1.2345678901234567</c>); the spec's printed last digit (…568)
/// differs from .NET output — the binary is the golden oracle, so the real output is locked.
/// </summary>
public class JsonHighPrecisionGoldenTests
{
    [Fact]
    public void SpecHighPrecisionExample_EmitsReprAndMachineValue()
        => Assert.Contains(
            "\"repr\":\"1.234567890123456789\",\"value\":1.2345678901234567",
            CalcRunner.EvaluateJson("1.234567890123456789"));

    [Fact]
    public void SpecHighPrecisionExample_FullEnvelope_MatchesBinaryOutput()
        => Assert.Equal(
            "{\"results\":[{\"expr\":\"1.234567890123456789\",\"repr\":\"1.234567890123456789\",\"value\":1.2345678901234567}],\"precision\":12,\"angle\":\"rad\",\"errors\":[]}",
            CalcRunner.EvaluateJson("1.234567890123456789"));

    [Fact]
    public void RepresentableDecimal_EmitsNoRepr()
    {
        var json = CalcRunner.EvaluateJson("5 / 2");
        Assert.DoesNotContain("\"repr\"", json);
        Assert.Contains("\"value\":2.5", json);
    }
}
