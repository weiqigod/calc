using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Functions;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

/// <summary>
/// P5-017 engine-conformance tests. Every input deliberately carries an authoritative
/// binary64 payload whose decimal shadow is zero; a decimal-only implementation therefore
/// cannot accidentally pass these checks.
/// </summary>
public sealed class Float64BuiltinFunctionsTests
{
    private static readonly SourceSpan Span = new(1, 1, 1);

    private static ScalarValue F(double value, bool isFloat = true) =>
        new(0m, isFloat, value);

    private static ImmutableArray<CalcValue> Args(params CalcValue[] values) => [.. values];

    private static CalcValue Apply(string name, params CalcValue[] values) =>
        BuiltinFunctions.Apply(
            name,
            Args(values),
            Span,
            AngleMode.Radians,
            complex: true,
            strict: false,
            useFloat64: true);

    private static double Binary(CalcValue value)
    {
        var scalar = Assert.IsType<ScalarValue>(value);
        return Assert.IsType<double>(scalar.Binary64Value);
    }

    private static double Numeric(CalcValue value) => value switch
    {
        IntegerValue integer => integer.Value,
        ScalarValue { Binary64Value: { } binary } => binary,
        _ => throw new Xunit.Sdk.XunitException(
            $"expected an integer or binary64 scalar, got {value.GetType().Name}"),
    };

    [Fact]
    public void Apply_ElementaryTrigAndLog_UseBinary64Payload()
    {
        Assert.Equal(1e100, Binary(Apply("cbrt", F(1e300))));
        Assert.Equal(1e300, Binary(Apply("abs", F(-1e300))));
        Assert.Equal(1e200, Binary(Apply("floor", F(1e200))));
        Assert.Equal(
            Math.Sin(0.30000000000000004d),
            Binary(Apply("sin", F(0.30000000000000004d))));
        Assert.Equal(300d, Numeric(Apply("log10", F(1e300))));
    }

    [Fact]
    public void Apply_MultiArgumentMath_UsesBinary64Payload()
    {
        Assert.Equal(
            double.Hypot(1e200, 1e200),
            Binary(Apply("hypot", F(1e200), F(1e200))));
        Assert.Equal(1e200, Binary(Apply("clamp", F(1e200), F(1e100), F(1e300))));
        Assert.Equal(1.5e200, Binary(Apply("lerp", F(1e200), F(2e200), F(0.5))));
    }

    [Fact]
    public void Apply_Statistics_UseBinary64Payload()
    {
        var vector = new VectorValue([F(1e200), F(2e200), F(3e200)]);

        Assert.Equal(2e200, Binary(Apply("mean", vector)));
        Assert.Equal(2e200, Binary(Apply("median", vector)));
        Assert.Equal(1e200, Binary(Apply("stdev", vector)));
        Assert.Equal(1e200, Binary(Apply("min", vector)));
        Assert.Equal(3e200, Binary(Apply("max", vector)));
    }

    [Fact]
    public void Apply_Linspace_UsesBinary64Payload()
    {
        var result = Assert.IsType<VectorValue>(
            Apply("linspace", F(1e200), F(2e200), new IntegerValue(3)));

        Assert.Equal(1e200, Binary(result.Elements[0]));
        Assert.Equal(1.5e200, Binary(result.Elements[1]));
        Assert.Equal(2e200, Binary(result.Elements[2]));
    }

    [Fact]
    public void Apply_LinearAlgebra_UsesBinary64Payload()
    {
        var matrix = new MatrixValue(2, 2,
            [F(1e100), F(0), F(0), F(2e100)]);
        var rhs = new VectorValue([F(1e100), F(2e100)]);

        Assert.Equal(2e200, Binary(Apply("det", matrix)));

        var solution = Assert.IsType<VectorValue>(Apply("solve", matrix, rhs));
        Assert.Equal(1d, Numeric(solution.Elements[0]));
        Assert.Equal(1d, Numeric(solution.Elements[1]));

        var cross = Assert.IsType<VectorValue>(Apply(
            "cross",
            new VectorValue([F(1e200), F(0), F(0)]),
            new VectorValue([F(0), F(1), F(0)])));
        Assert.Equal(1e200, Binary(cross.Elements[2]));
    }

    [Fact]
    public void Apply_NonFiniteLinearAlgebraResult_IsOverflowError()
    {
        var left = new VectorValue([F(1e308), F(1e308)]);
        var right = new VectorValue([F(1e308), F(1e308)]);

        var error = Assert.Throws<CalcError>(() => Apply("dot", left, right));

        Assert.Equal(ErrorKind.Overflow, error.Kind);
    }

    [Fact]
    public void Apply_TemperatureConversion_UsesBinary64Payload()
    {
        var registry = new UnitRegistry();
        var resolved = registry.Resolve("degC");
        Assert.True(resolved.HasValue);
        var input = F(20d) with { Unit = resolved.Value };

        var result = Apply("toK", input);

        Assert.Equal(293.15d, Binary(result));
        Assert.Equal("K", result.Unit?.DisplayName);
    }

    [Fact]
    public void Apply_OrderingAndEquality_UseBinary64Payload()
    {
        var lower = F(1e200);
        var upper = F(1e300);
        var sorted = Assert.IsType<VectorValue>(
            Apply("sort", new VectorValue([upper, lower])));
        var unique = Assert.IsType<VectorValue>(
            Apply("unique", new VectorValue([upper, F(1e300), lower])));

        Assert.Equal(1e200, Binary(sorted.Elements[0]));
        Assert.Equal(1e300, Binary(sorted.Elements[1]));
        Assert.Equal(2, unique.Elements.Length);
        Assert.True(Assert.IsType<BooleanValue>(
            Apply("contains", new VectorValue([upper]), F(1e300))).Value);
    }

    [Fact]
    public void Apply_RoundAndIntegerFamilies_ConsumeBinary64Payload()
    {
        Assert.Equal(
            0.30000000000000004d,
            Binary(Apply("round", F(0.30000000000000004d), new IntegerValue(28))));
        Assert.Equal(6d, Numeric(Apply("gcd", F(48d), F(18d))));
        Assert.Equal(120d, Numeric(Apply("factorial", F(5d))));

        var zeros = Assert.IsType<VectorValue>(Apply("zeros", F(3d)));
        Assert.Equal(3, zeros.Elements.Length);
    }

    [Fact]
    public void Apply_NanSkippingStatistics_UseBinary64Payload()
    {
        var vector = new VectorValue([F(1e200), new NaNValue(), F(3e200)]);

        Assert.Equal(4e200, Binary(Apply("nansum", vector)));
        Assert.Equal(2e200, Binary(Apply("nanmean", vector)));
        Assert.Equal(2e200, Binary(Apply("nanmedian", vector)));
        Assert.Equal(
            Math.Sqrt(2d) * 1e200,
            Binary(Apply("nanstdev", vector)));
    }

    [Theory]
    [InlineData("sum", 1)]
    [InlineData("mean", 1)]
    [InlineData("median", 1)]
    [InlineData("stdev", 1)]
    [InlineData("min", 1)]
    [InlineData("max", 1)]
    [InlineData("variance", 2)]
    public void Apply_UnitStatisticWithNaN_PreservesResultDimension(
        string name, int expectedLengthExponent)
    {
        var meter = new UnitRegistry().Resolve("m");
        Assert.True(meter.HasValue);
        var vector = new VectorValue([F(1), new NaNValue(), F(3)])
        {
            Unit = meter.Value,
        };

        var result = Assert.IsType<NaNValue>(Apply(name, vector));

        Assert.Equal(expectedLengthExponent, result.Unit?.Length);
    }
}
