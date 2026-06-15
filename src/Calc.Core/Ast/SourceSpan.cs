namespace Calc.Core.Ast;

/// <summary>
/// A location in source text, used to anchor tokens, AST nodes, and errors.
/// All positions are 1-based; <see cref="Length"/> is measured in characters.
/// </summary>
/// <param name="Line">1-based line number.</param>
/// <param name="Column">1-based column of the first character.</param>
/// <param name="Length">Number of characters the span covers (0 for end-of-input).</param>
/// <param name="FileName">Originating file, or <see langword="null"/> for inline (<c>-e</c>) input.</param>
public readonly record struct SourceSpan(int Line, int Column, int Length, string? FileName = null);
