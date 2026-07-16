using Calc.Core;
using Calc.Core.Errors;

namespace Calc.Golden.Tests;

/// <summary>
/// Golden tests locking the spec §13 error examples for hints and did-you-mean (P5-002).
/// Each test asserts both the rendered error message and (where applicable) the hint line,
/// driving the error through the real Core pipeline so wording changes are caught immediately.
/// </summary>
public class HintsDidYouMeanGoldenTests
{
    // -------------------------------------------------------------------------
    // B1: domain — factorial -1
    // spec §13: Error[domain] 'factorial' requires a non-negative integer, got -1
    //           hint: this function is defined only for non-negative integers
    // -------------------------------------------------------------------------
    [Fact]
    public void Golden_Domain_Factorial_Negative_MessageAndHint()
    {
        var result = Interpreter.TryRun("factorial -1");
        var error = result.Error!;
        Assert.Equal(ErrorKind.Domain, error.Kind);
        Assert.Equal("'factorial' requires a non-negative integer, got -1", error.Message);
        Assert.Equal("this function is defined only for non-negative integers", error.Hint);
    }

    // -------------------------------------------------------------------------
    // B2: singular-matrix — inv [1,2; 2,4]
    // spec §13: Error[singular-matrix] matrix is singular (determinant is 0); cannot invert
    //           hint: <an actionable hint>
    // -------------------------------------------------------------------------
    [Fact]
    public void Golden_SingularMatrix_HasHint()
    {
        var result = Interpreter.TryRun("inv [1,2; 2,4]");
        var error = result.Error!;
        Assert.Equal(ErrorKind.SingularMatrix, error.Kind);
        Assert.Contains("matrix is singular", error.Message);
        Assert.NotNull(error.Hint);
    }

    // -------------------------------------------------------------------------
    // B3: empty-collection — mean []
    // spec §13: Error[empty-collection] 'mean' requires a non-empty vector
    //           hint: supply at least one element, or guard against empty input
    // -------------------------------------------------------------------------
    [Fact]
    public void Golden_EmptyCollection_Mean_MessageAndHint()
    {
        var result = Interpreter.TryRun("mean []");
        var error = result.Error!;
        Assert.Equal(ErrorKind.EmptyCollection, error.Kind);
        Assert.Equal("'mean' requires a non-empty vector", error.Message);
        Assert.Equal("supply at least one element, or guard against empty input", error.Hint);
    }

    // -------------------------------------------------------------------------
    // B4: overflow — 1e308 * 10
    // spec §13: Error[overflow] result exceeds representable range
    //           hint: the decimal engine caps magnitudes near 7.9e28
    // -------------------------------------------------------------------------
    [Fact]
    public void Golden_Overflow_HasHint()
    {
        var result = Interpreter.TryRun("1e308 * 10");
        var error = result.Error!;
        Assert.Equal(ErrorKind.Overflow, error.Kind);
        Assert.Contains("result exceeds representable range", error.Message);
        Assert.NotNull(error.Hint);
    }

    // -------------------------------------------------------------------------
    // B5: reserved-word — let if = 5
    // spec §13: Error[reserved-word] 'if' is a reserved keyword and cannot be used as an identifier
    //           hint: <an actionable hint>
    // -------------------------------------------------------------------------
    [Fact]
    public void Golden_ReservedWord_HasHint()
    {
        var result = Interpreter.TryRun("let if = 5");
        var error = result.Error!;
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
        Assert.Contains("'if' is a reserved keyword", error.Message);
        Assert.NotNull(error.Hint);
    }

    // -------------------------------------------------------------------------
    // B6-fn: did-you-mean in message — unknown function averge with bracket argument
    // spec §13: Error[undefined] unknown function 'averge'; did you mean 'mean'?
    // -------------------------------------------------------------------------
    [Fact]
    public void Golden_UnknownFunction_DidYouMeanInMessage()
    {
        var result = Interpreter.TryRun("averge [1, 2, 3]");
        var error = result.Error!;
        Assert.Equal(ErrorKind.Undefined, error.Kind);
        Assert.Equal("unknown function 'averge'; did you mean 'mean'?", error.Message);
        Assert.Equal("mean", error.Suggestion);
        // DYM must NOT appear as a separate hint
        Assert.Null(error.Hint);
    }

    // -------------------------------------------------------------------------
    // B6-unit: did-you-mean in message — unknown unit meters
    // spec §13: Error[unknown-unit] unknown unit 'meters'; did you mean 'm'?
    // -------------------------------------------------------------------------
    [Fact]
    public void Golden_UnknownUnit_DidYouMeanInMessage()
    {
        var result = Interpreter.TryRun("10 meters");
        var error = result.Error!;
        Assert.Equal(ErrorKind.UnknownUnit, error.Kind);
        Assert.Equal("unknown unit 'meters'; did you mean 'm'?", error.Message);
        Assert.Equal("m", error.Suggestion);
        // DYM must NOT appear as a separate hint
        Assert.Null(error.Hint);
    }

    // -------------------------------------------------------------------------
    // B7: arity — sin 1 2
    // spec §13: Error[arity] 'sin' requires 1 argument, got 2
    //           hint: check the number of arguments against the function's signature
    // -------------------------------------------------------------------------
    [Fact]
    public void Golden_Arity_Sin_MessageAndHint()
    {
        var result = Interpreter.TryRun("sin 1 2");
        var error = result.Error!;
        Assert.Equal(ErrorKind.Arity, error.Kind);
        Assert.Equal("'sin' requires 1 argument, got 2", error.Message);
        Assert.Equal("check the number of arguments against the function's signature", error.Hint);
    }
}
