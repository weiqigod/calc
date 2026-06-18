using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A list comprehension <c>[body for v in src {, for v2 in src2} [if pred]]</c>
/// (spec §7, §11; engineering §14.3). Each <see cref="ComprehensionClause"/> binds its
/// variable to successive elements of a vector/range source in a CHILD scope, so loop
/// variables are local and never leak to the enclosing environment. Inner clauses see outer
/// loop variables; <see cref="Filter"/> and <see cref="Body"/> see all of them. Produces a
/// <see cref="Types.VectorValue"/>; matrix-producing comprehensions are deferred.
/// </summary>
public sealed record Comprehension(
    Expr Body,
    ImmutableArray<ComprehensionClause> Clauses,
    Expr? Filter) : Expr;

/// <summary>
/// One <c>for VAR in SOURCE</c> clause of a <see cref="Comprehension"/>.
/// Not an <see cref="Expr"/> — it is never evaluated standalone.
/// </summary>
/// <param name="Variable">The name of the loop variable bound by this clause (e.g. <c>x</c>).</param>
/// <param name="Source">The source expression that produces the values to iterate over (a range or vector).</param>
public sealed record ComprehensionClause(string Variable, Expr Source);
