namespace Calc.Core.Ast;

/// <summary>The <c>NaN</c> (not-a-number) literal. Evaluates to a
/// <see cref="Types.NaNValue"/>.</summary>
public sealed record NaNLiteral : Expr;
