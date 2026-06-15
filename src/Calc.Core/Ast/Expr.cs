namespace Calc.Core.Ast;

/// <summary>
/// Base type for every node in the expression tree. Each node carries the
/// <see cref="Span"/> of source it was produced from, for error reporting.
/// </summary>
public abstract record Expr
{
    /// <summary>The source location this node spans.</summary>
    public SourceSpan Span { get; init; }
}
