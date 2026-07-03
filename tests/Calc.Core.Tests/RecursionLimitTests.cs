using System;
using System.Linq;
using System.Text;
using System.Threading;
using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

/// <summary>
/// P5-012: a hard cap on user-function call depth (spec §17: 1,000 calls), tracked
/// BEFORE argument evaluation so argument-position recursion (<c>f (f (f (...))))</c>)
/// trips the guard instead of overflowing the real .NET call stack uncatchably.
/// </summary>
public class RecursionLimitTests
{
    // Deeply nested SOURCE must be parsed/evaluated on a large stack: the recursive-
    // descent parser uses ~6 frames/level and would overflow a 1 MB xunit worker thread
    // (uncatchably crashing the whole test host) before the evaluator's guard even runs.
    // 64 MB comfortably fits both the ~1500-level parse and the 1001-level eval descent,
    // so the modelled guard — not the host's own stack — is what stops evaluation.
    private static T RunWithLargeStack<T>(Func<T> body)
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

    [Fact]
    public void KindToken_RecursionLimit_IsKebabCase() =>
        Assert.Equal("recursion-limit", ErrorFormatter.KindToken(ErrorKind.RecursionLimit));

    [Fact] // Behavior 1 + 4: argument-position depth is tracked; guard fires, no crash.
    public void Eval_DeepArgumentNesting_RaisesRecursionLimit_NotStackOverflow()
    {
        var r = RunWithLargeStack(() => new Session().Evaluate(ArgNest(1500)));
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.RecursionLimit, r.Error!.Kind);
    }

    [Fact] // Behavior 4: 500<depth<1000 argument-position now WARNS (was untracked -> no warning before fix).
    public void Eval_ArgumentNesting_Over500Under1000_WarnsButNoError()
    {
        var r = RunWithLargeStack(() => new Session().Evaluate(ArgNest(700)));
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
