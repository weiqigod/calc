using System.Collections.Immutable;
using Calc.Core.Errors;

namespace Calc.IO;

/// <summary>
/// The outcome of loading a file (a <c>.calc</c> script or a data file such as
/// CSV/TSV/JSON) into a session.
/// For a <c>.calc</c> script: carries the names introduced or changed (for the
/// "loaded N bindings: ..." line), and — on a partial load — the first
/// <see cref="CalcError"/> that stopped execution.
/// For a CSV/TSV data load or a JSON Shape 3 (tabular) load: carries the imported
/// <see cref="Columns"/> (each with a name and element count), advisory
/// <see cref="Warnings"/>, and no <see cref="Error"/> in the happy path.
/// For a JSON Shape 2 (plain object) or Shape 4 (number array) load: carries the
/// imported <see cref="Bindings"/> (scalars, vectors, matrices, complex, boolean),
/// advisory <see cref="Warnings"/>, and no error in the happy path.
/// Pure data: the REPL decides how to render it.
/// </summary>
/// <param name="Names">
/// Binding names introduced or shadowed by the load, in alphabetical order.
/// Empty for data loads.
/// </param>
/// <param name="Error">The error that halted a partial load, or <see langword="null"/>.</param>
/// <param name="Columns">
/// Columns imported from a CSV/TSV file, or the default (empty) array for JSON/script loads.
/// </param>
/// <param name="Warnings">
/// Non-fatal advisory lines from a data load (renamed headers, skipped keys, etc.),
/// or the default array for a script load.
/// Use <see cref="SafeWarnings"/> to avoid null-checking the default state.
/// </param>
/// <param name="Bindings">
/// Bindings imported from a JSON file, or the default (empty) array for CSV/TSV/script loads.
/// Use <see cref="SafeBindings"/> to avoid null-checking the default state.
/// </param>
public sealed record LoadResult(
    ImmutableArray<string> Names,
    CalcError? Error,
    ImmutableArray<ImportedColumn> Columns = default,
    ImmutableArray<string> Warnings = default,
    ImmutableArray<ImportedBinding> Bindings = default)    // JSON (non-column) data load
{
    /// <summary>Whether the load completed without any script error.</summary>
    public bool Succeeded => Error is null;

    /// <summary>Whether this is a data-file load (CSV/TSV columns OR JSON bindings).</summary>
    // true when Columns OR Bindings was explicitly initialized by the data-load path.
    // The .calc script path leaves both at their default (uninitialized) values.
    public bool IsDataLoad => !Columns.IsDefault || !Bindings.IsDefault;

    /// <summary>True specifically for a binding-shaped data load (JSON).</summary>
    public bool IsBindingLoad => !Bindings.IsDefault;

    /// <summary>
    /// Non-fatal advisories from a data load (renamed/skipped/duplicate columns),
    /// or an empty array for a script load. Never the default (uninitialized) array.
    /// </summary>
    public ImmutableArray<string> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<string>.Empty : Warnings;

    /// <summary>Bindings from a JSON load, or an empty array otherwise.</summary>
    public ImmutableArray<ImportedBinding> SafeBindings =>
        Bindings.IsDefault ? ImmutableArray<ImportedBinding>.Empty : Bindings;
}
