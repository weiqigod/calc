using Calc.Core.Errors;
using Calc.Core.Lexing;

namespace Calc.Core.Tests;

public class LexerTests
{
    [Fact]
    public void Tokenize_IdentifierAt255Characters_IsAccepted()
    {
        var name = new string('x', 255);
        var tokens = new Lexer($"let {name} = 5").Tokenize();

        Assert.Contains(tokens, token => token.Lexeme == name);
    }

    [Fact]
    public void Tokenize_IdentifierOver255Characters_RaisesSystemLimitError()
    {
        var name = new string('x', 256);

        var error = Assert.Throws<CalcError>(() => new Lexer($"let {name} = 5").Tokenize());

        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Contains("identifier length exceeds the maximum of 255", error.Message);
    }

    [Fact]
    public void Tokenize_LineAt10000Characters_IsAccepted() =>
        Assert.NotEmpty(new Lexer(new string(' ', 10_000)).Tokenize());

    [Fact]
    public void Tokenize_LineOver10000Characters_RaisesSystemLimitError()
    {
        var error = Assert.Throws<CalcError>(
            () => new Lexer(new string(' ', 10_001)).Tokenize());

        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Equal(10_001, error.Span.Column);
        Assert.Contains("line length exceeds the maximum of 10000", error.Message);
    }

    [Fact]
    public void Tokenize_SingleInteger_ProducesIntegerThenEof()
    {
        var tokens = new Lexer("42").Tokenize();

        Assert.Equal(2, tokens.Count);
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal("42", tokens[0].Lexeme);
        Assert.Equal(1, tokens[0].Span.Column);
        Assert.Equal(2, tokens[0].Span.Length);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    [Theory]
    [InlineData("+", TokenKind.Plus)]
    [InlineData("-", TokenKind.Minus)]
    [InlineData("*", TokenKind.Star)]
    [InlineData("/", TokenKind.Slash)]
    [InlineData("^", TokenKind.Caret)]
    [InlineData("%", TokenKind.Percent)]
    [InlineData("(", TokenKind.LParen)]
    [InlineData(")", TokenKind.RParen)]
    public void Tokenize_Operator_ProducesExpectedKind(string src, TokenKind kind)
    {
        var tokens = new Lexer(src).Tokenize();

        Assert.Equal(kind, tokens[0].Kind);
        Assert.Equal(src, tokens[0].Lexeme);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    [Fact]
    public void Tokenize_Expression_SkipsWhitespaceAndTracksColumns()
    {
        var tokens = new Lexer("2 + 3").Tokenize();

        Assert.Equal(4, tokens.Count); // 2, +, 3, Eof
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(1, tokens[0].Span.Column);
        Assert.Equal(TokenKind.Plus, tokens[1].Kind);
        Assert.Equal(3, tokens[1].Span.Column);
        Assert.Equal(TokenKind.Integer, tokens[2].Kind);
        Assert.Equal(5, tokens[2].Span.Column);
    }

    [Fact]
    public void Tokenize_PreParsesIntegerValue()
    {
        var tokens = new Lexer("42").Tokenize();

        var value = Assert.IsType<long>(tokens[0].Value);
        Assert.Equal(42L, value);
    }

    [Fact]
    public void Tokenize_UnexpectedChar_ThrowsCalcErrorParse()
    {
        var error = Assert.Throws<CalcError>(() => new Lexer("2 @ 3").Tokenize());

        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Equal(3, error.Span.Column); // the '@'
    }

    [Fact]
    public void Tokenize_OversizedLiteral_CarriesDecimalValue()
    {
        // Exceeds long.MaxValue (9.2e18) but fits decimal: carried as a decimal,
        // consistent with the evaluator promoting long-overflow to a scalar.
        var tokens = new Lexer("99999999999999999999999999").Tokenize();

        var value = Assert.IsType<decimal>(tokens[0].Value);
        Assert.Equal(99999999999999999999999999m, value);
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
    }

    [Fact]
    public void Tokenize_LiteralExceedingDecimal_ThrowsCalcErrorParse()
    {
        // 30 nines exceeds decimal.MaxValue (29 digits): a clean parse error, not
        // an escaping OverflowException.
        var error = Assert.Throws<CalcError>(
            () => new Lexer("999999999999999999999999999999").Tokenize());

        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Equal(1, error.Span.Column);
    }

    // P1-016: out-of-decimal-range FLOAT literals (with e-notation) emit an overflow
    // sentinel Float token instead of a parse error, so the evaluator can raise
    // ErrorKind.Overflow (exit 3) rather than ErrorKind.Parse (exit 2).
    [Fact]
    public void Tokenize_OutOfRangeFloatLiteral_ProducesFloatTokenNotParseError()
    {
        // 1e308 is well-formed but beyond decimal's ≈7.9e28 range.
        // The lexer must emit a Float token (not throw) so the evaluator handles it.
        var tokens = new Lexer("1e308").Tokenize();

        Assert.Equal(TokenKind.Float, tokens[0].Kind);
        // The Value must carry the ScalarOverflow sentinel — not a decimal zero —
        // so the parser can set NumberLiteral.IsOverflow: true and the evaluator
        // raises ErrorKind.Overflow (exit 3) rather than returning 0.
        Assert.IsType<ScalarOverflow>(tokens[0].Value);
    }

    [Fact]
    public void Tokenize_Semicolon_ProducesSemicolonToken()
    {
        var tokens = new Lexer("2;3").Tokenize();
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(TokenKind.Semicolon, tokens[1].Kind);
        Assert.Equal(TokenKind.Integer, tokens[2].Kind);
        Assert.Equal(TokenKind.Eof, tokens[3].Kind);
    }

    [Fact]
    public void Tokenize_Newline_ProducesNewlineTokenAndAdvancesLine()
    {
        var tokens = new Lexer("2\n3").Tokenize();
        Assert.Equal(TokenKind.Newline, tokens[1].Kind);
        Assert.Equal(1, tokens[1].Span.Line);   // newline belongs to line 1
        Assert.Equal(2, tokens[2].Span.Line);   // the '3' is on line 2
        Assert.Equal(1, tokens[2].Span.Column);
    }

    [Fact]
    public void Tokenize_CrLf_ProducesSingleNewline()
    {
        var tokens = new Lexer("2\r\n3").Tokenize();
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(TokenKind.Newline, tokens[1].Kind);
        Assert.Equal(TokenKind.Integer, tokens[2].Kind);
        Assert.Equal(TokenKind.Eof, tokens[3].Kind);
    }

    [Fact]
    public void Tokenize_TrailingComment_IsStripped()
    {
        var tokens = new Lexer("5 # this is a comment").Tokenize();
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind); // comment produced no tokens
    }

    [Fact]
    public void Tokenize_CommentEndsAtNewline_KeepsFollowingExpression()
    {
        var tokens = new Lexer("5 # c\n6").Tokenize();
        Assert.Equal(TokenKind.Integer, tokens[0].Kind); // 5
        Assert.Equal(TokenKind.Newline, tokens[1].Kind); // newline survives the comment
        Assert.Equal(TokenKind.Integer, tokens[2].Kind); // 6
    }

    [Fact]
    public void Tokenize_CommentOnly_ProducesOnlyEof()
    {
        var tokens = new Lexer("# just a comment").Tokenize();
        Assert.Single(tokens);
        Assert.Equal(TokenKind.Eof, tokens[0].Kind);
    }

    [Fact]
    public void Tokenize_Identifier_ProducesIdentifierToken()
    {
        var tokens = new Lexer("x").Tokenize();
        Assert.Equal(TokenKind.Identifier, tokens[0].Kind);
        Assert.Equal("x", tokens[0].Lexeme);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    [Theory]
    [InlineData("foo")]
    [InlineData("my_var")]
    [InlineData("_x")]
    [InlineData("x1")]
    [InlineData("temp_c")]
    public void Tokenize_IdentifierForms_AreSingleIdentifierToken(string src)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(TokenKind.Identifier, tokens[0].Kind);
        Assert.Equal(src, tokens[0].Lexeme);
    }

    [Fact]
    public void Tokenize_Let_ProducesLetKeyword()
    {
        var tokens = new Lexer("let").Tokenize();
        Assert.Equal(TokenKind.Let, tokens[0].Kind);
    }

    [Fact]
    public void Tokenize_LetBinding_ProducesLetIdentEqExpr()
    {
        var tokens = new Lexer("let x = 5").Tokenize();
        Assert.Equal(TokenKind.Let, tokens[0].Kind);
        Assert.Equal(TokenKind.Identifier, tokens[1].Kind);
        Assert.Equal(TokenKind.Equals, tokens[2].Kind);
        Assert.Equal(TokenKind.Integer, tokens[3].Kind);
    }

    [Fact]
    public void Tokenize_Equals_ProducesEqualsToken()
    {
        var tokens = new Lexer("=").Tokenize();
        Assert.Equal(TokenKind.Equals, tokens[0].Kind);
        Assert.Equal("=", tokens[0].Lexeme);
    }

    [Fact]
    public void Tokenize_IdentifierAdjacentToDigitRun_LexesIdentifierThenStops()
    {
        // "x2" is one identifier; "2x" is integer '2' then identifier 'x'.
        var two = new Lexer("2x").Tokenize();
        Assert.Equal(TokenKind.Integer, two[0].Kind);
        Assert.Equal(TokenKind.Identifier, two[1].Kind);
    }

    // P1-006: boolean literals and if/then/else keywords; P3-009: for/in comprehension keywords
    [Theory]
    [InlineData("true", TokenKind.True)]
    [InlineData("false", TokenKind.False)]
    [InlineData("if", TokenKind.If)]
    [InlineData("then", TokenKind.Then)]
    [InlineData("else", TokenKind.Else)]
    [InlineData("for", TokenKind.For)]
    [InlineData("in", TokenKind.In)]
    public void Tokenize_Keyword_ProducesExpectedKind(string src, TokenKind kind)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(kind, tokens[0].Kind);
        Assert.Equal(src, tokens[0].Lexeme);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    [Theory]
    [InlineData("iffy")]     // keyword is a prefix of the identifier
    [InlineData("trueish")]
    [InlineData("then_")]
    [InlineData("forward")]  // P3-009: 'for' is a prefix of 'forward'
    [InlineData("index")]    // P3-009: 'in' is a prefix of 'index'
    [InlineData("inner")]    // P3-009: 'in' is a prefix of 'inner'
    public void Tokenize_KeywordPrefixIdentifier_IsIdentifier(string src)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(TokenKind.Identifier, tokens[0].Kind);
    }

    // P1-007: comparison and equality operators
    [Theory]
    [InlineData("==", TokenKind.EqualEqual)]
    [InlineData("!=", TokenKind.BangEqual)]
    [InlineData("<", TokenKind.Less)]
    [InlineData("<=", TokenKind.LessEqual)]
    [InlineData(">", TokenKind.Greater)]
    [InlineData(">=", TokenKind.GreaterEqual)]
    public void Tokenize_RelationalOperator_ProducesExpectedKind(string src, TokenKind kind)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(kind, tokens[0].Kind);
        Assert.Equal(src, tokens[0].Lexeme);
        Assert.Equal(2, tokens.Count); // operator + Eof
    }

    [Fact]
    public void Tokenize_SingleEquals_StillProducesEqualsForLet()
    {
        // Regression: '==' must not swallow the single '=' used by `let x = 5`.
        var tokens = new Lexer("x = 5").Tokenize();
        Assert.Equal(TokenKind.Equals, tokens[1].Kind);
    }

    [Fact]
    public void Tokenize_EqualEquals_HasLengthTwoAndCorrectColumn()
    {
        var tokens = new Lexer("2 == 2").Tokenize();
        Assert.Equal(TokenKind.EqualEqual, tokens[1].Kind);
        Assert.Equal(3, tokens[1].Span.Column);
        Assert.Equal(2, tokens[1].Span.Length);
    }

    // P1-008: logical operators && || !

    [Theory]
    [InlineData("&&", TokenKind.AmpAmp)]
    [InlineData("||", TokenKind.PipePipe)]
    [InlineData("!", TokenKind.Bang)]
    public void Tokenize_LogicalOperator_ProducesExpectedKind(string src, TokenKind kind)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(kind, tokens[0].Kind);
        Assert.Equal(src, tokens[0].Lexeme);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    [Fact]
    public void Tokenize_BangEquals_StillProducesBangEqual_NotBang()
    {
        // Regression: '!=' must not be split into Bang + Equals now that '!' lexes.
        var tokens = new Lexer("2 != 3").Tokenize();
        Assert.Equal(TokenKind.BangEqual, tokens[1].Kind);
    }

    [Fact]
    public void Tokenize_AmpAmp_HasLengthTwoAndCorrectColumn()
    {
        var tokens = new Lexer("true && false").Tokenize();
        Assert.Equal(TokenKind.AmpAmp, tokens[1].Kind);
        Assert.Equal(6, tokens[1].Span.Column);
        Assert.Equal(2, tokens[1].Span.Length);
    }

    [Theory]
    [InlineData("&")]   // single ampersand has no meaning in this slice
    [InlineData("|")]
    public void Tokenize_SingleAmpOrPipe_IsUnexpectedCharacter(string src)
    {
        var error = Assert.Throws<CalcError>(() => new Lexer(src).Tokenize());
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    // P1-019: INDENT/DEDENT lexer tokens

    // Helper to project token kinds for concise assertions.
    private static TokenKind[] Kinds(string src) =>
        new Lexer(src).Tokenize().Select(t => t.Kind).ToArray();

    [Fact]
    public void Tokenize_IndentedBodyLine_EmitsIndentThenDedent()
    {
        // "let f x =\n    y\nf 5" → header NEWLINE INDENT y NEWLINE DEDENT f 5 EOF
        var kinds = Kinds("let f x =\n    y\nf 5");
        Assert.Contains(TokenKind.Indent, kinds);
        Assert.Contains(TokenKind.Dedent, kinds);
        // INDENT precedes the body identifier; DEDENT precedes the return to col 1.
        var indentAt = Array.IndexOf(kinds, TokenKind.Indent);
        var dedentAt = Array.IndexOf(kinds, TokenKind.Dedent);
        Assert.True(indentAt < dedentAt);
    }

    [Fact]
    public void Tokenize_TwoIndentedBodyLines_EmitsSingleIndentDedentPair()
    {
        // Two lines at the SAME deeper level → exactly one INDENT and one DEDENT.
        var kinds = Kinds("let f x =\n    let y = x*2\n    y + 1\nf 5");
        Assert.Equal(1, kinds.Count(k => k == TokenKind.Indent));
        Assert.Equal(1, kinds.Count(k => k == TokenKind.Dedent));
    }

    [Fact]
    public void Tokenize_NestedIndentation_BalancesIndentDedent()
    {
        // behavior 2: a block within a block → balanced, nested INDENT/DEDENT.
        var kinds = Kinds("let f x =\n    let g y =\n        y + 1\n    g x\nf 5");
        Assert.Equal(2, kinds.Count(k => k == TokenKind.Indent));
        Assert.Equal(2, kinds.Count(k => k == TokenKind.Dedent));
    }

    [Fact]
    public void Tokenize_BlankLineInsideBlock_DoesNotEmitDedent()
    {
        // behavior 3: a blank line does not close the block.
        var kinds = Kinds("let f x =\n    let y = x*2\n\n    y + 1\nf 5");
        Assert.Equal(1, kinds.Count(k => k == TokenKind.Dedent)); // only the real block close
    }

    [Fact]
    public void Tokenize_CommentOnlyLineAtDeeperIndent_DoesNotAlterStack()
    {
        // behavior 4: a comment-only deeper line is logical-blank.
        var kinds = Kinds("let f x =\n    # note\n    y\nf 5");
        Assert.Equal(1, kinds.Count(k => k == TokenKind.Indent));
        Assert.Equal(1, kinds.Count(k => k == TokenKind.Dedent));
    }

    [Fact]
    public void Tokenize_MixedTabsAndSpaces_ThrowsCalcErrorParse()
    {
        // behavior 5: leading run mixes a tab and a space → Error[parse].
        var error = Assert.Throws<CalcError>(() => new Lexer("let f x =\n \ty\nf 5").Tokenize());
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void Tokenize_EofWithOpenBlock_FlushesAllDedents()
    {
        // behavior 6: EOF while indentation is open → DEDENT(s) before Eof.
        var tokens = new Lexer("let f x =\n    y").Tokenize();
        Assert.Equal(TokenKind.Dedent, tokens[^2].Kind); // DEDENT immediately before Eof
        Assert.Equal(TokenKind.Eof, tokens[^1].Kind);
    }

    [Fact]
    public void Tokenize_NestedEof_FlushesDedentsForAllOpenLevels()
    {
        var tokens = new Lexer("let f x =\n    let g y =\n        y").Tokenize();
        Assert.Equal(2, tokens.Count(t => t.Kind == TokenKind.Dedent));
        Assert.Equal(TokenKind.Eof, tokens[^1].Kind);
    }

    [Theory]
    [InlineData("2 + 2")]
    [InlineData("2+2\n3+3")]                        // newline-separated, no indentation
    [InlineData("let f x = let y = x*2; y+1; f 5")] // semicolon one-liner
    [InlineData("# just a comment")]
    public void Tokenize_NoDeeperIndentation_EmitsNoIndentOrDedent(string src)
    {
        var kinds = Kinds(src);
        Assert.DoesNotContain(TokenKind.Indent, kinds);
        Assert.DoesNotContain(TokenKind.Dedent, kinds);
    }

    [Fact]
    public void Tokenize_MismatchedDedentLevel_ThrowsCalcErrorParse()
    {
        // Finding 3: dedenting to a level that was never pushed (e.g. 2 spaces when
        // the only pushed depth was 4) must raise ErrorKind.Parse with a precise
        // "inconsistent indentation" message rather than suppressing the error and
        // producing a spurious INDENT token.
        var error = Assert.Throws<CalcError>(
            () => new Lexer("let f x =\n    y\n  z\nf 5").Tokenize());
        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Contains("inconsistent indentation", error.Message);
    }

    // P1-013: scientific notation literals

    [Theory]
    [InlineData("1.5e2", 150L)]   // value 150 → whole → Integer token
    [InlineData("2e3", 2000L)]    // value 2000 → whole → Integer token
    public void Tokenize_WholeValuedScientific_ProducesIntegerToken(string src, long expected)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(src, tokens[0].Lexeme);
        Assert.Equal(expected, Assert.IsType<long>(tokens[0].Value));
    }

    [Theory]
    [InlineData("1.23e-4", "0.000123")]    // 0.000123 → Float token
    [InlineData("1.5e-1", "0.15")]         // 0.15     → Float token
    public void Tokenize_FractionalScientific_ProducesFloatToken(string src, string expectedText)
    {
        var expected = decimal.Parse(expectedText, System.Globalization.CultureInfo.InvariantCulture);
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(TokenKind.Float, tokens[0].Kind);
        Assert.Equal(expected, Assert.IsType<decimal>(tokens[0].Value));
    }

    [Fact]
    public void Tokenize_DecimalPointLiteral_ProducesFloatToken()
    {
        // Migration: 3.7 now lexes as Float (was Integer w/ boxed decimal).
        var tokens = new Lexer("3.7").Tokenize();
        Assert.Equal(TokenKind.Float, tokens[0].Kind);
        Assert.Equal(3.7m, Assert.IsType<decimal>(tokens[0].Value));
    }

    [Theory]
    [InlineData("1e")]         // no exponent digits
    [InlineData("1e+")]        // sign but no digits
    [InlineData("2.5e")]
    public void Tokenize_ScientificMissingExponentDigits_ThrowsParse(string src)
    {
        var error = Assert.Throws<CalcError>(() => new Lexer(src).Tokenize());
        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Equal(1, error.Span.Column);
    }

    // P1-013: hex literals

    [Theory]
    [InlineData("0xFF", 255L)]
    [InlineData("0xff", 255L)]   // case-insensitive digits
    [InlineData("0x0", 0L)]
    [InlineData("0x10", 16L)]
    public void Tokenize_HexLiteral_ProducesIntegerValue(string src, long expected)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(expected, Assert.IsType<long>(tokens[0].Value));
    }

    // P1-013: binary literals

    [Theory]
    [InlineData("0b1010", 10L)]
    [InlineData("0b0", 0L)]
    [InlineData("0b1", 1L)]
    public void Tokenize_BinaryLiteral_ProducesIntegerValue(string src, long expected)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(expected, Assert.IsType<long>(tokens[0].Value));
    }

    // P1-013: malformed radix literals

    [Theory]
    [InlineData("0xG1")]   // illegal hex digit
    [InlineData("0b102")]  // illegal binary digit
    [InlineData("0x")]     // no digits after prefix
    [InlineData("0b")]
    public void Tokenize_MalformedRadixLiteral_ThrowsParse(string src)
    {
        var error = Assert.Throws<CalcError>(() => new Lexer(src).Tokenize());
        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Equal(1, error.Span.Column);
    }

    [Fact]
    public void Tokenize_HexLiteralOverflowingLong_CarriesDecimal()
    {
        // 0xFFFFFFFFFFFFFFFF = 18446744073709551615 > long.MaxValue → decimal payload.
        var tokens = new Lexer("0xFFFFFFFFFFFFFFFF").Tokenize();
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.IsType<decimal>(tokens[0].Value);
    }

    // P1-014: complex number literals

    [Theory]
    [InlineData("5i", 0, 5)]
    [InlineData("3+4i", 3, 4)]
    [InlineData("3-4i", 3, -4)]
    [InlineData("1.5e2+3i", 150, 3)]
    [InlineData("1+3e2i", 1, 300)]
    [InlineData("0i", 0, 0)]
    public void Tokenize_ComplexLiteral_ProducesComplexToken(string src, double re, double im)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(TokenKind.Complex, tokens[0].Kind);
        var (real, imag) = ((decimal, decimal))tokens[0].Value!;
        Assert.Equal((decimal)re, real);
        Assert.Equal((decimal)im, imag);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    [Fact]
    public void Tokenize_SpacedComplex_LexesAsTermPlusImaginary()
    {
        // "3 + 4i" must NOT be a single complex token: Integer(3), Plus, then Complex(0,4).
        var tokens = new Lexer("3 + 4i").Tokenize();
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(TokenKind.Plus, tokens[1].Kind);
        Assert.Equal(TokenKind.Complex, tokens[2].Kind);
    }

    [Fact]
    public void Tokenize_IdentifierAfterDigit_NotMistakenForImaginary()
    {
        // "3in" is Integer(3) then keyword "in" (P3-009: 'in' is now a hard keyword), never Complex.
        var tokens = new Lexer("3in").Tokenize();
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(TokenKind.In, tokens[1].Kind);  // P3-009: 'in' promoted to hard keyword
        Assert.Equal("in", tokens[1].Lexeme);
    }

    [Fact]
    public void Tokenize_ComplexNoI_LexesAsIntegerPlusOperator()
    {
        // "3+4" has no trailing 'i' — should not be a complex token.
        var tokens = new Lexer("3+4").Tokenize();
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(TokenKind.Plus, tokens[1].Kind);
        Assert.Equal(TokenKind.Integer, tokens[2].Kind);
    }

    [Fact]
    public void Tokenize_ComplexSuffix_MalformedImaginaryExponent_Backtracks()
    {
        // "3+4ei" — the imaginary part has a bare 'e' with no digits after it.
        // TryScanComplexSuffix should catch the CalcError from ScanExponent and
        // backtrack, leaving the lexer to re-lex starting from '+'. This results
        // in Integer(3), Plus, then a CalcError when trying to lex "4e" (missing
        // exponent digits) — not a complex token.
        var error = Assert.Throws<CalcError>(() => new Lexer("3+4ei").Tokenize());
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    // P1-015: NaN keyword lexing

    [Fact]
    public void Tokenize_NaN_ProducesNaNKeyword()
    {
        var tokens = new Lexer("NaN").Tokenize();
        Assert.Equal(TokenKind.NaN, tokens[0].Kind);
        Assert.Equal("NaN", tokens[0].Lexeme);
    }

    [Fact]
    public void Tokenize_NaNFollowedByLetters_IsIdentifier()
    {
        // 'NaNny' is a normal identifier — the keyword match is exact, not a prefix.
        var tokens = new Lexer("NaNny").Tokenize();
        Assert.Equal(TokenKind.Identifier, tokens[0].Kind);
        Assert.Equal("NaNny", tokens[0].Lexeme);
    }

    // P1-017: string literal lexing
    [Fact]
    public void Tokenize_StringLiteral_ProducesStringTokenWithUnquotedContent()
    {
        var tokens = new Lexer("\"hello\"").Tokenize();
        Assert.Equal(TokenKind.String, tokens[0].Kind);
        Assert.Equal("hello", tokens[0].Lexeme);
        Assert.Equal("hello", tokens[0].Value);
    }

    [Fact]
    public void Tokenize_EmptyString_ProducesEmptyStringToken()
    {
        var tokens = new Lexer("\"\"").Tokenize();
        Assert.Equal(TokenKind.String, tokens[0].Kind);
        Assert.Equal(string.Empty, tokens[0].Lexeme);
    }

    [Fact]
    public void Tokenize_StringWithSpacesAndColon_KeepsContentVerbatim()
    {
        var tokens = new Lexer("\"Grade: A\"").Tokenize();
        Assert.Equal("Grade: A", tokens[0].Lexeme);
    }

    [Fact]
    public void Tokenize_UnterminatedString_RaisesParseError()
    {
        var error = Assert.Throws<CalcError>(() => new Lexer("\"hello").Tokenize());
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void Tokenize_StringSpanningNewline_RaisesParseError()
    {
        var error = Assert.Throws<CalcError>(() => new Lexer("\"a\nb\"").Tokenize());
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    // P2-004: FatArrow (=>) token for unit conversion.
    [Fact]
    public void Tokenize_FatArrow_ProducesSingleToken()
    {
        var tokens = new Lexer("10 m => m").Tokenize();
        Assert.Contains(tokens, t => t.Kind == TokenKind.FatArrow && t.Lexeme == "=>");
    }

    [Theory]
    [InlineData("=>", TokenKind.FatArrow)]
    [InlineData("==", TokenKind.EqualEqual)]   // regression: '==' still wins
    [InlineData("=", TokenKind.Equals)]       // regression: bare '=' unaffected
    public void Tokenize_EqualsFamily_DisambiguatesCorrectly(string src, TokenKind expected)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(expected, tokens[0].Kind);
    }

    // ─── P2-007: micro sign µ (U+00B5) as legal identifier character ─────────

    /// <summary>
    /// The micro sign µ (U+00B5) is a legal identifier start/continuation character
    /// per spec §UNIT_IDENT. Prefixed unit names like µs, µm, µOhm must tokenize
    /// as a single Identifier token, not cause an "unexpected character" parse error.
    /// </summary>
    [Theory]
    [InlineData("µs")]      // micro + second
    [InlineData("µm")]      // micro + metre
    [InlineData("µOhm")]    // micro + multi-char base
    public void Lex_MicroPrefixedName_IsSingleIdentifier(string src)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(TokenKind.Identifier, tokens[0].Kind);
        Assert.Equal(src, tokens[0].Lexeme);
    }

    // P3-001: bracket and comma tokens for vector literals
    [Theory]
    [InlineData("[", TokenKind.LBracket)]
    [InlineData("]", TokenKind.RBracket)]
    [InlineData(",", TokenKind.Comma)]
    public void Tokenize_SingleChar_ProducesKind(string src, TokenKind kind)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(kind, tokens[0].Kind);
        Assert.Equal(src, tokens[0].Lexeme);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    [Fact]
    public void Tokenize_Vector_ProducesBracketCommaSequence()
    {
        var kinds = new Lexer("[1, 2, 3]").Tokenize().Select(t => t.Kind).ToArray();
        Assert.Equal(
            [
                TokenKind.LBracket, TokenKind.Integer, TokenKind.Comma, TokenKind.Integer,
                TokenKind.Comma, TokenKind.Integer, TokenKind.RBracket, TokenKind.Eof,
            ],
            kinds);
    }

    // P3-008: Arrow and Underscore tokens

    [Fact]
    public void Tokenize_Arrow_ProducesArrowToken()
    {
        var t = new Lexer("->").Tokenize();
        Assert.Equal(TokenKind.Arrow, t[0].Kind);
        Assert.Equal("->", t[0].Lexeme);
    }

    [Fact]
    public void Tokenize_BareUnderscore_ProducesUnderscoreToken() =>
        Assert.Equal(TokenKind.Underscore, new Lexer("_").Tokenize()[0].Kind);

    [Theory]
    [InlineData("my_var")]
    [InlineData("_x")]
    [InlineData("temp_c")]
    public void Tokenize_UnderscoreInIdentifier_StaysIdentifier(string src) =>
        Assert.Equal(TokenKind.Identifier, new Lexer(src).Tokenize()[0].Kind);

    [Fact]
    public void Tokenize_MinusGreater_WithSpaces_IsArrowNotMinusThenGreater()
    {
        var k = new Lexer("x -> y").Tokenize().Select(t => t.Kind).ToArray();
        Assert.Equal(
            new[] { TokenKind.Identifier, TokenKind.Arrow, TokenKind.Identifier, TokenKind.Eof },
            k);
    }

    [Fact]
    public void Tokenize_DigitMinusGreater_DoesNotMisreadComplex()
    {
        var kinds = new Lexer("2 -> 3").Tokenize().Select(t => t.Kind).ToArray();
        Assert.Contains(TokenKind.Arrow, kinds);
        Assert.DoesNotContain(TokenKind.Complex, kinds);
    }

    // P3-003: DotDot range operator lexing

    [Fact]
    public void Tokenize_DotDot_ProducesDotDotKind()
    {
        // "1..5" -> Integer, DotDot, Integer, Eof
        var tokens = new Lexer("1..5").Tokenize();

        Assert.Equal(4, tokens.Count);
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal("1", tokens[0].Lexeme);
        Assert.Equal(TokenKind.DotDot, tokens[1].Kind);
        Assert.Equal("..", tokens[1].Lexeme);
        Assert.Equal(TokenKind.Integer, tokens[2].Kind);
        Assert.Equal("5", tokens[2].Lexeme);
        Assert.Equal(TokenKind.Eof, tokens[3].Kind);
    }

    [Fact]
    public void Tokenize_DecimalNotConfusedWithRange()
    {
        // "1.5" -> Float, Eof (decimal point consumed as part of Float, regression guard)
        var tokens = new Lexer("1.5").Tokenize();

        Assert.Equal(2, tokens.Count);
        Assert.Equal(TokenKind.Float, tokens[0].Kind);
        Assert.Equal("1.5", tokens[0].Lexeme);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    [Fact]
    public void Tokenize_StepRange_ProducesTwoDotDots()
    {
        // "0..2..10" -> Integer, DotDot, Integer, DotDot, Integer, Eof
        var tokens = new Lexer("0..2..10").Tokenize();

        Assert.Equal(6, tokens.Count);
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(TokenKind.DotDot, tokens[1].Kind);
        Assert.Equal(TokenKind.Integer, tokens[2].Kind);
        Assert.Equal(TokenKind.DotDot, tokens[3].Kind);
        Assert.Equal(TokenKind.Integer, tokens[4].Kind);
        Assert.Equal(TokenKind.Eof, tokens[5].Kind);
    }

    [Fact]
    public void Tokenize_LoneDot_ProducesDotToken()
    {
        // Phase 9: '.' is the record member-access token (two-char '..' and '.*' still take priority).
        var tokens = new Lexer(".").Tokenize();
        Assert.Equal(2, tokens.Count);
        Assert.Equal(TokenKind.Dot, tokens[0].Kind);
        Assert.Equal(".", tokens[0].Lexeme);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    // P3-007: dotted elementwise operators (.* ./ .^ .+ .-)
    [Theory]
    [InlineData(".*", TokenKind.DotStar)]
    [InlineData("./", TokenKind.DotSlash)]
    [InlineData(".^", TokenKind.DotCaret)]
    [InlineData(".+", TokenKind.DotPlus)]
    [InlineData(".-", TokenKind.DotMinus)]
    public void Tokenize_DottedOperator_ProducesExpectedKind(string src, TokenKind kind)
    {
        var tokens = new Lexer(src).Tokenize();
        Assert.Equal(kind, tokens[0].Kind);
        Assert.Equal(src, tokens[0].Lexeme);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    // P3-007: regression guards — float literals, range operator, and sequences
    // that start with '.' must not be mis-lexed as dotted operators.
    [Fact]
    public void Tokenize_FloatLiteral_NotMisreadAsDottedOp()
    {
        // "3.5" must be a single Float token (decimal point consumed by digit scanner).
        var tokens = new Lexer("3.5").Tokenize();
        Assert.Equal(TokenKind.Float, tokens[0].Kind);
        Assert.Equal("3.5", tokens[0].Lexeme);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
    }

    [Fact]
    public void Tokenize_RangeWithDotDot_NotMisreadAsDottedOps()
    {
        // "1..5" must lex as Integer DotDot Integer Eof (4 tokens), not Integer DotPlus ...
        var tokens = new Lexer("1..5").Tokenize();
        Assert.Equal(4, tokens.Count);
        Assert.Equal(TokenKind.Integer, tokens[0].Kind);
        Assert.Equal(TokenKind.DotDot, tokens[1].Kind);
        Assert.Equal(TokenKind.Integer, tokens[2].Kind);
        Assert.Equal(TokenKind.Eof, tokens[3].Kind);
    }

    [Fact]
    public void Tokenize_VectorFollowedByDotStar_LexesCorrectly()
    {
        // "[1,2,3].*2" must lex RBracket then DotStar then Integer
        var tokens = new Lexer("[1,2,3].*2").Tokenize();
        // tokens: LBracket, Int, Comma, Int, Comma, Int, RBracket, DotStar, Int, Eof
        var rbIndex = tokens.ToList().FindIndex(t => t.Kind == TokenKind.RBracket);
        Assert.True(rbIndex >= 0);
        Assert.Equal(TokenKind.DotStar, tokens[rbIndex + 1].Kind);
        Assert.Equal(TokenKind.Integer, tokens[rbIndex + 2].Kind);
    }

    // P1-029: bracket-depth-aware Newline/Indent/Dedent suppression (spec §16,
    // engineering design §3.2 — "inside brackets [] and (), indentation is ignored").

    [Fact]
    public void Tokenize_MultiLineVector_HasNoNewlineInsideBrackets()
    {
        var kinds = Kinds("[1,\n2,\n3]");
        Assert.DoesNotContain(TokenKind.Newline, kinds);
    }

    [Fact]
    public void Tokenize_MultiLineParenExpr_HasNoNewlineInsideParens()
    {
        var kinds = Kinds("(1 +\n2)");
        Assert.DoesNotContain(TokenKind.Newline, kinds);
    }

    [Fact]
    public void Tokenize_MultiLineIndentedVector_HasNoIndentOrDedentInsideBrackets()
    {
        var kinds = Kinds("[\n  1,\n  2\n]");
        Assert.DoesNotContain(TokenKind.Indent, kinds);
        Assert.DoesNotContain(TokenKind.Dedent, kinds);
    }

    [Fact]
    public void Tokenize_TwoStatementsOnSeparateLines_StillHasNewline()
    {
        // Regression: depth-0 newlines (no brackets involved) must still be emitted.
        var kinds = Kinds("1\n2");
        Assert.Contains(TokenKind.Newline, kinds);
    }

    [Fact]
    public void Tokenize_NewlineAfterClosedBracket_IsStillEmitted()
    {
        // Regression: the newline immediately after ']' (depth back to 0) is a real
        // statement separator.
        var kinds = Kinds("[1,2]\n3");
        Assert.Contains(TokenKind.Newline, kinds);
    }

    [Theory]
    [InlineData("]")]   // stray closing bracket
    [InlineData(")")]   // stray closing paren — same shared bracketDepth counter
    public void Tokenize_StrayClosingBracket_ClampsDepthAtZero(string stray)
    {
        // Finding 1 (P1-029 review): a stray/unbalanced ']' or ')' must clamp
        // bracketDepth at 0 (Math.Max(0, ...)) rather than driving it negative.
        // Without the clamp, every subsequent depth-0 '\n' would fail the
        // `bracketDepth == 0` check and be silently suppressed — a systemic
        // mis-tokenization of the rest of the file. Proof of no cascading
        // suppression: after the stray bracket, all three following
        // statement-separating newlines are still emitted. (The stray bracket
        // itself is surfaced as a parse error downstream, not swallowed here.)
        var kinds = Kinds($"{stray}\n1\n2\n3");
        Assert.Equal(3, kinds.Count(k => k == TokenKind.Newline));
    }
}
