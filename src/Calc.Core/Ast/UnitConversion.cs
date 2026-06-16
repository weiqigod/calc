namespace Calc.Core.Ast;

/// <summary>
/// A unit conversion (<c>10 ft =&gt; m</c>, spec §6): the value of
/// <see cref="Value"/> is re-expressed in <see cref="TargetUnit"/> by the
/// multiplicative scale ratio. Distinct from <see cref="UnitAttachment"/>: the
/// right side is a <em>target</em> unit, not an attached unit on a bare literal.
/// The target is parsed as a <see cref="UnitExpr"/> (the RHS of <c>=&gt;</c> is a
/// unit expression, not a value expression — engineering §4.1/§5.5).
/// </summary>
/// <param name="Value">The expression whose value is converted (the source).</param>
/// <param name="TargetUnit">The parsed target unit expression.</param>
public sealed record UnitConversion(Expr Value, UnitExpr TargetUnit) : Expr;
