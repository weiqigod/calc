using System;
using System.Linq;
using System.Threading;
using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Golden.Tests;

/// <summary>
/// Golden test for P5-012: the spec §17 hard recursion-depth limit (1,000 calls)
/// renders as a modelled Error[recursion-limit], NOT an uncatchable StackOverflow.
/// </summary>
public class RecursionLimitGoldenTests
{
    private static T RunWithLargeStack<T>(Func<T> body)
    {
        T result = default!;
        Exception? captured = null;
        var t = new Thread(() =>
        {
            try { result = body(); } catch (Exception ex) { captured = ex; }
        }, maxStackSize: 64 * 1024 * 1024);
        t.Start(); t.Join();
        if (captured is not null) throw captured;
        return result;
    }

    [Fact]
    public void Golden_DeepArgumentRecursion_RaisesRecursionLimit_NotCrash()
    {
        var src = "let f x = x\n" + string.Concat(Enumerable.Repeat("f (", 1500)) + "0" + new string(')', 1500);
        var r = RunWithLargeStack(() => new Session().Evaluate(src));

        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.RecursionLimit, r.Error!.Kind);
        Assert.Equal("recursion-limit", ErrorFormatter.KindToken(r.Error.Kind));
        Assert.Contains("recursion depth exceeded 1000 levels", r.Error.Message);
    }
}
