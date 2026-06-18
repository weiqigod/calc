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
/// element count), advisory <see cref="Warnings"/> (renamed/skipped/duplicate columns),
/// and no <see cref="Error"/> in the happy path.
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
/// <param name="Warnings">
/// Non-fatal advisory lines from a data load (renamed headers, skipped non-numeric
/// columns, duplicate-name disambiguation), or the default array for a script load.
/// Use <see cref="SafeWarnings"/> to avoid null-checking the default state.
/// </param>
public sealed record LoadResult(
    ImmutableArray<string> Names,
    CalcError? Error,
    ImmutableArray<ImportedColumn> Columns = default,
    ImmutableArray<string> Warnings = default)
{
    /// <summary>Whether the load completed without any script error.</summary>
    public bool Succeeded => Error is null;

    /// <summary>Whether this is a data-file load (CSV/TSV) as opposed to a .calc script load.</summary>
    // true when Columns was explicitly initialized by the data-load path (even if the result
    // has zero columns, e.g. an empty CSV file). The .calc script path leaves Columns at its
    // default (uninitialized) value. We test IsDefault, NOT IsDefaultOrEmpty, so that a
    // zero-column data load still renders with the "columns" noun rather than falling through
    // to the script-load branch.
    public bool IsDataLoad => !Columns.IsDefault;

    /// <summary>
    /// Non-fatal advisories from a data load (renamed/skipped/duplicate columns),
    /// or an empty array for a script load. Never the default (uninitialized) array.
    /// </summary>
    public ImmutableArray<string> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<string>.Empty : Warnings;
}
