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
    /// <c>== !=</c> (left-associative, spec §5 level 7 equality tier). Loosest of the
    /// operators in this slice, still tighter than <c>if/then/else</c> (Conditional),
    /// so a comparison can feed an <c>if</c> condition directly.
    /// </summary>
    public static readonly (int L, int R) Equality = (12, 13);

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
    /// operators, tighter than a future <c>=&gt;</c> conversion. Every operator in the
    /// current slice has a left binding power ≥ this, so each branch greedily swallows
    /// its arithmetic (e.g. the else-branch of <c>if false then 10 else 20 * 2</c> is
    /// the whole <c>20 * 2</c>).
    /// </summary>
    public const int Conditional = 10;
}
