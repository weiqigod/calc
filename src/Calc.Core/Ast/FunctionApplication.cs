namespace Calc.Core.Ast;

/// <summary>
/// A function applied to a single argument, e.g. <c>sqrt 49</c> or <c>abs(-42)</c>.
/// Application is left-associative and binds tighter than every operator, so a
/// multi-argument call <c>f x y</c> nests as <c>App(App(f, x), y)</c>. Both the
/// space-separated and parenthesised argument forms produce this same node.
/// </summary>
/// <param name="Callee">The function expression (an <see cref="Identifier"/> in
/// this slice; resolved to a builtin at evaluation).</param>
/// <param name="Argument">The single argument expression.</param>
/// <param name="CalleeSpan">The source span of the callee, for anchoring
/// undefined-function and domain errors at the function name.</param>
public sealed record FunctionApplication(Expr Callee, Expr Argument, SourceSpan CalleeSpan) : Expr;
