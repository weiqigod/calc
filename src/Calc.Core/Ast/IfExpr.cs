namespace Calc.Core.Ast;

/// <summary>
/// An <c>if</c>/<c>then</c>/<c>else</c> conditional expression. Both branches are
/// mandatory (no dangling <c>else</c>, spec §9). Evaluates <see cref="Condition"/>
/// — which must be a boolean — then returns the value of the chosen branch; the
/// untaken branch is not evaluated. Else-if chaining is just an <see cref="IfExpr"/>
/// in the <see cref="Else"/> position.
/// </summary>
/// <param name="Condition">The boolean condition.</param>
/// <param name="Then">The branch taken when the condition is true.</param>
/// <param name="Else">The branch taken when the condition is false.</param>
public sealed record IfExpr(Expr Condition, Expr Then, Expr Else) : Expr;
