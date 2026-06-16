namespace Calc.Core.Ast;

/// <summary>The prefix (unary) operators supported in this slice.</summary>
public enum UnaryOperator
{
    /// <summary>Arithmetic negation (prefix <c>-</c>).</summary>
    Negate,

    /// <summary>Logical negation (prefix <c>!</c>): requires a boolean operand.</summary>
    Not,
}
