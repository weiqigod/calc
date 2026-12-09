using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Xunit;

namespace Calc.Core.Tests;

/// <summary>
/// Regression tests for bugs uncovered during the codebase audit and live dogfooding.
/// </summary>
public sealed class AuditBugFixTests
{
    private static Session CreateSession(bool useFloat64 = false, bool strict = false)
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with
        {
            UseFloat64 = useFloat64,
            Strict = strict,
        });
        return session;
    }

    // ─── Temperature arithmetic & conversion ─────────────────────────────────

    [Theory]
    [InlineData("20 degC + 5", false)]
    [InlineData("20 degC - 5", false)]
    [InlineData("20 degC + 5 m", false)]
    [InlineData("20 degC - 5 m", false)]
    [InlineData("5 + 20 degC", false)]
    [InlineData("5 - 20 degC", false)]
    [InlineData("5 m + 20 degC", false)]
    [InlineData("5 m - 20 degC", false)]
    [InlineData("20 degC + 5", true)]
    [InlineData("5 m + 20 degC", true)]
    public void Evaluate_AbsoluteTemperatureWithNonTemperature_IsUnitMismatch(
        string source, bool useFloat64)
    {
        var result = CreateSession(useFloat64).Evaluate(source);

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.UnitMismatch, result.Error.Kind);
    }

    [Theory]
    [InlineData("20 degC - 68 degF", "0 deltaC", false)]
    [InlineData("68 degF - 20 degC", "0 deltaF", false)]
    [InlineData("100 degC - 32 degF", "100 deltaC", false)]
    [InlineData("212 degF - 0 degC", "180 deltaF", false)]
    [InlineData("20 degC - 68 degF", "0 deltaC", true)]
    [InlineData("68 degF - 20 degC", "0 deltaF", true)]
    [InlineData("100 degC - 32 degF", "100 deltaC", true)]
    [InlineData("212 degF - 0 degC", "180 deltaF", true)]
    public void Evaluate_CrossScaleAbsoluteTemperatureSubtraction_ConvertsOffsets(
        string source, string expected, bool useFloat64)
    {
        var result = CreateSession(useFloat64).Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Theory]
    [InlineData("300 K => degC", false)]
    [InlineData("300 K => degF", false)]
    [InlineData("5 deltaC => degC", false)]
    [InlineData("300 K => degC", true)]
    public void Evaluate_ConvertToAbsoluteTemperatureWithArrow_IsUnitMismatch(
        string source, bool useFloat64)
    {
        var result = CreateSession(useFloat64).Evaluate(source);

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.UnitMismatch, result.Error.Kind);
    }

    // ─── Modulo (%) with units ───────────────────────────────────────────────

    [Theory]
    [InlineData("7 m % 3 m", "1 m", false)]
    [InlineData("7 m % 300 cm", "1 m", false)]
    [InlineData("-7 m % 3 m", "2 m", false)]
    [InlineData("7 m % 3 m", "1 m", true)]
    [InlineData("7 m % 300 cm", "1 m", true)]
    public void Evaluate_ModuloWithCompatibleUnits_ReconcilesAndPreservesUnit(
        string source, string expected, bool useFloat64)
    {
        var result = CreateSession(useFloat64).Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Theory]
    [InlineData("7 m % 3 s", false)]
    [InlineData("7 m % 3", false)]
    [InlineData("7 % 3 m", false)]
    [InlineData("20 degC % 5 degC", false)]
    [InlineData("7 m % 3 s", true)]
    [InlineData("7 m % 3", true)]
    public void Evaluate_ModuloWithIncompatibleOrOffsetUnits_IsUnitMismatch(
        string source, bool useFloat64)
    {
        var result = CreateSession(useFloat64).Evaluate(source);

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.UnitMismatch, result.Error.Kind);
    }

    // ─── Unit attachment validation ──────────────────────────────────────────

    [Fact]
    public void Evaluate_UnitAttachment_OnAlreadyUnitBearingValue_IsAlreadyHasUnit()
    {
        var result = CreateSession().Evaluate("(5 m) s");

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.AlreadyHasUnit, result.Error.Kind);
    }

    [Theory]
    [InlineData("true m")]
    [InlineData("\"hi\" m")]
    [InlineData("[true, false] m")]
    public void Evaluate_UnitAttachment_OnNonNumericValue_IsTypeError(string source)
    {
        var result = CreateSession().Evaluate(source);

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Type, result.Error.Kind);
    }

    // ─── Indexing & ranges with unit-bearing integers ────────────────────────

    [Theory]
    [InlineData("[10, 20, 30][1 m]")]
    [InlineData("[1, 2; 3, 4][0 m, 1]")]
    [InlineData("[1, 2; 3, 4][0, 1 s]")]
    [InlineData("[1 m..5]")]
    [InlineData("[1..5 s]")]
    [InlineData("[1..2 m..5]")]
    public void Evaluate_IndexingAndRangesWithUnitBearingIntegers_IsUnitMismatch(string source)
    {
        var result = CreateSession().Evaluate(source);

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.UnitMismatch, result.Error.Kind);
    }

    // ─── Strict-mode inverse trig rejects angle units ────────────────────────

    [Theory]
    [InlineData("asin(0.5 deg)", false)]
    [InlineData("acos(0.5 rad)", false)]
    [InlineData("atan(1 deg)", false)]
    [InlineData("asin(0.5 deg)", true)]
    [InlineData("acos(0.5 rad)", true)]
    [InlineData("atan(1 deg)", true)]
    public void Evaluate_StrictInverseTrig_RejectsAngleUnits(string source, bool useFloat64)
    {
        var result = CreateSession(useFloat64, strict: true).Evaluate(source);

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.UnitMismatch, result.Error.Kind);
    }

    // ─── Flatten on nested unit-bearing vectors ──────────────────────────────

    [Theory]
    [InlineData("flatten [[1 m, 2 m], [3 m]]", "[1, 2, 3] m", false)]
    [InlineData("flatten [[1 m, 2 m], [300 cm]]", "[1, 2, 3] m", false)]
    [InlineData("flatten [[1 m, 2 m], [300 cm]]", "[1, 2, 3] m", true)]
    public void Evaluate_FlattenNestedUnitVectors_NormalizesToSharedContainerUnit(
        string source, string expected, bool useFloat64)
    {
        var result = CreateSession(useFloat64).Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Theory]
    [InlineData("flatten [[1 m], [2 s]]")]
    [InlineData("flatten [[1 m], [2]]")]
    public void Evaluate_FlattenIncompatibleNestedUnitVectors_IsUnitMismatch(string source)
    {
        var result = CreateSession().Evaluate(source);

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.UnitMismatch, result.Error.Kind);
    }

    // ─── Dimensionless elementwise .^ with differing exponents ───────────────

    [Theory]
    [InlineData("[2, 3] .^ [1, 2]", "[2, 9]", false)]
    [InlineData("[2, 3] .^ [1, 2]", "[2.0, 9.0]", true)]
    [InlineData("[4, 9] .^ [0.5, 2]", "[2, 81]", false)]
    [InlineData("[2, 3; 4, 5] .^ [1, 2; 3, 2]", "[2, 9; 64, 25]", false)]
    [InlineData("[2, 3; 4, 5] .^ [1, 2; 3, 2]", "[2.0, 9.0; 64.0, 25.0]", true)]
    public void Evaluate_DimensionlessElementwisePower_AllowsDifferingExponents(
        string source, string expected, bool useFloat64)
    {
        var result = CreateSession(useFloat64).Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Theory]
    [InlineData("[2, 3] .^ [1 m, 2 m]")]
    [InlineData("[2, 3; 4, 5] .^ [1 m, 2 m; 3 m, 4 m]")]
    [InlineData("[2 m, 3 m] .^ [1, 2]")]
    public void Evaluate_ElementwisePower_UnitViolations_AreUnitMismatch(string source)
    {
        var result = CreateSession().Evaluate(source);

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.UnitMismatch, result.Error.Kind);
    }

    // ─── sortBy under --float64 ──────────────────────────────────────────────

    [Fact]
    public void Evaluate_SortBy_UnderFloat64_HandlesBinary64RangeBeyondDecimal()
    {
        var result = CreateSession(useFloat64: true)
            .Evaluate("sortBy (x -> x) [1e300, 1e200, 1e250]");

        Assert.Null(result.Error);
        Assert.Equal("[1e200, 1e250, 1e300]", result.Output);
    }

    [Fact]
    public void Evaluate_SortBy_UnderFloat64_ReconcilesCompatibleUnits()
    {
        var result = CreateSession(useFloat64: true)
            .Evaluate("sortBy (x -> x) [1 km, 500 cm, 20 m]");

        Assert.Null(result.Error);
        Assert.Equal("[0.005, 0.02, 1] km", result.Output);
    }

    // ─── Non-decimal base formatting under scientific/engineering notation ───

    [Theory]
    [InlineData(255L, 16, NotationMode.Engineering, "0xff")]
    [InlineData(255L, 16, NotationMode.Scientific, "0xff")]
    [InlineData(42L, 2, NotationMode.Engineering, "0b101010")]
    [InlineData(64L, 8, NotationMode.Scientific, "0o100")]
    public void ValueFormatter_NonDecimalBase_TakesPrecedenceOverNotationMode(
        long value, int integerBase, NotationMode mode, string expected)
    {
        var actual = ValueFormatter.Format(
            new Calc.Core.Types.IntegerValue(value),
            precision: 6,
            mode: mode,
            integerBase: integerBase);

        Assert.Equal(expected, actual);
    }

    // ─── Multi-line script error line tracking & caret snippet ───────────────

    [Fact]
    public void EvaluateScript_MultilineError_ReportsActualLineAndEchoesFailingLine()
    {
        const string source =
            "#!calc lang=1.0\n"
            + "# comment line\n"
            + "let x = 10\n"
            + "let y = 0\n"
            + "x / y\n";

        var batch = CreateSession().EvaluateScript(source);

        Assert.Single(batch.Errors);
        var error = batch.Errors[0];
        Assert.Equal(5, error.Span.Line);

        var formatted = ErrorFormatter.Format(error, source);
        Assert.Contains("at line 5, col 3", formatted);
        Assert.Contains("  x / y", formatted);
        Assert.DoesNotContain("#!calc lang=1.0", formatted);
    }

    [Fact]
    public void EvaluateScript_MultilineDirectiveError_ReportsActualLine()
    {
        const string source =
            "# header\n"
            + "let a = 1\n"
            + "\n"
            + ":precision 0\n";

        var batch = CreateSession().EvaluateScript(source);

        Assert.Single(batch.Errors);
        Assert.Equal(4, batch.Errors[0].Span.Line);
    }
}
