using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Evaluation;
using Calc.Core.Types;

namespace Calc.Core.Tests;

public class TypeNameTests
{
    [Fact]
    public void Of_Integer_ReturnsInteger() =>
        Assert.Equal("integer", TypeName.Of(new IntegerValue(5)));

    [Fact]
    public void Of_Scalar_ReturnsScalar() =>
        Assert.Equal("scalar", TypeName.Of(new ScalarValue(2.5m, IsFloat: true)));

    [Fact]
    public void Of_Boolean_ReturnsBoolean() =>
        Assert.Equal("boolean", TypeName.Of(new BooleanValue(true)));

    [Fact]
    public void Of_Complex_ReturnsComplex() =>
        Assert.Equal("complex", TypeName.Of(new ComplexValue(3m, 4m)));

    [Fact]
    public void Of_String_ReturnsString() =>
        Assert.Equal("string", TypeName.Of(new StringValue("hi")));

    [Fact]
    public void Of_NaN_ReturnsNaN() =>
        Assert.Equal("NaN", TypeName.Of(new NaNValue()));

    [Theory]
    [InlineData(1, "function (1 param)")]
    [InlineData(2, "function (2 params)")]
    public void Of_Function_ReportsArity(int arity, string expected)
    {
        var ps = Enumerable.Range(0, arity).Select(i => $"p{i}").ToImmutableArray();
        var fn = new FunctionValue(
            "f",
            ps,
            new FunctionBody(ImmutableArray<Expr>.Empty, new NumberLiteral(0m, IsInteger: true)),
            Evaluation.Environment.Empty);
        Assert.Equal(expected, TypeName.Of(fn));
    }

    // P3-001: vector type name
    [Fact]
    public void Of_Vector_ReturnsVector() =>
        Assert.Equal("vector", TypeName.Of(new VectorValue([new IntegerValue(1)])));

    [Fact]
    public void Of_EmptyVector_ReturnsVector() =>
        Assert.Equal("vector", TypeName.Of(new VectorValue([])));

    // P3-005: matrix type name
    [Fact]
    public void Of_Matrix_ReturnsMatrix() =>
        Assert.Equal("matrix", TypeName.Of(new MatrixValue(2, 2,
            [new IntegerValue(1), new IntegerValue(2), new IntegerValue(3), new IntegerValue(4)])));
}
