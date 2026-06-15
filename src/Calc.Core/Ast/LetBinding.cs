namespace Calc.Core.Ast;

/// <summary>
/// A single-line value binding (<c>let name = value</c>). Parameterised function
/// bindings (<c>let f x = ...</c>) arrive in a later slice, so this node carries
/// no parameter list yet. Evaluating a binding is silent — it adds the name to the
/// environment and produces no output.
/// </summary>
/// <param name="Name">The bound name.</param>
/// <param name="Value">The right-hand-side expression, evaluated in the
/// environment that exists <em>before</em> this binding is added.</param>
public sealed record LetBinding(string Name, Expr Value) : Expr;
