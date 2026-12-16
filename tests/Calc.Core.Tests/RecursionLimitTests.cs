using System;
using System.Linq;
using System.Text;
using System.Threading;
using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

/// <summary>
/// A hard cap on callable depth (spec §17: 1,000 calls), plus a separate parser
/// nesting guard that rejects pathologically deep delimiter structure before the
/// recursive-descent parser can overflow the host stack.
/// </summary>
public class RecursionLimitTests
{
    // Deeply nested SOURCE must be parsed/evaluated on a large stack: the recursive-
    // descent parser uses ~6 frames/level and would overflow a 1 MB xunit worker thread
    // (uncatchably crashing the whole test host) before the evaluator's guard even runs.
    // 64 MB comfortably fits the boundary-shaped parser and evaluator tests, so the
    // modeled guards — not the test host's own stack — determine the outcome.
    internal static T RunWithLargeStack<T>(Func<T> body)
    {
        T result = default!;
        Exception? captured = null;
        var t = new Thread(() =>
        {
            try { result = body(); }
            catch (Exception ex) { captured = ex; }
        }, maxStackSize: 64 * 1024 * 1024);
        t.Start();
        t.Join();
        if (captured is not null) throw captured;
        return result;
    }

    // let f x = x  then  f (f (f (... (f 0) ...)))  nested `depth` levels.
    private static string ArgNest(int depth) =>
        "let f x = x\n" + string.Concat(Enumerable.Repeat("f (", depth)) + "0" + new string(')', depth);

    private static string BuiltinNest(int depth) =>
        string.Concat(Enumerable.Repeat("sqrt(", depth)) + "1" + new string(')', depth);

    private static string ReturnChain(int depth)
    {
        var source = new StringBuilder("let f0 x = x\n");
        for (var index = 1; index <= depth; index++)
        {
            source.AppendLine($"let f{index} x = f{index - 1} x + 1");
        }

        source.Append($"f{depth} 0");
        return source.ToString();
    }

    [Fact]
    public void KindToken_RecursionLimit_IsKebabCase() =>
        Assert.Equal("recursion-limit", ErrorFormatter.KindToken(ErrorKind.RecursionLimit));

    [Fact]
    public void Parse_DelimiterNestingOverSafetyLimit_RaisesModeledParseError()
    {
        var r = RunWithLargeStack(() => new Session().Evaluate(BuiltinNest(513)));
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Parse, r.Error!.Kind);
        Assert.Contains("nesting depth exceeds", r.Error.Message);
    }

    [Fact]
    public void Eval_DeepReturnChain_RaisesRecursionLimit_NotStackOverflow()
    {
        var r = RunWithLargeStack(() => new Session().Evaluate(ReturnChain(1000)));
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.RecursionLimit, r.Error!.Kind);
    }

    [Fact]
    public void Eval_BuiltinNesting_Over500Under1000_WarnsButReturns()
    {
        var r = RunWithLargeStack(() => new Session().Evaluate(BuiltinNest(510)));
        Assert.Null(r.Error);
        Assert.Equal("1", r.Output);
        Assert.Contains(r.SafeWarnings,
            warning => warning.Kind == "performance" && warning.Message.Contains("500 levels"));
    }

    [Fact] // Behavior 4: 500<depth<1000 argument-position now WARNS (was untracked -> no warning before fix).
    public void Eval_ArgumentNesting_Over500Under1000_WarnsButNoError()
    {
        var r = RunWithLargeStack(() => new Session().Evaluate(ArgNest(510)));
        Assert.Null(r.Error);
        Assert.Equal("0", r.Output);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "performance" && w.Message.Contains("500 levels"));
    }

    [Fact] // Behavior 3: moderate nesting -> no warning, no error, normal result.
    public void Eval_ModerateArgumentNesting_NoWarningNoError()
    {
        var r = RunWithLargeStack(() => new Session().Evaluate(ArgNest(200)));
        Assert.Null(r.Error);
        Assert.Equal("0", r.Output);
        Assert.DoesNotContain(r.SafeWarnings, w => w.Kind == "performance");
    }

    [Fact] // Behavior 2: return-position chain unchanged — still warns, still returns.
    public void Eval_ReturnPositionChain_700Deep_WarnsAndReturns()
    {
        var sb = new StringBuilder();
        sb.AppendLine("let f0 x = x");
        for (int i = 1; i <= 700; i++) sb.AppendLine($"let f{i} x = f{i - 1} x + 1");
        sb.Append("f700 0");
        var r = RunWithLargeStack(() => new Session().Evaluate(sb.ToString()));
        Assert.Null(r.Error);
        Assert.Equal("700", r.Output);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "performance" && w.Message.Contains("500 levels"));
    }
}
