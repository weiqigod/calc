namespace Calc.Core.Ast;

/// <summary>
/// A location in source text, used to anchor tokens, AST nodes, and errors.
/// All positions are 1-based; <see cref="Length"/> is measured in characters.
/// A zero <see cref="Line"/> is the sentinel "no specific location" (see <see cref="None"/>).
/// </summary>
/// <param name="Line">1-based line number, or 0 for <see cref="None"/>.</param>
/// <param name="Column">1-based column of the first character, or 0 for <see cref="None"/>.</param>
/// <param name="Length">Number of characters the span covers (0 for end-of-input or <see cref="None"/>).</param>
/// <param name="FileName">Originating file, or <see langword="null"/> for inline (<c>-e</c>) input.</param>
public readonly record struct SourceSpan(int Line, int Column, int Length, string? FileName = null)
{
    /// <summary>
    /// Sentinel span meaning "no specific source location" (e.g. file-level errors such as
    /// file-not-found where there is no meaningful line/column to report).
    /// <see cref="ErrorFormatter"/> omits location information when <see cref="Line"/> is 0.
    /// </summary>
    public static readonly SourceSpan None = new(0, 0, 0);
}
