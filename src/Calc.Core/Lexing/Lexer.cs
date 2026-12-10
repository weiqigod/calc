using System.Globalization;
using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Core.Lexing;

/// <summary>
/// Marker payload placed in a <see cref="Token"/> of kind <see cref="TokenKind.Float"/>
/// when the source literal is syntactically valid but exceeds decimal's representable
/// range (e.g. <c>1e308</c>). The evaluator inspects this marker and raises
/// <see cref="ErrorKind.Overflow"/> rather than returning a value, producing exit 3.
/// Malformed literals (missing exponent digits, illegal radix chars) are still rejected
/// as <see cref="ErrorKind.Parse"/> before the range check is reached.
/// </summary>
internal readonly record struct ScalarOverflow;

/// <summary>
/// Turns source text into a flat list of <see cref="Token"/>s in a single pass.
/// Whitespace is skipped; an unexpected character raises a <see cref="CalcError"/>
/// of kind <see cref="ErrorKind.Parse"/> anchored at the offending column.
/// </summary>
public sealed class Lexer
{
    private const int MaxLineLength = 10_000;
    private const int MaxIdentifierLength = 255;

    // Singleton payload placed in the Token.Value of an overflow-sentinel Float token.
    // The parser checks for this exact reference type when building a NumberLiteral so
    // an out-of-range literal becomes NumberLiteral { IsOverflow: true }.
    internal static readonly object OverflowSentinel = new ScalarOverflow();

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
        ValidateLineLengths();

        var tokens = new List<Token>();
        var line = 1;
        var column = 1;
        var i = 0;

        // Bracket-depth-aware Newline/Indent/Dedent suppression (spec §16, engineering
        // design §3.2: "inside brackets [] and (), indentation is ignored — continuation
        // is implicit"). bracketDepth counts open '('/'[' not yet closed; a newline is
        // insignificant (not emitted, and cannot start an INDENT/DEDENT check) whenever
        // it occurs at depth > 0. lineStartsInBracket[n] records whether physical line n
        // begins inside an open bracket, consumed later by ComputeLineDepths.
        var bracketDepth = 0;
        var lineCount = 1;
        foreach (var ch in _source)
        {
            if (ch == '\n')
            {
                lineCount++;
            }
        }

        var lineStartsInBracket = new bool[lineCount + 2]; // 1-based; line 1 starts outside

        while (i < _source.Length)
        {
            var c = _source[i];

            // A newline is normally a significant statement separator: emit a token, then
            // advance to the next line. (Spaces, tabs, and a bare '\r' are skipped
            // below, so "\r\n" yields exactly one Newline.) Inside an open bracket
            // (bracketDepth > 0) the newline is insignificant continuation and is not
            // emitted, but line/column bookkeeping still advances so spans stay correct.
            if (c == '\n')
            {
                if (bracketDepth == 0)
                {
                    tokens.Add(new Token(TokenKind.Newline, "\n", new SourceSpan(line, column, 1), null));
                }

                line++;
                column = 1;
                i++;
                if (line < lineStartsInBracket.Length)
                {
                    lineStartsInBracket[line] = bracketDepth > 0;
                }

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

            // A '"' opens a double-quoted string literal. Scan to the closing quote;
            // the content carries no surrounding quotes. A string may not span a
            // newline and must be closed before end-of-input — either is an
            // unterminated-string parse error anchored at the opening quote. No escape
            // sequences in this slice (spec §12): every interior char is literal.
            if (c == '"')
            {
                var startColumn = column;
                i++; column++;                    // consume the opening '"'
                var contentStart = i;
                while (i < _source.Length && _source[i] != '"' && _source[i] != '\n')
                {
                    i++; column++;
                }

                if (i >= _source.Length || _source[i] == '\n')
                {
                    throw new CalcError(
                        ErrorKind.Parse,
                        new SourceSpan(line, startColumn, 1),
                        "unterminated string literal",
                        hint: "add a closing '\"'");
                }

                var content = _source[contentStart..i];
                i++; column++;                    // consume the closing '"'
                var span = new SourceSpan(line, startColumn, content.Length + 2);
                tokens.Add(new Token(TokenKind.String, content, span, content));
                continue;
            }

            if (char.IsAsciiDigit(c))
            {
                var start = i;
                var startColumn = column;

                // Radix-prefixed integer literals: 0x.. (hex) and 0b.. (binary).
                // The prefix is recognised only when '0' is immediately followed by
                // 'x'/'b'; otherwise '0' begins an ordinary decimal run.
                if (c == '0' && i + 1 < _source.Length
                    && (_source[i + 1] == 'x' || _source[i + 1] == 'b'))
                {
                    var radixToken = ScanRadixInteger(ref i, ref column, line, start, startColumn);
                    tokens.Add(radixToken);
                    continue;
                }

                while (i < _source.Length && char.IsAsciiDigit(_source[i]))
                {
                    i++;
                    column++;
                }

                // Optional fractional part: digits '.' digits.
                var hasFraction = i < _source.Length && _source[i] == '.'
                    && i + 1 < _source.Length && char.IsAsciiDigit(_source[i + 1]);
                if (hasFraction)
                {
                    i++; column++;                       // consume '.'
                    while (i < _source.Length && char.IsAsciiDigit(_source[i]))
                    {
                        i++; column++;
                    }
                }

                // Optional exponent: e/E, optional sign, mandatory digits.
                var hasExponent = i < _source.Length && (_source[i] == 'e' || _source[i] == 'E');
                if (hasExponent)
                {
                    var literalSpan = new SourceSpan(line, startColumn, i - start + 1);
                    ScanExponent(ref i, ref column, line, startColumn, literalSpan);
                }

                var lexeme = _source[start..i];
                var span = new SourceSpan(line, startColumn, lexeme.Length);

                // Probe for a complex suffix BEFORE emitting a plain number token.
                // This handles:
                //   NUMBERi            → Complex(0, NUMBER)    e.g. 5i, 3e2i
                //   NUMBER[+-]NUMBERi  → Complex(±real, ±imag) e.g. 3+4i, 3-4i (no spaces)
                // If the probe fails it returns null and we fall through to the plain
                // number path (token index i is unchanged).
                var complexToken = TryScanComplexSuffix(
                    ref i, ref column, line, startColumn,
                    lexeme, hasFraction || hasExponent);
                if (complexToken is { } ct)
                {
                    tokens.Add(ct);
                    continue;
                }

                // A literal is FLOAT-valued only when its decimal value is not a whole
                // number representable as a long. Both '.' and 'e' forms are routed
                // through the same value-based decision so 1.5e2 → 150 (Integer) and
                // 1.23e-4 → 0.000123 (Float).
                tokens.Add(MakeNumberToken(lexeme, span, hasFraction || hasExponent));
                continue;
            }

            // An identifier starts with an ASCII letter, underscore, or the micro sign µ
            // (U+00B5, spec §UNIT_IDENT) and continues with letters, digits, underscores,
            // or µ. The keyword 'let' is recognised by lexeme; every other run is a user
            // identifier or unit name.
            if (IsIdentifierStart(c))
            {
                var start = i;
                var startColumn = column;
                while (i < _source.Length && IsIdentifierPart(_source[i]))
                {
                    i++;
                    column++;
                }

                var lexeme = _source[start..i];
                var span = new SourceSpan(line, startColumn, lexeme.Length);

                if (lexeme.Length > MaxIdentifierLength)
                {
                    throw new CalcError(
                        ErrorKind.Parse,
                        span,
                        $"identifier length exceeds the maximum of {MaxIdentifierLength} characters");
                }

                // A bare '_' (exactly one underscore) is the lambda placeholder token.
                // Underscores embedded in identifiers (my_var, _x, temp_c) are unaffected
                // because their lexeme length > 1 or they start with another char.
                if (lexeme == "_")
                {
                    tokens.Add(new Token(TokenKind.Underscore, "_", span, null));
                    continue;
                }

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

            // Track bracket depth so the newline-suppression logic above knows when a
            // '\n' sits inside an open '('/'[' . A stray closing bracket clamps at 0
            // rather than going negative — the resulting parse error for the stray
            // bracket itself is surfaced downstream by the parser, not swallowed here.
            if (singleKind.Value is TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace)
            {
                bracketDepth++;
            }
            else if (singleKind.Value is TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace)
            {
                bracketDepth = Math.Max(0, bracketDepth - 1);
            }

            column++;
            i++;
        }

        tokens.Add(new Token(TokenKind.Eof, string.Empty, new SourceSpan(line, column, 0), null));
        return ApplyIndentation(tokens, lineStartsInBracket);
    }

    // Spec section 17 hard limit. Check before token allocation so an oversized
    // whitespace/comment line is rejected just like an oversized expression line.
    private void ValidateLineLengths()
    {
        var line = 1;
        var column = 0;
        for (var i = 0; i < _source.Length; i++)
        {
            if (_source[i] == '\n')
            {
                line++;
                column = 0;
                continue;
            }

            // A CR in CRLF is a line terminator, not source content.
            if (_source[i] == '\r' && i + 1 < _source.Length && _source[i + 1] == '\n')
            {
                continue;
            }

            column++;
            if (column > MaxLineLength)
            {
                throw new CalcError(
                    ErrorKind.Parse,
                    new SourceSpan(line, column, 1),
                    $"line length exceeds the maximum of {MaxLineLength} characters");
            }
        }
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
    //
    // <paramref name="lineStartsInBracket"/> marks physical lines that begin inside an
    // open '('/'[' (continuation lines of a multi-line bracket literal, spec §16 /
    // engineering design §3.2). Those lines are invisible to the offside rule — see
    // ComputeLineDepths.
    private IReadOnlyList<Token> ApplyIndentation(IReadOnlyList<Token> tokens, bool[] lineStartsInBracket)
    {
        var lineDepths = ComputeLineDepths(lineStartsInBracket); // depth per 1-based line, -1 for logical-blank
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
    // logical-blank (empty, whitespace-only, or comment-only) OR a bracket-continuation
    // line (begins inside an open '('/'[', per <paramref name="lineStartsInBracket"/>).
    // A leading run that mixes spaces and tabs raises a parse error, except on a
    // bracket-continuation line, where indentation is purely cosmetic (spec §16 /
    // engineering design §3.2) and the offside rule does not apply.
    private int[] ComputeLineDepths(bool[] lineStartsInBracket)
    {
        var lines = _source.Split('\n');
        var depths = new int[lines.Length + 2];  // 1-based; index 0 unused, pad for safety
        for (var n = 0; n < lines.Length; n++)
        {
            var lineNumber = n + 1;
            depths[lineNumber] = lineNumber < lineStartsInBracket.Length && lineStartsInBracket[lineNumber]
                ? -1 // bracket-continuation line: invisible to the offside rule
                : LeadingDepth(lines[n].TrimEnd('\r'), lineNumber);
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

    // Probe for a complex-number suffix starting at position i (immediately after the
    // real part has been scanned). Two forms are recognised:
    //
    //   1. Purely imaginary (NUMBERi): _source[i] == 'i' and the char after 'i' is
    //      not an identifier-continuation character (letter/digit/_). Examples:
    //        5i → Complex(0, 5)    3e2i → Complex(0, 300)
    //
    //   2. Full complex (NUMBER[+-]NUMBERi): _source[i] is '+' or '-' AND the next
    //      character immediately starts a digit (no whitespace allowed between the
    //      real part and the sign). We scan the imaginary number and require a
    //      trailing 'i' not followed by an identifier char. Examples:
    //        3+4i  → Complex(3,  4)   3-4i   → Complex(3, -4)
    //        1.5e2+3i → Complex(150, 3)    1+3e2i → Complex(1, 300)
    //      On any failure (no digit after sign, no trailing 'i', etc.), no characters
    //      are consumed and null is returned.
    //
    // When the probe succeeds, i and column are advanced past the consumed suffix.
    // When it fails, i and column are left unchanged.
    private Token? TryScanComplexSuffix(
        ref int i, ref int column, int line, int startColumn,
        string realLexeme, bool couldBeFloat)
    {
        var realParsed = decimal.TryParse(
            realLexeme, NumberStyles.Float, CultureInfo.InvariantCulture, out var realValue);
        var realOverflow = !realParsed;

        // Form 1: purely imaginary (NUMBERi) — e.g. 5i, 3e2i, 0i.
        // The 'i' must not be followed by an identifier-continuation char (letter/digit/_).
        if (i < _source.Length && _source[i] == 'i')
        {
            var afterI = i + 1;
            if (afterI >= _source.Length || !IsIdentifierContinuation(_source[afterI]))
            {
                var span = new SourceSpan(line, startColumn, realLexeme.Length + 1);
                column++;
                i++;
                var value = realOverflow
                    ? (object)(decimal.Zero, decimal.Zero, true)
                    : (decimal.Zero, realValue);
                return new Token(TokenKind.Complex, realLexeme + "i", span, value);
            }
        }

        // Form 2: full complex (NUMBER[+-]NUMBERi) — no whitespace before sign.
        if (i < _source.Length && (_source[i] == '+' || _source[i] == '-'))
        {
            var positive = _source[i] == '+';
            var savedI = i;
            var savedColumn = column;

            i++; column++; // consume the sign

            // The character immediately after the sign must start a digit run.
            if (i >= _source.Length || !char.IsAsciiDigit(_source[i]))
            {
                i = savedI; column = savedColumn; // backtrack
                return null;
            }

            // Scan the imaginary number: digits, optional fraction, optional exponent.
            var imagStart = i;
            while (i < _source.Length && char.IsAsciiDigit(_source[i]))
            {
                i++; column++;
            }

            var imagHasFraction = i < _source.Length && _source[i] == '.'
                && i + 1 < _source.Length && char.IsAsciiDigit(_source[i + 1]);
            if (imagHasFraction)
            {
                i++; column++; // consume '.'
                while (i < _source.Length && char.IsAsciiDigit(_source[i]))
                {
                    i++; column++;
                }
            }

            if (i < _source.Length && (_source[i] == 'e' || _source[i] == 'E'))
            {
                var imagSpan = new SourceSpan(line, startColumn, i - imagStart + 1);
                try
                {
                    ScanExponent(ref i, ref column, line, startColumn, imagSpan);
                }
                catch (CalcError)
                {
                    i = savedI; column = savedColumn; // backtrack the whole complex attempt
                    return null;
                }
            }

            var imagLexeme = _source[imagStart..i];

            // Require trailing 'i' not followed by an identifier char.
            if (i >= _source.Length || _source[i] != 'i')
            {
                i = savedI; column = savedColumn; // backtrack
                return null;
            }

            var afterI = i + 1;
            if (afterI < _source.Length && IsIdentifierContinuation(_source[afterI]))
            {
                i = savedI; column = savedColumn; // backtrack — e.g. "3+4in" should not match
                return null;
            }

            // Consume the 'i'.
            i++; column++;

            var imagParsed = decimal.TryParse(
                imagLexeme, NumberStyles.Float, CultureInfo.InvariantCulture, out var imagAbs);
            var imagOverflow = !imagParsed;

            var fullLexeme = realLexeme + (positive ? "+" : "-") + imagLexeme + "i";
            var fullSpan = new SourceSpan(line, startColumn, fullLexeme.Length);
            var value = realOverflow || imagOverflow
                ? (object)(realValue, positive ? imagAbs : -imagAbs, true)
                : (realValue, positive ? imagAbs : -imagAbs);
            return new Token(TokenKind.Complex, fullLexeme, fullSpan, value);
        }

        return null;
    }

    // The micro sign U+00B5 is a legal unit-identifier character per spec §UNIT_IDENT:
    // UNIT_IDENT ← [a-zA-Z_µ] [a-zA-Z0-9_µ]*. Greek mu U+03BC is intentionally not
    // accepted — single canonical micro spelling matches the spec grammar.
    private const char MicroSign = 'µ';  // U+00B5

    // Returns true when ch can start an identifier (ASCII letter, underscore, or µ).
    private static bool IsIdentifierStart(char ch) =>
        char.IsAsciiLetter(ch) || ch == '_' || ch == MicroSign;

    // Returns true when ch can continue an identifier (letter, digit, underscore, or µ).
    private static bool IsIdentifierPart(char ch) =>
        char.IsAsciiLetterOrDigit(ch) || ch == '_' || ch == MicroSign;

    // Returns true when ch can appear in the interior of an identifier (letter,
    // digit, or underscore). Used to verify the 'i' suffix terminates cleanly
    // so that '3in' is not misread as a complex literal followed by 'n'.
    // NOTE: intentionally ASCII-only — µ after '3i' is not a complex suffix concern.
    private static bool IsIdentifierContinuation(char ch) =>
        char.IsAsciiLetterOrDigit(ch) || ch == '_';

    // Scan a 0x.. / 0b.. radix-prefixed integer starting at the '0'. Advances
    // i/column past the whole literal. Throws ErrorKind.Parse for a missing or
    // illegal digit after the prefix.
    private Token ScanRadixInteger(ref int i, ref int column, int line, int start, int startColumn)
    {
        var isHex = _source[i + 1] == 'x';
        var radix = isHex ? 16 : 2;

        // Consume the '0' and the 'x'/'b' prefix.
        i += 2;
        column += 2;

        // Collect the run of valid radix digits (and any contiguous alphanumeric
        // chars so that "0xG1" is reported as a single malformed literal rather
        // than silently lexing "0x" then "G1").
        var digitStart = i;
        while (i < _source.Length && (char.IsAsciiLetterOrDigit(_source[i]) || _source[i] == '_'))
        {
            i++;
            column++;
        }

        var digitSpan = _source.AsSpan(digitStart, i - digitStart);
        var literalSpan = new SourceSpan(line, startColumn, i - start);

        if (digitSpan.IsEmpty)
        {
            var prefix = isHex ? "0x" : "0b";
            throw new CalcError(ErrorKind.Parse, literalSpan,
                $"expected digit after '{prefix}' prefix");
        }

        var value = ParseRadixDigits(digitSpan, radix, literalSpan);
        return new Token(TokenKind.Integer, _source[start..i], literalSpan, value);
    }

    // Scan an exponent suffix (e/E [sign] digits) starting at the 'e'/'E'. Advances
    // i/column. Throws ErrorKind.Parse at the literal start span when no digit
    // follows e/E (with optional sign).
    private void ScanExponent(ref int i, ref int column, int line, int startColumn, SourceSpan literalSpan)
    {
        i++; column++;      // consume 'e'/'E'
        if (i < _source.Length && (_source[i] == '+' || _source[i] == '-'))
        {
            i++; column++;  // consume optional sign
        }

        if (i >= _source.Length || !char.IsAsciiDigit(_source[i]))
        {
            throw new CalcError(ErrorKind.Parse, literalSpan,
                "expected digits after exponent marker in numeric literal");
        }

        while (i < _source.Length && char.IsAsciiDigit(_source[i]))
        {
            i++; column++;
        }
    }

    // Build an Integer or Float token from a decimal/scientific lexeme. When
    // couldBeFloat is false the lexeme is a plain digit run (delegates to the
    // existing ParseInteger path). When true, parse the value and emit:
    //   whole number within long range    → TokenKind.Integer, boxed long
    //   within decimal range (not whole)  → TokenKind.Float,   boxed decimal
    //   beyond decimal range (e.g. 1e308) → TokenKind.Float,   OverflowSentinel
    //
    // A syntactically malformed float (e.g. "1e" — missing exponent digits) is
    // rejected BEFORE reaching this method by ScanExponent, which throws
    // ErrorKind.Parse. So a decimal.TryParse failure here is always a magnitude
    // overflow (the lexeme is valid but too large), not a syntax error.
    private static Token MakeNumberToken(string lexeme, SourceSpan span, bool couldBeFloat)
    {
        if (!couldBeFloat)
        {
            return new Token(TokenKind.Integer, lexeme, span, ParseInteger(lexeme, span));
        }

        if (!decimal.TryParse(lexeme, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            // Well-formed but beyond decimal's ≈7.9e28 range (e.g. 1e308). Emit a
            // sentinel Float token so the evaluator raises ErrorKind.Overflow (exit 3)
            // rather than a parse error (exit 2). The OverflowSentinel value signals the
            // parser to produce a NumberLiteral { IsOverflow: true }.
            return new Token(TokenKind.Float, lexeme, span, OverflowSentinel);
        }

        var isWhole = value == decimal.Truncate(value);
        if (isWhole && value >= long.MinValue && value <= long.MaxValue)
        {
            return new Token(TokenKind.Integer, lexeme, span, (long)value);
        }

        return new Token(TokenKind.Float, lexeme, span, value);
    }

    // Parse the digit portion of a 0x/0b literal to a boxed long (or decimal if
    // the value overflows long but fits decimal). Throws ErrorKind.Parse if any
    // digit is invalid for the given radix or the value exceeds decimal range.
    private static object ParseRadixDigits(ReadOnlySpan<char> digits, int radix, SourceSpan span)
    {
        // Validate every digit first so the error message is maximally clear.
        foreach (var ch in digits)
        {
            var valid = radix == 16
                ? char.IsAsciiHexDigit(ch)
                : ch == '0' || ch == '1';
            if (!valid)
            {
                var kind = radix == 16 ? "hexadecimal" : "binary";
                throw new CalcError(ErrorKind.Parse, span,
                    $"'{ch}' is not a valid {kind} digit");
            }
        }

        // Try to fit in long first (fast path, covers the typical case).
        try
        {
            long result = 0;
            foreach (var ch in digits)
            {
                var digit = ch >= '0' && ch <= '9' ? ch - '0'
                    : ch >= 'a' && ch <= 'f' ? ch - 'a' + 10
                    : ch - 'A' + 10;
                checked { result = result * radix + digit; }
            }

            return result;
        }
        catch (OverflowException)
        {
            // Falls through to decimal path below.
        }

        // Overflow of long: try decimal (mirrors ParseInteger's overflow path).
        try
        {
            decimal result = 0;
            foreach (var ch in digits)
            {
                var digit = ch >= '0' && ch <= '9' ? ch - '0'
                    : ch >= 'a' && ch <= 'f' ? ch - 'a' + 10
                    : ch - 'A' + 10;
                checked { result = result * radix + digit; }
            }

            return result;
        }
        catch (OverflowException)
        {
            throw new CalcError(ErrorKind.Parse, span, "integer literal is too large");
        }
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
        "for" => TokenKind.For,
        "in" => TokenKind.In,
        "NaN" => TokenKind.NaN,
        _ => TokenKind.Identifier,
    };

    // Match two-character relational/equality/logical operators. Two-char matches are
    // checked before single-char so '!=' takes priority over bare '!' and '==' over '='.
    // A bare '&' or '|' (not doubled) falls through to SingleCharKind → "unexpected character".
    // '=>' is matched before '=' (assignment) so a bare '=' is not mis-consumed as part of '=>'.
    private static TokenKind? TwoCharKind(char c, char next) => (c, next) switch
    {
        ('=', '=') => TokenKind.EqualEqual,
        ('=', '>') => TokenKind.FatArrow,    // unit conversion (spec §6); probed before bare '='
        ('-', '>') => TokenKind.Arrow,        // lambda arrow (spec §8a); probed before bare '-'
        ('!', '=') => TokenKind.BangEqual,   // keep '!=' ahead of bare '!' in SingleCharKind
        ('<', '=') => TokenKind.LessEqual,
        ('>', '=') => TokenKind.GreaterEqual,
        ('&', '&') => TokenKind.AmpAmp,
        ('|', '|') => TokenKind.PipePipe,
        ('|', '>') => TokenKind.PipeForward, // forward pipeline operator (Phase 9)
        ('+', '-') => TokenKind.PlusMinus,   // Gaussian uncertainty operator (Phase 11)
        ('.', '.') => TokenKind.DotDot,      // range operator (spec §7); a lone '.' is not a token
        ('.', '*') => TokenKind.DotStar,     // elementwise multiply (spec §5)
        ('.', '/') => TokenKind.DotSlash,    // elementwise divide (spec §5)
        ('.', '^') => TokenKind.DotCaret,    // elementwise power (spec §5)
        ('.', '+') => TokenKind.DotPlus,     // elementwise add (spec §5)
        ('.', '-') => TokenKind.DotMinus,    // elementwise subtract (spec §5)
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
        '[' => TokenKind.LBracket,
        ']' => TokenKind.RBracket,
        '{' => TokenKind.LBrace,
        '}' => TokenKind.RBrace,
        ':' => TokenKind.Colon,
        '.' => TokenKind.Dot,
        ',' => TokenKind.Comma,
        ';' => TokenKind.Semicolon,
        '=' => TokenKind.Equals,
        '<' => TokenKind.Less,
        '>' => TokenKind.Greater,
        '!' => TokenKind.Bang,   // prefix logical-not (P1-008); '!=' is handled in TwoCharKind
        '\u00B1' => TokenKind.PlusMinus, // Unicode ± Gaussian uncertainty operator (Phase 11)
        _ => null,
    };
}
