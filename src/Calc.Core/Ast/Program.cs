using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A whole parsed program: a sequence of statements in source order. In this
/// slice every statement is a bare <see cref="Expr"/>; later phases add bindings
/// and other statement forms. Empty statements (redundant or trailing separators)
/// are dropped during parsing, so this list holds only evaluable statements.
/// </summary>
/// <param name="Statements">The program's statements, in source order.</param>
public sealed record Program(ImmutableArray<Expr> Statements) : Expr;
