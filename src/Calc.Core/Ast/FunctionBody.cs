using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// The body of a function: zero or more body statements (local <c>let</c>
/// bindings and nested <see cref="FunctionDefinition"/>s, in source order)
/// followed by a single return expression (spec §8 "the last expression in the
/// body is the return value"). Body statements are scoped to the body and do not
/// leak — the evaluator binds them onto a child of the closure environment that is
/// discarded once the return is computed. Nested functions are therefore callable
/// only within the body.
/// </summary>
/// <param name="Statements">Body statements (each a <see cref="LetBinding"/> or a
/// <see cref="FunctionDefinition"/>), in source order.</param>
/// <param name="Return">The return expression (the body's value).</param>
public sealed record FunctionBody(
    ImmutableArray<Expr> Statements,
    Expr Return);
