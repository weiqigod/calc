using System.Collections.Immutable;
using Calc.Core.Types;
using Calc.IO;

namespace Calc.IO.Tests;

public class JsonPipelineTests
{
    // Helper: process JSON text, assert succeeded (no warnings), and return bindings.
    private static ImmutableArray<ImportedBinding> Process(string json, string stem = "file") =>
        JsonPipeline.Process(json, stem).Bindings;

    // Helper: process JSON and return warnings.
    private static ImmutableArray<string> ProcessWarnings(string json, string stem = "file") =>
        JsonPipeline.Process(json, stem).Warnings;

    // ─────────────────────────────────────────────
    // Type mapping (behaviors 1, 6)
    // ─────────────────────────────────────────────

    [Fact]
    public void Process_PlainObject_NumberInteger_MapsToIntegerValue()
    {
        var bindings = Process("{\"n\":3}");
        Assert.Single(bindings);
        Assert.Equal("n", bindings[0].Name);
        var v = Assert.IsType<IntegerValue>(bindings[0].Value);
        Assert.Equal(3L, v.Value);
    }

    [Fact]
    public void Process_PlainObject_NumberDecimalPoint_MapsToFloatScalar()
    {
        var bindings = Process("{\"x\":1.0}");
        Assert.Single(bindings);
        var v = Assert.IsType<ScalarValue>(bindings[0].Value);
        Assert.True(v.IsFloat);
        Assert.Equal(1.0m, v.Value);
    }

    [Theory]
    [InlineData("{\"n\":1}", false)]
    [InlineData("{\"n\":1.0}", true)]
    [InlineData("{\"n\":1e3}", true)]
    [InlineData("{\"n\":-0}", false)]
    [InlineData("{\"n\":9.81}", true)]
    public void Process_Number_IntegerVsFloat(string json, bool isFloat)
    {
        var bindings = Process(json);
        Assert.Single(bindings);
        if (isFloat)
        {
            var sv = Assert.IsType<ScalarValue>(bindings[0].Value);
            Assert.True(sv.IsFloat);
        }
        else
        {
            Assert.IsType<IntegerValue>(bindings[0].Value);
        }
    }

    [Fact]
    public void Process_HugeInteger_OverflowsToDecimalScalar()
    {
        // A number larger than Int64.MaxValue (9223372036854775807) → ScalarValue(IsFloat:false)
        var bindings = Process("{\"n\":99999999999999999999}");
        Assert.Single(bindings);
        var sv = Assert.IsType<ScalarValue>(bindings[0].Value);
        Assert.False(sv.IsFloat);
        Assert.Equal(99999999999999999999m, sv.Value);
    }

    [Fact]
    public void Process_ArrayOfNumbers_MapsToVector()
    {
        var bindings = Process("{\"r\":[20.1,20.5,21.0]}");
        Assert.Single(bindings);
        Assert.Equal("r", bindings[0].Name);
        var v = Assert.IsType<VectorValue>(bindings[0].Value);
        Assert.Equal(3, v.Elements.Length);
    }

    [Fact]
    public void Process_EqualLengthArrays_MapsToMatrix()
    {
        var bindings = Process("{\"t\":[[1,0],[0,1]]}");
        Assert.Single(bindings);
        Assert.Equal("t", bindings[0].Name);
        var m = Assert.IsType<MatrixValue>(bindings[0].Value);
        Assert.Equal(2, m.Rows);
        Assert.Equal(2, m.Cols);
    }

    [Fact]
    public void Process_ReImObject_MapsToComplex()
    {
        var bindings = Process("{\"z\":{\"re\":3,\"im\":4}}");
        Assert.Single(bindings);
        Assert.Equal("z", bindings[0].Name);
        var c = Assert.IsType<ComplexValue>(bindings[0].Value);
        Assert.Equal(3m, c.Real);
        Assert.Equal(4m, c.Imaginary);
    }

    [Fact]
    public void Process_Boolean_MapsToBoolean()
    {
        var bindings = Process("{\"b\":true}");
        Assert.Single(bindings);
        var b = Assert.IsType<BooleanValue>(bindings[0].Value);
        Assert.True(b.Value);
    }

    [Fact]
    public void Process_Decimal_PreservesExactValue()
    {
        // Must parse as decimal (exact), not double (imprecise).
        // 0.1 is not exactly representable in double but is in decimal.
        var bindings = Process("{\"x\":0.1}");
        Assert.Single(bindings);
        var sv = Assert.IsType<ScalarValue>(bindings[0].Value);
        Assert.Equal(0.1m, sv.Value);
    }

    // ─────────────────────────────────────────────
    // Skip-with-warning (behaviors 2, 7)
    // ─────────────────────────────────────────────

    [Fact]
    public void Process_StringValue_SkippedWithWarning()
    {
        var result = JsonPipeline.Process("{\"name\":\"lab\"}");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
        Assert.Contains("name", result.Warnings[0]);
    }

    [Fact]
    public void Process_NestedObject_SkippedWithWarning()
    {
        var result = JsonPipeline.Process("{\"meta\":{\"a\":1}}");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
        Assert.Contains("meta", result.Warnings[0]);
    }

    [Fact]
    public void Process_MixedArray_SkippedWithWarning()
    {
        var result = JsonPipeline.Process("{\"m\":[1,2,\"x\"]}");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
        Assert.Contains("m", result.Warnings[0]);
    }

    [Fact]
    public void Process_RaggedArrayOfArrays_NotMatrix_SkippedWithWarning()
    {
        // Engineering §12 note 2: ragged inner arrays → skip, not matrix
        var result = JsonPipeline.Process("{\"r\":[[1,2],[3]]}");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
        Assert.Contains("r", result.Warnings[0]);
    }

    [Fact]
    public void Process_ComplexWithExtraKey_SkippedAsNestedObject()
    {
        var result = JsonPipeline.Process("{\"z\":{\"re\":3,\"im\":4,\"extra\":5}}");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
        Assert.Contains("z", result.Warnings[0]);
    }

    [Fact]
    public void Process_ComplexMissingIm_Skipped()
    {
        var result = JsonPipeline.Process("{\"z\":{\"re\":3}}");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
        Assert.Contains("z", result.Warnings[0]);
    }

    [Fact]
    public void Process_ComplexReNotNumber_Skipped()
    {
        var result = JsonPipeline.Process("{\"z\":{\"re\":\"x\",\"im\":4}}");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
        Assert.Contains("z", result.Warnings[0]);
    }

    [Fact]
    public void Process_NullValue_Skipped()
    {
        var result = JsonPipeline.Process("{\"x\":null}");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
        Assert.Contains("x", result.Warnings[0]);
    }

    [Fact]
    public void Process_EmptyArrayValue_Skipped()
    {
        var result = JsonPipeline.Process("{\"e\":[]}");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
        Assert.Contains("e", result.Warnings[0]);
    }

    [Fact]
    public void Process_InnerArrayNonNumber_NotMatrix_Skipped()
    {
        var result = JsonPipeline.Process("{\"m\":[[1,2],[3,\"x\"]]}");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
        Assert.Contains("m", result.Warnings[0]);
    }

    // ─────────────────────────────────────────────
    // Shape 3: tabular array of uniform objects (behavior 3)
    // ─────────────────────────────────────────────

    [Fact]
    public void Process_UniformObjectArray_EachKeyBecomesColumnVector()
    {
        // Shape 3 (tabular) routes through the column channel, not bindings (spec §11).
        var result = JsonPipeline.Process("[{\"time\":0,\"temp\":20.1},{\"time\":1,\"temp\":20.5}]");
        Assert.True(result.IsColumnar);
        Assert.Empty(result.Bindings);
        Assert.Equal(2, result.Columns.Length);
        Assert.Equal("time", result.Columns[0].Name);
        Assert.IsType<VectorValue>(result.Columns[0].Values);
        Assert.Equal("temp", result.Columns[1].Name);
        Assert.IsType<VectorValue>(result.Columns[1].Values);
    }

    [Fact]
    public void Process_TabularMatchesCsv_ColumnVectorContent()
    {
        // The tabular array should produce the same column vectors as the equivalent CSV.
        var result = JsonPipeline.Process("[{\"a\":1,\"b\":10},{\"a\":2,\"b\":20}]");
        Assert.True(result.IsColumnar);
        Assert.Equal(2, result.Columns.Length);
        var aVec = result.Columns[0].Values;
        var bVec = result.Columns[1].Values;
        Assert.Equal(2, aVec.Elements.Length);
        Assert.Equal(2, bVec.Elements.Length);
        Assert.IsType<IntegerValue>(aVec.Elements[0]);
        Assert.Equal(1L, ((IntegerValue)aVec.Elements[0]).Value);
    }

    [Fact]
    public void Process_NonUniformObjectArray_WholeFileSkipped()
    {
        // [{"a":1},{"a":2,"b":3}] → non-uniform → whole-file skip
        var result = JsonPipeline.Process("[{\"a\":1},{\"a\":2,\"b\":3}]");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void Process_TabularNonNumberColumn_SkippedColumnWithWarning()
    {
        // Keep numeric columns, skip string columns — result is still columnar (Shape 3).
        var result = JsonPipeline.Process("[{\"a\":1,\"label\":\"x\"},{\"a\":2,\"label\":\"y\"}]");
        Assert.True(result.IsColumnar);
        Assert.Single(result.Columns);
        Assert.Equal("a", result.Columns[0].Name);
        Assert.Single(result.Warnings);
        Assert.Contains("label", result.Warnings[0]);
    }

    [Fact]
    public void Process_TabularNullCell_MapsToNaN()
    {
        var result = JsonPipeline.Process("[{\"a\":1},{\"a\":null}]");
        Assert.True(result.IsColumnar);
        Assert.Single(result.Columns);
        var vec = result.Columns[0].Values;
        Assert.Equal(2, vec.Elements.Length);
        Assert.IsType<NaNValue>(vec.Elements[1]);
    }

    // ─────────────────────────────────────────────
    // Shape 4: array of bare numbers (behavior 4)
    // ─────────────────────────────────────────────

    [Fact]
    public void Process_NumberArray_SingleVectorNamedAfterStem()
    {
        var result = JsonPipeline.Process("[1.5,2.3,4.1]", "samples");
        Assert.Single(result.Bindings);
        Assert.Equal("samples", result.Bindings[0].Name);
        Assert.IsType<VectorValue>(result.Bindings[0].Value);
    }

    [Fact]
    public void Process_NumberArrayStem_Sanitized()
    {
        var result = JsonPipeline.Process("[1.5,2.3]", "my data");
        Assert.Single(result.Bindings);
        Assert.Equal("my_data", result.Bindings[0].Name);
    }

    [Fact]
    public void Process_NumberArrayStem_LeadingDigit_Sanitized()
    {
        var result = JsonPipeline.Process("[1,2,3]", "123data");
        Assert.Single(result.Bindings);
        Assert.Equal("_123data", result.Bindings[0].Name);
    }

    // ─────────────────────────────────────────────
    // Edge shapes
    // ─────────────────────────────────────────────

    [Fact]
    public void Process_EmptyArray_WholeFileSkipped()
    {
        var result = JsonPipeline.Process("[]");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void Process_TopLevelMatrix_WholeFileSkipped()
    {
        // Array-of-arrays at root is not a recognized shape (no binding name for stem-naming)
        var result = JsonPipeline.Process("[[1,2],[3,4]]");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void Process_TopLevelScalar_WholeFileSkipped()
    {
        var result = JsonPipeline.Process("42");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void Process_EmptyObject_ZeroBindingsNoWarning()
    {
        var result = JsonPipeline.Process("{}");
        Assert.Empty(result.Bindings);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Process_VarsKey_SkippedDeferred()
    {
        // {"vars":{...}} → 0 bindings + "not yet supported" warning (P4-004 seam)
        var result = JsonPipeline.Process("{\"vars\":{\"x\":1}}");
        Assert.Empty(result.Bindings);
        Assert.Single(result.Warnings);
        Assert.Contains("not yet supported", result.Warnings[0]);
    }

    [Fact]
    public void Process_BindingsPreserveDocumentOrder()
    {
        // Document order must be preserved: b comes before a.
        var result = JsonPipeline.Process("{\"b\":1,\"a\":2}");
        Assert.Equal(2, result.Bindings.Length);
        Assert.Equal("b", result.Bindings[0].Name);
        Assert.Equal("a", result.Bindings[1].Name);
    }

    [Fact]
    public void Process_MixedBindingsAndSkips_OnlyBindingsReturned()
    {
        // Skipped items appear in warnings; bound items appear in bindings.
        var result = JsonPipeline.Process("{\"g\":9.81,\"name\":\"lab\",\"h\":1.5}");
        Assert.Equal(2, result.Bindings.Length);
        Assert.Equal("g", result.Bindings[0].Name);
        Assert.Equal("h", result.Bindings[1].Name);
        Assert.Single(result.Warnings);
    }
}
