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

    /// <summary><c>*</c> and <c>/</c> (left-associative, binds tighter than additive).</summary>
    public static readonly (int L, int R) Multiplicative = (18, 19);
}
