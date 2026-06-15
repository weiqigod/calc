namespace Calc.Core.Types;

/// <summary>
/// A boolean truth value. Produced in this slice only by the <c>true</c>/<c>false</c>
/// literals and consumed by the <c>if</c> condition; comparison and logical
/// operators that also yield booleans arrive in P1-007/P1-008.
/// </summary>
/// <param name="Value">The boolean value.</param>
public sealed record BooleanValue(bool Value) : CalcValue;
