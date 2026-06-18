using System.Collections.Immutable;
using Calc.Core.Errors;

namespace Calc.IO;

/// <summary>
/// The outcome of loading a file (a <c>.calc</c> script or a data file such as CSV/TSV)
/// into a session.
/// For a <c>.calc</c> script: carries the names introduced or changed (for the
/// "loaded N bindings: ..." line), and — on a partial load — the first
/// <see cref="CalcError"/> that stopped execution.
/// For a data load: carries the imported <see cref="Columns"/> (each with a name and
/// element count) and no <see cref="Error"/> in the happy path.
/// Pure data: the REPL decides how to render it.
/// </summary>
/// <param name="Names">
/// Binding names introduced or shadowed by the load, in alphabetical order.
/// Empty for data loads (columns are carried in <see cref="Columns"/> instead).
/// </param>
/// <param name="Error">The error that halted a partial load, or <see langword="null"/>.</param>
/// <param name="Columns">
/// Columns imported from a data file (CSV/TSV), or the default (empty) array for a
/// <c>.calc</c> script load.
/// </param>
public sealed record LoadResult(
    ImmutableArray<string> Names,
    CalcError? Error,
    ImmutableArray<ImportedColumn> Columns = default)
{
    /// <summary>Whether the load completed without any script error.</summary>
    public bool Succeeded => Error is null;

    /// <summary>Whether this is a data-file load (CSV/TSV) as opposed to a .calc script load.</summary>
    public bool IsDataLoad => !Columns.IsDefault && !Columns.IsEmpty || IsEmptyDataLoad;

    // A data load with zero columns (e.g. header-only CSV) still reports IsDataLoad = true.
    private bool IsEmptyDataLoad => !Columns.IsDefault && Columns.IsEmpty;
}
