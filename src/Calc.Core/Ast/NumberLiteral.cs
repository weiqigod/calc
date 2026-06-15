namespace Calc.Core.Ast;

/// <summary>
/// A numeric literal. <paramref name="IsInteger"/> records whether the source
/// wrote a whole number (so the evaluator can keep it an integer value); the
/// magnitude is always carried as <see cref="decimal"/>. <paramref name="IsFloat"/>
/// is set when the source literal contains a decimal point (e.g. <c>3.7</c>),
/// so the evaluator produces a <c>ScalarValue</c> with <c>IsFloat = true</c> and
/// the rendered output preserves the fractional form.
/// </summary>
/// <param name="Value">The literal's numeric value.</param>
/// <param name="IsInteger">Whether the literal was written without a fraction.</param>
/// <param name="IsFloat">Whether the literal contains a decimal point.</param>
public sealed record NumberLiteral(decimal Value, bool IsInteger, bool IsFloat = false) : Expr;
