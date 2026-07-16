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
/// <param name="PerformanceWarnings">
/// Advisory spec §17 performance notes (e.g. file size over 10 MB), or the default array
/// when no threshold was crossed. Use <see cref="SafePerformanceWarnings"/> to avoid null-checking.
/// These are routed to stderr by the CLI without affecting the exit code (P5-011).
/// </param>
/// <param name="EvaluationWarnings">
/// Non-fatal warnings raised while evaluating a calc script, including warnings carried
/// through nested script and data-file loads.
/// </param>
public sealed record LoadResult(
    ImmutableArray<string> Names,
    CalcError? Error,
    ImmutableArray<ImportedColumn> Columns = default,
    ImmutableArray<string> Warnings = default,
    ImmutableArray<ImportedBinding> Bindings = default,    // JSON (non-column) data load
    ImmutableArray<CalcWarning> PerformanceWarnings = default,  // P5-011: §17 advisory notes
    ImmutableArray<CalcWarning> EvaluationWarnings = default)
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

    /// <summary>
    /// Advisory spec §17 performance notes (file-size threshold). Never affects exit code.
    /// Never the default (uninitialized) array — use in place of <see cref="PerformanceWarnings"/>
    /// to avoid IsDefault checks.
    /// </summary>
    public ImmutableArray<CalcWarning> SafePerformanceWarnings =>
        PerformanceWarnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : PerformanceWarnings;

    /// <summary>Script-evaluation warnings as a never-default array.</summary>
    public ImmutableArray<CalcWarning> SafeEvaluationWarnings =>
        EvaluationWarnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : EvaluationWarnings;
}
