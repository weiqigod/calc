using Calc.Core.Evaluation;
using Xunit;

namespace Calc.Core.Tests;

/// <summary>Unit tests for the <see cref="LanguageVersion"/> policy helper (P5-008).</summary>
public class LanguageVersionTests
{
    [Theory]
    [InlineData("1.0", true)]
    [InlineData("9.9", false)]
    [InlineData("abc", false)]
    [InlineData("1", false)]
    [InlineData("1.0.0", false)]
    [InlineData("", false)]
    public void IsSupported_MatchesExactly(string version, bool expected) =>
        Assert.Equal(expected, LanguageVersion.IsSupported(version));

    [Fact]
    public void Latest_IsOneZero() => Assert.Equal("1.0", LanguageVersion.Latest);

    [Fact]
    public void SupportedList_IsOneZero() => Assert.Equal("1.0", LanguageVersion.SupportedList);

    [Fact]
    public void UnsupportedMessage_FormatsExactly() =>
        Assert.Equal(
            "language version '9.9' is not supported; this build supports 1.0",
            LanguageVersion.UnsupportedMessage("9.9"));
}
