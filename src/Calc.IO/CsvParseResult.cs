using System.Collections.Immutable;

namespace Calc.IO;

/// <summary>
/// The outcome of parsing a CSV/TSV document: the numeric columns that became
/// bindings, plus non-fatal advisories (renamed headers, skipped non-numeric columns,
/// duplicate-name disambiguation) to surface to the user.
/// </summary>
/// <param name="Columns">Numeric columns, in header order, with sanitized/disambiguated names.</param>
/// <param name="Warnings">Human-readable advisory lines, already formatted
/// (e.g. <c>skipped 1 non-numeric column: location</c>).</param>
public sealed record CsvParseResult(
    ImmutableArray<ImportedColumn> Columns,
    ImmutableArray<string> Warnings);
