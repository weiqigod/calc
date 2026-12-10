using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

public sealed class FirstClassFunctionTests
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

    [Theory]
    [InlineData("let double = (x -> x * 2); double 21", "42")]
    [InlineData("let double = (_ * 2); double 21", "42")]
    [InlineData("let sumV = (v -> sum v); sumV [1, 2, 3]", "6")]
    [InlineData("let make_adder n = (x -> x + n); let add5 = make_adder 5; add5 3", "8")]
    [InlineData("let make_adder n = (x -> x + n); (make_adder 5) 3", "8")]
    [InlineData("let make_adder n = (x -> x + n); make_adder 5 3", "8")]
    [InlineData("let make_adder n = (x -> x + n); 3 |> make_adder 5", "8")]
    [InlineData("let make_adder n = (x -> x + n); map (make_adder 10) [1, 2, 3]", "[11, 12, 13]")]
    [InlineData("let compose f g = (x -> f (g x)); let h = compose sqrt abs; h (-16)", "4")]
    [InlineData("let compose f g x = f (g x); compose sqrt abs (-16)", "4")]
    [InlineData("let compose f g = (x -> f (g x)); map (compose sqrt abs) [-4, -9, -16]", "[2, 3, 4]")]
    [InlineData("let apply f x = f x; apply (x -> x^2) 7", "49")]
    [InlineData("let apply f x = f x; apply sqrt 49", "7")]
    [InlineData("let apply2 f a b = f a b; apply2 hypot 3 4", "5")]
    [InlineData("(x -> x * 2) 5", "10")]
    [InlineData("(_ + 1) 9", "10")]
    [InlineData("(a b -> a - b) 10 3", "7")]
    [InlineData("let r = { fn: (x -> x * 3), g: sqrt }; r.fn 4", "12")]
    [InlineData("let r = { fn: (x -> x * 3), g: sqrt }; r.g 25", "5")]
    [InlineData("let r = { fn: (x -> x * 3) }; 4 |> r.fn", "12")]
    [InlineData("let r = { fn: (x -> x * 3) }; map r.fn [1, 2, 3]", "[3, 6, 9]")]
    [InlineData("let fns = [(x -> x + 1), (x -> x * 2)]; fns[0] 5", "6")]
    [InlineData("let fns = [(x -> x + 1), (x -> x * 2)]; fns[1] 5", "10")]
    [InlineData("let fns = [(x -> x + 1), (x -> x * 2)]; 5 |> fns[1]", "10")]
    [InlineData("let s = sqrt; s 81", "9")]
    [InlineData("let m = map; m (_ * 2) [1, 2, 3]", "[2, 4, 6]")]
    [InlineData("let n = 10; let add = (x -> x + n); let n = 999; add 5", "15")]
    [InlineData("let f x = x + 1; (f 5) - 2", "4")]
    [InlineData("(3+4i) Ohm", "(3+4i) Ohm")]
    [InlineData("10 - 2", "8")]
    public void Evaluate_FirstClassFunctionsAndClosures_ProduceExpectedOutput(string source, string expected)
    {
        var res = Eval(source);
        Assert.Null(res.Error);
        Assert.Equal(expected, res.Output);
    }

    [Theory]
    [InlineData("(x -> x * 2)", "<lambda(x)>")]
    [InlineData("let f x y = x + y; f", "<function f(x, y)>")]
    [InlineData("sin", "<builtin sin>")]
    [InlineData("map", "<builtin map>")]
    public void Format_FirstClassFunctionValue_FormatsCleanly(string source, string expected)
    {
        var res = Eval(source);
        Assert.Null(res.Error);
        Assert.Equal(expected, res.Output);
    }

    [Fact]
    public void JsonOutput_StandaloneLambda_SerializesCleanly()
    {
        var json = JsonOutputFormatter.Format(Interpreter.TryRunJson("(x -> x * 2)"));
        Assert.Contains("\"value\":\"<lambda(x)>\"", json);
    }

    [Fact]
    public void Evaluate_UnderApplication_StillRaisesArityError()
    {
        var res = Eval("let add x y = x + y; add 1");
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.Arity, res.Error.Kind);
    }

    [Fact]
    public void Evaluate_OverApplicationToNonFunctionReturn_StillRaisesArityError()
    {
        var res = Eval("let f x = x + 1; f 1 2");
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.Arity, res.Error.Kind);
    }

    [Fact]
    public void Evaluate_ClosureAcrossReplLines_PreservesCallability()
    {
        var session = new Session();
        Assert.Null(session.Evaluate("let make_adder n = (x -> x + n)").Error);
        Assert.Null(session.Evaluate("let add5 = make_adder 5").Error);
        var res = session.Evaluate("add5 10");
        Assert.Null(res.Error);
        Assert.Equal("15", res.Output);
    }
}
