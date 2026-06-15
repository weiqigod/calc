namespace Calc.Core.Ast;

/// <summary>A binary operation applied to two sub-expressions.</summary>
/// <param name="Left">The left operand.</param>
/// <param name="Op">The operator.</param>
/// <param name="Right">The right operand.</param>
/// <param name="OperatorSpan">
/// The source span of the operator token, used to anchor operator-level errors
/// such as division by zero (the node's own <see cref="Expr.Span"/> covers the
/// whole sub-expression).
/// </param>
public sealed record BinaryOp(Expr Left, BinaryOperator Op, Expr Right, SourceSpan OperatorSpan) : Expr;
