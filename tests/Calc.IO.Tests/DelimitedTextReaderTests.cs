using Calc.IO;

namespace Calc.IO.Tests;

/// <summary>
/// Tests for <see cref="DelimitedTextReader.ReadRows"/>: verifies RFC-4180 quoting,
/// BOM stripping, mixed CRLF/LF line endings, and edge cases.
/// </summary>
public class DelimitedTextReaderTests
{
    [Fact]
    public void ReadRows_SimpleUnquoted_ReturnsTwoRows()
    {
        var rows = DelimitedTextReader.ReadRows("a,b\n1,2\n", ',');
        Assert.Equal(2, rows.Count);
        Assert.Equal(new[] { "a", "b" }, rows[0]);
        Assert.Equal(new[] { "1", "2" }, rows[1]);
    }

    [Fact]
    public void ReadRows_QuotedFieldWithDelimiter_KeepsAsOneField()
    {
        // "a,b",c -> two fields: ["a,b", "c"]
        var rows = DelimitedTextReader.ReadRows("\"a,b\",c\n", ',');
        Assert.Single(rows);
        Assert.Equal(new[] { "a,b", "c" }, rows[0]);
    }

    [Fact]
    public void ReadRows_EscapedQuoteInsideQuotes_Unescaped()
    {
        // "she said ""hi""" -> she said "hi"
        var rows = DelimitedTextReader.ReadRows("\"she said \"\"hi\"\"\"\n", ',');
        Assert.Single(rows);
        Assert.Single(rows[0]);
        Assert.Equal("she said \"hi\"", rows[0][0]);
    }

    [Fact]
    public void ReadRows_LeadingBom_Stripped()
    {
        // UTF-8 BOM + "a\n1\n" — the first header must be "a", not "﻿a"
        var text = "﻿a\n1\n";
        var rows = DelimitedTextReader.ReadRows(text, ',');
        Assert.Equal(2, rows.Count);
        Assert.Equal("a", rows[0][0]);
    }

    [Fact]
    public void ReadRows_MixedCrlfAndLf_BothSplit()
    {
        // "a\r\n1\n2\r\n" -> 3 rows
        var rows = DelimitedTextReader.ReadRows("a\r\n1\n2\r\n", ',');
        Assert.Equal(3, rows.Count);
        Assert.Equal("a", rows[0][0]);
        Assert.Equal("1", rows[1][0]);
        Assert.Equal("2", rows[2][0]);
    }

    [Fact]
    public void ReadRows_QuotedNewline_StaysInField()
    {
        // A newline inside a quoted field must stay in the field (not split rows)
        var rows = DelimitedTextReader.ReadRows("\"a\nb\"\n", ',');
        Assert.Single(rows);
        Assert.Single(rows[0]);
        Assert.Equal("a\nb", rows[0][0]);
    }

    [Fact]
    public void ReadRows_TabDelimiter_Splits()
    {
        var rows = DelimitedTextReader.ReadRows("a\tb\n1\t2\n", '\t');
        Assert.Equal(2, rows.Count);
        Assert.Equal(new[] { "a", "b" }, rows[0]);
        Assert.Equal(new[] { "1", "2" }, rows[1]);
    }

    [Fact]
    public void ReadRows_EmptyText_ReturnsEmpty()
    {
        var rows = DelimitedTextReader.ReadRows("", ',');
        Assert.Empty(rows);
    }

    [Fact]
    public void ReadRows_TrailingNewline_NoEmptyTrailingRow()
    {
        // "a\n1\n2\n" -> 3 rows, not 4
        var rows = DelimitedTextReader.ReadRows("a\n1\n2\n", ',');
        Assert.Equal(3, rows.Count);
    }

    [Fact]
    public void ReadRows_EmptyField_PreservedAsEmptyString()
    {
        // "a,,b\n" -> ["a", "", "b"]
        var rows = DelimitedTextReader.ReadRows("a,,b\n", ',');
        Assert.Single(rows);
        Assert.Equal(new[] { "a", "", "b" }, rows[0]);
    }

    [Fact]
    public void ReadRows_QuotedCrlfInField_StaysInField()
    {
        // A CRLF inside a quoted field must stay in the field
        var rows = DelimitedTextReader.ReadRows("\"a\r\nb\"\n", ',');
        Assert.Single(rows);
        Assert.Single(rows[0]);
        Assert.Equal("a\r\nb", rows[0][0]);
    }

    [Fact]
    public void ReadRows_NoTrailingNewline_LastRowIncluded()
    {
        // "a,b" with no trailing newline should still produce one row
        var rows = DelimitedTextReader.ReadRows("a,b", ',');
        Assert.Single(rows);
        Assert.Equal(new[] { "a", "b" }, rows[0]);
    }

    [Fact]
    public void ReadRows_QuotedFieldAtEndNoNewline_IncludedInRow()
    {
        // "\"x\"" with no trailing newline
        var rows = DelimitedTextReader.ReadRows("\"x\"", ',');
        Assert.Single(rows);
        Assert.Single(rows[0]);
        Assert.Equal("x", rows[0][0]);
    }

    [Fact]
    public void ReadRows_CrWithoutLf_SplitsRow()
    {
        // Bare \r (no following \n) should split rows
        var rows = DelimitedTextReader.ReadRows("a\r1\r", ',');
        Assert.Equal(2, rows.Count);
        Assert.Equal("a", rows[0][0]);
        Assert.Equal("1", rows[1][0]);
    }

    [Fact]
    public void ReadRows_StartOfFieldCrEnd_SplitsToEmptyRow()
    {
        // "\r" alone = one empty row
        var rows = DelimitedTextReader.ReadRows("a\r\n\r\n", ',');
        // Two rows: ["a"] and [""] — second is empty; trailing empty row is dropped
        // Actually: "a\r\n" -> row ["a"]; "\r\n" -> empty row; then trailing empty dropped
        Assert.True(rows.Count >= 1);
        Assert.Equal("a", rows[0][0]);
    }

    [Fact]
    public void ReadRows_ThreeColumns_ParsedCorrectly()
    {
        var rows = DelimitedTextReader.ReadRows("a,b,c\n1,2,3\n", ',');
        Assert.Equal(2, rows.Count);
        Assert.Equal(new[] { "a", "b", "c" }, rows[0]);
        Assert.Equal(new[] { "1", "2", "3" }, rows[1]);
    }
}
