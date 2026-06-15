using Calc.Repl;

namespace Calc.Repl.Tests;

public class HistoryFileTests
{
    [Fact]
    public void ResolvePath_UsesXdgStateHome_WhenSet()
    {
        var tmp = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var prior = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        try
        {
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", tmp);
            Assert.Equal(Path.Combine(tmp, "calc", "history"), HistoryFile.ResolvePath());
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", prior);
        }
    }

    [Fact]
    public void Append_CreatesDirsAndPersistsLines()
    {
        var dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var path = Path.Combine(dir, "calc", "history");
        try
        {
            var history = new HistoryFile(path);
            history.Append("2 + 3");
            history.Append("ans * 10");
            var lines = File.ReadAllLines(path);
            Assert.Equal(new[] { "2 + 3", "ans * 10" }, lines);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Append_OnUnwritablePath_DoesNotThrow()
    {
        // A path whose parent cannot be created (a file used as a directory segment).
        var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        File.WriteAllText(file, "x");
        try
        {
            var history = new HistoryFile(Path.Combine(file, "calc", "history"));
            history.Append("noop");          // must swallow, not throw
        }
        finally
        {
            File.Delete(file);
        }
    }
}
