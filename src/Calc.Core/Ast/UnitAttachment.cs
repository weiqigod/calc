namespace Calc.Core.Ast;

/// <summary>
/// A value with a postfix unit (<c>5 m</c>). Distinct from <see cref="BinaryOp"/>/<c>Mul</c>:
/// different precedence (bp 24) and semantics (engineering §2.4 decision 1).
/// The unit is attached only to number literals in this slice; the
/// function-application-vs-unit ambiguity (<c>f 5 m</c>) is handled in P2-003.
/// </summary>
/// <param name="Value">The number literal the unit is attached to.</param>
/// <param name="Unit">The parsed unit expression.</param>
public sealed record UnitAttachment(Expr Value, UnitExpr Unit) : Expr;
