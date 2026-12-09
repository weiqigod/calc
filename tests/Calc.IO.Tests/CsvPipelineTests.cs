using System.Collections.Immutable;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using Calc.IO;

namespace Calc.IO.Tests;

public class CsvPipelineTests
{
    [Fact]
    public void Process_HeaderAt1000Columns_IsAccepted()
    {
        var header = string.Join(',', Enumerable.Range(1, 1000).Select(i => $"c{i}"));
        var row = string.Join(',', Enumerable.Repeat("1", 1000));

        var result = CsvPipeline.Process($"{header}\n{row}\n", ',');

        Assert.Equal(1000, result.Columns.Length);
    }

    [Fact]
    public void Process_HeaderOver1000Columns_RaisesSystemLimitError()
    {
        var header = string.Join(',', Enumerable.Range(1, 1001).Select(i => $"c{i}"));

        var error = Assert.Throws<CalcError>(() => CsvPipeline.Process(header, ','));

        Assert.Equal(ErrorKind.CsvParse, error.Kind);
        Assert.Contains("1001 columns", error.Message);
        Assert.Contains("maximum of 1000", error.Message);
    }

    // --- column type tests ---

    [Fact]
    public void Process_IntegerColumn_ProducesIntegerValues()
    {
        var result = CsvPipeline.Process("n\n1\n2\n3\n", ',');

        Assert.Single(result.Columns);
        var col = result.Columns[0];
        Assert.Equal("n", col.Name);
        Assert.Equal(3, col.Count);
        Assert.All(col.Values.Elements, e => Assert.IsType<IntegerValue>(e));
        Assert.Equal(1L, ((IntegerValue)col.Values.Elements[0]).Value);
        Assert.Equal(2L, ((IntegerValue)col.Values.Elements[1]).Value);
        Assert.Equal(3L, ((IntegerValue)col.Values.Elements[2]).Value);
    }

    [Fact]
    public void Process_DecimalColumn_ProducesFloatScalarValues()
    {
        var result = CsvPipeline.Process("t\n20.1\n21.0\n", ',');

        Assert.Single(result.Columns);
        var col = result.Columns[0];
        Assert.Equal(2, col.Count);
        Assert.All(col.Values.Elements, e =>
        {
            var sv = Assert.IsType<ScalarValue>(e);
            Assert.True(sv.IsFloat);
        });
    }

    [Fact]
    public void Process_MixedWholeAndDecimalInColumn_WholeColumnIsFloat()
    {
        // When any non-empty cell has a decimal point, the whole column is float
        var result = CsvPipeline.Process("t\n21\n20.5\n", ',');

        Assert.Single(result.Columns);
        var col = result.Columns[0];
        Assert.Equal(2, col.Count);
        // First element (21) must be ScalarValue(21m, IsFloat: true), NOT IntegerValue
        var first = Assert.IsType<ScalarValue>(col.Values.Elements[0]);
        Assert.True(first.IsFloat);
        Assert.Equal(21m, first.Value);
    }

    [Fact]
    public void Process_EmptyCell_ProducesNaNValue()
    {
        var result = CsvPipeline.Process("x\n1\n\n3\n", ',');

        Assert.Single(result.Columns);
        var col = result.Columns[0];
        Assert.Equal(3, col.Count);
        Assert.IsType<IntegerValue>(col.Values.Elements[0]); // 1 is integer
        Assert.IsType<NaNValue>(col.Values.Elements[1]);     // empty → NaN
        Assert.IsType<IntegerValue>(col.Values.Elements[2]); // 3 is integer
    }

    [Fact]
    public void Process_WhitespaceCell_ProducesNaNValue()
    {
        var result = CsvPipeline.Process("x\n1\n   \n3\n", ',');

        Assert.Single(result.Columns);
        var col = result.Columns[0];
        Assert.IsType<NaNValue>(col.Values.Elements[1]);
    }

    [Fact]
    public void Process_MultipleColumns_OnePerHeader()
    {
        // Sensor CSV from task observable
        const string csv = "time,temp_celsius,pressure_kpa\n0,20.1,101.3\n1,20.5,101.2\n2,21.0,101.1\n3,21.3,101.0\n";
        var result = CsvPipeline.Process(csv, ',');

        Assert.Equal(3, result.Columns.Length);
        Assert.Equal("time", result.Columns[0].Name);
        Assert.Equal("temp_celsius", result.Columns[1].Name);
        Assert.Equal("pressure_kpa", result.Columns[2].Name);
        Assert.All(result.Columns, col => Assert.Equal(4, col.Count));
    }

    [Fact]
    public void Process_TsvDelimiter_SplitsOnTab()
    {
        var result = CsvPipeline.Process("a\tb\n1\t2\n", '\t');

        Assert.Equal(2, result.Columns.Length);
        Assert.Equal("a", result.Columns[0].Name);
        Assert.Equal("b", result.Columns[1].Name);
        Assert.Single(result.Columns[0].Values.Elements);
        Assert.Single(result.Columns[1].Values.Elements);
    }

    [Fact]
    public void Process_HeaderOnly_ProducesEmptyColumns()
    {
        var result = CsvPipeline.Process("a,b\n", ',');

        Assert.Equal(2, result.Columns.Length);
        Assert.Equal(0, result.Columns[0].Count);
        Assert.Equal(0, result.Columns[1].Count);
    }

    [Fact]
    public void Process_CrlfLineEndings_Parsed()
    {
        var result = CsvPipeline.Process("a\r\n1\r\n2\r\n", ',');

        Assert.Single(result.Columns);
        Assert.Equal(2, result.Columns[0].Count);
    }

    [Fact]
    public void Process_TrailingNewline_NoPhantomRow()
    {
        // "a\n1\n2\n" should yield exactly 2 elements, not 3 (phantom empty row)
        var result = CsvPipeline.Process("a\n1\n2\n", ',');

        Assert.Single(result.Columns);
        Assert.Equal(2, result.Columns[0].Count);
    }

    [Fact]
    public void Process_ValuesWithSurroundingWhitespace_Trimmed()
    {
        var result = CsvPipeline.Process("a\n 1 \n 2 \n", ',');

        Assert.Single(result.Columns);
        Assert.Equal(2, result.Columns[0].Count);
        Assert.Equal(1L, ((IntegerValue)result.Columns[0].Values.Elements[0]).Value);
        Assert.Equal(2L, ((IntegerValue)result.Columns[0].Values.Elements[1]).Value);
    }

    [Fact]
    public void Process_SensorColumn_FormatsExactly()
    {
        // behavior 4 requires [20.1, 20.5, 21.0, 21.3] exactly (21.0 not 21)
        const string csv = "time,temp_celsius,pressure_kpa\n0,20.1,101.3\n1,20.5,101.2\n2,21.0,101.1\n3,21.3,101.0\n";
        var result = CsvPipeline.Process(csv, ',');

        var tempCol = result.Columns[1]; // temp_celsius
        var formatted = ValueFormatter.Format(tempCol.Values);
        Assert.Equal("[20.1, 20.5, 21.0, 21.3]", formatted);
    }

    [Fact]
    public void Process_EmptyText_ReturnsEmptyResult()
    {
        var result = CsvPipeline.Process("", ',');

        Assert.Empty(result.Columns);
    }

    [Fact]
    public void Process_NaNInIntegerColumn_DoesNotPromoteIntegers()
    {
        // An empty cell in an otherwise-integer column: non-NaN elements stay IntegerValue
        var result = CsvPipeline.Process("x\n1\n\n3\n", ',');

        var col = result.Columns[0];
        Assert.IsType<IntegerValue>(col.Values.Elements[0]);
        Assert.IsType<NaNValue>(col.Values.Elements[1]);
        Assert.IsType<IntegerValue>(col.Values.Elements[2]);
    }

    // --- P4-002: new behavior tests ---

    [Fact]
    public void Process_NonNumericColumn_SkippedAndWarned()
    {
        // "a,location\n1,lab-a\n2,lab-b\n" -> only column "a" kept; warning about location
        var result = CsvPipeline.Process("a,location\n1,lab-a\n2,lab-b\n", ',');

        Assert.Single(result.Columns);
        Assert.Equal("a", result.Columns[0].Name);
        Assert.Contains(result.Warnings, w => w.Contains("skipped 1 non-numeric column: location"));
    }

    [Fact]
    public void Process_NonAsciiHeader_RenamedAndWarned()
    {
        // "Temp (°C)\n20.1\n" -> col "temp_c"; warning contains "renamed columns:" and "temp_c"
        var result = CsvPipeline.Process("Temp (°C)\n20.1\n", ',');

        Assert.Single(result.Columns);
        Assert.Equal("temp_c", result.Columns[0].Name);
        Assert.Contains(result.Warnings, w => w.Contains("renamed columns:") && w.Contains("temp_c"));
    }

    [Fact]
    public void Process_LeadingDigitHeader_GetsUnderscore()
    {
        // "3d_pos\n1\n" -> col "_3d_pos" (leading underscore for digit start)
        var result = CsvPipeline.Process("3d_pos\n1\n", ',');

        Assert.Single(result.Columns);
        Assert.Equal("_3d_pos", result.Columns[0].Name);
    }

    [Fact]
    public void Process_DuplicateHeaders_SuffixedAndWarned()
    {
        // "value,value\n1,2\n3,4\n" -> names ["value","value_2"]; warning contains "value_2"
        var result = CsvPipeline.Process("value,value\n1,2\n3,4\n", ',');

        Assert.Equal(2, result.Columns.Length);
        Assert.Equal("value", result.Columns[0].Name);
        Assert.Equal("value_2", result.Columns[1].Name);
        Assert.Contains(result.Warnings, w => w.Contains("value_2"));
    }

    [Fact]
    public void Process_DuplicateCollidesWithExistingSuffix_BumpsFurther()
    {
        // "value,value,value_2\n1,2,3\n" -> ["value","value_2","value_3"]
        var result = CsvPipeline.Process("value,value,value_2\n1,2,3\n", ',');

        Assert.Equal(3, result.Columns.Length);
        Assert.Equal("value", result.Columns[0].Name);
        Assert.Equal("value_2", result.Columns[1].Name);
        Assert.Equal("value_3", result.Columns[2].Name);
    }

    [Fact]
    public void Process_AllColumnsNonNumeric_NoColumnsAllSkipped()
    {
        // "name,city\nbob,nyc\n" -> no columns; warning mentions both skipped names
        var result = CsvPipeline.Process("name,city\nbob,nyc\n", ',');

        Assert.Empty(result.Columns);
        Assert.Contains(result.Warnings, w => w.Contains("name") && w.Contains("city"));
    }

    [Fact]
    public void Process_HeaderOnly_StillNumericEmptyColumns()
    {
        // regression: header-only file should produce columns (empty ones), no skip
        var result = CsvPipeline.Process("a,b\n", ',');

        Assert.Equal(2, result.Columns.Length);
    }

    [Fact]
    public void Process_EmptyHeaderSanitizesToEmpty_FallbackName()
    {
        // "°°°\n1\n" -> col "column_1"; rename warning present
        var result = CsvPipeline.Process("°°°\n1\n", ',');

        Assert.Single(result.Columns);
        Assert.Equal("column_1", result.Columns[0].Name);
        Assert.Contains(result.Warnings, w => w.Contains("renamed columns:"));
    }

    [Fact]
    public void Process_MixedNumericAndNonNumericCells_ColumnIsNonNumeric_Skipped()
    {
        // "x\n1\nabc\n" -> x skipped (one non-numeric cell makes whole column non-numeric)
        var result = CsvPipeline.Process("x\n1\nabc\n", ',');

        Assert.Empty(result.Columns);
        Assert.Contains(result.Warnings, w => w.Contains("skipped") && w.Contains("x"));
    }

    [Fact]
    public void Process_RaggedRow_ThrowsCsvParseWithRowNumber()
    {
        // header 3 cols + 13 good data rows + 1 short row -> "at row 15: expected 3 columns, found 2"
        var sb = new System.Text.StringBuilder("a,b,c\n");
        for (var i = 0; i < 13; i++) sb.Append("1,2,3\n");
        sb.Append("4,5\n"); // row 15 (header=row1, 13 good rows=rows 2-14, bad row=row 15)
        var csv = sb.ToString();

        var ex = Assert.Throws<CalcError>(() => CsvPipeline.Process(csv, ','));
        Assert.Equal(ErrorKind.CsvParse, ex.Kind);
        Assert.Contains("at row 15: expected 3 columns, found 2", ex.Message);
        Assert.NotNull(ex.Hint);
    }

    [Fact]
    public void Process_NonNumericDuplicate_SkippedThenNoSuffixNeeded()
    {
        // numeric "value" + non-numeric "value" (string cells) -> skip non-numeric "value";
        // surviving numeric "value" needs no suffix
        var result = CsvPipeline.Process("value,value\n1,abc\n2,def\n", ',');

        Assert.Single(result.Columns);
        Assert.Equal("value", result.Columns[0].Name);
    }

    [Fact]
    public void Process_LeadingBomViaProcess_HeaderClean()
    {
        // "﻿a\n1\n" -> col "a" (BOM stripped via DelimitedTextReader)
        var result = CsvPipeline.Process("﻿a\n1\n", ',');

        Assert.Single(result.Columns);
        Assert.Equal("a", result.Columns[0].Name);
    }

    [Fact]
    public void Process_CleanSensorCsv_NoWarnings()
    {
        // A fully clean CSV with already-sanitized headers should produce no warnings
        const string csv = "time,temp_celsius,pressure_kpa\n0,20.1,101.3\n1,20.5,101.2\n";
        var result = CsvPipeline.Process(csv, ',');

        Assert.Equal(3, result.Columns.Length);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Process_AllThreeWarningTypes_EmittedInPinnedOrder()
    {
        // Triggers all three warning kinds at once and pins their order:
        //   [0] skipped non-numeric   [1] renamed duplicate   [2] header rename
        // (spec §11 / task observable order; CsvPipeline Step 9). Assert.Contains is
        // order-insensitive, so positional assertions are required to catch a reorder.
        //   Temp (°C) -> temp_c       (header rename -> warning[2])
        //   value, value              (duplicate -> value_2 -> warning[1])
        //   location (lab-a/lab-b)    (non-numeric -> skipped -> warning[0])
        var result = CsvPipeline.Process(
            "Temp (°C),value,value,location\n20.1,1,2,lab-a\n20.5,3,4,lab-b\n", ',');

        // Three numeric columns survive: temp_c, value, value_2
        Assert.Equal(3, result.Columns.Length);
        Assert.Equal("temp_c", result.Columns[0].Name);
        Assert.Equal("value", result.Columns[1].Name);
        Assert.Equal("value_2", result.Columns[2].Name);

        // Exactly three warnings, in the required order
        Assert.Equal(3, result.Warnings.Length);
        Assert.StartsWith("skipped", result.Warnings[0]);
        Assert.Contains("location", result.Warnings[0]);
        Assert.StartsWith("renamed duplicate columns:", result.Warnings[1]);
        Assert.Contains("value_2", result.Warnings[1]);
        Assert.StartsWith("warning: renamed columns:", result.Warnings[2]);
        Assert.Contains("temp_c", result.Warnings[2]);
    }

    [Fact]
    public void Process_NumericColumns_ReturnPackedNumericVectors()
    {
        const string csv = "idx,voltage,label\n0,4.98,a\n1,,b\n2,5.02,c\n";
        var result = CsvPipeline.Process(csv, ',');

        Assert.Equal(2, result.Columns.Length);
        var idx = result.Columns[0].Values;
        var voltage = result.Columns[1].Values;

        Assert.True(idx.IsPackedInt64);
        Assert.False(idx.HasNaN);
        Assert.Equal(3, idx.Length);

        Assert.True(voltage.IsPackedDecimal);
        Assert.True(voltage.PackedIsFloat);
        Assert.True(voltage.HasNaN);
        Assert.Equal(3, voltage.Length);
        Assert.Equal(2, voltage.NonNaNCount);
        Assert.IsType<NaNValue>(voltage.ElementAt(1));
        Assert.Equal(new ScalarValue(5.02m, IsFloat: true), voltage.ElementAt(2));
    }
}
