namespace Calc.Repl.Tests;

public class LineBufferTests
{
    [Fact]
    public void Insert_AppendsAtCaret()
    {
        var b = new LineBuffer();
        b.Insert('h');
        b.Insert('i');
        Assert.Equal("hi", b.Text);
        Assert.Equal(2, b.Caret);
    }

    [Fact]
    public void Insert_InsertsAtMiddleCaret()
    {
        var b = new LineBuffer();
        b.Insert('a');
        b.Insert('c');
        b.MoveLeft();
        b.Insert('b');
        Assert.Equal("abc", b.Text);
        Assert.Equal(2, b.Caret);
    }

    [Fact]
    public void Backspace_RemovesCharBeforeCaret()
    {
        var b = new LineBuffer();
        b.Insert('a');
        b.Insert('b');
        b.Backspace();
        Assert.Equal("a", b.Text);
        Assert.Equal(1, b.Caret);
    }

    [Fact]
    public void Backspace_AtStart_DoesNothing()
    {
        var b = new LineBuffer();
        b.Backspace(); // no-op
        Assert.Equal(string.Empty, b.Text);
        Assert.Equal(0, b.Caret);
    }

    [Fact]
    public void MoveLeft_DecrementsCaretByOne()
    {
        var b = new LineBuffer();
        b.Insert('x');
        b.MoveLeft();
        Assert.Equal(0, b.Caret);
    }

    [Fact]
    public void MoveLeft_ClampsAtZero()
    {
        var b = new LineBuffer();
        b.MoveLeft(); // already at 0
        Assert.Equal(0, b.Caret);
    }

    [Fact]
    public void MoveRight_IncrementsCaretByOne()
    {
        var b = new LineBuffer();
        b.Insert('x');
        b.MoveLeft();
        b.MoveRight();
        Assert.Equal(1, b.Caret);
    }

    [Fact]
    public void MoveRight_ClampsAtLength()
    {
        var b = new LineBuffer();
        b.Insert('x');
        b.MoveRight(); // already at end
        Assert.Equal(1, b.Caret);
    }

    [Fact]
    public void ApplyCompletion_ReplacesSpanWithInsert_SingleToken()
    {
        var b = new LineBuffer();
        b.Insert('s');
        b.Insert('q');
        // Buffer = "sq", caret = 2. Complete "sq" (start=0, length=2) → "sqrt"
        var result = new CompletionResult(
            System.Collections.Immutable.ImmutableArray.Create("sqrt"),
            ReplaceStart: 0, ReplaceLength: 2, Insert: "sqrt");
        b.ApplyCompletion(result);
        Assert.Equal("sqrt", b.Text);
        Assert.Equal(4, b.Caret);
    }

    [Fact]
    public void ApplyCompletion_ReplacesTokenInMiddleOfLine()
    {
        var b = new LineBuffer();
        foreach (var c in "let sq") b.Insert(c);
        // Complete "sq" at position 4 (start=4, length=2) → "sqrt"
        var result = new CompletionResult(
            System.Collections.Immutable.ImmutableArray.Create("sqrt"),
            ReplaceStart: 4, ReplaceLength: 2, Insert: "sqrt");
        b.ApplyCompletion(result);
        Assert.Equal("let sqrt", b.Text);
        Assert.Equal(8, b.Caret);
    }

    [Fact]
    public void Clear_ResetsBufferAndCaret()
    {
        var b = new LineBuffer();
        b.Insert('a');
        b.Insert('b');
        b.Clear();
        Assert.Equal(string.Empty, b.Text);
        Assert.Equal(0, b.Caret);
    }
}
