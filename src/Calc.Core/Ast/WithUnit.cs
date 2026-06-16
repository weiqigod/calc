namespace Calc.Core.Ast;

/// <summary>
/// The <c>withUnit UNIT VALUE</c> special form (spec §1663-1671): stamps
/// <see cref="Unit"/> onto the dimensionless <see cref="Value"/> with no magnitude
/// change (it asserts the value is already in that unit, it does not convert).
/// Syntactically special: the first argument is parsed as a <see cref="UnitExpr"/>
/// (like the RHS of <c>=&gt;</c>), not as a value/variable lookup, so
/// <c>withUnit K 20.1</c> reads <c>K</c> as kelvin, not an identifier.
/// </summary>
/// <param name="Unit">The parsed unit expression to attach.</param>
/// <param name="Value">The (expected dimensionless) value expression.</param>
public sealed record WithUnit(UnitExpr Unit, Expr Value) : Expr;
