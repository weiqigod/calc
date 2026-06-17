using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A matrix literal <c>[r1; r2; …]</c> where each row is a list of element
/// expressions (spec §7, grammar §2153). Distinct from <see cref="VectorLiteral"/>:
/// the parser produces a <see cref="MatrixLiteral"/> only when a <c>;</c> row
/// separator appears inside the brackets. Ragged rows are a runtime
/// dimension-mismatch error, not a parse error.
/// </summary>
public sealed record MatrixLiteral(ImmutableArray<ImmutableArray<Expr>> RowsExprs) : Expr;
