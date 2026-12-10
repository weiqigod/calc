namespace Calc.Core.Ast;

/// <summary>
/// A postfix record field access expression <c>target.field</c>.
/// </summary>
/// <param name="Target">The expression expected to evaluate to a record.</param>
/// <param name="FieldName">The accessed field name.</param>
/// <param name="FieldSpan">The source span of the field identifier (for error anchoring).</param>
public sealed record FieldAccess(Expr Target, string FieldName, SourceSpan FieldSpan) : Expr;
