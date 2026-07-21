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
/// <param name="IsOverflow">
/// Whether the literal is a well-formed float that exceeds decimal's representable
/// range (e.g. <c>1e308</c>). When set, <see cref="Value"/> is a sentinel
/// (<c>decimal.Zero</c>). The evaluator raises <see cref="Errors.ErrorKind.Overflow"/>
/// rather than returning a value.
/// </param>
/// <param name="RawText">
/// Original source spelling for a literal outside the decimal range. This lets the
/// alternate binary64 engine parse values such as <c>1e308</c> without weakening the
/// default engine's overflow contract.
/// </param>
public sealed record NumberLiteral(
    decimal Value,
    bool IsInteger,
    bool IsFloat = false,
    bool IsOverflow = false,
    string? RawText = null) : Expr;
