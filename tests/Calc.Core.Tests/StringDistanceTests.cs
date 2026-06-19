using Calc.Core.Errors;

namespace Calc.Core.Tests;

/// <summary>
/// Unit tests for <see cref="StringDistance.Suggest"/>, the synonym-aware
/// did-you-mean helper introduced in P5-002.
/// </summary>
public class StringDistanceTests
{
    [Fact]
    public void Suggest_SynonymTarget_InCandidateSet_ReturnsSynonym() =>
        Assert.Equal("mean", StringDistance.Suggest("averge", new[] { "mean", "median" }));

    [Fact]
    public void Suggest_SynonymTarget_NotInCandidateSet_FallsThroughToLevenshtein() =>
        Assert.Null(StringDistance.Suggest("averge", new[] { "median" }));   // mean absent, lev > 2

    [Fact]
    public void Suggest_UnitSynonym_ReturnsSymbol() =>
        Assert.Equal("m", StringDistance.Suggest("meters", new[] { "m", "cm", "km" }));

    [Fact]
    public void Suggest_NoSynonym_UsesLevenshtein() =>
        Assert.Equal("sqrt", StringDistance.Suggest("sqt", new[] { "sqrt", "sin" }));

    [Fact]
    public void Suggest_FarMiss_NoSynonym_ReturnsNull() =>
        Assert.Null(StringDistance.Suggest("zzzzzzz", new[] { "sqrt" }));

    [Fact]
    public void Suggest_Tie_ReturnsFirstInEnumeration() =>
        // lock tie-break = first in the given enumerable
        Assert.Equal("ac", StringDistance.Suggest("ab", new[] { "ac", "ad" }));

    [Fact]
    public void Suggest_EmptyCandidates_ReturnsNull() =>
        Assert.Null(StringDistance.Suggest("anything", System.Array.Empty<string>()));
}
