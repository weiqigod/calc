namespace Calc.Core.Ast;

/// <summary>
/// A forward pipeline expression <c>left |&gt; right</c> that feeds the value of
/// <paramref name="Left"/> as the final argument to the callable expression
/// <paramref name="Right"/> (e.g. <c>x |&gt; f</c> evaluates as <c>f x</c>, and
/// <c>x |&gt; f a</c> evaluates as <c>f a x</c>).
/// </summary>
/// <param name="Left">The piped input expression.</param>
/// <param name="Right">The target callable or partial application expression.</param>
/// <param name="OperatorSpan">The source span of the <c>|&gt;</c> operator.</param>
public sealed record PipelineExpr(Expr Left, Expr Right, SourceSpan OperatorSpan) : Expr;
