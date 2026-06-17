namespace Calc.Core.Ast;

/// <summary>
/// A range expression <c>start..end</c> or step range <c>start..step..end</c>
/// (spec §7, §20; engineering §AST). <see cref="Step"/> is the optional MIDDLE
/// operand (null for the two-operand form, defaulting to step 1 at evaluation).
/// Produced both inside brackets (<c>[1..5]</c>) and as the bare infix form
/// (<c>1..5</c>); the evaluator materialises it to a <see cref="Types.VectorValue"/>.
/// Note: the constructor order is (Start, Step, End) — the step is the middle
/// operand, matching the surface syntax <c>a..s..b</c>.
/// </summary>
public sealed record RangeLiteral(Expr Start, Expr? Step, Expr End) : Expr;
