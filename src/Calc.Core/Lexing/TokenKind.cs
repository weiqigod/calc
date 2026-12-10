namespace Calc.Core.Lexing;

/// <summary>
/// The lexical categories produced by the <see cref="Lexer"/>: integer and
/// float literals (including hex/binary/<c>0x</c>/<c>0b</c> prefixes and scientific
/// notation), the six arithmetic operators (<c>+ - * / ^ %</c>), the five
/// elementwise operators (<c>.* ./ .^ .+ .-</c>), six relational
/// operators (<c>== != &lt; &lt;= &gt; &gt;=</c>), logical operators
/// (<c>&amp;&amp; || !</c>), grouping parentheses, statement separators
/// (<c>;</c> and newline), identifiers, the <c>let</c> keyword, boolean literal
/// keywords (<c>true</c>/<c>false</c>), conditional keywords (<c>if</c>/<c>then</c>/<c>else</c>),
/// the <c>NaN</c> not-a-number literal keyword, comprehension keywords (<c>for</c>/<c>in</c>),
/// double-quoted string literals (<c>"..."</c>),
/// the assignment <c>=</c>, synthetic
/// indentation markers (<c>Indent</c>/<c>Dedent</c>), and the synthetic
/// end-of-input marker. Single-line <c>#</c> comments are stripped by the lexer
/// and produce no token.
/// </summary>
public enum TokenKind
{
    /// <summary>A run of decimal digits, e.g. <c>42</c>, or a hex/binary integer
    /// literal (<c>0xFF</c>, <c>0b1010</c>).</summary>
    Integer,

    /// <summary>A floating-point literal: a decimal-point form (<c>3.7</c>) or
    /// scientific notation (<c>1.23e-4</c>) whose value is not a whole number.</summary>
    Float,

    /// <summary>An identifier (variable/function/unit name), e.g. <c>x</c>.</summary>
    Identifier,

    /// <summary>The <c>let</c> binding keyword.</summary>
    Let,

    /// <summary>The <c>true</c> boolean literal keyword.</summary>
    True,

    /// <summary>The <c>false</c> boolean literal keyword.</summary>
    False,

    /// <summary>The <c>if</c> conditional keyword.</summary>
    If,

    /// <summary>The <c>then</c> conditional keyword.</summary>
    Then,

    /// <summary>The <c>else</c> conditional keyword.</summary>
    Else,

    /// <summary>The <c>NaN</c> (not-a-number) literal keyword.</summary>
    NaN,

    /// <summary>The assignment <c>=</c> operator in a <c>let</c> binding.</summary>
    Equals,

    /// <summary>
    /// The <c>=&gt;</c> unit-conversion operator (spec §6). Used as an infix
    /// operator whose right operand is a unit expression (not a value expression).
    /// Example: <c>10 ft =&gt; m</c> converts 10 feet to metres.
    /// </summary>
    FatArrow,

    /// <summary>The <c>==</c> equality operator.</summary>
    EqualEqual,

    /// <summary>The <c>!=</c> inequality operator.</summary>
    BangEqual,

    /// <summary>The <c>&lt;</c> less-than operator.</summary>
    Less,

    /// <summary>The <c>&lt;=</c> less-than-or-equal operator.</summary>
    LessEqual,

    /// <summary>The <c>&gt;</c> greater-than operator.</summary>
    Greater,

    /// <summary>The <c>&gt;=</c> greater-than-or-equal operator.</summary>
    GreaterEqual,

    /// <summary>The <c>&amp;&amp;</c> logical-and operator (short-circuiting).</summary>
    AmpAmp,

    /// <summary>The <c>||</c> logical-or operator (short-circuiting).</summary>
    PipePipe,

    /// <summary>The <c>!</c> prefix logical-not operator.</summary>
    Bang,

    /// <summary>The <c>+</c> operator.</summary>
    Plus,

    /// <summary>The <c>-</c> operator.</summary>
    Minus,

    /// <summary>The <c>*</c> operator.</summary>
    Star,

    /// <summary>The <c>/</c> operator.</summary>
    Slash,

    /// <summary>The <c>^</c> (power) operator.</summary>
    Caret,

    /// <summary>The <c>%</c> (modulo) operator.</summary>
    Percent,

    /// <summary>The opening parenthesis <c>(</c>.</summary>
    LParen,

    /// <summary>The closing parenthesis <c>)</c>.</summary>
    RParen,

    /// <summary>The opening bracket <c>[</c> (vector literal / indexing).</summary>
    LBracket,

    /// <summary>The closing bracket <c>]</c>.</summary>
    RBracket,

    /// <summary>The element separator <c>,</c> in vector literals.</summary>
    Comma,

    /// <summary>The statement separator <c>;</c>.</summary>
    Semicolon,

    /// <summary>A newline acting as a statement separator.</summary>
    Newline,

    /// <summary>An increase in indentation that opens a block (multi-line body).</summary>
    Indent,

    /// <summary>A decrease in indentation that closes a block (multi-line body).</summary>
    Dedent,

    /// <summary>
    /// A complex-number literal: either a purely-imaginary suffix (<c>5i</c>)
    /// or a combined real+imaginary form with no whitespace (<c>3+4i</c>, <c>3-4i</c>).
    /// The token's <c>Value</c> is normally a boxed
    /// <c>(decimal Real, decimal Imaginary)</c> value-tuple. When a component exceeds
    /// decimal range, a third boolean overflow marker is included so the float64
    /// engine can parse the retained lexeme. See spec §12 and <see cref="Lexer"/>.
    /// </summary>
    Complex,

    /// <summary>
    /// A double-quoted string literal (spec §12 "String Literals"). The token's
    /// <c>Lexeme</c> and <c>Value</c> both carry the content <em>without</em> the
    /// surrounding quotes. Display-only: strings support equality only.
    /// </summary>
    String,

    /// <summary>The synthetic marker for the end of input.</summary>
    Eof,

    /// <summary>The <c>-&gt;</c> lambda arrow (spec §8a). Valid only inside a
    /// parenthesized lambda; binds the entire body up to the closing ')'.</summary>
    Arrow,

    /// <summary>The <c>for</c> comprehension keyword (spec §7).</summary>
    For,

    /// <summary>The <c>in</c> comprehension keyword (spec §7).</summary>
    In,

    /// <summary>A bare <c>_</c> lambda placeholder (spec §8a, §"Identifiers"). Distinct
    /// from an identifier; underscores inside identifiers (<c>my_var</c>) are unaffected.</summary>
    Underscore,

    /// <summary>
    /// The <c>..</c> range operator (spec §7). Separates start and end (and optionally
    /// step) in a range literal: <c>1..5</c> or <c>0..2..10</c>.
    /// Disambiguation: the digit scanner only consumes a <c>.</c> as a decimal point when
    /// a digit follows (e.g. <c>1.5</c> is a single <c>Float</c> token), so
    /// <c>1..5</c> lexes unambiguously as <c>Integer DotDot Integer</c>.
    /// A lone <c>.</c> is not a valid token and raises <see cref="ErrorKind.Parse"/>.
    /// </summary>
    DotDot,

    /// <summary>The <c>.*</c> elementwise multiply operator (spec §5).</summary>
    DotStar,

    /// <summary>The <c>./</c> elementwise divide operator (spec §5).</summary>
    DotSlash,

    /// <summary>The <c>.^</c> elementwise power operator (right-associative, spec §5).</summary>
    DotCaret,

    /// <summary>The <c>.+</c> elementwise add operator (spec §5).</summary>
    DotPlus,

    /// <summary>The <c>.-</c> elementwise subtract operator (spec §5).</summary>
    DotMinus,

    /// <summary>The <c>|&gt;</c> forward pipeline operator (Phase 9).</summary>
    PipeForward,

    /// <summary>The opening brace <c>{</c> (record literal).</summary>
    LBrace,

    /// <summary>The closing brace <c>}</c> (record literal).</summary>
    RBrace,

    /// <summary>The field separator <c>:</c> in record literals.</summary>
    Colon,

    /// <summary>The member access operator <c>.</c> (record field access).</summary>
    Dot,

    /// <summary>The <c>+-</c> or <c>±</c> (U+00B1) Gaussian uncertainty operator (Phase 11).</summary>
    PlusMinus,
}
