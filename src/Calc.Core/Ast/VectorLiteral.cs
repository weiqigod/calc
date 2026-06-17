using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A vector literal <c>[e1, e2, …]</c> (spec §7). Empty for <c>[]</c>.
/// </summary>
public sealed record VectorLiteral(ImmutableArray<Expr> Elements) : Expr;
