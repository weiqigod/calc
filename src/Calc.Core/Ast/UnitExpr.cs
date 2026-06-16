using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A compound unit expression <c>UnitAtom (('*'|'/') UnitAtom)*</c> (engineering §6.3).
/// Carries the verbatim source text in <see cref="DisplayName"/> for output and the
/// factor list for dimension computation.
/// </summary>
/// <param name="Factors">The ordered list of unit factors (each carries its sign in the exponent).</param>
/// <param name="DisplayName">The verbatim source text of the unit expression (e.g. <c>m/s^2</c>).</param>
public sealed record UnitExpr(ImmutableArray<UnitFactor> Factors, string DisplayName) : Expr;
