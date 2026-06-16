namespace Calc.Core.Ast;

/// <summary>
/// One atom of a unit expression: a name and a signed integer exponent.
/// A denominator factor like the <c>s^2</c> in <c>m/s^2</c> is stored as
/// <see cref="Exponent"/> = -2 (the sign is folded in during parsing).
/// </summary>
/// <param name="Name">The unit name (e.g. <c>m</c>, <c>s</c>, <c>km</c>).</param>
/// <param name="Exponent">The signed exponent (+1 for numerator, negative for denominator).</param>
/// <param name="Span">The source location of this unit atom.</param>
public sealed record UnitFactor(string Name, int Exponent, SourceSpan Span);
