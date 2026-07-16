namespace Calc.Repl;

/// <summary>
/// File-backed REPL history at <c>$XDG_STATE_HOME/calc/history</c> (falling back to
/// <c>~/.local/state/calc/history</c> when <c>XDG_STATE_HOME</c> is unset, per the
/// XDG Base Directory spec and calc spec §15). The file retains only the configured
/// number of newest physical input lines (1000 by default).
/// Failures to write history are swallowed — history is a convenience, never a
/// reason to break the REPL.
/// </summary>
public sealed class HistoryFile : IHistorySink
{
    private readonly string _path;
    private readonly int _maxEntries;

    /// <summary>Resolves the history file path from the environment.</summary>
    public HistoryFile() : this(ResolvePath(), 1000) { }

    /// <summary>Resolves the history path and retains at most
    /// <paramref name="maxEntries"/> entries.</summary>
    /// <param name="maxEntries">Maximum number of physical input lines to retain.</param>
    public HistoryFile(int maxEntries) : this(ResolvePath(), maxEntries) { }

    /// <summary>Creates a history file at an explicit path (for tests).</summary>
    public HistoryFile(string path) : this(path, 1000) { }

    /// <summary>Creates a bounded history file at an explicit path.</summary>
    /// <param name="path">History-file path.</param>
    /// <param name="maxEntries">Maximum number of physical input lines to retain.</param>
    public HistoryFile(string path, int maxEntries)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        _path = path;
        _maxEntries = maxEntries;
    }

    /// <summary>The resolved history file path.</summary>
    internal string Path => _path;

    /// <summary>Resolves <c>$XDG_STATE_HOME/calc/history</c> with the XDG fallback.</summary>
    public static string ResolvePath()
    {
        // Use System.Environment to avoid ambiguity with Calc.Core.Evaluation.Environment
        // (pulled in transitively via Calc.IO → Calc.Core).
        var stateHome = System.Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        if (string.IsNullOrEmpty(stateHome))
        {
            var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
            stateHome = System.IO.Path.Combine(home, ".local", "state");
        }

        return System.IO.Path.Combine(stateHome, "calc", "history");
    }

    /// <inheritdoc/>
    public void Append(string line)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
            {
                System.IO.Directory.CreateDirectory(dir);
            }

            var appended = line
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n');
            var retainedNew = appended.TakeLast(_maxEntries).ToArray();
            var existingCapacity = _maxEntries - retainedNew.Length;
            var retainedExisting = System.IO.File.Exists(_path) && existingCapacity > 0
                ? System.IO.File.ReadLines(_path).TakeLast(existingCapacity).ToArray()
                : [];

            System.IO.File.WriteAllLines(_path, retainedExisting.Concat(retainedNew));
        }
        catch (IOException) { /* history is best-effort; never break the REPL */ }
        catch (UnauthorizedAccessException) { /* idem */ }
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> Load()
    {
        try
        {
            return System.IO.File.Exists(_path)
                ? System.IO.File.ReadLines(_path).TakeLast(_maxEntries).ToArray()
                : Array.Empty<string>();
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }
}
