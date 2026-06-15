namespace Calc.Core.Ast;

/// <summary>
/// A reference to a bound name. Resolved against the environment at evaluation;
/// an unbound name raises a <see cref="Errors.ErrorKind.Undefined"/> error.
/// </summary>
/// <param name="Name">The identifier's text.</param>
public sealed record Identifier(string Name) : Expr;
