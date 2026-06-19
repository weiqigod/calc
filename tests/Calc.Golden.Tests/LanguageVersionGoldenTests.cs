using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Xunit;

namespace Calc.Golden.Tests;

/// <summary>
/// Golden tests for language versioning (P5-008, spec §12). These lock the exact
/// observable strings at the Core seam so the integration layer (CLI) can trust
/// that the rendered output is byte-identical regardless of the call path.
/// </summary>
public class LanguageVersionGoldenTests
{
    [Fact]
    public void Unsupported_RendersExactObservableString()
    {
        var err = new CalcError(
            ErrorKind.Unsupported,
            SourceSpan.None,
            LanguageVersion.UnsupportedMessage("9.9"));
        Assert.Equal(
            "Error[unsupported] language version '9.9' is not supported; this build supports 1.0",
            ErrorFormatter.Format(err));
    }

    [Theory]
    [InlineData("1.0", true)]
    [InlineData("9.9", false)]
    public void LanguageVersion_SupportPolicy(string v, bool expected) =>
        Assert.Equal(expected, LanguageVersion.IsSupported(v));

    [Fact]
    public void Pragma_StripsAndReturnsVersion() =>
        Assert.Equal("1.0", LanguagePragma.Detect("#!calc lang=1.0\n2+2").DeclaredVersion);

    [Fact]
    public void Pragma_GenericShebang_NotDetected() =>
        Assert.Null(LanguagePragma.Detect("#!/usr/bin/env calc\n2+2").DeclaredVersion);
}
