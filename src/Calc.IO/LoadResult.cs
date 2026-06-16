using System.Collections.Immutable;
using Calc.Core.Errors;

namespace Calc.IO;

/// <summary>
/// The outcome of loading a <c>.calc</c> script into a session. Carries the names the
/// load introduced or changed (for the "loaded N bindings: ..." line), and — on a
/// partial load — the first <see cref="CalcError"/> that stopped execution (for the
/// "K of N bindings loaded (stopped at first error)" message).
/// Pure data: the REPL decides how to render it.
/// </summary>
/// <param name="Names">
/// Binding names introduced or shadowed by the load, in alphabetical order.
/// </param>
/// <param name="Error">The error that halted a partial load, or <see langword="null"/>.</param>
public sealed record LoadResult(
    ImmutableArray<string> Names,
    CalcError? Error)
{
    /// <summary>Whether the load completed without any script error.</summary>
    public bool Succeeded => Error is null;
}
