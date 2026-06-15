namespace Calc.Core.Types;

/// <summary>
/// A real number carried as <see cref="decimal"/> (28-29 significant digits,
/// exact base-10). Produced by division and by any operation with a fractional
/// or out-of-integer-range result.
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
public sealed record ScalarValue(decimal Value, bool IsFloat = false) : CalcValue;
