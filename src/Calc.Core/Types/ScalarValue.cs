namespace Calc.Core.Types;

/// <summary>
/// A real number. The default engine carries <see cref="decimal"/> (28-29
/// significant digits, exact base-10). The optional <paramref name="Binary64Value"/>
/// carries the authoritative IEEE-754 value when the alternate engine is active;
/// <paramref name="Value"/> remains a compatibility shadow for decimal-only APIs.
/// </summary>
/// <param name="Value">The decimal value.</param>
/// <param name="IsFloat">
/// <see langword="true"/> when this value was produced by a division operation and
/// must therefore retain a decimal point in its rendered form (spec "Numeric Type
/// Promotion": <c>7 / 1</c> is <c>7.0</c>, not <c>7</c>).
/// <see langword="false"/> for oversized integer literals that overflow <c>long</c>
/// and integer-arithmetic results that overflow <c>long</c> — those print bare like
/// a regular integer (e.g. <c>99999999999999999999999999</c>).
/// </param>
/// <param name="Binary64Value">
/// The authoritative IEEE-754 binary64 value, or <see langword="null"/> for a
/// default-engine decimal scalar.
/// </param>
public sealed record ScalarValue(
    decimal Value,
    bool IsFloat = false,
    double? Binary64Value = null) : CalcValue;
