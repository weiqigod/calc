using Calc.Core.Ast;

namespace Calc.Core.Lexing;

/// <summary>
/// A single lexical token: its <paramref name="Kind"/>, the exact source text
/// (<paramref name="Lexeme"/>), where it was found (<paramref name="Span"/>), and
/// an optional pre-parsed <paramref name="Value"/> (a boxed <see cref="long"/> for
/// integer literals — or a boxed <see cref="decimal"/> when the literal is too
/// large for <see cref="long"/>; <see langword="null"/> for punctuation and
/// end-of-input).
/// </summary>
/// <param name="Kind">The lexical category.</param>
/// <param name="Lexeme">The verbatim source text of the token.</param>
/// <param name="Span">The token's location in the source.</param>
/// <param name="Value">The pre-parsed literal value, or <see langword="null"/>.</param>
public readonly record struct Token(TokenKind Kind, string Lexeme, SourceSpan Span, object? Value);
