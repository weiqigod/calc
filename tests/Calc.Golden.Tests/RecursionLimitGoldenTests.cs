using System;
using System.Linq;
using System.Threading;
using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Golden.Tests;

/// <summary>
/// Golden test for the spec §17 hard recursion-depth limit (1,000 calls)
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
    public void Golden_DeepCallChain_RaisesRecursionLimit_NotCrash()
    {
        var src = new System.Text.StringBuilder("let f0 x = x\n");
        for (var index = 1; index <= 1000; index++)
        {
            src.AppendLine($"let f{index} x = f{index - 1} x + 1");
        }
        src.Append("f1000 0");
        var r = RunWithLargeStack(() => new Session().Evaluate(src.ToString()));

        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.RecursionLimit, r.Error!.Kind);
        Assert.Equal("recursion-limit", ErrorFormatter.KindToken(r.Error.Kind));
        Assert.Contains("recursion depth exceeded 1000 levels", r.Error.Message);
    }
}
