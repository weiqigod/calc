namespace Calc.Core.Ast;

/// <summary>A binary operation applied to two sub-expressions.</summary>
/// <param name="Left">The left operand.</param>
/// <param name="Op">The operator.</param>
/// <param name="Right">The right operand.</param>
public sealed record BinaryOp(Expr Left, BinaryOperator Op, Expr Right) : Expr;
