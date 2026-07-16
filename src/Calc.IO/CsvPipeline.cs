using System.Collections.Immutable;
using System.Globalization;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.IO;

/// <summary>
/// Parses delimited text (CSV or TSV) into typed column vectors.
/// This is a pure function over text — no I/O, no file system access.
/// Each numeric column becomes an <see cref="ImportedColumn"/> carrying a
/// <see cref="VectorValue"/> of <see cref="IntegerValue"/>, <see cref="ScalarValue"/>,
/// or <see cref="NaNValue"/> elements. Non-numeric columns are skipped and reported as
/// warnings. Duplicate sanitized names are disambiguated with <c>_2</c>, <c>_3</c>, …
/// suffixes.
/// </summary>
public static class CsvPipeline
{
    private const int MaxColumns = 1_000;

    /// <summary>
    /// Parses <paramref name="text"/> into one <see cref="ImportedColumn"/> per numeric
    /// header field. Non-numeric columns are skipped with a warning. Duplicate sanitized
    /// header names are disambiguated. Ragged rows (wrong column count) throw a
    /// <see cref="CalcError"/> with <see cref="ErrorKind.CsvParse"/>.
    /// </summary>
    /// <param name="text">The full file text (UTF-8, any line ending, optional BOM).</param>
    /// <param name="delimiter">Field separator: <c>','</c> for CSV, <c>'\t'</c> for TSV.</param>
    /// <returns>
    /// A <see cref="CsvParseResult"/> with numeric columns and advisory warnings.
    /// </returns>
    /// <exception cref="CalcError">
    /// Thrown with <see cref="ErrorKind.CsvParse"/> when a data row has a different
    /// column count than the header (1-based row number included in the message).
    /// </exception>
    public static CsvParseResult Process(string text, char delimiter)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new CsvParseResult(ImmutableArray<ImportedColumn>.Empty, ImmutableArray<string>.Empty);
        }

        // Step 1: Parse into rows using the RFC-4180 state machine (handles quoted fields,
        // BOM, mixed CRLF/LF).
        var rows = DelimitedTextReader.ReadRows(text, delimiter);

        if (rows.Count == 0)
        {
            return new CsvParseResult(ImmutableArray<ImportedColumn>.Empty, ImmutableArray<string>.Empty);
        }

        var header = rows[0];
        var colCount = header.Length;

        if (colCount > MaxColumns)
        {
            throw new CalcError(
                ErrorKind.CsvParse,
                SourceSpan.None,
                $"CSV has {colCount} columns, exceeding the maximum of {MaxColumns}");
        }

        // Step 2: Ragged-row check (1-based; header is row 1, first data row is row 2).
        for (var r = 1; r < rows.Count; r++)
        {
            if (rows[r].Length != colCount)
            {
                throw new CalcError(
                    ErrorKind.CsvParse,
                    SourceSpan.None,
                    $"at row {r + 1}: expected {colCount} columns, found {rows[r].Length}",
                    hint: "check for missing or extra delimiters on this row");
            }
        }

        // Step 3: Sanitize headers; substitute "column_{i+1}" for empty results.
        // Track which headers were renamed so we can emit a "renamed columns:" warning.
        var sanitizedNames = new string[colCount];
        var renamedPairs = new List<(string Raw, string Sanitized)>();

        for (var c = 0; c < colCount; c++)
        {
            var rawTrimmed = header[c].Trim();
            var sanitized = HeaderSanitizer.Sanitize(rawTrimmed);

            if (sanitized.Length == 0)
            {
                sanitized = $"column_{c + 1}";
            }

            sanitizedNames[c] = sanitized;

            // Track if the header was actually changed (trim doesn't count as a "rename")
            if (rawTrimmed != sanitized)
            {
                renamedPairs.Add((rawTrimmed, sanitized));
            }
        }

        // Step 4: Build column-major cell arrays (trimmed strings).
        var dataRowCount = rows.Count - 1; // excludes header
        var rawColumns = new string[colCount][];
        for (var c = 0; c < colCount; c++)
        {
            rawColumns[c] = new string[dataRowCount];
        }

        for (var r = 1; r < rows.Count; r++)
        {
            for (var c = 0; c < colCount; c++)
            {
                rawColumns[c][r - 1] = rows[r][c].Trim();
            }
        }

        // Step 5: Classify each column as numeric or non-numeric.
        // A column is numeric iff every non-empty cell parses as decimal.
        // A header-only file (0 data rows) is numeric (preserves Process_HeaderOnly_* behavior).
        var isNumeric = new bool[colCount];
        for (var c = 0; c < colCount; c++)
        {
            isNumeric[c] = true; // assume numeric until proven otherwise
            foreach (var cell in rawColumns[c])
            {
                if (string.IsNullOrWhiteSpace(cell)) continue; // empty cells are OK
                if (!decimal.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                {
                    isNumeric[c] = false;
                    break;
                }
            }
        }

        // Step 6: Collect skipped column names (non-numeric columns).
        var skippedNames = new List<string>();
        for (var c = 0; c < colCount; c++)
        {
            if (!isNumeric[c])
            {
                skippedNames.Add(sanitizedNames[c]);
            }
        }

        // Step 7: Disambiguate duplicate names among KEPT (numeric) columns.
        // Use a seen-set to track assigned names; for any collision, probe _2, _3, ... using
        // the base name (stripping any existing _N suffix) so that "value, value, value_2"
        // resolves to "value, value_2, value_3" (not "value, value_2, value_2_2").
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var finalNames = new string[colCount];
        var disambiguatedPairs = new List<(string Original, string Disambiguated)>();

        for (var c = 0; c < colCount; c++)
        {
            if (!isNumeric[c])
            {
                finalNames[c] = sanitizedNames[c]; // won't be used, but set for completeness
                continue;
            }

            var name = sanitizedNames[c];
            if (!seenNames.Contains(name))
            {
                seenNames.Add(name);
                finalNames[c] = name;
            }
            else
            {
                // Determine the base name: strip any trailing _N suffix so that "value_2"
                // probes as "value_3" not "value_2_2".
                var baseName = StripNumericSuffix(name);

                // Probe baseName_2, baseName_3, ... until we find a free slot.
                var suffix = 2;
                string candidate;
                do
                {
                    candidate = $"{baseName}_{suffix}";
                    suffix++;
                }
                while (seenNames.Contains(candidate));

                seenNames.Add(candidate);
                finalNames[c] = candidate;
                disambiguatedPairs.Add((name, candidate));
            }
        }

        // Step 8: Build the ImportedColumn list for numeric columns.
        var columnsBuilder = ImmutableArray.CreateBuilder<ImportedColumn>(colCount - skippedNames.Count);

        for (var c = 0; c < colCount; c++)
        {
            if (!isNumeric[c]) continue;

            var cells = rawColumns[c];

            // Determine per-column integer-vs-float by scanning non-empty cells.
            var isFloat = false;
            foreach (var cell in cells)
            {
                if (string.IsNullOrWhiteSpace(cell)) continue;
                if (cell.Contains('.') || cell.Contains('e') || cell.Contains('E'))
                {
                    isFloat = true;
                    break;
                }
            }

            // Build elements.
            var elemBuilder = ImmutableArray.CreateBuilder<CalcValue>(cells.Length);
            foreach (var cell in cells)
            {
                if (string.IsNullOrWhiteSpace(cell))
                {
                    elemBuilder.Add(new NaNValue());
                    continue;
                }

                decimal.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed);
                CalcValue element = isFloat
                    ? new ScalarValue(parsed, IsFloat: true)
                    : new IntegerValue((long)parsed);

                elemBuilder.Add(element);
            }

            var vector = new VectorValue(elemBuilder.MoveToImmutable());
            columnsBuilder.Add(new ImportedColumn(finalNames[c], vector));
        }

        // Step 9: Assemble warnings in the specified order:
        // 1. skipped non-numeric columns
        // 2. renamed duplicate columns
        // 3. renamed headers (sanitization)
        var warningsBuilder = ImmutableArray.CreateBuilder<string>();

        if (skippedNames.Count > 0)
        {
            var noun = skippedNames.Count == 1 ? "non-numeric column" : "non-numeric columns";
            warningsBuilder.Add($"skipped {skippedNames.Count} {noun}: {string.Join(", ", skippedNames)}");
        }

        if (disambiguatedPairs.Count > 0)
        {
            var pairs = string.Join(", ", disambiguatedPairs.Select(p => $"{p.Original} -> {p.Disambiguated}"));
            warningsBuilder.Add($"renamed duplicate columns: {pairs}");
        }

        if (renamedPairs.Count > 0)
        {
            var pairs = string.Join(", ", renamedPairs.Select(p => $"\"{p.Raw}\" -> {p.Sanitized}"));
            warningsBuilder.Add($"warning: renamed columns: {pairs}");
        }

        return new CsvParseResult(columnsBuilder.ToImmutable(), warningsBuilder.ToImmutable());
    }

    // Strips a trailing _N numeric suffix from a name so that duplicate probing uses the
    // base name as the stem. E.g. "value_2" → "value", "sensor_id_3" → "sensor_id".
    // If the name has no numeric suffix, returns the name unchanged.
    private static string StripNumericSuffix(string name)
    {
        var lastUnderscore = name.LastIndexOf('_');
        if (lastUnderscore < 0 || lastUnderscore == name.Length - 1)
            return name;

        var suffix = name.AsSpan(lastUnderscore + 1);
        foreach (var ch in suffix)
        {
            if (!char.IsAsciiDigit(ch)) return name;
        }

        return name[..lastUnderscore];
    }
}
