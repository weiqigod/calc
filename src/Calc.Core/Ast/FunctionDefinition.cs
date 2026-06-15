using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A single-line function definition (<c>let f x y = body</c>). Evaluating it is
/// silent — like a value <see cref="LetBinding"/>, it adds a name to the
/// environment (bound to a <see cref="Types.FunctionValue"/>) and produces no
/// output. Parameterless <c>let</c> remains a <see cref="LetBinding"/>; this node
/// is produced only when at least one parameter is present.
/// </summary>
/// <param name="Name">The function name.</param>
/// <param name="Parameters">The positional parameter names (≥ 1).</param>
/// <param name="Body">The body block.</param>
public sealed record FunctionDefinition(
    string Name,
    ImmutableArray<string> Parameters,
    FunctionBody Body) : Expr;
