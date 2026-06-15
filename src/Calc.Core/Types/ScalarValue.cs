namespace Calc.Core.Types;

/// <summary>
/// A real number carried as <see cref="decimal"/> (28-29 significant digits,
/// exact base-10). Produced by division and by any operation with a fractional
/// or out-of-integer-range result.
/// </summary>
/// <param name="Value">The decimal value.</param>
public sealed record ScalarValue(decimal Value) : CalcValue;
