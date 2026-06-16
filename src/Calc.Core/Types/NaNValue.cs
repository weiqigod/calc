namespace Calc.Core.Types;

/// <summary>
/// The floating-point "not a number" value. Arises from a <c>NaN</c> literal
/// (and, in later phases, from CSV empty cells). It propagates through every
/// arithmetic operation (any arithmetic involving NaN yields NaN) and follows
/// IEEE comparison rules: <c>NaN == NaN</c> is <see langword="false"/>,
/// <c>NaN != NaN</c> is <see langword="true"/>, and every ordering comparison
/// against NaN is <see langword="false"/> (spec §"Special Values").
/// </summary>
public sealed record NaNValue : CalcValue;
