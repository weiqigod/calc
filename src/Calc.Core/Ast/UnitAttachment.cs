namespace Calc.Core.Ast;

/// <summary>
/// A value with a postfix unit (<c>5 m</c>, <c>(f 5) m</c>). Distinct from
/// <see cref="BinaryOp"/>/<c>Mul</c>: different precedence (bp 24) and semantics
/// (engineering §2.4 decision 1). The unit is realised as a postfix in the
/// precedence loop so function application (bp 30) binds tighter: <c>f 5 m</c>
/// parses as <c>(f 5) m</c>, not <c>f (5 m)</c> (P2-003).
/// </summary>
/// <param name="Value">The value expression the unit is attached to (a
/// <see cref="NumberLiteral"/> for bare literals; a <see cref="FunctionApplication"/>
/// when a unit follows a function call as in <c>sqrt 4 m</c>).</param>
/// <param name="Unit">The parsed unit expression.</param>
public sealed record UnitAttachment(Expr Value, UnitExpr Unit) : Expr;
