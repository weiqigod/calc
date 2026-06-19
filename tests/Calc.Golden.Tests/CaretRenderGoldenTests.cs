using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Golden.Tests;

/// <summary>
/// Golden tests that lock the spec §13 caret block rendering (echoed source line +
/// caret underline) for the three anchor examples from the spec and engineering-design §7.2.
/// These tests are the unfakeable oracle: any change to <see cref="ErrorFormatter.Format"/>
/// that breaks these is a breaking change to the user-visible error format.
/// </summary>
public class CaretRenderGoldenTests
{
    // spec §13 / task P5-001 observable 1:
    //   Error[unit-mismatch] at col 5: cannot add length [L] and time [T]
    //     5 m + 3 s
    //         ^
    //     hint: convert compatible units before adding
    [Fact]
    public void Golden_UnitMismatch_CaretBlock()
    {
        var error = new CalcError(ErrorKind.UnitMismatch, new SourceSpan(1, 5, 1),
            "cannot add length [L] and time [T]",
            hint: "convert compatible units before adding");
        Assert.Equal(
            "Error[unit-mismatch] at col 5: cannot add length [L] and time [T]"
                + Environment.NewLine + "  5 m + 3 s"
                + Environment.NewLine + "      ^"
                + Environment.NewLine + "  hint: convert compatible units before adding",
            ErrorFormatter.Format(error, "5 m + 3 s"));
    }

    // spec §13 / task P5-001 observable 2:
    //   Error[division-by-zero] at col 3: division by zero
    //     1 / 0
    //       ^
    //     hint: check that the divisor is non-zero
    [Fact]
    public void Golden_DivisionByZero_CaretBlock()
    {
        var error = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(1, 3, 1),
            "division by zero", hint: "check that the divisor is non-zero");
        Assert.Equal(
            "Error[division-by-zero] at col 3: division by zero"
                + Environment.NewLine + "  1 / 0"
                + Environment.NewLine + "    ^"
                + Environment.NewLine + "  hint: check that the divisor is non-zero",
            ErrorFormatter.Format(error, "1 / 0"));
    }

    // spec §13 / engineering-design §7.2 call-frame example:
    //   Error[division-by-zero] at line 2, col 15: division by zero
    //       let y = x / 0
    //                   ^
    //     in function 'f', called at line 4
    //     hint: check that the divisor is non-zero
    [Fact]
    public void Golden_DivByZeroInFunctionBody_CaretBlockWithFrame()
    {
        var source = "let f x =\n    let y = x / 0\n    y + 1\nf 5";
        var error = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(2, 15, 1),
            "division by zero", hint: "check that the divisor is non-zero")
        { CallSite = new CallFrame("f", 4) };
        Assert.Equal(
            "Error[division-by-zero] at line 2, col 15: division by zero"
                + Environment.NewLine + "      let y = x / 0"
                + Environment.NewLine + "                ^"
                + Environment.NewLine + "  in function 'f', called at line 4"
                + Environment.NewLine + "  hint: check that the divisor is non-zero",
            ErrorFormatter.Format(error, source));
    }
}
