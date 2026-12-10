using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A record literal expression <c>{ key: expr, ... }</c>. Field names are unique
/// identifiers preserved in insertion order.
/// </summary>
/// <param name="Fields">The ordered field definitions.</param>
public sealed record RecordLiteral(
    ImmutableArray<(string Key, Expr Value, SourceSpan KeySpan)> Fields) : Expr;
