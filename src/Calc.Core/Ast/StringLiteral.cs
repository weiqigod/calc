namespace Calc.Core.Ast;

/// <summary>A string literal (e.g. <c>"hello"</c>). Carries the unquoted content.</summary>
/// <param name="Value">The literal's string content, without the surrounding quotes.</param>
public sealed record StringLiteral(string Value) : Expr;
