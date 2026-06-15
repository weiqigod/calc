namespace Calc.Core.Ast;

/// <summary>
/// A numeric literal. <paramref name="IsInteger"/> records whether the source
/// wrote a whole number (so the evaluator can keep it an integer value); the
/// magnitude is always carried as <see cref="decimal"/>.
/// </summary>
/// <param name="Value">The literal's numeric value.</param>
/// <param name="IsInteger">Whether the literal was written without a fraction.</param>
public sealed record NumberLiteral(decimal Value, bool IsInteger) : Expr;
