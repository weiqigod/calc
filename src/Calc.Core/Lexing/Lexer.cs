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
            // '<', '>=' before '>', and '!=' takes priority over bare '!'
            // (P1-008 added Bang as a second '!' form; '!=' still wins here).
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
        return ApplyIndentation(tokens);
    }

    // Rewrites the flat token stream into one carrying INDENT/DEDENT around the
    // existing Newline tokens, mirroring Python's off-side rule. Logical-blank
    // lines (empty / whitespace-only / comment-only) never move the stack;
    // a leading run mixing spaces and tabs is a parse error; EOF flushes all
    // remaining DEDENTs. The pass is a no-op (returns tokens with the same
    // structure) when no line is indented deeper than its predecessor — so
    // single-line and ';'/newline-separated programs are unaffected.
    //
    // Token ordering: INDENT is emitted before the first non-blank token of a
    // deeper line; DEDENT is emitted *before* the Newline that ends the last
    // deeper line (i.e. the Newline that separates the deeper block from the
    // de-indented context). This ordering ensures that after ParseIndentedBody
    // consumes INDENT … DEDENT, the remaining Newline is still in the stream
    // for ParseProgram's separator check.
    //
    // Stream example for "let f x =\n    y + 1\nf 5":
    //   let f x = NEWLINE(1) INDENT y + 1 DEDENT NEWLINE(2) f 5 EOF
    private IReadOnlyList<Token> ApplyIndentation(IReadOnlyList<Token> tokens)
    {
        var lineDepths = ComputeLineDepths();    // depth per 1-based line, -1 for logical-blank
        var result = new List<Token>(tokens.Count + 4);
        var indentStack = new Stack<int>();
        indentStack.Push(0);
        var currentLineNum = 1;
        var lastIndentCheckedLine = 0;           // prevents double-emit for multiple tokens per line

        foreach (var token in tokens)
        {
            if (token.Kind == TokenKind.Newline)
            {
                // Peek at the next significant (non-blank) line to see if the
                // indentation will decrease. If so, emit DEDENT(s) BEFORE this
                // Newline — i.e. insert them before the Newline in the stream.
                // This keeps the Newline available for ParseProgram's post-statement
                // separator check after ParseIndentedBody has consumed the DEDENT.
                var nextDepth = NextSignificantDepth(lineDepths, currentLineNum + 1);
                if (nextDepth >= 0 && nextDepth < indentStack.Peek())
                {
                    EmitDedents(result, indentStack, nextDepth, token.Span);
                }

                result.Add(token);
                currentLineNum++;
                continue;
            }

            if (token.Kind == TokenKind.Eof)
            {
                // Flush every open block before the terminal Eof.
                while (indentStack.Peek() > 0)
                {
                    indentStack.Pop();
                    result.Add(new Token(TokenKind.Dedent, string.Empty, token.Span, null));
                }

                result.Add(token);
                continue;
            }

            // First significant token on a new line: check for INDENT.
            // (DEDENTs on de-indent are handled at the preceding NEWLINE above;
            // this branch handles the INDENT case for deeper lines.)
            var lineNum = token.Span.Line;
            var depth = lineDepths[lineNum];
            if (depth > 0 && lineNum != lastIndentCheckedLine)
            {
                lastIndentCheckedLine = lineNum;
                if (depth > indentStack.Peek())
                {
                    indentStack.Push(depth);
                    result.Add(new Token(TokenKind.Indent, string.Empty, token.Span, null));
                }
            }

            result.Add(token);
        }

        return result;
    }

    // Returns the indentation depth of the next non-blank line at or after
    // <paramref name="startLine"/>, or -1 if no such line exists.
    private static int NextSignificantDepth(int[] lineDepths, int startLine)
    {
        for (var n = startLine; n < lineDepths.Length; n++)
        {
            if (lineDepths[n] >= 0)
            {
                return lineDepths[n];
            }
        }

        return -1;
    }

    // Emit DEDENT tokens until the indentation stack top matches <paramref name="targetDepth"/>.
    private static void EmitDedents(List<Token> result, Stack<int> indentStack, int targetDepth, SourceSpan span)
    {
        while (targetDepth < indentStack.Peek())
        {
            indentStack.Pop();
            result.Add(new Token(TokenKind.Dedent, string.Empty, span, null));
        }

        // Any remaining mismatch (targetDepth not on the stack) is a dedent to a
        // level that was never pushed — raise an error unconditionally.
        // The previous guard `&& indentStack.Peek() > 0` incorrectly suppressed
        // the error when the stack had been reduced to [0]: Peek()==0 fails the >0
        // check, causing the orphaned line to be re-processed as an INDENT instead
        // of receiving the precise "inconsistent indentation" error it deserves.
        if (targetDepth != indentStack.Peek())
        {
            throw new CalcError(
                ErrorKind.Parse,
                new SourceSpan(span.Line + 1, 1, 1),
                "inconsistent indentation");
        }
    }

    // For each 1-based line in the source, the count of leading whitespace
    // characters before the first significant character, or -1 if the line is
    // logical-blank (empty, whitespace-only, or comment-only). A leading run that
    // mixes spaces and tabs raises a parse error.
    private int[] ComputeLineDepths()
    {
        var lines = _source.Split('\n');
        var depths = new int[lines.Length + 2];  // 1-based; index 0 unused, pad for safety
        for (var n = 0; n < lines.Length; n++)
        {
            depths[n + 1] = LeadingDepth(lines[n].TrimEnd('\r'), n + 1);
        }

        return depths;
    }

    // Returns the count of leading whitespace characters on the given line before
    // the first significant character, or -1 if the line is logical-blank
    // (empty, all-whitespace, or comment-only). Raises ErrorKind.Parse if the
    // leading whitespace run mixes spaces and tabs.
    private static int LeadingDepth(string line, int lineNumber)
    {
        var sawSpace = false;
        var sawTab = false;
        var i = 0;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
        {
            sawSpace |= line[i] == ' ';
            sawTab |= line[i] == '\t';
            i++;
        }

        // Logical-blank: nothing left, or the first significant char starts a comment.
        if (i >= line.Length || line[i] == '#')
        {
            return -1;
        }

        if (sawSpace && sawTab)
        {
            throw new CalcError(
                ErrorKind.Parse,
                new SourceSpan(lineNumber, 1, 1),
                "inconsistent indentation (mixed tabs and spaces)");
        }

        return i;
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

    // Match two-character relational/equality/logical operators. Two-char matches are
    // checked before single-char so '!=' takes priority over bare '!' and '==' over '='.
    // A bare '&' or '|' (not doubled) falls through to SingleCharKind → "unexpected character".
    private static TokenKind? TwoCharKind(char c, char next) => (c, next) switch
    {
        ('=', '=') => TokenKind.EqualEqual,
        ('!', '=') => TokenKind.BangEqual,   // keep '!=' ahead of bare '!' in SingleCharKind
        ('<', '=') => TokenKind.LessEqual,
        ('>', '=') => TokenKind.GreaterEqual,
        ('&', '&') => TokenKind.AmpAmp,
        ('|', '|') => TokenKind.PipePipe,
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
        '!' => TokenKind.Bang,   // prefix logical-not (P1-008); '!=' is handled in TwoCharKind
        _ => null,
    };
}
