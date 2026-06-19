using System.Collections.Immutable;

namespace Calc.Repl;

/// <summary>
/// The outcome of a completion query: which candidates matched, where in the text the
/// active token sits, and what text should be inserted. Pure data — no console I/O.
/// </summary>
public sealed record CompletionResult(
    /// <summary>
    /// Ordinal-sorted candidate strings; empty when there is no match.
    /// </summary>
    ImmutableArray<string> Candidates,

    /// <summary>
    /// Index in the original text where replacement begins (start of the active token).
    /// </summary>
    int ReplaceStart,

    /// <summary>
    /// Length of the active token being replaced (equals <c>caret - ReplaceStart</c>).
    /// </summary>
    int ReplaceLength,

    /// <summary>
    /// The text to insert: the full match (single candidate), the longest common prefix
    /// (multiple candidates), or the original token (no match).
    /// </summary>
    string Insert)
{
    /// <summary>
    /// A no-match result: candidates are empty and the original token is preserved.
    /// </summary>
    public static CompletionResult None(int start, int length, string original) =>
        new(ImmutableArray<string>.Empty, start, length, original);
}
