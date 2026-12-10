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
    public static readonly (int L, int R) Additive = (18, 19);

    /// <summary>
    /// <c>&lt; &lt;= &gt; &gt;=</c> (left-associative, spec §5 level 7). Looser than
    /// additive and tighter than equality, so <c>2 &lt; 3 == true</c> parses as
    /// <c>(2 &lt; 3) == true</c>. Left-assoc (<c>R = L + 1</c>) makes
    /// <c>1 &lt; 2 &lt; 3</c> parse as <c>(1 &lt; 2) &lt; 3</c> — the chaining type
    /// error documented in spec §1474.
    /// </summary>
    public static readonly (int L, int R) Comparison = (16, 17);

    /// <summary>
    /// <c>== !=</c> (left-associative, spec §5 level 7 equality tier). Tighter than
    /// the logical operators (<c>&amp;&amp;</c> and <c>||</c>) so a comparison can feed
    /// a logical expression directly: <c>1 &lt; 2 &amp;&amp; 2 &lt; 3</c> parses as
    /// <c>(1 &lt; 2) &amp;&amp; (2 &lt; 3)</c>.
    /// </summary>
    public static readonly (int L, int R) Equality = (14, 15);

    /// <summary>
    /// <c>&amp;&amp;</c> (logical-and, left-associative, spec §5 level 8). Looser than
    /// equality so <c>1 &lt; 2 &amp;&amp; 2 &lt; 3</c> parses as
    /// <c>(1 &lt; 2) &amp;&amp; (2 &lt; 3)</c>; tighter than <c>||</c> so
    /// <c>a || b &amp;&amp; c</c> parses as <c>a || (b &amp;&amp; c)</c>.
    /// </summary>
    public static readonly (int L, int R) And = (12, 13);

    /// <summary>
    /// <c>||</c> (logical-or, left-associative, spec §5 level 9). Looser than
    /// <c>&amp;&amp;</c>, tighter than <c>|&gt;</c> and <c>if/then/else</c>.
    /// </summary>
    public static readonly (int L, int R) Or = (10, 11);

    /// <summary>
    /// <c>|&gt;</c> (forward pipeline, left-associative, Phase 9). Sits just above
    /// <see cref="Conditional"/> and <see cref="Conversion"/> so
    /// <c>x |&gt; f =&gt; km</c> parses as <c>(x |&gt; f) =&gt; km</c>,
    /// <c>if c then a |&gt; f else b |&gt; g</c> parses pipelines inside each branch,
    /// and <c>1 + 2 |&gt; f</c> feeds <c>1 + 2</c> into <c>f</c>.
    /// </summary>
    public static readonly (int L, int R) Pipeline = (8, 9);

    /// <summary>
    /// <c>=&gt;</c> (unit conversion, left-associative, spec §5 level 11). The
    /// loosest binary operator — looser than every arithmetic/logical operator,
    /// looser than <c>|&gt;</c>, and looser than <c>if/then/else</c>
    /// (recursion floor <see cref="Conditional"/> = 6), so
    /// <c>if c then a else b =&gt; km</c> parses as <c>(if c then a else b) =&gt; km</c>.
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
    public static readonly (int L, int R) Multiplicative = (20, 21);

    /// <summary>
    /// <c>+-</c> / <c>±</c> (Gaussian uncertainty, left-associative, Phase 11).
    /// Sits just above <see cref="Multiplicative"/> and below <see cref="UnaryPrefix"/>
    /// so <c>-10 +- 0.1</c> parses as <c>(-10) +- 0.1</c>,
    /// <c>10 +- 0.1 / 2 +- 0.05</c> parses as <c>(10 +- 0.1) / (2 +- 0.05)</c>, and
    /// <c>10 +- 0.1 m</c> parses as <c>10 +- (0.1 m)</c>.
    /// </summary>
    public static readonly (int L, int R) PlusMinus = (22, 23);

    /// <summary>
    /// Prefix unary <c>-</c>. A single binding power used as the recursion floor for
    /// the operand. Sits above <see cref="PlusMinus"/> and just below power's right
    /// binding power, so a trailing <c>^</c> binds before negation (<c>-2^2</c> is
    /// <c>-(2^2)</c>, spec §5) and <c>-10 +- 0.1</c> is <c>(-10) +- 0.1</c>.
    /// </summary>
    public const int UnaryPrefix = 25;

    /// <summary>
    /// <c>^</c> (power, right-associative, binds tightest of the arithmetic
    /// operators). Right-associativity is encoded as <c>R &lt; L</c>: recursing on
    /// <c>R = 25</c> lets a following <c>^</c> (<c>L = 26 ≥ 25</c>) bind, so
    /// <c>2 ^ 3 ^ 2</c> parses as <c>2 ^ (3 ^ 2)</c>.
    /// </summary>
    public static readonly (int L, int R) Power = (26, 25);

    /// <summary>
    /// Postfix indexing <c>v[i]</c> (spec §5 level 2). Binds looser than function
    /// application (34) and tighter than unit attachment (28).
    /// Left-associative so <c>v[0][1]</c> nests as <c>(v[0])[1]</c>.
    /// </summary>
    public const int Indexing = 30;

    /// <summary>
    /// Postfix unit attachment (<c>5 m</c>), spec §5 precedence level 3. Binds tighter
    /// than power (L=26) so <c>2 m^2</c> attaches the unit <c>m^2</c>, and looser than
    /// function application (34) so <c>f 5 m</c> is <c>(f 5) m</c>. Realised as a
    /// postfix operator in the <see cref="Parser.ParseExpr"/> precedence loop (P2-003):
    /// when arguments are parsed at the Application floor (34), <c>28 &lt; 34</c>
    /// suppresses the postfix, so a trailing unit attaches to the whole call expression
    /// in the outer loop rather than to the last argument.
    /// </summary>
    public const int UnitAttachment = 28;

    /// <summary>
    /// Function application (left-associative, tightest precedence). Passed as the
    /// <c>minBp</c> floor to <see cref="Parser"/> when parsing each argument in the
    /// prefix-tail loop. Because Application (34) exceeds every infix operator's
    /// left binding power (the highest is <see cref="Power"/> at L=26), the argument
    /// sub-expression never swallows a trailing infix: <c>sqrt 49 * 2</c> parses as
    /// <c>(sqrt 49) * 2</c>.
    /// </summary>
    public const int Application = 34;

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
