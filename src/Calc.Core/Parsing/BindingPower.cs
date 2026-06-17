namespace Calc.Core.Parsing;

/// <summary>
/// The Pratt-parser precedence table. Each operator class stores its left and
/// right binding powers as <c>(L, R)</c>; higher binds tighter. The parser
/// breaks its loop with <c>if (L &lt; minBp) break;</c> and recurses on <c>R</c>,
/// so a left-associative operator uses <c>R = L + 1</c>.
/// <para>
/// Values are spaced out so later slices can slot in new rungs — a unary prefix
/// rung above multiplication, a right-associative power rung above that — without
/// renumbering the existing ones.
/// </para>
/// </summary>
internal static class BindingPower
{
    /// <summary><c>+</c> and <c>-</c> (left-associative).</summary>
    public static readonly (int L, int R) Additive = (16, 17);

    /// <summary>
    /// <c>&lt; &lt;= &gt; &gt;=</c> (left-associative, spec §5 level 7). Looser than
    /// additive and tighter than equality, so <c>2 &lt; 3 == true</c> parses as
    /// <c>(2 &lt; 3) == true</c>. Left-assoc (<c>R = L + 1</c>) makes
    /// <c>1 &lt; 2 &lt; 3</c> parse as <c>(1 &lt; 2) &lt; 3</c> — the chaining type
    /// error documented in spec §1474.
    /// </summary>
    public static readonly (int L, int R) Comparison = (14, 15);

    /// <summary>
    /// <c>== !=</c> (left-associative, spec §5 level 7 equality tier). Tighter than
    /// the logical operators (<c>&amp;&amp;</c> and <c>||</c>) so a comparison can feed
    /// a logical expression directly: <c>1 &lt; 2 &amp;&amp; 2 &lt; 3</c> parses as
    /// <c>(1 &lt; 2) &amp;&amp; (2 &lt; 3)</c>.
    /// </summary>
    public static readonly (int L, int R) Equality = (12, 13);

    /// <summary>
    /// <c>&amp;&amp;</c> (logical-and, left-associative, spec §5 level 8). Looser than
    /// equality so <c>1 &lt; 2 &amp;&amp; 2 &lt; 3</c> parses as
    /// <c>(1 &lt; 2) &amp;&amp; (2 &lt; 3)</c>; tighter than <c>||</c> so
    /// <c>a || b &amp;&amp; c</c> parses as <c>a || (b &amp;&amp; c)</c>.
    /// </summary>
    public static readonly (int L, int R) And = (10, 11);

    /// <summary>
    /// <c>||</c> (logical-or, left-associative, spec §5 level 9). Loosest binary
    /// operator in this slice — looser than <c>&amp;&amp;</c>, tighter than
    /// <c>if/then/else</c>.
    /// </summary>
    public static readonly (int L, int R) Or = (8, 9);

    /// <summary>
    /// <c>=&gt;</c> (unit conversion, left-associative, spec §5 level 11). The
    /// loosest binary operator — looser than every arithmetic/logical operator and
    /// looser than <c>if/then/else</c> (recursion floor <see cref="Conditional"/> = 6),
    /// so <c>if c then a else b =&gt; km</c> parses as <c>(if c then a else b) =&gt; km</c>.
    /// Left-associative (<c>R = L + 1</c>). The right operand is NOT parsed as a value
    /// at <c>R</c>; it is read as a <see cref="Ast.UnitExpr"/> by the parser.
    /// </summary>
    public static readonly (int L, int R) Conversion = (4, 5);

    /// <summary>
    /// <c>..</c> range operator (spec §7). Lowest-binding value operator — below
    /// additive/multiplicative so <c>1..n+1</c> parses as <c>1..(n+1)</c>, and below
    /// <c>=&gt;</c> so a range never participates in unit conversion. The step form
    /// <c>a..s..b</c> is parsed specially (a second <c>..</c> after the first folds
    /// into a single RangeLiteral with Step = s) rather than as nested binaries.
    /// </summary>
    public static readonly (int L, int R) Range = (2, 3);

    /// <summary><c>* / %</c> (left-associative, binds tighter than additive).</summary>
    public static readonly (int L, int R) Multiplicative = (18, 19);

    /// <summary>
    /// Prefix unary <c>-</c>. A single binding power used as the recursion floor for
    /// the operand. Sits above multiplicative and just below power's right binding
    /// power, so a trailing <c>^</c> binds before negation (<c>-2^2</c> is
    /// <c>-(2^2)</c>, spec §5).
    /// </summary>
    public const int UnaryPrefix = 21;

    /// <summary>
    /// <c>^</c> (power, right-associative, binds tightest of the arithmetic
    /// operators). Right-associativity is encoded as <c>R &lt; L</c>: recursing on
    /// <c>R = 21</c> lets a following <c>^</c> (<c>L = 22 ≥ 21</c>) bind, so
    /// <c>2 ^ 3 ^ 2</c> parses as <c>2 ^ (3 ^ 2)</c>.
    /// </summary>
    public static readonly (int L, int R) Power = (22, 21);

    /// <summary>
    /// Postfix indexing <c>v[i]</c> (spec §5 level 2). Binds looser than function
    /// application (30) and tighter than unit attachment (24).
    /// Left-associative so <c>v[0][1]</c> nests as <c>(v[0])[1]</c>.
    /// </summary>
    public const int Indexing = 26;

    /// <summary>
    /// Postfix unit attachment (<c>5 m</c>), spec §5 precedence level 3. Binds tighter
    /// than power (L=22) so <c>2 m^2</c> attaches the unit <c>m^2</c>, and looser than
    /// function application (30) so <c>f 5 m</c> is <c>(f 5) m</c>. Realised as a
    /// postfix operator in the <see cref="Parser.ParseExpr"/> precedence loop (P2-003):
    /// when arguments are parsed at the Application floor (30), <c>24 &lt; 30</c>
    /// suppresses the postfix, so a trailing unit attaches to the whole call expression
    /// in the outer loop rather than to the last argument.
    /// </summary>
    public const int UnitAttachment = 24;

    /// <summary>
    /// Function application (left-associative, tightest precedence). Passed as the
    /// <c>minBp</c> floor to <see cref="Parser"/> when parsing each argument in the
    /// prefix-tail loop. Because Application (30) exceeds every infix operator's
    /// left binding power (the highest is <see cref="Power"/> at L=22), the argument
    /// sub-expression never swallows a trailing infix: <c>sqrt 49 * 2</c> parses as
    /// <c>(sqrt 49) * 2</c>.
    /// </summary>
    public const int Application = 30;

    /// <summary>
    /// The recursion floor for the three sub-expressions of an <c>if/then/else</c>
    /// (spec §9 precedence level 10): looser than all arithmetic/comparison/logical
    /// operators so each branch greedily swallows its sub-expression
    /// (e.g. the else-branch of <c>if false then 10 else 20 * 2</c> is the whole
    /// <c>20 * 2</c>). Lowered from 10 to 6 in P1-008 to open room for the
    /// <c>&amp;&amp;</c> (L=10) and <c>||</c> (L=8) rungs between Conditional and
    /// Equality (L=12). Purely relative — Conditional is only ever a recursion
    /// floor (the <c>if</c> parser passes it as minBp to ParseExpr), never compared
    /// as a left binding power in the infix loop. Every operator's L ≥ 8 &gt; 6,
    /// so each branch still greedily swallows its full sub-expression.
    /// </summary>
    public const int Conditional = 6;
}
