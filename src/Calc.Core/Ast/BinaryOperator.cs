namespace Calc.Core.Ast;

/// <summary>
/// The binary operators supported by the evaluator: arithmetic
/// (<c>+ - * / ^ %</c>), relational (<c>== != &lt; &lt;= &gt; &gt;=</c>),
/// logical (<c>&amp;&amp; ||</c>), and elementwise
/// (<c>.* ./ .^ .+ .-</c>, i.e. <see cref="DotMul"/>/<see cref="DotDiv"/>/<see cref="DotPow"/>/<see cref="DotAdd"/>/<see cref="DotSub"/>).
/// </summary>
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

    /// <summary>Equality (<c>==</c>): true when both operands are equal.</summary>
    Eq,

    /// <summary>Inequality (<c>!=</c>): true when the operands differ.</summary>
    Ne,

    /// <summary>Less-than (<c>&lt;</c>).</summary>
    Lt,

    /// <summary>Less-than-or-equal (<c>&lt;=</c>).</summary>
    Le,

    /// <summary>Greater-than (<c>&gt;</c>).</summary>
    Gt,

    /// <summary>Greater-than-or-equal (<c>&gt;=</c>).</summary>
    Ge,

    /// <summary>Logical AND (<c>&amp;&amp;</c>), short-circuiting, left-associative.</summary>
    And,

    /// <summary>Logical OR (<c>||</c>), short-circuiting, left-associative.</summary>
    Or,

    /// <summary>Elementwise multiply (<c>.*</c>).</summary>
    DotMul,

    /// <summary>Elementwise divide (<c>./</c>).</summary>
    DotDiv,

    /// <summary>Elementwise power (<c>.^</c>, right-associative).</summary>
    DotPow,

    /// <summary>Elementwise add (<c>.+</c>).</summary>
    DotAdd,

    /// <summary>Elementwise subtract (<c>.-</c>).</summary>
    DotSub,

    /// <summary>Gaussian uncertainty constructor (<c>+-</c> or <c>±</c>).</summary>
    PlusMinus,
}
