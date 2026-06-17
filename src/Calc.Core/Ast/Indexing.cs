namespace Calc.Core.Ast;

/// <summary>
/// A postfix index <c>collection[index]</c> (0-based, spec §7). Single index in
/// this slice; matrix multi-index (<c>M[0,1]</c>) is deferred.
/// </summary>
public sealed record Indexing(Expr Collection, Expr Index) : Expr;
