using System.Globalization;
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
    public IReadOnlyList<Token> Tokenize()
    {
        var tokens = new List<Token>();
        var line = 1;
        var column = 1;
        var i = 0;

        while (i < _source.Length)
        {
            var c = _source[i];

            // A newline is a significant statement separator: emit a token, then
            // advance to the next line. (Spaces, tabs, and a bare '\r' are skipped
            // below, so "\r\n" yields exactly one Newline.)
            if (c == '\n')
            {
                tokens.Add(new Token(TokenKind.Newline, "\n", new SourceSpan(line, column, 1), null));
                line++;
                column = 1;
                i++;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                column++;
                i++;
                continue;
            }

            // A '#' starts a comment: discard to end of line (the terminating
            // newline, if any, is emitted on the next loop iteration).
            if (c == '#')
            {
                while (i < _source.Length && _source[i] != '\n')
                {
                    i++;
                    column++;
                }

                continue;
            }

            if (char.IsAsciiDigit(c))
            {
                var start = i;
                var startColumn = column;
                while (i < _source.Length && char.IsAsciiDigit(_source[i]))
                {
                    i++;
                    column++;
                }

                // Optional fractional part: digits '.' digits makes a decimal literal.
                var hasDecimalPoint = i < _source.Length && _source[i] == '.'
                    && i + 1 < _source.Length && char.IsAsciiDigit(_source[i + 1]);
                if (hasDecimalPoint)
                {
                    i++; // consume '.'
                    column++;
                    while (i < _source.Length && char.IsAsciiDigit(_source[i]))
                    {
                        i++;
                        column++;
                    }

                    var decimalLexeme = _source[start..i];
                    var decimalSpan = new SourceSpan(line, startColumn, decimalLexeme.Length);
                    tokens.Add(new Token(TokenKind.Integer, decimalLexeme, decimalSpan, ParseDecimalLiteral(decimalLexeme, decimalSpan)));
                    continue;
                }

                var lexeme = _source[start..i];
                var span = new SourceSpan(line, startColumn, lexeme.Length);
                tokens.Add(new Token(TokenKind.Integer, lexeme, span, ParseInteger(lexeme, span)));
                continue;
            }

            // An identifier starts with an ASCII letter or underscore and continues
            // with letters, digits, or underscores. The keyword 'let' is recognised
            // by lexeme; every other run is a user identifier.
            if (char.IsAsciiLetter(c) || c == '_')
            {
                var start = i;
                var startColumn = column;
                while (i < _source.Length &&
                       (char.IsAsciiLetterOrDigit(_source[i]) || _source[i] == '_'))
                {
                    i++;
                    column++;
                }

                var lexeme = _source[start..i];
                var span = new SourceSpan(line, startColumn, lexeme.Length);
                tokens.Add(new Token(KeywordKind(lexeme), lexeme, span, null));
                continue;
            }

            // Two-character relational/equality operators take priority over their
            // single-char prefixes: '==' before '=' (let assignment), '<=' before
            // '<', '>=' before '>', and '!=' (the only '!' form in this slice).
            var next = i + 1 < _source.Length ? _source[i + 1] : '\0';
            var twoCharKind = TwoCharKind(c, next);
            if (twoCharKind is not null)
            {
                var lexeme = _source.Substring(i, 2);
                tokens.Add(new Token(twoCharKind.Value, lexeme, new SourceSpan(line, column, 2), null));
                column += 2;
                i += 2;
                continue;
            }

            var singleKind = SingleCharKind(c);
            if (singleKind is null)
            {
                throw new CalcError(
                    ErrorKind.Parse,
                    new SourceSpan(line, column, 1),
                    $"unexpected character '{c}'");
            }

            tokens.Add(new Token(singleKind.Value, c.ToString(), new SourceSpan(line, column, 1), null));
            column++;
            i++;
        }

        tokens.Add(new Token(TokenKind.Eof, string.Empty, new SourceSpan(line, column, 0), null));
        return tokens;
    }

    // Pre-parse a decimal literal (digit '.' digit form). Always stored as decimal
    // so the parser can detect the '.' in the lexeme and mark it IsFloat.
    private static object ParseDecimalLiteral(string lexeme, SourceSpan span)
    {
        if (decimal.TryParse(lexeme, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }

        throw new CalcError(ErrorKind.Parse, span, "decimal literal is out of range");
    }

    // Pre-parse a digit run. It stays a long when it fits; otherwise it falls back
    // to decimal (consistent with the evaluator promoting integer overflow to a
    // scalar), and is rejected only when it exceeds decimal's range.
    private static object ParseInteger(string lexeme, SourceSpan span)
    {
        if (long.TryParse(lexeme, NumberStyles.None, CultureInfo.InvariantCulture, out var asLong))
        {
            return asLong;
        }

        if (decimal.TryParse(lexeme, NumberStyles.None, CultureInfo.InvariantCulture, out var asDecimal))
        {
            return asDecimal;
        }

        throw new CalcError(ErrorKind.Parse, span, "integer literal is too large");
    }

    // Identifier runs that exactly match a reserved keyword become that keyword's
    // token; everything else is a user identifier. Boolean literals carry no
    // pre-parsed Value — the parser builds BooleanLiteral from the token kind.
    private static TokenKind KeywordKind(string lexeme) => lexeme switch
    {
        "let" => TokenKind.Let,
        "true" => TokenKind.True,
        "false" => TokenKind.False,
        "if" => TokenKind.If,
        "then" => TokenKind.Then,
        "else" => TokenKind.Else,
        _ => TokenKind.Identifier,
    };

    // Match two-character relational/equality operators. A bare '!' not followed by
    // '=' returns null and falls through to SingleCharKind → "unexpected character".
    private static TokenKind? TwoCharKind(char c, char next) => (c, next) switch
    {
        ('=', '=') => TokenKind.EqualEqual,
        ('!', '=') => TokenKind.BangEqual,
        ('<', '=') => TokenKind.LessEqual,
        ('>', '=') => TokenKind.GreaterEqual,
        _ => null,
    };

    private static TokenKind? SingleCharKind(char c) => c switch
    {
        '+' => TokenKind.Plus,
        '-' => TokenKind.Minus,
        '*' => TokenKind.Star,
        '/' => TokenKind.Slash,
        '^' => TokenKind.Caret,
        '%' => TokenKind.Percent,
        '(' => TokenKind.LParen,
        ')' => TokenKind.RParen,
        ';' => TokenKind.Semicolon,
        '=' => TokenKind.Equals,
        '<' => TokenKind.Less,
        '>' => TokenKind.Greater,
        _ => null,
    };
}
