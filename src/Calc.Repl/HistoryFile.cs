namespace Calc.Repl;

/// <summary>
/// File-backed REPL history at <c>$XDG_STATE_HOME/calc/history</c> (falling back to
/// <c>~/.local/state/calc/history</c> when <c>XDG_STATE_HOME</c> is unset, per the
/// XDG Base Directory spec and calc spec §15). Each input is one appended line.
/// Failures to write history are swallowed — history is a convenience, never a
/// reason to break the REPL.
/// </summary>
public sealed class HistoryFile : IHistorySink
{
    private readonly string _path;

    /// <summary>Resolves the history file path from the environment.</summary>
    public HistoryFile() : this(ResolvePath()) { }

    /// <summary>Creates a history file at an explicit path (for tests).</summary>
    public HistoryFile(string path) => _path = path;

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

            System.IO.File.AppendAllText(_path, line + System.Environment.NewLine);
        }
        catch (IOException) { /* history is best-effort; never break the REPL */ }
        catch (UnauthorizedAccessException) { /* idem */ }
    }
}
