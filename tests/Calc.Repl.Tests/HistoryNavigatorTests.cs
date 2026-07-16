using Calc.Repl;

namespace Calc.Repl.Tests;

public sealed class HistoryNavigatorTests
{
    [Fact]
    public void PreviousAndNext_WalkEntriesAndRestoreDraft()
    {
        var navigator = new HistoryNavigator(["one", "two"]);

        Assert.Equal("two", navigator.Previous("draft"));
        Assert.Equal("one", navigator.Previous("two"));
        Assert.Equal("two", navigator.Next());
        Assert.Equal("draft", navigator.Next());
        Assert.Null(navigator.Next());
    }

    [Fact]
    public void Commit_AddsSubmittedLineAsNewestEntry()
    {
        var navigator = new HistoryNavigator(["one"]);

        navigator.Commit("two");

        Assert.Equal("two", navigator.Previous(string.Empty));
        Assert.Equal("one", navigator.Previous("two"));
    }

    [Fact]
    public void EmptyHistory_PreviousAndNextDoNothing()
    {
        var navigator = new HistoryNavigator([]);

        Assert.Null(navigator.Previous("draft"));
        Assert.Null(navigator.Next());
    }
}
