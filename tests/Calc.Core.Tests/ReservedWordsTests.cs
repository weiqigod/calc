using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Parsing;

namespace Calc.Core.Tests;

public class ReservedWordsTests
{
    // ── IsReserved: words that must be blocked ──────────────────────────────

    [Theory]
    [InlineData("let")]
    [InlineData("if")]
    [InlineData("then")]
    [InlineData("else")]
    [InlineData("for")]
    [InlineData("in")]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData("ans")]
    [InlineData("unit")]
    [InlineData("load")]
    [InlineData("NaN")]
    [InlineData("_")]
    public void IsReserved_ReservedWord_ReturnsTrue(string word) =>
        Assert.True(ReservedWords.IsReserved(word));

    // ── IsReserved: words that must be allowed ──────────────────────────────

    [Theory]
    [InlineData("my_var")]
    [InlineData("temp_c")]
    [InlineData("sin")]
    [InlineData("x")]
    [InlineData("_x")]
    [InlineData("ans2")]
    [InlineData("If")]    // case-sensitive: capital 'I'
    public void IsReserved_NonReserved_ReturnsFalse(string word) =>
        Assert.False(ReservedWords.IsReserved(word));

    // ── Validate: reserved name raises ReservedWord ─────────────────────────

    [Fact]
    public void Validate_Reserved_ThrowsReservedWord()
    {
        var error = Assert.Throws<CalcError>(
            () => ReservedWords.Validate("if", new SourceSpan(1, 5, 2)));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
        Assert.Contains("'if'", error.Message);
    }

    [Fact]
    public void Validate_BarePlaceholder_ThrowsReservedWord()
    {
        var error = Assert.Throws<CalcError>(
            () => ReservedWords.Validate("_", SourceSpan.None));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
        Assert.Contains("'_'", error.Message);
    }

    [Fact]
    public void Validate_Ans_ThrowsReservedWord()
    {
        var error = Assert.Throws<CalcError>(
            () => ReservedWords.Validate("ans", SourceSpan.None));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
    }

    [Fact]
    public void Validate_NaN_ThrowsReservedWord()
    {
        var error = Assert.Throws<CalcError>(
            () => ReservedWords.Validate("NaN", SourceSpan.None));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
    }

    // ── Validate: non-reserved name is returned unchanged ───────────────────

    [Fact]
    public void Validate_NonReserved_ReturnsNameUnchanged() =>
        Assert.Equal("my_var", ReservedWords.Validate("my_var", SourceSpan.None));

    [Fact]
    public void Validate_LeadingUnderscore_ReturnsNameUnchanged() =>
        Assert.Equal("_x", ReservedWords.Validate("_x", SourceSpan.None));
}
