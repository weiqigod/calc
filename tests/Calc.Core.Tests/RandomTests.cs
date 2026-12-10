using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

public sealed class RandomTests
{
    private static SessionResult Eval(string source, bool float64 = false)
    {
        var session = new Session();
        if (float64)
        {
            session.ApplySettings(session.Settings with { UseFloat64 = true });
        }

        return session.Evaluate(source);
    }

    [Fact]
    public void PrngState_SameSeed_ProducesIdenticalSequence()
    {
        var a = PrngState.FromSeed(42);
        var b = PrngState.FromSeed(42);
        for (var i = 0; i < 32; i++)
        {
            var va = a.NextUInt64(out a);
            var vb = b.NextUInt64(out b);
            Assert.Equal(va, vb);
        }
    }

    [Fact]
    public void PrngState_NextUnitDouble_StaysInHalfOpenUnitInterval()
    {
        var state = PrngState.FromSeed(99);
        for (var i = 0; i < 1000; i++)
        {
            var u = state.NextUnitDouble(out state);
            Assert.InRange(u, 0.0, 1.0);
            Assert.True(u < 1.0);
        }
    }

    [Fact]
    public void RandSeed_ReproducesExactSequenceAcrossSessions()
    {
        var r1 = Eval("randSeed 42; rand 5");
        var r2 = Eval("randSeed 42; rand 5");
        Assert.Null(r1.Error);
        Assert.Null(r2.Error);
        Assert.Equal(r1.Output, r2.Output);
    }

    [Fact]
    public void Rand_ConsecutiveCalls_AdvanceState()
    {
        var session = new Session();
        Assert.Null(session.Evaluate("randSeed 42").Error);
        var first = session.Evaluate("rand 5");
        var second = session.Evaluate("rand 5");
        Assert.Null(first.Error);
        Assert.Null(second.Error);
        Assert.NotEqual(first.Output, second.Output);
    }

    [Fact]
    public void Rand_Undo_RollsBackPrngState()
    {
        var session = new Session();
        Assert.Null(session.Evaluate("randSeed 123").Error);
        var first = session.Evaluate("rand 5");
        Assert.Null(first.Error);

        Assert.True(session.TryUndo());

        var replay = session.Evaluate("rand 5");
        Assert.Null(replay.Error);
        Assert.Equal(first.Output, replay.Output);
    }

    [Fact]
    public void Rand_FailedSubmission_RollsBackPrngStateAtomically()
    {
        var session = new Session();
        Assert.Null(session.Evaluate("randSeed 77").Error);
        var failed = session.Evaluate("rand 5; 1 / 0");
        Assert.NotNull(failed.Error);

        var expected = Eval("let s = randSeed 77; rand 5");
        var actual = session.Evaluate("rand 5");
        Assert.Null(actual.Error);
        Assert.Equal(expected.Output, actual.Output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rand_ZeroCount_ReturnsEmptyVector(bool float64)
    {
        var res = Eval("rand 0", float64);
        Assert.Null(res.Error);
        Assert.Equal("[]", res.Output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rand_SamplesLieInUnitInterval(bool float64)
    {
        var res = Eval("let s = randSeed 1; let xs = rand 500; min xs >= 0 && max xs < 1 && length xs == 500", float64);
        Assert.Null(res.Error);
        Assert.Equal("true", res.Output);
    }

    [Fact]
    public void Rand_OverTenThousand_EmitsPerformanceWarning()
    {
        var res = Eval("let s = randSeed 1; length (rand 10001)");
        Assert.Null(res.Error);
        Assert.Equal("10001", res.Output);
        Assert.Contains(res.SafeWarnings, w => w.Kind == "performance");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RandUniform_WithCompatibleUnits_PreservesLeftUnitAndBounds(bool float64)
    {
        var res = Eval(
            "let s = randSeed 42; let xs = randUniform 1000 (9.9 mm) (10.1 mm); min xs >= 9.9 mm && max xs < 10.1 mm",
            float64);
        Assert.Null(res.Error);
        Assert.Equal("true", res.Output);

        var cross = Eval(
            "let s = randSeed 42; let xs = randUniform 100 (1 m) (200 cm); (min xs >= 1 m) && (max xs < 2 m)",
            float64);
        Assert.Null(cross.Error);
        Assert.Equal("true", cross.Output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RandNorm_BoxMuller_MatchesMeanAndStdevAndPreservesUnits(bool float64)
    {
        var res = Eval(
            "let s = randSeed 42; let xs = randNorm 5000 (10 mm) (0.1 mm); abs ((mean xs) - 10 mm) < 0.02 mm && abs ((stdev xs) - 0.1 mm) < 0.02 mm",
            float64);
        Assert.Null(res.Error);
        Assert.Equal("true", res.Output);
    }

    [Fact]
    public void Rand_MonteCarloPipeline_WorksDeterministically()
    {
        const string script =
            "randSeed 42; let a = randNorm 2000 (10 mm) (0.1 mm); let b = randNorm 2000 (20 mm) (0.2 mm); (a + b) |> filter (_ > 30 mm) |> length";
        var r1 = Eval(script);
        var r2 = Eval(script);
        Assert.Null(r1.Error);
        Assert.Equal(r1.Output, r2.Output);
    }

    [Fact]
    public void Rand_FirstClassReference_AdvancesState()
    {
        var direct = Eval("randSeed 7; rand 4");
        var viaVar = Eval("randSeed 7; let r = rand; r 4");
        Assert.Null(direct.Error);
        Assert.Null(viaVar.Error);
        Assert.Equal(direct.Output, viaVar.Output);
    }

    [Theory]
    [InlineData("randSeed 1.5", ErrorKind.Domain)]
    [InlineData("randSeed (5 m)", ErrorKind.UnitMismatch)]
    [InlineData("rand (-1)", ErrorKind.Domain)]
    [InlineData("rand 1000001", ErrorKind.Domain)]
    [InlineData("rand 1.5", ErrorKind.Domain)]
    [InlineData("rand (5 m)", ErrorKind.UnitMismatch)]
    [InlineData("randUniform 10 5 2", ErrorKind.Domain)]
    [InlineData("randUniform 10 (1 m) (2 s)", ErrorKind.UnitMismatch)]
    [InlineData("randNorm 10 0 0", ErrorKind.Domain)]
    [InlineData("randNorm 10 0 (-1)", ErrorKind.Domain)]
    [InlineData("randNorm 10 (1 m) (1 s)", ErrorKind.UnitMismatch)]
    public void Rand_InvalidArguments_RaiseExpectedError(string source, ErrorKind expected)
    {
        var res = Eval(source);
        Assert.NotNull(res.Error);
        Assert.Equal(expected, res.Error.Kind);
    }
}
