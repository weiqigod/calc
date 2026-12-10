using Calc.Core.Errors;
using Calc.Core.Lexing;

namespace Calc.Core.Parsing;

/// <summary>
/// Classifies whether a REPL input buffer is a complete program or needs more
/// input by inspecting its token stream (spec §8.3). Pure: string in, verdict
/// out — no I/O, so it is safe inside the <c>Calc.Core</c> boundary and
/// unit-testable in isolation. An explicit trailing backslash is handled by the
/// caller (stripped before classification); this type never sees one.
/// </summary>
public static class InputCompleteness
{
    /// <summary>
    /// Returns the continuation verdict for <paramref name="buffer"/>.
    /// </summary>
    /// <param name="buffer">The accumulated REPL input so far.</param>
    /// <returns>
    /// <see cref="Completeness.Complete"/> when the buffer forms a whole program;
    /// otherwise the reason it is incomplete.
    /// </returns>
    public static Completeness Classify(string buffer)
    {
        if (buffer.Length == 0)
        {
            return Completeness.Complete;
        }

        IReadOnlyList<Token> tokens;
        try
        {
            tokens = new Lexer(buffer).Tokenize();
        }
        catch (CalcError)
        {
            // A lexer error on a partial buffer (e.g. an unterminated construct) is not
            // a continuation trigger — let the evaluator surface the real error on submit.
            return Completeness.Complete;
        }

        // 1. Unbalanced parentheses or brackets → continue (the open bracket is still
        //    pending; P1-029 extends this to '['/']' alongside the original '('/')' so
        //    an unclosed multi-line vector/matrix/comprehension literal also continues).
        //    Only trigger when depth goes *positive* — a negative depth (extra close
        //    paren, e.g. "2 ) 3") is a genuine parse error, not recoverable.
        var depth = 0;
        foreach (var t in tokens)
        {
            if (t.Kind is TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace) depth++;
            else if (t.Kind is TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace) depth--;
        }

        if (depth > 0) return Completeness.ContinueExpression;

        // 2. Indented body in progress: a function-body `let f x =` header exists in
        //    the buffer AND the last non-blank source line has leading indentation
        //    (depth > 0). The lexer always emits a matching DEDENT at EOF (even without
        //    a trailing newline), so counting INDENT/DEDENT tokens is not useful.
        //    Instead: check the source text directly. If the last non-blank line is
        //    indented, a body block is still open.
        if (HasOpenBody(buffer, tokens)) return Completeness.ContinueBody;

        // 3. Last significant token (ignoring trailing Newline/Dedent/Eof) drives the
        //    remaining triggers: trailing operator, trailing `=` on a let header,
        //    dangling `if`/`then`.
        var last = LastSignificantKind(tokens);
        if (last is { } k)
        {
            // 3a. Trailing binary operator (infix binary needs right operand).
            if (IsTrailingOperator(k)) return Completeness.ContinueExpression;

            // 3b. Trailing `=` — only possible as a let header (let NAME PARAMS =),
            //     since the lexer only produces Equals in that syntactic position.
            if (k == TokenKind.Equals) return Completeness.ContinueExpression;
        }

        // 4. `if` without `else` / trailing `then` or `else` keyword: when brackets are
        //    balanced and we are not in a body, an If/Else imbalance means the
        //    conditional is dangling. Also handle a trailing `then` or `else` keyword
        //    (both require a following expression that hasn't been provided yet).
        if (last is { } lastKind
            && lastKind is TokenKind.Then or TokenKind.Else)
        {
            // `then` or `else` at the tail: the branch expression is missing.
            return Completeness.ContinueExpression;
        }

        var ifCount = 0;
        var elseCount = 0;
        foreach (var t in tokens)
        {
            if (t.Kind == TokenKind.If) ifCount++;
            else if (t.Kind == TokenKind.Else) elseCount++;
        }

        if (ifCount > elseCount) return Completeness.ContinueExpression;

        return Completeness.Complete;
    }

    // Returns the kind of the last significant token, ignoring trailing Newline,
    // Dedent, and Eof tokens (which are structural noise in a partial buffer).
    // Returns null when the stream has no significant token.
    private static TokenKind? LastSignificantKind(IReadOnlyList<Token> tokens)
    {
        for (var i = tokens.Count - 1; i >= 0; i--)
        {
            var kind = tokens[i].Kind;
            if (kind is TokenKind.Eof or TokenKind.Newline or TokenKind.Dedent)
            {
                continue;
            }

            return kind;
        }

        return null;
    }

    // Returns true when the buffer has a function-body `let NAME … =` header AND the
    // last non-blank source line is indented (depth > 0). This signals that an
    // indented body block is still being collected. The condition fails (returns false)
    // when:
    //   - There is no `let` header with parameters (a value `let x = expr` is not a
    //     function, and its trailing `=` is followed by the expression on the same line).
    //   - The last non-blank line is at depth 0 (the body has returned to the outer
    //     level, which means the DEDENT was already triggered by the lexer).
    //   - The buffer ends with a blank line (also depth 0, triggering a DEDENT).
    // The token stream is used to verify there is at least one INDENT (meaning the
    // buffer actually entered a block at some point), and the source lines are
    // inspected to see whether the last non-blank line is still inside that block.
    private static bool HasOpenBody(string buffer, IReadOnlyList<Token> tokens)
    {
        // Quick exit: if no INDENT token was emitted, no block was ever opened.
        var hasIndent = false;
        foreach (var t in tokens)
        {
            if (t.Kind == TokenKind.Indent) { hasIndent = true; break; }
        }

        if (!hasIndent) return false;

        // A body is "open" only when the buffer does NOT end with a newline (or a blank
        // line following the body). When the buffer ends with '\n', the blank segment
        // after it is a logical-blank line that triggers DEDENT — the block is already
        // closed. When there is no trailing newline, the body's last line is still
        // unfinished (the REPL hasn't seen the blank/non-indented line that closes it).
        if (buffer[^1] == '\n') return false;

        // The buffer doesn't end with '\n': check the last non-blank line.
        var lines = buffer.Split('\n');
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;

            // Measure leading whitespace depth.
            var d = 0;
            foreach (var ch in line)
            {
                if (ch == ' ' || ch == '\t') d++;
                else break;
            }

            // The line is significant and has content.
            return d > 0; // indented → body still open; at depth 0 → body closed
        }

        return false;
    }

    // Returns true when the given token kind is a binary (infix) operator that
    // requires a right-hand operand — i.e. trailing it would make the expression
    // incomplete. Bang (prefix not) is NOT included; a trailing `!` is technically
    // a prefix operator for the next operand, but in practice a trailing `!` is
    // unusual enough that submitting and letting the parser error is acceptable.
    private static bool IsTrailingOperator(TokenKind k) => k switch
    {
        TokenKind.Plus => true,
        TokenKind.Minus => true,
        TokenKind.Star => true,
        TokenKind.Slash => true,
        TokenKind.Caret => true,
        TokenKind.Percent => true,
        TokenKind.Less => true,
        TokenKind.LessEqual => true,
        TokenKind.Greater => true,
        TokenKind.GreaterEqual => true,
        TokenKind.EqualEqual => true,
        TokenKind.BangEqual => true,
        TokenKind.AmpAmp => true,
        TokenKind.PipePipe => true,
        TokenKind.PipeForward => true,
        TokenKind.Dot => true,
        TokenKind.DotDot => true,  // range operator; trailing '..' signals more input needed
        TokenKind.PlusMinus => true,
        _ => false,
    };
}
