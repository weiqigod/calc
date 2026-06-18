using System.Collections.Immutable;

namespace Calc.IO;

/// <summary>
/// The outcome of parsing a JSON data file: the bindings to merge into the session
/// (in document order) and any non-fatal advisory warnings (skipped keys/shapes).
/// Parallels <see cref="CsvParseResult"/>.
/// </summary>
/// <param name="Bindings">Bindings in document order.</param>
/// <param name="Warnings">Advisory lines for skipped keys or whole-file skips.</param>
public sealed record JsonParseResult(
    ImmutableArray<ImportedBinding> Bindings,
    ImmutableArray<string> Warnings);
