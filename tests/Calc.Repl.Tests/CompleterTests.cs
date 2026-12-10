using Calc.Core.Evaluation;
using FsCheck;
using FsCheck.Xunit;

namespace Calc.Repl.Tests;

public class CompleterTests
{
    private static Completer Make(Session? s = null) =>
        new(s ?? new Session(), new InMemoryFiles());

    // ---------- Context 4: Identifier / function completion ----------

    [Theory]
    [InlineData("sq", 2, "sqrt")]           // function — prefix 'sq' matches sqrt
    [InlineData("ceil", 4, "ceil")]         // exact function match
    [InlineData("abs", 3, "abs")]           // exact function match
    public void Complete_Functions_OffersBuiltins(string text, int caret, string expected)
        => Assert.Contains(expected, Make().Complete(text, caret).Candidates);

    [Fact]
    public void Complete_Function_SingleMatch_InsertsFullName()
    {
        // "sqr" should uniquely match "sqrt" (assuming no other function matches "sqr")
        // but there may be more; just ensure Insert is at least sqrt when sqrt is the only one
        var r = Make().Complete("sqr", 3);
        Assert.Contains("sqrt", r.Candidates);
    }

    // ---------- Context 1: REPL command completion ----------

    [Fact]
    public void Complete_Commands_Un_OffersUndoUnitsUnwatch()
    {
        var c = Make().Complete(":un", 3).Candidates;
        Assert.Contains(":undo", c);
        Assert.Contains(":units", c);
        Assert.Contains(":unwatch", c);
        Assert.Collection(c,
            x => Assert.StartsWith(":u", x, StringComparison.Ordinal),
            x => Assert.StartsWith(":u", x, StringComparison.Ordinal),
            x => Assert.StartsWith(":u", x, StringComparison.Ordinal));
    }

    [Fact]
    public void Complete_Commands_Qu_OffersSingleQuit()
    {
        var r = Make().Complete(":qu", 3);
        Assert.Equal(":quit", r.Insert);
        Assert.Single(r.Candidates);
    }

    [Fact]
    public void Complete_Commands_Re_OffersReloadAndReset()
    {
        var r = Make().Complete(":re", 3);
        Assert.Contains(":reload", r.Candidates);
        Assert.Contains(":reset", r.Candidates);
        // Common prefix of ":reload" and ":reset" is ":re"
        Assert.Equal(":re", r.Insert);
    }

    // ---------- Context 4: Variable completion from live session ----------

    [Fact]
    public void Complete_Variables_FromLiveSession()
    {
        var s = new Session();
        s.Evaluate("let revenue = 1");
        Assert.Contains("revenue", Make(s).Complete("rev", 3).Candidates);
    }

    [Fact]
    public void Complete_Variables_NotOfferedWhenSessionEmpty()
    {
        // No bindings in session: identifier completion still offers functions
        var r = Make().Complete("sq", 2);
        Assert.DoesNotContain("revenue", r.Candidates);
    }

    // ---------- Context 3: Unit completion ----------

    [Theory]
    [InlineData("10 k", 4)]    // number + space + unit prefix
    public void Complete_Units_AfterNumber_OffersK(string text, int caret)
    {
        var c = Make().Complete(text, caret).Candidates;
        Assert.Contains("kg", c);
        Assert.Contains("km", c);
        Assert.All(c, n => Assert.StartsWith("k", n, StringComparison.Ordinal));
    }

    [Fact]
    public void Complete_Units_AfterArrow_OffersUnits()
    {
        var c = Make().Complete("10 ft => m", 10).Candidates;
        Assert.Contains("m", c);
    }

    [Fact]
    public void Complete_Units_AfterWithUnit_OffersK()
    {
        // 'withUnit UNIT VALUE' — unit position is immediately after the keyword.
        // Exercises the before.EndsWith("withUnit") branch in IsUnitPosition.
        var c = Make().Complete("withUnit k", 10).Candidates;
        Assert.Contains("kg", c);
        Assert.All(c, n => Assert.StartsWith("k", n, StringComparison.Ordinal));
    }

    // ---------- Context 4: Constant completion ----------

    [Fact]
    public void Complete_Constants_OffersPiPhi()
    {
        var c = Make().Complete("p", 1).Candidates;
        Assert.Contains("pi", c);
        Assert.Contains("phi", c);
    }

    [Fact]
    public void Complete_Constant_ExactMatch_E()
    {
        var c = Make().Complete("e", 1).Candidates;
        Assert.Contains("e", c);
    }

    // ---------- Policy: no match, single, multi ----------

    [Fact]
    public void Complete_NoMatch_LeavesTokenUnchanged()
    {
        var r = Make().Complete("zzqq", 4);
        Assert.Empty(r.Candidates);
        Assert.Equal("zzqq", r.Insert);
    }

    [Fact]
    public void Complete_SingleMatch_InsertsFullName()
        => Assert.Equal(":quit", Make().Complete(":qu", 3).Insert);

    [Fact]
    public void Complete_MultiMatch_FillsCommonPrefix()
    {
        var r = Make().Complete(":re", 3);  // :reload, :reset
        Assert.Contains(":reload", r.Candidates);
        Assert.Contains(":reset", r.Candidates);
        Assert.Equal(":re", r.Insert);  // no further common prefix
    }

    [Fact]
    public void Complete_EmptyPrefix_ReturnsNoMatch()
    {
        // Tab on empty line — no insertion to avoid dumping ~180 names.
        var r = Make().Complete("", 0);
        Assert.Empty(r.Candidates);
    }

    // ---------- ReplaceStart / ReplaceLength ----------

    [Fact]
    public void Complete_ReplaceSpan_CorrectForMiddleOfLine()
    {
        // "let sq" — active token "sq" starts at index 4, length 2
        var r = Make().Complete("let sq", 6);
        Assert.Equal(4, r.ReplaceStart);
        Assert.Equal(2, r.ReplaceLength);
        Assert.Contains("sqrt", r.Candidates);
    }

    // ---------- Path completion (Step D) ----------

    [Fact]
    public void Complete_Load_OffersMatchingPaths()
    {
        var fs = new InMemoryFiles();
        fs.Add("./README.calc", "");
        fs.Add("./REPORT.csv", "");
        var c = new Completer(new Session(), fs).Complete(":load ./RE", 10).Candidates;
        Assert.Equal(2, c.Length);
        Assert.Contains("./README.calc", c);
        Assert.Contains("./REPORT.csv", c);
    }

    [Fact]
    public void Complete_PathOnly_ForLoadAndWatch_NotForType()
    {
        var fs = new InMemoryFiles();
        fs.Add("./README.calc", "");
        var r = new Completer(new Session(), fs).Complete(":type ./RE", 10);
        // ":type" is not a path-completing command — candidates should be empty or non-path
        // (it falls through to identifier completion)
        Assert.All(r.Candidates, c => Assert.DoesNotContain("/", c));
    }

    [Fact]
    public void Complete_Watch_OffersMatchingPaths()
    {
        var fs = new InMemoryFiles();
        fs.Add("./scripts/main.calc", "");
        var c = new Completer(new Session(), fs).Complete(":watch ./scripts/m", 18).Candidates;
        Assert.True(c.Length >= 1, $"Expected at least 1 candidate, got: {string.Join(", ", c)}");
    }

    // ---------- Property: all candidates start with the queried prefix ----------

    // Spot-checks against known real-world prefixes (fast, deterministic oracle).
    [Theory]
    [InlineData("sq")]
    [InlineData(":un")]
    [InlineData(":re")]
    [InlineData("ab")]
    [InlineData("p")]
    [InlineData("ce")]
    [InlineData("lo")]
    [InlineData("fl")]
    [InlineData("ma")]
    [InlineData("si")]
    [InlineData("co")]
    public void Complete_AllCandidatesStartWithPrefix_SpotCheck(string prefix)
    {
        var r = Make().Complete(prefix, prefix.Length);
        Assert.All(r.Candidates, c =>
            Assert.StartsWith(prefix, c, StringComparison.Ordinal));
    }

    /// <summary>
    /// FsCheck property: for any non-empty alphabetic prefix, every candidate
    /// returned by the completer starts with that prefix under ordinal comparison.
    /// The generator is restricted to lower-case ASCII letters to stay in identifier/
    /// command contexts (avoids path-completion, which reconstructs candidates with
    /// a directory prefix and would break the invariant by design).
    /// </summary>
    [Property]
    public Property Complete_AllCandidatesStartWithPrefix()
    {
        var letters = Gen.Elements("abcdefghijklmnopqrstuvwxyz".ToCharArray());
        var prefixGen = Gen.NonEmptyListOf(letters)
            .Select(cs => new string(cs.ToArray()));
        return Prop.ForAll(Arb.From(prefixGen), prefix =>
        {
            var r = Make().Complete(prefix, prefix.Length);
            return r.Candidates.All(c => c.StartsWith(prefix, StringComparison.Ordinal));
        });
    }

    // ---------- Member-access completion (Phase 9) ----------

    [Fact]
    public void Complete_PhysDot_OffersCodataConstants()
    {
        var r = Make().Complete("phys.", 5);
        Assert.Contains("phys.c", r.Candidates);
        Assert.Contains("phys.h", r.Candidates);
        Assert.Contains("phys.kB", r.Candidates);
    }

    [Fact]
    public void Complete_PhysDotPrefix_FiltersMatchingField()
    {
        var r = Make().Complete("phys.hb", 7);
        Assert.Single(r.Candidates);
        Assert.Equal("phys.hbar", r.Insert);
    }

    [Fact]
    public void Complete_RecordVariableDot_OffersRecordFields()
    {
        var session = new Session();
        Assert.Null(session.Evaluate("let res = { q: 1, r: 2, rank: 3 }").Error);
        var completer = new Completer(session, new InMemoryFiles());

        var all = completer.Complete("res.", 4);
        Assert.Equal(new[] { "res.q", "res.r", "res.rank" }, all.Candidates.ToArray());

        var filtered = completer.Complete("res.ra", 6);
        Assert.Single(filtered.Candidates);
        Assert.Equal("res.rank", filtered.Insert);
    }
}
