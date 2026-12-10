using System.Buffers;
using System.Buffers.Text;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.IO;

/// <summary>
/// Parses delimited text (CSV or TSV) into typed column vectors in a single streaming
/// pass without materializing intermediate per-cell strings or boxed value records.
/// Supports both in-memory text (<see cref="Process(string, char)"/>) and zero-allocation
/// chunked UTF-8 streaming via <see cref="Utf8Parser"/> (<see cref="ProcessUtf8(Stream, char, bool)"/>).
/// Each numeric column becomes an <see cref="ImportedColumn"/> carrying a packed
/// <see cref="VectorValue"/> (<see cref="long"/>, <see cref="decimal"/>, or <see cref="double"/>
/// with a lazy NaN bitset). Non-numeric columns are skipped and reported as warnings. Duplicate
/// sanitized names are disambiguated with <c>_2</c>, <c>_3</c>, … suffixes.
/// </summary>
public static class CsvPipeline
{
    private const int MaxColumns = 1_000;
    private const int Utf8ReadBufferSize = 65_536;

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
    public static CsvParseResult Process(string text, char delimiter) =>
        Process(text, delimiter, useFloat64: false);

    /// <summary>
    /// Parses <paramref name="text"/> into typed column vectors, optionally storing
    /// fractional columns as packed binary64 (<see cref="double"/>) when
    /// <paramref name="useFloat64"/> is <see langword="true"/>.
    /// </summary>
    /// <param name="text">The full file text (UTF-8, any line ending, optional BOM).</param>
    /// <param name="delimiter">Field separator: <c>','</c> for CSV, <c>'\t'</c> for TSV.</param>
    /// <param name="useFloat64">Whether fractional numeric columns should use packed binary64 storage.</param>
    /// <returns>A <see cref="CsvParseResult"/> with numeric columns and advisory warnings.</returns>
    public static CsvParseResult Process(string text, char delimiter, bool useFloat64)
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
        ValidateColumnCount(colCount);

        var (sanitizedNames, renamedPairs) = SanitizeHeaders(header);

        // Estimate row count in <1ms via SIMD newline count; allocate lazily after row 0
        // so fractional columns do not waste a giant long[] before promoting.
        var remaining = span[pos..];
        var newlineCount = remaining.Count('\n');
        var crCount = newlineCount == 0 ? remaining.Count('\r') : 0;
        var estimatedRows = Math.Max(0, newlineCount > 0 ? newlineCount : crCount);
        if (remaining.Length > 0 && remaining[^1] is not ('\n' or '\r'))
        {
            estimatedRows++;
        }

        var targetCap = Math.Clamp(estimatedRows, 4, 2_000_000);
        var accumulators = new ColumnAccumulator[colCount];
        for (var c = 0; c < colCount; c++)
        {
            accumulators[c] = new ColumnAccumulator(initialCapacity: Math.Min(16, targetCap), useFloat64);
        }

        var dataRowCount = 0;
        var rowNumber = 1; // header is row 1; first data row is row 2

        while (pos < span.Length)
        {
            if (dataRowCount == 1 && targetCap > 16)
            {
                for (var c = 0; c < colCount; c++)
                {
                    accumulators[c].ReserveIfNumeric(targetCap);
                }
            }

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
                throw RaggedRowError(rowNumber, colCount, fieldIndex);
            }

            dataRowCount++;
        }

        return FinalizeResult(accumulators, sanitizedNames, renamedPairs, dataRowCount);
    }

    /// <summary>
    /// Streams raw UTF-8 bytes from <paramref name="stream"/> in pooled 64 KiB chunks and
    /// parses numeric cells directly via <see cref="Utf8Parser"/> without allocating per-line
    /// or per-cell strings.
    /// </summary>
    /// <param name="stream">Readable UTF-8 CSV/TSV byte stream (optional UTF-8 BOM).</param>
    /// <param name="delimiter">ASCII field separator (<c>','</c> for CSV, <c>'\t'</c> for TSV).</param>
    /// <param name="useFloat64">
    /// When <see langword="true"/>, fractional numeric columns pack directly into
    /// <see cref="double"/> (8 bytes/cell) instead of <see cref="decimal"/> (16 bytes/cell).
    /// </param>
    /// <returns>A <see cref="CsvParseResult"/> with packed numeric columns and advisory warnings.</returns>
    /// <exception cref="CalcError">
    /// Thrown with <see cref="ErrorKind.CsvParse"/> when the header exceeds 1,000 columns
    /// or any data row has a mismatched column count.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static CsvParseResult ProcessUtf8(Stream stream, char delimiter, bool useFloat64 = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (delimiter > 0x7F)
        {
            throw new ArgumentOutOfRangeException(nameof(delimiter), "CSV delimiter must be ASCII.");
        }

        var buffer = ArrayPool<byte>.Shared.Rent(Utf8ReadBufferSize);
        try
        {
            var initialStreamPos = stream.CanSeek ? stream.Position : 0L;
            var reader = new Utf8ChunkReader(stream, buffer, (byte)delimiter);
            reader.SkipUtf8Bom();
            if (!reader.HasMoreBytes())
            {
                return new CsvParseResult(ImmutableArray<ImportedColumn>.Empty, ImmutableArray<string>.Empty);
            }

            var header = reader.ReadHeaderRow();
            if (header.Count == 0)
            {
                return new CsvParseResult(ImmutableArray<ImportedColumn>.Empty, ImmutableArray<string>.Empty);
            }

            var colCount = header.Count;
            ValidateColumnCount(colCount);

            var (sanitizedNames, renamedPairs) = SanitizeHeaders(header);

            var streamLength = stream.CanSeek ? stream.Length : -1L;
            var exactLineEstimate = -1;
            if (reader.HasMoreBytes()
                && stream.CanSeek
                && streamLength - (initialStreamPos + reader.TotalBytesConsumed) >= Utf8ReadBufferSize)
            {
                exactLineEstimate = CountRemainingRows(stream, initialStreamPos + reader.TotalBytesConsumed);
            }

            var accumulators = new ColumnAccumulator[colCount];
            for (var c = 0; c < colCount; c++)
            {
                accumulators[c] = new ColumnAccumulator(initialCapacity: 16, useFloat64);
            }

            var dataRowCount = 0;
            var rowNumber = 1; // header is row 1; first data row is row 2
            var reserved = false;

            while (reader.HasMoreBytes())
            {
                // After 16 rows, every column's storage kind (Int64 / Decimal / Float64 / non-numeric)
                // is settled; reserve exact row count once so ToPackedVector needs zero EOF Array.Resize.
                if (!reserved && dataRowCount == 16 && exactLineEstimate > 16)
                {
                    reserved = true;
                    var cap = Math.Clamp(exactLineEstimate, 16, 2_000_000);
                    for (var c = 0; c < colCount; c++)
                    {
                        accumulators[c].ReserveIfNumeric(cap);
                    }
                }

                rowNumber++;
                var fieldIndex = 0;
                var rowEnded = false;

                while (!rowEnded)
                {
                    var field = reader.ReadNextField(out rowEnded);
                    if (fieldIndex < colCount)
                    {
                        accumulators[fieldIndex].AddUtf8Cell(field, dataRowCount);
                    }

                    fieldIndex++;
                }

                if (fieldIndex != colCount)
                {
                    throw RaggedRowError(rowNumber, colCount, fieldIndex);
                }

                dataRowCount++;
            }

            return FinalizeResult(accumulators, sanitizedNames, renamedPairs, dataRowCount);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static int CountRemainingRows(Stream stream, long dataStartOffset)
    {
        var savedPos = stream.Position;
        var scanBuf = ArrayPool<byte>.Shared.Rent(Utf8ReadBufferSize);
        try
        {
            stream.Position = dataStartOffset;
            long lfCount = 0;
            long crCount = 0;
            byte lastByte = 0;
            var hasBytes = false;
            int read;
            while ((read = stream.Read(scanBuf, 0, scanBuf.Length)) > 0)
            {
                hasBytes = true;
                var slice = scanBuf.AsSpan(0, read);
                lfCount += slice.Count((byte)'\n');
                if (lfCount == 0)
                {
                    crCount += slice.Count((byte)'\r');
                }

                lastByte = slice[read - 1];
            }

            var rows = lfCount > 0 ? lfCount : crCount;
            if (hasBytes && lastByte is not ((byte)'\n' or (byte)'\r'))
            {
                rows++;
            }

            return (int)Math.Clamp(rows, 0L, int.MaxValue);
        }
        finally
        {
            stream.Position = savedPos;
            ArrayPool<byte>.Shared.Return(scanBuf);
        }
    }

    private static void ValidateColumnCount(int colCount)
    {
        if (colCount > MaxColumns)
        {
            throw new CalcError(
                ErrorKind.CsvParse,
                SourceSpan.None,
                $"CSV has {colCount} columns, exceeding the maximum of {MaxColumns}");
        }
    }

    private static CalcError RaggedRowError(int rowNumber, int colCount, int fieldIndex) =>
        new(
            ErrorKind.CsvParse,
            SourceSpan.None,
            $"at row {rowNumber}: expected {colCount} columns, found {fieldIndex}",
            hint: "check for missing or extra delimiters on this row");

    private static (string[] SanitizedNames, List<(string Raw, string Sanitized)> RenamedPairs) SanitizeHeaders(
        List<string> header)
    {
        var colCount = header.Count;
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

        return (sanitizedNames, renamedPairs);
    }

    private static CsvParseResult FinalizeResult(
        ColumnAccumulator[] accumulators,
        string[] sanitizedNames,
        List<(string Raw, string Sanitized)> renamedPairs,
        int dataRowCount)
    {
        var colCount = accumulators.Length;

        // Collect skipped column names (non-numeric columns).
        var skippedNames = new List<string>();
        for (var c = 0; c < colCount; c++)
        {
            if (!accumulators[c].IsNumeric)
            {
                skippedNames.Add(sanitizedNames[c]);
            }
        }

        // Disambiguate duplicate names among KEPT (numeric) columns.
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

        // Materialize packed numeric VectorValues for kept columns.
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

        // Assemble warnings in the specified order:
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

    // Streaming RFC-4180 UTF-8 byte reader backed by a single pooled 64 KiB read buffer.
    // Common unquoted fields are sliced straight from the read buffer via SIMD IndexOfAny
    // with zero allocations; fields straddling a chunk boundary or containing "" escapes
    // spill into a reusable byte[] scratch buffer.
    private ref struct Utf8ChunkReader
    {
        private readonly Stream _stream;
        private readonly byte[] _buf;
        private readonly byte _delim;
        private int _bufPos;
        private int _bufLen;
        private bool _eof;
        private bool _skipLeadingLf;
        private long _totalConsumed;
        private byte[] _scratch;
        private int _scratchLen;

        public Utf8ChunkReader(Stream stream, byte[] buffer, byte delimiter)
        {
            _stream = stream;
            _buf = buffer;
            _delim = delimiter;
            _bufPos = 0;
            _bufLen = 0;
            _eof = false;
            _skipLeadingLf = false;
            _totalConsumed = 0;
            _scratch = new byte[256];
            _scratchLen = 0;
        }

        public readonly long TotalBytesConsumed => _totalConsumed;

        public void SkipUtf8Bom()
        {
            // Fill at least 3 bytes if available so a BOM split across tiny reads is detected.
            while (_bufLen < 3 && !_eof)
            {
                var read = _stream.Read(_buf, _bufLen, _buf.Length - _bufLen);
                if (read == 0)
                {
                    _eof = true;
                    break;
                }

                _bufLen += read;
            }

            if (_bufLen >= 3 && _buf[0] == 0xEF && _buf[1] == 0xBB && _buf[2] == 0xBF)
            {
                _bufPos = 3;
                _totalConsumed += 3;
            }
        }

        public bool HasMoreBytes()
        {
            ConsumePendingLf();
            return EnsureByte();
        }

        public List<string> ReadHeaderRow()
        {
            var fields = new List<string>();
            var rowEnded = false;
            while (!rowEnded)
            {
                var field = ReadNextField(out rowEnded);
                fields.Add(Encoding.UTF8.GetString(field));
                if (fields.Count > MaxColumns + 1)
                {
                    break;
                }
            }

            return fields;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public ReadOnlySpan<byte> ReadNextField(out bool rowEnded)
        {
            ConsumePendingLf();
            if (!EnsureByte())
            {
                rowEnded = true;
                return ReadOnlySpan<byte>.Empty;
            }

            if (_buf[_bufPos] == (byte)'"')
            {
                return ReadQuotedField(out rowEnded);
            }

            // Fast path: unquoted field completely contained in the current chunk.
            var start = _bufPos;
            var rest = _buf.AsSpan(start, _bufLen - start);
            var idx = rest.IndexOfAny(_delim, (byte)'\r', (byte)'\n');
            if (idx >= 0)
            {
                var field = rest[..idx];
                var sep = rest[idx];
                _bufPos = start + idx + 1;
                _totalConsumed += idx + 1;

                if (sep == _delim)
                {
                    rowEnded = false;
                }
                else
                {
                    if (sep == (byte)'\r')
                    {
                        if (_bufPos < _bufLen)
                        {
                            if (_buf[_bufPos] == (byte)'\n')
                            {
                                _bufPos++;
                                _totalConsumed++;
                            }
                        }
                        else if (!_eof)
                        {
                            _skipLeadingLf = true;
                        }
                    }

                    rowEnded = true;
                }

                return field;
            }

            if (_eof)
            {
                _bufPos = _bufLen;
                _totalConsumed += rest.Length;
                rowEnded = true;
                return rest;
            }

            // Slow path: unquoted field straddles the 64 KiB read buffer boundary.
            _scratchLen = 0;
            AppendScratch(rest);
            _totalConsumed += rest.Length;
            _bufPos = _bufLen;

            while (EnsureByte())
            {
                var chunk = _buf.AsSpan(_bufPos, _bufLen - _bufPos);
                var hit = chunk.IndexOfAny(_delim, (byte)'\r', (byte)'\n');
                if (hit < 0)
                {
                    AppendScratch(chunk);
                    _totalConsumed += chunk.Length;
                    _bufPos = _bufLen;
                    continue;
                }

                AppendScratch(chunk[..hit]);
                var sep = chunk[hit];
                _bufPos += hit + 1;
                _totalConsumed += hit + 1;

                if (sep == _delim)
                {
                    rowEnded = false;
                }
                else
                {
                    if (sep == (byte)'\r')
                    {
                        if (_bufPos < _bufLen)
                        {
                            if (_buf[_bufPos] == (byte)'\n')
                            {
                                _bufPos++;
                                _totalConsumed++;
                            }
                        }
                        else if (!_eof)
                        {
                            _skipLeadingLf = true;
                        }
                    }

                    rowEnded = true;
                }

                return _scratch.AsSpan(0, _scratchLen);
            }

            rowEnded = true;
            return _scratch.AsSpan(0, _scratchLen);
        }

        private ReadOnlySpan<byte> ReadQuotedField(out bool rowEnded)
        {
            _bufPos++; // consume opening '"'
            _totalConsumed++;

            // Fast path: closing quote + trailing delimiter/newline inside the current chunk
            // with no escaped "" quotes.
            if (_bufPos < _bufLen)
            {
                var rest = _buf.AsSpan(_bufPos, _bufLen - _bufPos);
                var qIdx = rest.IndexOf((byte)'"');
                if (qIdx >= 0 && qIdx + 1 < rest.Length)
                {
                    var next = rest[qIdx + 1];
                    if (next == _delim)
                    {
                        var field = rest[..qIdx];
                        _bufPos += qIdx + 2;
                        _totalConsumed += qIdx + 2;
                        rowEnded = false;
                        return field;
                    }

                    if (next == (byte)'\n')
                    {
                        var field = rest[..qIdx];
                        _bufPos += qIdx + 2;
                        _totalConsumed += qIdx + 2;
                        rowEnded = true;
                        return field;
                    }

                    if (next == (byte)'\r')
                    {
                        var field = rest[..qIdx];
                        _bufPos += qIdx + 2;
                        _totalConsumed += qIdx + 2;
                        if (_bufPos < _bufLen)
                        {
                            if (_buf[_bufPos] == (byte)'\n')
                            {
                                _bufPos++;
                                _totalConsumed++;
                            }
                        }
                        else if (!_eof)
                        {
                            _skipLeadingLf = true;
                        }

                        rowEnded = true;
                        return field;
                    }
                }
            }

            // General path: handles "" escapes, chunk-boundary splits, EOF closing quotes,
            // and non-standard trailing characters.
            _scratchLen = 0;
            while (EnsureByte())
            {
                var rest = _buf.AsSpan(_bufPos, _bufLen - _bufPos);
                var qIdx = rest.IndexOf((byte)'"');
                if (qIdx < 0)
                {
                    AppendScratch(rest);
                    _totalConsumed += rest.Length;
                    _bufPos = _bufLen;
                    continue;
                }

                AppendScratch(rest[..qIdx]);
                _bufPos += qIdx + 1; // consume '"'
                _totalConsumed += qIdx + 1;

                if (!EnsureByte())
                {
                    rowEnded = true;
                    return _scratch.AsSpan(0, _scratchLen);
                }

                var next = _buf[_bufPos];
                if (next == (byte)'"')
                {
                    // Escaped quote ("").
                    AppendScratchByte((byte)'"');
                    _bufPos++;
                    _totalConsumed++;
                    continue;
                }

                if (next == _delim)
                {
                    _bufPos++;
                    _totalConsumed++;
                    rowEnded = false;
                    return _scratch.AsSpan(0, _scratchLen);
                }

                if (next == (byte)'\n')
                {
                    _bufPos++;
                    _totalConsumed++;
                    rowEnded = true;
                    return _scratch.AsSpan(0, _scratchLen);
                }

                if (next == (byte)'\r')
                {
                    _bufPos++;
                    _totalConsumed++;
                    if (_bufPos < _bufLen)
                    {
                        if (_buf[_bufPos] == (byte)'\n')
                        {
                            _bufPos++;
                            _totalConsumed++;
                        }
                    }
                    else if (!_eof)
                    {
                        _skipLeadingLf = true;
                    }

                    rowEnded = true;
                    return _scratch.AsSpan(0, _scratchLen);
                }

                // Non-standard trailing characters after closing quote: append until separator/EOL.
                while (EnsureByte())
                {
                    var tail = _buf.AsSpan(_bufPos, _bufLen - _bufPos);
                    var hit = tail.IndexOfAny(_delim, (byte)'\r', (byte)'\n');
                    if (hit < 0)
                    {
                        AppendScratch(tail);
                        _totalConsumed += tail.Length;
                        _bufPos = _bufLen;
                        continue;
                    }

                    AppendScratch(tail[..hit]);
                    var sep = tail[hit];
                    _bufPos += hit + 1;
                    _totalConsumed += hit + 1;

                    if (sep == _delim)
                    {
                        rowEnded = false;
                    }
                    else
                    {
                        if (sep == (byte)'\r')
                        {
                            if (_bufPos < _bufLen)
                            {
                                if (_buf[_bufPos] == (byte)'\n')
                                {
                                    _bufPos++;
                                    _totalConsumed++;
                                }
                            }
                            else if (!_eof)
                            {
                                _skipLeadingLf = true;
                            }
                        }

                        rowEnded = true;
                    }

                    return _scratch.AsSpan(0, _scratchLen);
                }

                rowEnded = true;
                return _scratch.AsSpan(0, _scratchLen);
            }

            // Unclosed quoted field at EOF.
            rowEnded = true;
            return _scratch.AsSpan(0, _scratchLen);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ConsumePendingLf()
        {
            if (!_skipLeadingLf)
            {
                return;
            }

            _skipLeadingLf = false;
            if (EnsureByte() && _buf[_bufPos] == (byte)'\n')
            {
                _bufPos++;
                _totalConsumed++;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool EnsureByte()
        {
            if (_bufPos < _bufLen)
            {
                return true;
            }

            if (_eof)
            {
                return false;
            }

            _bufPos = 0;
            _bufLen = _stream.Read(_buf, 0, _buf.Length);
            if (_bufLen == 0)
            {
                _eof = true;
                return false;
            }

            return true;
        }

        private void AppendScratch(ReadOnlySpan<byte> data)
        {
            if (data.IsEmpty)
            {
                return;
            }

            var needed = _scratchLen + data.Length;
            if (_scratch.Length < needed)
            {
                Array.Resize(ref _scratch, Math.Max(needed, _scratch.Length * 2));
            }

            data.CopyTo(_scratch.AsSpan(_scratchLen));
            _scratchLen = needed;
        }

        private void AppendScratchByte(byte value)
        {
            if (_scratchLen == _scratch.Length)
            {
                Array.Resize(ref _scratch, _scratch.Length * 2);
            }

            _scratch[_scratchLen++] = value;
        }
    }

    // Per-column accumulator that starts in compact Int64 mode (8 bytes/cell), promotes to
    // Decimal mode (16 bytes/cell) or Float64 mode (8 bytes/cell when --float64 is active)
    // on the first fractional/exponent/overflow cell, tracks missing/NaN cells in a lazy
    // 1-bit-per-row NaN bitset (or double.NaN in Float64 mode), and drops storage immediately
    // if a non-numeric cell disqualifies the column.
    private sealed class ColumnAccumulator
    {
        private enum Mode : byte
        {
            Int64 = 0,
            Decimal = 1,
            Float64 = 2,
        }

        private readonly bool _preferFloat64;
        private Mode _mode;
        private long[]? _longs;
        private decimal[]? _decimals;
        private double[]? _doubles;
        private ulong[]? _nanBits;
        private int _nanCount;
        private bool _isFloat;
        private bool _isNumeric = true;

        public ColumnAccumulator(int initialCapacity, bool preferFloat64)
        {
            _preferFloat64 = preferFloat64;
            _mode = Mode.Int64;
            _longs = new long[Math.Max(4, initialCapacity)];
        }

        public bool IsNumeric => _isNumeric;

        public void ReserveIfNumeric(int capacity)
        {
            if (!_isNumeric)
            {
                return;
            }

            switch (_mode)
            {
                case Mode.Int64:
                    if (_longs!.Length < capacity)
                    {
                        Array.Resize(ref _longs, capacity);
                    }

                    break;

                case Mode.Decimal:
                    if (_decimals!.Length < capacity)
                    {
                        Array.Resize(ref _decimals, capacity);
                    }

                    break;

                case Mode.Float64:
                    if (_doubles!.Length < capacity)
                    {
                        Array.Resize(ref _doubles, capacity);
                    }

                    break;
            }
        }

        public void AddCell(ReadOnlySpan<char> rawField, int rowIndex)
        {
            if (!_isNumeric)
            {
                return;
            }

            var cell = rawField.Trim();
            if (cell.IsEmpty || IsAsciiNaN(cell))
            {
                EnsureCapacity(rowIndex + 1);
                MarkNaN(rowIndex);
                return;
            }

            if (_mode == Mode.Int64)
            {
                var hasFloatSyntax = cell.IndexOfAny('.', 'e', 'E') >= 0;
                if (!hasFloatSyntax
                    && long.TryParse(cell, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
                {
                    EnsureCapacity(rowIndex + 1);
                    _longs![rowIndex] = intVal;
                    return;
                }

                if (_preferFloat64)
                {
                    if (!double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var dblVal)
                        || !double.IsFinite(dblVal))
                    {
                        Abandon();
                        return;
                    }

                    PromoteToFloat64(rowIndex, hasFloatSyntax);
                    EnsureCapacity(rowIndex + 1);
                    _doubles![rowIndex] = dblVal;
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

            if (_mode == Mode.Float64)
            {
                if (!double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var dblParsed)
                    || !double.IsFinite(dblParsed))
                {
                    Abandon();
                    return;
                }

                if (!_isFloat && cell.IndexOfAny('.', 'e', 'E') >= 0)
                {
                    _isFloat = true;
                }

                EnsureCapacity(rowIndex + 1);
                _doubles![rowIndex] = dblParsed;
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

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void AddUtf8Cell(ReadOnlySpan<byte> rawField, int rowIndex)
        {
            if (!_isNumeric)
            {
                return;
            }

            var cell = TrimAsciiWhitespace(rawField);
            if (cell.IsEmpty || IsAsciiNaN(cell))
            {
                EnsureCapacity(rowIndex + 1);
                MarkNaN(rowIndex);
                return;
            }

            if (_mode == Mode.Int64)
            {
                var hasFloatSyntax = cell.IndexOfAny((byte)'.', (byte)'e', (byte)'E') >= 0;
                if (!hasFloatSyntax && TryParseFastInt64(cell, out var intVal))
                {
                    EnsureCapacity(rowIndex + 1);
                    _longs![rowIndex] = intVal;
                    return;
                }

                if (_preferFloat64)
                {
                    if (!TryParseUtf8Float64(cell, out var dblVal))
                    {
                        Abandon();
                        return;
                    }

                    PromoteToFloat64(rowIndex, hasFloatSyntax);
                    EnsureCapacity(rowIndex + 1);
                    _doubles![rowIndex] = dblVal;
                    return;
                }

                if (!TryParseFastDecimal(cell, out var decVal))
                {
                    Abandon();
                    return;
                }

                PromoteToDecimal(rowIndex, hasFloatSyntax);
                EnsureCapacity(rowIndex + 1);
                _decimals![rowIndex] = decVal;
                return;
            }

            if (_mode == Mode.Float64)
            {
                if (!TryParseUtf8Float64(cell, out var dblParsed))
                {
                    Abandon();
                    return;
                }

                if (!_isFloat && cell.IndexOfAny((byte)'.', (byte)'e', (byte)'E') >= 0)
                {
                    _isFloat = true;
                }

                EnsureCapacity(rowIndex + 1);
                _doubles![rowIndex] = dblParsed;
                return;
            }

            if (!TryParseFastDecimal(cell, out var parsed))
            {
                Abandon();
                return;
            }

            if (!_isFloat && cell.IndexOfAny((byte)'.', (byte)'e', (byte)'E') >= 0)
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

            if (_mode == Mode.Float64)
            {
                var arr = _doubles!;
                if (arr.Length != rowCount)
                {
                    Array.Resize(ref arr, rowCount);
                }

                _doubles = null;
                return VectorValue.WrapFloat64s(arr, isFloat: _isFloat);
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

            if (_mode == Mode.Decimal)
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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ReadOnlySpan<byte> TrimAsciiWhitespace(ReadOnlySpan<byte> span)
        {
            var start = 0;
            var end = span.Length;
            while (start < end && span[start] <= (byte)' ')
            {
                start++;
            }

            while (end > start && span[end - 1] <= (byte)' ')
            {
                end--;
            }

            return span[start..end];
        }

        private static bool IsAsciiNaN(ReadOnlySpan<char> cell) =>
            cell.Length == 3
            && (cell[0] | 0x20) == 'n'
            && (cell[1] | 0x20) == 'a'
            && (cell[2] | 0x20) == 'n';

        private static bool IsAsciiNaN(ReadOnlySpan<byte> cell) =>
            cell.Length == 3
            && (cell[0] | 0x20) == (byte)'n'
            && (cell[1] | 0x20) == (byte)'a'
            && (cell[2] | 0x20) == (byte)'n';

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryParseFastInt64(ReadOnlySpan<byte> cell, out long value)
        {
            var i = 0;
            var neg = false;
            var first = cell[0];
            if (first == (byte)'-')
            {
                neg = true;
                i = 1;
            }
            else if (first == (byte)'+')
            {
                i = 1;
            }

            var digitCount = cell.Length - i;
            if (digitCount is > 0 and <= 18)
            {
                var acc = 0UL;
                for (; i < cell.Length; i++)
                {
                    var d = (uint)(cell[i] - (byte)'0');
                    if (d > 9U)
                    {
                        value = 0L;
                        return false;
                    }

                    acc = (acc * 10UL) + d;
                }

                value = neg ? -(long)acc : (long)acc;
                return true;
            }

            return Utf8Parser.TryParse(cell, out value, out var consumed) && consumed == cell.Length;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryParseFastDecimal(ReadOnlySpan<byte> cell, out decimal value)
        {
            var i = 0;
            var neg = false;
            if (cell[0] == (byte)'-')
            {
                neg = true;
                i = 1;
            }

            var acc = 0UL;
            var digits = 0;
            var scale = 0;
            var seenDot = false;
            var fastOk = true;

            for (; i < cell.Length; i++)
            {
                var b = cell[i];
                var d = (uint)(b - (byte)'0');
                if (d <= 9U)
                {
                    digits++;
                    if (digits > 18)
                    {
                        fastOk = false;
                        break;
                    }

                    acc = (acc * 10UL) + d;
                    if (seenDot)
                    {
                        scale++;
                    }
                }
                else if (b == (byte)'.' && !seenDot)
                {
                    seenDot = true;
                }
                else
                {
                    fastOk = false;
                    break;
                }
            }

            if (fastOk && digits > 0)
            {
                value = new decimal((int)acc, (int)(acc >> 32), 0, neg, (byte)scale);
                return true;
            }

            return Utf8Parser.TryParse(cell, out value, out var consumed) && consumed == cell.Length;
        }

        private static readonly double[] Pow10Table =
        [
            1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7,
            1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15,
        ];

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryParseUtf8Float64(ReadOnlySpan<byte> cell, out double value)
        {
            // Fast 0-ULP IEEE-754 path: integers up to 15 digits (<= 2^53) and 10^scale (scale <= 15)
            // are both exact in binary64, so a single hardware division yields exact rounding.
            var i = 0;
            var neg = false;
            if (cell[0] == (byte)'-')
            {
                neg = true;
                i = 1;
            }

            var acc = 0UL;
            var digits = 0;
            var scale = 0;
            var seenDot = false;
            var fastOk = true;

            for (; i < cell.Length; i++)
            {
                var b = cell[i];
                var d = (uint)(b - (byte)'0');
                if (d <= 9U)
                {
                    digits++;
                    if (digits > 15)
                    {
                        fastOk = false;
                        break;
                    }

                    acc = (acc * 10UL) + d;
                    if (seenDot)
                    {
                        scale++;
                    }
                }
                else if (b == (byte)'.' && !seenDot)
                {
                    seenDot = true;
                }
                else
                {
                    fastOk = false;
                    break;
                }
            }

            if (fastOk && digits > 0 && scale < Pow10Table.Length)
            {
                var v = scale == 0 ? (double)acc : (double)acc / Pow10Table[scale];
                value = neg ? -v : v;
                return true;
            }

            return Utf8Parser.TryParse(cell, out value, out var consumed)
                && consumed == cell.Length
                && double.IsFinite(value);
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
            _mode = Mode.Decimal;
            _isFloat = isFloat;
        }

        private void PromoteToFloat64(int filledCount, bool isFloat)
        {
            var old = _longs!;
            var next = new double[Math.Max(old.Length, filledCount + 1)];
            var hasNaN = _nanCount > 0 && _nanBits is not null;
            for (var i = 0; i < filledCount; i++)
            {
                if (hasNaN && ((_nanBits![i >> 6] & (1UL << (i & 63))) != 0UL))
                {
                    next[i] = double.NaN;
                }
                else
                {
                    next[i] = old[i];
                }
            }

            _doubles = next;
            _longs = null;
            _nanBits = null;
            _nanCount = 0;
            _mode = Mode.Float64;
            _isFloat = isFloat;
        }

        private static int GrowCapacity(int current, int needed)
        {
            // Double while small; switch to 1.25x growth above 64k elements to keep peak RSS low.
            var next = current < 65_536
                ? current * 2
                : current + Math.Max(current >> 2, 16_384);
            return Math.Max(needed, next);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void EnsureCapacity(int needed)
        {
            switch (_mode)
            {
                case Mode.Decimal:
                    if (_decimals!.Length < needed)
                    {
                        Array.Resize(ref _decimals, GrowCapacity(_decimals.Length, needed));
                    }

                    break;

                case Mode.Float64:
                    if (_doubles!.Length < needed)
                    {
                        Array.Resize(ref _doubles, GrowCapacity(_doubles.Length, needed));
                    }

                    break;

                default:
                    if (_longs!.Length < needed)
                    {
                        Array.Resize(ref _longs, GrowCapacity(_longs.Length, needed));
                    }

                    break;
            }
        }

        private void MarkNaN(int rowIndex)
        {
            if (_mode == Mode.Float64)
            {
                _doubles![rowIndex] = double.NaN;
                return;
            }

            var wordIndex = rowIndex >> 6;
            if (_nanBits is null)
            {
                var cap = _mode == Mode.Decimal ? _decimals!.Length : _longs!.Length;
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
            _doubles = null;
            _nanBits = null;
            _nanCount = 0;
        }
    }
}
