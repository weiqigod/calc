using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Lexing;

namespace Calc.Core.Parsing;

/// <summary>
/// A Pratt (precedence-climbing) parser that turns a token list into an
/// expression tree. Malformed input raises a <see cref="CalcError"/> of kind
/// <see cref="ErrorKind.Parse"/>.
/// </summary>
public sealed class Parser
{
    private readonly IReadOnlyList<Token> _tokens;

    /// <summary>Initializes a parser over a tokenized source.</summary>
    /// <param name="tokens">The tokens to parse, terminated by <see cref="TokenKind.Eof"/>.</param>
    public Parser(IReadOnlyList<Token> tokens) => _tokens = tokens;

    /// <summary>
    /// Parses a complete expression and requires that all input is consumed.
    /// </summary>
    /// <returns>The root of the expression tree.</returns>
    /// <exception cref="CalcError">The input was not a single, complete expression.</exception>
    public Expr ParseProgram() => throw new NotImplementedException();
}
