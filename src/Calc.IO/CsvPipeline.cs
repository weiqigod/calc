using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.IO;

/// <summary>
/// Parses delimited text (CSV or TSV) into typed column vectors in a single streaming
/// span pass without materializing intermediate per-cell strings or boxed value records.
/// This is a pure function over text — no I/O, no file system access.
/// Each numeric column becomes an <see cref="ImportedColumn"/> carrying a packed
/// <see cref="VectorValue"/> (<see cref="long"/> or <see cref="decimal"/> with a lazy
/// NaN bitset). Non-numeric columns are skipped and reported as warnings. Duplicate
/// sanitized names are disambiguated with <c>_2</c>, <c>_3</c>, … suffixes.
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

        var span = text.AsSpan();
        var pos = span.Length > 0 && span[0] == '\uFEFF' ? 1 : 0;
        if (pos >= span.Length)
        {
            return new CsvParseResult(ImmutableArray<ImportedColumn>.Empty, ImmutableArray<string>.Empty);
        }

        var quoteScratch = new StringBuilder();
        var header = ReadHeaderRow(span, ref pos, delimiter, quoteScratch);
        if (header.Count == 0)
        {
            return new CsvParseResult(ImmutableArray<ImportedColumn>.Empty, ImmutableArray<string>.Empty);
        }

        var colCount = header.Count;
        if (colCount > MaxColumns)
        {
            throw new CalcError(
                ErrorKind.CsvParse,
                SourceSpan.None,
                $"CSV has {colCount} columns, exceeding the maximum of {MaxColumns}");
        }

        // Step 1: Sanitize headers; substitute "column_{i+1}" for empty results.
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

            if (rawTrimmed != sanitized)
            {
                renamedPairs.Add((rawTrimmed, sanitized));
            }
        }

        // Estimate row count in <1ms via SIMD newline count so column arrays rarely resize.
        var remaining = span[pos..];
        var newlineCount = remaining.Count('\n');
        var crCount = newlineCount == 0 ? remaining.Count('\r') : 0;
        var estimatedRows = Math.Max(0, newlineCount > 0 ? newlineCount : crCount);
        if (remaining.Length > 0 && remaining[^1] is not ('\n' or '\r'))
        {
            estimatedRows++;
        }

        var initialCap = Math.Clamp(estimatedRows, 4, 2_000_000);
        var accumulators = new ColumnAccumulator[colCount];
        for (var c = 0; c < colCount; c++)
        {
            accumulators[c] = new ColumnAccumulator(initialCap);
        }

        // Step 2: Single-pass streaming parse of all data rows with ragged-row checking.
        var dataRowCount = 0;
        var rowNumber = 1; // header is row 1; first data row is row 2

        while (pos < span.Length)
        {
            rowNumber++;
            var fieldIndex = 0;
            var rowEnded = false;

            while (!rowEnded)
            {
                var field = ReadNextField(span, ref pos, delimiter, quoteScratch, out rowEnded);
                if (fieldIndex < colCount)
                {
                    accumulators[fieldIndex].AddCell(field, dataRowCount);
                }

                fieldIndex++;
            }

            if (fieldIndex != colCount)
            {
                throw new CalcError(
                    ErrorKind.CsvParse,
                    SourceSpan.None,
                    $"at row {rowNumber}: expected {colCount} columns, found {fieldIndex}",
                    hint: "check for missing or extra delimiters on this row");
            }

            dataRowCount++;
        }

        // Step 3: Collect skipped column names (non-numeric columns).
        var skippedNames = new List<string>();
        for (var c = 0; c < colCount; c++)
        {
            if (!accumulators[c].IsNumeric)
            {
                skippedNames.Add(sanitizedNames[c]);
            }
        }

        // Step 4: Disambiguate duplicate names among KEPT (numeric) columns.
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var finalNames = new string[colCount];
        var disambiguatedPairs = new List<(string Original, string Disambiguated)>();

        for (var c = 0; c < colCount; c++)
        {
            if (!accumulators[c].IsNumeric)
            {
                finalNames[c] = sanitizedNames[c];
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
                var baseName = StripNumericSuffix(name);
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

        // Step 5: Materialize packed numeric VectorValues for kept columns.
        var columnsBuilder = ImmutableArray.CreateBuilder<ImportedColumn>(colCount - skippedNames.Count);
        for (var c = 0; c < colCount; c++)
        {
            if (!accumulators[c].IsNumeric)
            {
                continue;
            }

            var vector = accumulators[c].ToPackedVector(dataRowCount);
            columnsBuilder.Add(new ImportedColumn(finalNames[c], vector));
        }

        // Step 6: Assemble warnings in the specified order:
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

    private static List<string> ReadHeaderRow(
        ReadOnlySpan<char> span,
        ref int pos,
        char delimiter,
        StringBuilder scratch)
    {
        var fields = new List<string>();
        var rowEnded = false;
        while (!rowEnded)
        {
            var field = ReadNextField(span, ref pos, delimiter, scratch, out rowEnded);
            fields.Add(field.ToString());
            if (fields.Count > MaxColumns + 1)
            {
                break; // will be caught by the MaxColumns check immediately after
            }
        }

        return fields;
    }

    // Reads one RFC-4180 field from span starting at pos. Unquoted fields (the common case)
    // are sliced directly via SIMD IndexOfAny with zero allocations. Quoted fields without
    // escaped quotes are also sliced directly; only fields with "" escapes use scratch.
    private static ReadOnlySpan<char> ReadNextField(
        ReadOnlySpan<char> span,
        ref int pos,
        char delimiter,
        StringBuilder scratch,
        out bool rowEnded)
    {
        if (pos >= span.Length)
        {
            rowEnded = true;
            return ReadOnlySpan<char>.Empty;
        }

        if (span[pos] == '"')
        {
            return ReadQuotedField(span, ref pos, delimiter, scratch, out rowEnded);
        }

        var start = pos;
        var rest = span[start..];
        var offset = rest.IndexOfAny(delimiter, '\r', '\n');
        if (offset < 0)
        {
            pos = span.Length;
            rowEnded = true;
            return rest;
        }

        var field = rest[..offset];
        var sep = rest[offset];
        pos = start + offset + 1;

        if (sep == delimiter)
        {
            rowEnded = false;
        }
        else
        {
            if (sep == '\r' && pos < span.Length && span[pos] == '\n')
            {
                pos++;
            }

            rowEnded = true;
        }

        return field;
    }

    private static ReadOnlySpan<char> ReadQuotedField(
        ReadOnlySpan<char> span,
        ref int pos,
        char delimiter,
        StringBuilder scratch,
        out bool rowEnded)
    {
        pos++; // consume opening '"'
        var contentStart = pos;
        var hasEscapes = false;

        while (pos < span.Length)
        {
            var ch = span[pos];
            if (ch == '"')
            {
                if (pos + 1 < span.Length && span[pos + 1] == '"')
                {
                    // Escaped quote (""): switch to scratch builder on first escape.
                    if (!hasEscapes)
                    {
                        scratch.Clear();
                        scratch.Append(span[contentStart..pos]);
                        hasEscapes = true;
                    }

                    scratch.Append('"');
                    pos += 2;
                    continue;
                }

                // Closing quote.
                var endOfContent = pos;
                pos++; // consume closing '"'

                if (pos >= span.Length)
                {
                    rowEnded = true;
                    return hasEscapes ? scratch.ToString().AsSpan() : span[contentStart..endOfContent];
                }

                var next = span[pos];
                if (next == delimiter)
                {
                    pos++;
                    rowEnded = false;
                    return hasEscapes ? scratch.ToString().AsSpan() : span[contentStart..endOfContent];
                }

                if (next == '\n')
                {
                    pos++;
                    rowEnded = true;
                    return hasEscapes ? scratch.ToString().AsSpan() : span[contentStart..endOfContent];
                }

                if (next == '\r')
                {
                    pos++;
                    if (pos < span.Length && span[pos] == '\n')
                    {
                        pos++;
                    }

                    rowEnded = true;
                    return hasEscapes ? scratch.ToString().AsSpan() : span[contentStart..endOfContent];
                }

                // Non-standard trailing garbage after closing quote: treat remaining chars as unquoted.
                if (!hasEscapes)
                {
                    scratch.Clear();
                    scratch.Append(span[contentStart..endOfContent]);
                    hasEscapes = true;
                }

                var tailStart = pos;
                var tailOffset = span[tailStart..].IndexOfAny(delimiter, '\r', '\n');
                if (tailOffset < 0)
                {
                    scratch.Append(span[tailStart..]);
                    pos = span.Length;
                    rowEnded = true;
                    return scratch.ToString().AsSpan();
                }

                scratch.Append(span.Slice(tailStart, tailOffset));
                var sep = span[tailStart + tailOffset];
                pos = tailStart + tailOffset + 1;
                if (sep == delimiter)
                {
                    rowEnded = false;
                }
                else
                {
                    if (sep == '\r' && pos < span.Length && span[pos] == '\n')
                    {
                        pos++;
                    }

                    rowEnded = true;
                }

                return scratch.ToString().AsSpan();
            }

            if (hasEscapes)
            {
                scratch.Append(ch);
            }

            pos++;
        }

        // Unclosed quoted field at EOF.
        rowEnded = true;
        return hasEscapes ? scratch.ToString().AsSpan() : span[contentStart..];
    }

    // Strips a trailing _N numeric suffix from a name so that duplicate probing uses the
    // base name as the stem. E.g. "value_2" → "value", "sensor_id_3" → "sensor_id".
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

    // Per-column accumulator that starts in compact Int64 mode (8 bytes/cell), promotes to
    // Decimal mode (16 bytes/cell) on the first fractional/exponent/overflow cell, tracks
    // missing cells in a lazy 1-bit-per-row NaN bitset, and drops storage immediately if a
    // non-numeric cell disqualifies the column.
    private sealed class ColumnAccumulator
    {
        private long[]? _longs;
        private decimal[]? _decimals;
        private ulong[]? _nanBits;
        private int _nanCount;
        private bool _isDecimal;
        private bool _isFloat;
        private bool _isNumeric = true;

        public ColumnAccumulator(int initialCapacity)
        {
            _longs = new long[Math.Max(4, initialCapacity)];
        }

        public bool IsNumeric => _isNumeric;

        public void AddCell(ReadOnlySpan<char> rawField, int rowIndex)
        {
            if (!_isNumeric)
            {
                return;
            }

            var cell = rawField.Trim();
            if (cell.IsEmpty)
            {
                EnsureCapacity(rowIndex + 1);
                MarkNaN(rowIndex);
                return;
            }

            if (!_isDecimal)
            {
                var hasFloatSyntax = cell.IndexOfAny('.', 'e', 'E') >= 0;
                if (!hasFloatSyntax
                    && long.TryParse(cell, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
                {
                    EnsureCapacity(rowIndex + 1);
                    _longs![rowIndex] = intVal;
                    return;
                }

                if (!decimal.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var decVal))
                {
                    Abandon();
                    return;
                }

                PromoteToDecimal(rowIndex, hasFloatSyntax);
                EnsureCapacity(rowIndex + 1);
                _decimals![rowIndex] = decVal;
                return;
            }

            if (!decimal.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            {
                Abandon();
                return;
            }

            if (!_isFloat && cell.IndexOfAny('.', 'e', 'E') >= 0)
            {
                _isFloat = true;
            }

            EnsureCapacity(rowIndex + 1);
            _decimals![rowIndex] = parsed;
        }

        public VectorValue ToPackedVector(int rowCount)
        {
            if (rowCount == 0)
            {
                return VectorValue.FromInt64s(ImmutableArray<long>.Empty);
            }

            ulong[]? finalNanBits = null;
            if (_nanCount > 0 && _nanBits is not null)
            {
                var wordsNeeded = (rowCount + 63) >> 6;
                if (_nanBits.Length != wordsNeeded)
                {
                    Array.Resize(ref _nanBits, wordsNeeded);
                }

                finalNanBits = _nanBits;
            }

            if (_isDecimal)
            {
                var arr = _decimals!;
                if (arr.Length != rowCount)
                {
                    Array.Resize(ref arr, rowCount);
                }

                _decimals = null;
                return VectorValue.WrapDecimals(arr, isFloat: _isFloat, finalNanBits, _nanCount);
            }
            else
            {
                var arr = _longs!;
                if (arr.Length != rowCount)
                {
                    Array.Resize(ref arr, rowCount);
                }

                _longs = null;
                return VectorValue.WrapInt64s(arr, finalNanBits, _nanCount);
            }
        }

        private void PromoteToDecimal(int filledCount, bool isFloat)
        {
            var old = _longs!;
            var next = new decimal[Math.Max(old.Length, filledCount + 1)];
            for (var i = 0; i < filledCount; i++)
            {
                next[i] = old[i];
            }

            _decimals = next;
            _longs = null;
            _isDecimal = true;
            _isFloat = isFloat;
        }

        private void EnsureCapacity(int needed)
        {
            if (_isDecimal)
            {
                if (_decimals!.Length < needed)
                {
                    var nextCap = Math.Max(needed, _decimals.Length * 2);
                    Array.Resize(ref _decimals, nextCap);
                }
            }
            else
            {
                if (_longs!.Length < needed)
                {
                    var nextCap = Math.Max(needed, _longs.Length * 2);
                    Array.Resize(ref _longs, nextCap);
                }
            }
        }

        private void MarkNaN(int rowIndex)
        {
            var wordIndex = rowIndex >> 6;
            if (_nanBits is null)
            {
                var cap = _isDecimal ? _decimals!.Length : _longs!.Length;
                _nanBits = new ulong[Math.Max(wordIndex + 1, (cap + 63) >> 6)];
            }
            else if (wordIndex >= _nanBits.Length)
            {
                Array.Resize(ref _nanBits, Math.Max(wordIndex + 1, _nanBits.Length * 2));
            }

            _nanBits[wordIndex] |= 1UL << (rowIndex & 63);
            _nanCount++;
        }

        private void Abandon()
        {
            _isNumeric = false;
            _longs = null;
            _decimals = null;
            _nanBits = null;
            _nanCount = 0;
        }
    }
}
