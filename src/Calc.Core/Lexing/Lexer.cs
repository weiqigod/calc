using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Core.Lexing;

/// <summary>
/// Turns source text into a flat list of <see cref="Token"/>s in a single pass.
/// Whitespace is skipped; an unexpected character raises a <see cref="CalcError"/>
/// of kind <see cref="ErrorKind.Parse"/> anchored at the offending column.
/// </summary>
public sealed class Lexer
{
    private readonly string _source;

    /// <summary>Initializes a lexer over the given source text.</summary>
    /// <param name="source">The text to tokenize.</param>
    public Lexer(string source) => _source = source;

    /// <summary>
    /// Scans the source and returns its tokens, terminated by a single
    /// <see cref="TokenKind.Eof"/> token.
    /// </summary>
    /// <returns>The tokens in source order.</returns>
    /// <exception cref="CalcError">An unexpected character was encountered.</exception>
    public IReadOnlyList<Token> Tokenize() => throw new NotImplementedException();
}
