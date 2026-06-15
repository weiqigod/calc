namespace Calc.Core.Ast;

/// <summary>The binary arithmetic operators supported in this slice.</summary>
public enum BinaryOperator
{
    /// <summary>Addition (<c>+</c>).</summary>
    Add,

    /// <summary>Subtraction (<c>-</c>).</summary>
    Sub,

    /// <summary>Multiplication (<c>*</c>).</summary>
    Mul,

    /// <summary>Division (<c>/</c>).</summary>
    Div,

    /// <summary>Exponentiation (<c>^</c>, right-associative).</summary>
    Pow,

    /// <summary>Floored modulo (<c>%</c>): result takes the sign of the divisor.</summary>
    Mod,
}
