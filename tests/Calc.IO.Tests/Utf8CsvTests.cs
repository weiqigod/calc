using System.Text;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using Calc.IO;
using Calc.TestSupport;

namespace Calc.IO.Tests;

/// <summary>
/// Unit tests for the zero-allocation UTF-8 streaming CSV reader
/// (<see cref="CsvPipeline.ProcessUtf8(Stream, char, bool)"/> and
/// <see cref="DataImporter.ProcessData(Stream, DataImporter.ImportKind, bool)"/>).
/// Covers BOM, CRLF, quoted commas/escaped quotes, NaN/missing cells, large
/// Int64/Decimal/Float64 columns, mixed string/numeric columns, ragged rows,
/// and chunk-boundary splits across the 64 KiB buffer boundary.
/// </summary>
public sealed class Utf8CsvTests
{
    private static MemoryStream Utf8Stream(string text, bool withBom = false)
    {
        var payload = Encoding.UTF8.GetBytes(text);
        if (!withBom)
        {
            return new MemoryStream(payload, writable: false);
        }

        var withPrefix = new byte[payload.Length + 3];
        withPrefix[0] = 0xEF;
        withPrefix[1] = 0xBB;
        withPrefix[2] = 0xBF;
        Buffer.BlockCopy(payload, 0, withPrefix, 3, payload.Length);
        return new MemoryStream(withPrefix, writable: false);
    }

    [Fact]
    public void ProcessUtf8_WithUtf8BomAndCrlf_StripsBomAndParsesCleanly()
    {
        using var stream = Utf8Stream("time,voltage\r\n0,4.95\r\n1,5.05\r\n", withBom: true);
        var result = CsvPipeline.ProcessUtf8(stream, ',');

        Assert.Equal(2, result.Columns.Length);
        Assert.Empty(result.Warnings);
        Assert.Equal("time", result.Columns[0].Name);
        Assert.Equal("voltage", result.Columns[1].Name);
        Assert.True(result.Columns[0].Values.IsPackedInt64);
        Assert.True(result.Columns[1].Values.IsPackedDecimal);
        Assert.Equal(new IntegerValue(1), result.Columns[0].Values.ElementAt(1));
        Assert.Equal(new ScalarValue(5.05m, IsFloat: true), result.Columns[1].Values.ElementAt(1));
    }

    [Fact]
    public void ProcessUtf8_QuotedFieldsWithCommasAndEscapedQuotes_ParsedCorrectly()
    {
        const string csv = "\"Temp (\"\"C\"\")\",\"Notes, raw\",value\n\"20.5\",\"ok, \"\"fine\"\"\",\"100\"\n\"21.25\",\"line1\nline2\",\"200.5\"\n";
        using var stream = Utf8Stream(csv);
        var result = CsvPipeline.ProcessUtf8(stream, ',');

        Assert.Equal(2, result.Columns.Length);
        Assert.Equal("temp_c", result.Columns[0].Name);
        Assert.Equal("value", result.Columns[1].Name);
        Assert.Equal(20.5m, Assert.IsType<ScalarValue>(result.Columns[0].Values.ElementAt(0)).Value);
        Assert.Equal(21.25m, Assert.IsType<ScalarValue>(result.Columns[0].Values.ElementAt(1)).Value);
        Assert.Equal(100m, Assert.IsType<ScalarValue>(result.Columns[1].Values.ElementAt(0)).Value);
        Assert.Equal(200.5m, Assert.IsType<ScalarValue>(result.Columns[1].Values.ElementAt(1)).Value);
        Assert.Contains(result.Warnings, w => w.Contains("skipped 1 non-numeric column: notes_raw"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProcessUtf8_MissingAndExplicitNaNCells_PreserveNaN(bool useFloat64)
    {
        const string csv = "i,x\n1,1.5\n,NaN\n3,   \n4,4.25\n";
        using var stream = Utf8Stream(csv);
        var result = CsvPipeline.ProcessUtf8(stream, ',', useFloat64);

        Assert.Equal(2, result.Columns.Length);
        var iCol = result.Columns[0].Values;
        var xCol = result.Columns[1].Values;

        Assert.True(iCol.IsPackedInt64);
        Assert.True(iCol.HasNaN);
        Assert.Equal(4, iCol.Length);
        Assert.Equal(3, iCol.NonNaNCount);
        Assert.IsType<NaNValue>(iCol.ElementAt(1));
        Assert.Equal(new IntegerValue(4), iCol.ElementAt(3));

        if (useFloat64)
        {
            Assert.True(xCol.IsPackedFloat64);
        }
        else
        {
            Assert.True(xCol.IsPackedDecimal);
        }

        Assert.True(xCol.HasNaN);
        Assert.Equal(4, xCol.Length);
        Assert.Equal(2, xCol.NonNaNCount);
        Assert.IsType<NaNValue>(xCol.ElementAt(1));
        Assert.IsType<NaNValue>(xCol.ElementAt(2));
    }

    [Fact]
    public void ProcessUtf8_LargeIntegersHighPrecisionDecimalsAndFloat64Mode_AreAccurate()
    {
        const string csv = "big_int,overflow_int,precise_dec,sci\n9223372036854775807,9223372036854775808,1.234567890123456789012345678,1.5e-3\n-9223372036854775808,10,0.000000000000000000000000001,-2.5E+2\n";

        using (var decStream = Utf8Stream(csv))
        {
            var decResult = CsvPipeline.ProcessUtf8(decStream, ',', useFloat64: false);
            Assert.Equal(4, decResult.Columns.Length);

            var bigInt = decResult.Columns[0].Values;
            Assert.True(bigInt.IsPackedInt64);
            Assert.Equal(long.MaxValue, Assert.IsType<IntegerValue>(bigInt.ElementAt(0)).Value);
            Assert.Equal(long.MinValue, Assert.IsType<IntegerValue>(bigInt.ElementAt(1)).Value);

            var overflowInt = decResult.Columns[1].Values;
            Assert.True(overflowInt.IsPackedDecimal);
            Assert.False(overflowInt.PackedIsFloat);
            Assert.Equal(9223372036854775808m, Assert.IsType<ScalarValue>(overflowInt.ElementAt(0)).Value);

            var preciseDec = decResult.Columns[2].Values;
            Assert.True(preciseDec.IsPackedDecimal);
            Assert.Equal(1.234567890123456789012345678m, Assert.IsType<ScalarValue>(preciseDec.ElementAt(0)).Value);
            Assert.Equal(0.000000000000000000000000001m, Assert.IsType<ScalarValue>(preciseDec.ElementAt(1)).Value);

            var sci = decResult.Columns[3].Values;
            Assert.True(sci.IsPackedDecimal);
            Assert.Equal(0.0015m, Assert.IsType<ScalarValue>(sci.ElementAt(0)).Value);
            Assert.Equal(-250m, Assert.IsType<ScalarValue>(sci.ElementAt(1)).Value);
        }

        using (var f64Stream = Utf8Stream(csv))
        {
            var f64Result = CsvPipeline.ProcessUtf8(f64Stream, ',', useFloat64: true);
            Assert.Equal(4, f64Result.Columns.Length);
            Assert.True(f64Result.Columns[0].Values.IsPackedInt64);
            Assert.True(f64Result.Columns[2].Values.IsPackedFloat64);
            Assert.True(f64Result.Columns[3].Values.IsPackedFloat64);
            Assert.Equal(0.0015d, f64Result.Columns[3].Values.AsFloat64Span()[0], 12);
            Assert.Equal(-250d, f64Result.Columns[3].Values.AsFloat64Span()[1], 12);
        }
    }

    [Fact]
    public void ProcessUtf8_MixedStringAndNumericColumns_MatchesStringPipeline()
    {
        const string csv = "Temp (°C),value,value,location\n20.1,1,2,lab-a\n20.5,3,4,lab-b\n";
        var fromString = CsvPipeline.Process(csv, ',');
        using var stream = Utf8Stream(csv);
        var fromUtf8 = CsvPipeline.ProcessUtf8(stream, ',');

        Assert.Equal(fromString.Columns.Length, fromUtf8.Columns.Length);
        for (var i = 0; i < fromString.Columns.Length; i++)
        {
            Assert.Equal(fromString.Columns[i].Name, fromUtf8.Columns[i].Name);
            Assert.Equal(fromString.Columns[i].Values, fromUtf8.Columns[i].Values);
        }

        Assert.True(fromString.Warnings.SequenceEqual(fromUtf8.Warnings));
    }

    [Fact]
    public void ProcessUtf8_RaggedRow_ThrowsCsvParseWithRowNumber()
    {
        const string csv = "a,b,c\n1,2,3\n4,5\n";
        using var stream = Utf8Stream(csv);

        var ex = Assert.Throws<CalcError>(() => CsvPipeline.ProcessUtf8(stream, ','));
        Assert.Equal(ErrorKind.CsvParse, ex.Kind);
        Assert.Contains("at row 3: expected 3 columns, found 2", ex.Message);
    }

    [Fact]
    public void ProcessUtf8_RowAndQuotedFieldStraddling64KiBBoundary_ParsedIdentically()
    {
        // Build a CSV > 140 KiB so rows, numbers, CRLF pairs, and quoted escaped-quote fields
        // straddle the 65,536-byte read buffer boundary at multiple offsets.
        var sb = new StringBuilder(160_000);
        sb.Append("id,label,val\r\n");
        var expectedRows = 0;
        for (var i = 0; i < 4_500; i++)
        {
            sb.Append(i)
              .Append(",\"row \"\"")
              .Append(i)
              .Append("\"\", tag\",")
              .Append((i * 0.125m).ToString(System.Globalization.CultureInfo.InvariantCulture))
              .Append("\r\n");
            expectedRows++;
        }

        var csv = sb.ToString();
        Assert.True(Encoding.UTF8.GetByteCount(csv) > 131_072);

        var expected = CsvPipeline.Process(csv, ',');
        using var stream = Utf8Stream(csv, withBom: true);
        var actual = CsvPipeline.ProcessUtf8(stream, ',');

        Assert.Equal(expected.Columns.Length, actual.Columns.Length);
        Assert.Equal(expectedRows, actual.Columns[0].Count);
        Assert.Equal(expected.Columns[0].Values, actual.Columns[0].Values);
        Assert.Equal(expected.Columns[1].Values, actual.Columns[1].Values);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(13)]
    public void ProcessUtf8_TinyAdversarialStreamChunks_HandleEveryBoundarySplit(int maxChunkBytes)
    {
        const string csv = "a,note,b\r\n1,\"he\"\"llo,\r\nworld\",2.5\r\n3,\"\"\"\",4.75\r\n5,,NaN\r\n";
        var raw = Utf8Stream(csv, withBom: true).ToArray();
        using var chunked = new ChunkedReadStream(raw, maxChunkBytes);

        var actual = CsvPipeline.ProcessUtf8(chunked, ',');
        Assert.Equal(2, actual.Columns.Length);
        Assert.Equal("a", actual.Columns[0].Name);
        Assert.Equal("b", actual.Columns[1].Name);
        Assert.Equal(3, actual.Columns[0].Count);
        Assert.Equal(new IntegerValue(1), actual.Columns[0].Values.ElementAt(0));
        Assert.Equal(new IntegerValue(3), actual.Columns[0].Values.ElementAt(1));
        Assert.Equal(new IntegerValue(5), actual.Columns[0].Values.ElementAt(2));
        Assert.Equal(2.5m, Assert.IsType<ScalarValue>(actual.Columns[1].Values.ElementAt(0)).Value);
        Assert.Equal(4.75m, Assert.IsType<ScalarValue>(actual.Columns[1].Values.ElementAt(1)).Value);
        Assert.IsType<NaNValue>(actual.Columns[1].Values.ElementAt(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScriptLoader_LoadsCsvViaStreamingIFileSystem_RespectsFloat64Setting(bool useFloat64)
    {
        var files = new InMemoryFiles();
        files.Add("/data/readings.csv", "t,v\n0,1.25\n1,2.75\n2,3.50\n");

        var loader = new ScriptLoader(files);
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { UseFloat64 = useFloat64 });

        var loadResult = loader.Load("/data/readings.csv", session);
        Assert.True(loadResult.Succeeded);
        Assert.Equal(2, loadResult.Columns.Length);
        if (useFloat64)
        {
            Assert.True(loadResult.Columns[1].Values.IsPackedFloat64);
        }
        else
        {
            Assert.True(loadResult.Columns[1].Values.IsPackedDecimal);
        }

        var mean = session.Evaluate("mean v");
        Assert.Null(mean.Error);
        Assert.Equal("2.5", mean.Output);
    }

    private sealed class ChunkedReadStream(byte[] data, int maxChunkSize) : Stream
    {
        private int _offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => _offset;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var remaining = data.Length - _offset;
            if (remaining <= 0)
            {
                return 0;
            }

            var toCopy = Math.Min(Math.Min(count, maxChunkSize), remaining);
            Buffer.BlockCopy(data, _offset, buffer, offset, toCopy);
            _offset += toCopy;
            return toCopy;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
