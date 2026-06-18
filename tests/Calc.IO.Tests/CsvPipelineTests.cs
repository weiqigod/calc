using System.Collections.Immutable;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using Calc.IO;

namespace Calc.IO.Tests;

public class CsvPipelineTests
{
    // --- column type tests ---

    [Fact]
    public void Process_IntegerColumn_ProducesIntegerValues()
    {
        var result = CsvPipeline.Process("n\n1\n2\n3\n", ',');

        Assert.Single(result);
        var col = result[0];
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

        Assert.Single(result);
        var col = result[0];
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

        Assert.Single(result);
        var col = result[0];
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

        Assert.Single(result);
        var col = result[0];
        Assert.Equal(3, col.Count);
        Assert.IsType<IntegerValue>(col.Values.Elements[0]); // 1 is integer
        Assert.IsType<NaNValue>(col.Values.Elements[1]);     // empty → NaN
        Assert.IsType<IntegerValue>(col.Values.Elements[2]); // 3 is integer
    }

    [Fact]
    public void Process_WhitespaceCell_ProducesNaNValue()
    {
        var result = CsvPipeline.Process("x\n1\n   \n3\n", ',');

        Assert.Single(result);
        var col = result[0];
        Assert.IsType<NaNValue>(col.Values.Elements[1]);
    }

    [Fact]
    public void Process_MultipleColumns_OnePerHeader()
    {
        // Sensor CSV from task observable
        const string csv = "time,temp_celsius,pressure_kpa\n0,20.1,101.3\n1,20.5,101.2\n2,21.0,101.1\n3,21.3,101.0\n";
        var result = CsvPipeline.Process(csv, ',');

        Assert.Equal(3, result.Length);
        Assert.Equal("time", result[0].Name);
        Assert.Equal("temp_celsius", result[1].Name);
        Assert.Equal("pressure_kpa", result[2].Name);
        Assert.All(result, col => Assert.Equal(4, col.Count));
    }

    [Theory]
    [InlineData('\t')]
    public void Process_TsvDelimiter_SplitsOnTab(char delimiter)
    {
        var result = CsvPipeline.Process("a\tb\n1\t2\n", delimiter);

        Assert.Equal(2, result.Length);
        Assert.Equal("a", result[0].Name);
        Assert.Equal("b", result[1].Name);
        Assert.Single(result[0].Values.Elements);
        Assert.Single(result[1].Values.Elements);
    }

    [Fact]
    public void Process_HeaderOnly_ProducesEmptyColumns()
    {
        var result = CsvPipeline.Process("a,b\n", ',');

        Assert.Equal(2, result.Length);
        Assert.Equal(0, result[0].Count);
        Assert.Equal(0, result[1].Count);
    }

    [Fact]
    public void Process_CrlfLineEndings_Parsed()
    {
        var result = CsvPipeline.Process("a\r\n1\r\n2\r\n", ',');

        Assert.Single(result);
        Assert.Equal(2, result[0].Count);
    }

    [Fact]
    public void Process_TrailingNewline_NoPhantomRow()
    {
        // "a\n1\n2\n" should yield exactly 2 elements, not 3 (phantom empty row)
        var result = CsvPipeline.Process("a\n1\n2\n", ',');

        Assert.Single(result);
        Assert.Equal(2, result[0].Count);
    }

    [Fact]
    public void Process_ValuesWithSurroundingWhitespace_Trimmed()
    {
        var result = CsvPipeline.Process("a\n 1 \n 2 \n", ',');

        Assert.Single(result);
        Assert.Equal(2, result[0].Count);
        Assert.Equal(1L, ((IntegerValue)result[0].Values.Elements[0]).Value);
        Assert.Equal(2L, ((IntegerValue)result[0].Values.Elements[1]).Value);
    }

    [Fact]
    public void Process_SensorColumn_FormatsExactly()
    {
        // behavior 4 requires [20.1, 20.5, 21.0, 21.3] exactly (21.0 not 21)
        const string csv = "time,temp_celsius,pressure_kpa\n0,20.1,101.3\n1,20.5,101.2\n2,21.0,101.1\n3,21.3,101.0\n";
        var result = CsvPipeline.Process(csv, ',');

        var tempCol = result[1]; // temp_celsius
        var formatted = ValueFormatter.Format(tempCol.Values);
        Assert.Equal("[20.1, 20.5, 21.0, 21.3]", formatted);
    }

    [Fact]
    public void Process_EmptyText_ReturnsEmptyResult()
    {
        var result = CsvPipeline.Process("", ',');

        Assert.Empty(result);
    }

    [Fact]
    public void Process_NaNInIntegerColumn_DoesNotPromoteIntegers()
    {
        // An empty cell in an otherwise-integer column: non-NaN elements stay IntegerValue
        var result = CsvPipeline.Process("x\n1\n\n3\n", ',');

        var col = result[0];
        Assert.IsType<IntegerValue>(col.Values.Elements[0]);
        Assert.IsType<NaNValue>(col.Values.Elements[1]);
        Assert.IsType<IntegerValue>(col.Values.Elements[2]);
    }
}
