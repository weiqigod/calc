using Calc.Core.Parsing;

namespace Calc.Core.Tests;

/// <summary>
/// Unit tests for <see cref="InputCompleteness.Classify"/>, which classifies a REPL
/// input buffer as complete or in need of more input (spec §8.3).
/// </summary>
public class InputCompletenessTests
{
    [Theory]
    // complete: balanced expressions
    [InlineData("2 + 2", Completeness.Complete)]
    [InlineData("(1 + 2)", Completeness.Complete)]
    [InlineData("if true then 1 else 2", Completeness.Complete)]
    [InlineData("let x = 5", Completeness.Complete)]            // value let: '=' then expr present
    [InlineData("1 + 2; 3 + 4", Completeness.Complete)]
    // continue: unclosed bracket
    [InlineData("(1 +", Completeness.ContinueExpression)]
    [InlineData("(1 + 2", Completeness.ContinueExpression)]
    [InlineData("((1)", Completeness.ContinueExpression)]
    // continue: trailing operator
    [InlineData("2 +", Completeness.ContinueExpression)]
    [InlineData("3 *", Completeness.ContinueExpression)]
    [InlineData("true &&", Completeness.ContinueExpression)]
    // continue: let header (trailing '=')
    [InlineData("let f x =", Completeness.ContinueExpression)]
    // continue: if without else
    [InlineData("if x > 0 then 1", Completeness.ContinueExpression)]
    [InlineData("if x > 0", Completeness.ContinueExpression)]   // missing 'then' too
    public void Classify_ReturnsExpectedVerdict(string buffer, Completeness expected)
    {
        Assert.Equal(expected, InputCompleteness.Classify(buffer));
    }

    [Fact]
    public void Classify_IndentedBodyInProgress_ReturnsContinueBody()
    {
        // header + one indented body line, no closing dedent line yet.
        Assert.Equal(Completeness.ContinueBody,
            InputCompleteness.Classify("let f x =\n    x * 2"));
    }

    [Fact]
    public void Classify_ClosedExtraParen_IsComplete_NotContinuation()
    {
        // 2 ) 3 is a genuine parse error, NOT recoverable — depth never goes positive.
        Assert.Equal(Completeness.Complete, InputCompleteness.Classify("2 ) 3"));
    }

    [Fact]
    public void Classify_EmptyBuffer_IsComplete()
    {
        Assert.Equal(Completeness.Complete, InputCompleteness.Classify(""));
    }

    [Fact]
    public void Classify_CompletedLetWithBody_IsComplete()
    {
        // A complete multi-line let with a blank line to close:
        // "let f x =\n    x * 2\n" — after the body + newline dedent the block is closed.
        Assert.Equal(Completeness.Complete,
            InputCompleteness.Classify("let f x =\n    x * 2\n"));
    }

    [Fact]
    public void Classify_TrailingMinus_IsExpression()
    {
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("3 -"));
    }

    [Fact]
    public void Classify_TrailingSlash_IsExpression()
    {
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("6 /"));
    }

    [Fact]
    public void Classify_TrailingCaret_IsExpression()
    {
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("2 ^"));
    }

    [Fact]
    public void Classify_TrailingPipePipe_IsExpression()
    {
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("true ||"));
    }

    [Fact]
    public void Classify_IfWithThenButNoElse_IsExpression()
    {
        Assert.Equal(Completeness.ContinueExpression,
            InputCompleteness.Classify("if x > 0 then x + 1"));
    }

    [Fact]
    public void Classify_CompleteIfWithNestedIf_IsComplete()
    {
        // nested if/else: 2 If, 2 Else — should be complete
        Assert.Equal(Completeness.Complete,
            InputCompleteness.Classify("if a then if b then 1 else 2 else 3"));
    }

    [Fact]
    public void Classify_MultipleStatements_TrailingOp_IsExpression()
    {
        // Even when earlier statements are complete, trailing operator still continues.
        Assert.Equal(Completeness.ContinueExpression,
            InputCompleteness.Classify("1 + 2; 3 +"));
    }

    [Fact]
    public void Classify_TrailingThen_IsExpression()
    {
        // `if true then` — `then` keyword needs a branch expression.
        Assert.Equal(Completeness.ContinueExpression,
            InputCompleteness.Classify("if true then"));
    }

    [Fact]
    public void Classify_TrailingElse_IsExpression()
    {
        // `if true then 1 else` — `else` keyword needs its branch expression.
        Assert.Equal(Completeness.ContinueExpression,
            InputCompleteness.Classify("if true then 1 else"));
    }

    // P1-029: bracket-depth companion to the lexer's newline suppression — an
    // unclosed '[' at the REPL prompt must trigger continuation, not a premature parse.

    [Fact]
    public void Classify_UnclosedBracket_ReturnsContinueExpression()
    {
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("[1, 2"));
    }

    [Fact]
    public void Classify_UnclosedBracketMultiLine_ReturnsContinueExpression()
    {
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("[\n1,\n2"));
    }

    [Fact]
    public void Classify_ClosedBracket_ReturnsComplete()
    {
        Assert.Equal(Completeness.Complete, InputCompleteness.Classify("[1, 2]"));
    }

    [Fact]
    public void Classify_UnclosedParen_StillReturnsContinueExpression()
    {
        // Regression: existing paren-depth behavior unchanged.
        Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify("(1 + 2"));
    }

    // P1-031: pins the exact verdict transition ReplEngine.ReadUnit depends on — a
    // dedented trailing statement closes an open body (HasOpenBody sees depth 0 on the
    // last non-blank line) and the whole buffer is a complete 2-statement program.
    // Classify itself is already correct; this test documents the contract so a future
    // regression in the classifier cannot silently reopen the ReplEngine bug class.

    [Fact]
    public void Classify_BodyThenDedentedCall_ReturnsComplete()
    {
        Assert.Equal(Completeness.Complete,
            InputCompleteness.Classify("let f x =\n    x*2\nf 3"));
    }
}
