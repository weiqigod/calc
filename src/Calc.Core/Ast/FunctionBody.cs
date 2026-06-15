using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// The body of a single-line function: zero or more local <c>let</c> bindings
/// followed by a single return expression (spec §8 "the last expression in the
/// body is the return value"). On one line the locals and the return are
/// separated by <c>;</c>: <c>let y = x * 2; y + 1</c> parses to one local binding
/// and the return expression <c>y + 1</c>. Local bindings are scoped to the body
/// and do not leak (the evaluator binds them onto a copy of the closure
/// environment).
/// </summary>
/// <param name="Locals">Local <c>let</c> bindings, in source order.</param>
/// <param name="Return">The return expression (the body's value).</param>
public sealed record FunctionBody(
    ImmutableArray<LetBinding> Locals,
    Expr Return);
