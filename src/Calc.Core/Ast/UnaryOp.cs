namespace Calc.Core.Ast;

/// <summary>A unary (prefix) operation applied to one sub-expression.</summary>
/// <param name="Op">The prefix operator.</param>
/// <param name="Operand">The operand expression.</param>
/// <param name="OperatorSpan">
/// The source span of the operator token, for anchoring operator-level errors
/// (the node's own <see cref="Expr.Span"/> covers the whole sub-expression).
/// </param>
public sealed record UnaryOp(UnaryOperator Op, Expr Operand, SourceSpan OperatorSpan) : Expr;
