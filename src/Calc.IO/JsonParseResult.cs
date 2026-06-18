using System.Collections.Immutable;

namespace Calc.IO;

/// <summary>
/// The outcome of parsing a JSON data file: the bindings to merge into the session
/// (in document order) and any non-fatal advisory warnings (skipped keys/shapes).
/// Parallels <see cref="CsvParseResult"/>.
/// </summary>
/// <remarks>
/// Shape 2 (plain object) and Shape 4 (number array) populate <see cref="Bindings"/>.
/// Shape 3 (tabular array of uniform objects) populates <see cref="Columns"/> and
/// renders as <c>"loaded N columns: ..."</c> to match the equivalent CSV (spec §11).
/// </remarks>
/// <param name="Bindings">Bindings in document order (shapes 2 and 4).</param>
/// <param name="Warnings">Advisory lines for skipped keys or whole-file skips.</param>
/// <param name="Columns">Column vectors from Shape 3 (tabular), or default for shapes 2/4.</param>
public sealed record JsonParseResult(
    ImmutableArray<ImportedBinding> Bindings,
    ImmutableArray<string> Warnings,
    ImmutableArray<ImportedColumn> Columns = default)
{
    /// <summary>Column vectors from a Shape 3 tabular load, or an empty array otherwise.</summary>
    public ImmutableArray<ImportedColumn> SafeColumns =>
        Columns.IsDefault ? ImmutableArray<ImportedColumn>.Empty : Columns;

    /// <summary>True when this result came from the Shape 3 tabular path (Columns was set).</summary>
    public bool IsColumnar => !Columns.IsDefault;
}
