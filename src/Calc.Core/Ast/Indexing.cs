namespace Calc.Core.Ast;

/// <summary>
/// A postfix index <c>collection[index]</c> (0-based, spec §7). For matrices a
/// second index is supplied (<c>M[row, col]</c>); <see cref="SecondIndex"/> is
/// <see langword="null"/> for ordinary 1-D vector indexing.
/// </summary>
public sealed record Indexing(Expr Collection, Expr Index, Expr? SecondIndex = null) : Expr;
