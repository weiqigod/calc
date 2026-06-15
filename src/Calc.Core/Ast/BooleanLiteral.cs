namespace Calc.Core.Ast;

/// <summary>A boolean literal (<c>true</c> or <c>false</c>).</summary>
/// <param name="Value">The literal's boolean value.</param>
public sealed record BooleanLiteral(bool Value) : Expr;
