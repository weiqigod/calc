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
    public void ResolvePath_FallsBackToHomeLocalState_WhenXdgNotSet()
    {
        // Temporarily clear XDG_STATE_HOME so the fallback branch is exercised.
        var prior = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        try
        {
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", null);
            var expected = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local", "state", "calc", "history");
            Assert.Equal(expected, HistoryFile.ResolvePath());
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", prior);
        }
    }

    [Fact]
    public void DefaultCtor_UsesResolvedPath()
    {
        // Exercises the default constructor (line 15) and the Path property (line 21).
        var expected = HistoryFile.ResolvePath();
        var history = new HistoryFile();
        Assert.Equal(expected, history.Path);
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
    public void Append_ConfiguredMaximum_KeepsOnlyNewestEntries()
    {
        var dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var path = Path.Combine(dir, "calc", "history");
        try
        {
            var history = new HistoryFile(path, maxEntries: 2);
            history.Append("first");
            history.Append("second");
            history.Append("third");

            Assert.Equal(new[] { "second", "third" }, File.ReadAllLines(path));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_ReturnsPersistedEntriesWithinConfiguredMaximum()
    {
        var dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var path = Path.Combine(dir, "calc", "history");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, ["first", "second", "third"]);

            var history = new HistoryFile(path, maxEntries: 2);

            Assert.Equal(new[] { "second", "third" }, history.Load());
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
            history.Append("noop");          // must swallow (IOException), not throw
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Append_OnReadOnlyDirectory_DoesNotThrow()
    {
        // Exercises the UnauthorizedAccessException catch block by writing into a
        // directory whose permissions deny writes. Skipped on platforms that do not
        // support Unix file mode (e.g. Windows without elevated rights).
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return; // platform does not support chmod-style permission removal
        }

        var dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(dir);
        try
        {
            // Mark the directory read-only so CreateDirectory on a subdirectory throws.
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            var history = new HistoryFile(Path.Combine(dir, "calc", "history"));
            history.Append("noop");          // must swallow (UnauthorizedAccessException), not throw
        }
        finally
        {
            // Restore write permission so cleanup can delete the directory.
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Directory.Delete(dir, recursive: true);
        }
    }
}
