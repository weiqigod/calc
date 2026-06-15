namespace Calc.Core.Types;

/// <summary>
/// An exact integer result. Kept distinct from <see cref="ScalarValue"/> so that
/// integer arithmetic stays integer-typed until a fractional operation (or an
/// overflow) promotes it to a decimal scalar.
/// </summary>
/// <param name="Value">The integer value.</param>
public sealed record IntegerValue(long Value) : CalcValue;
