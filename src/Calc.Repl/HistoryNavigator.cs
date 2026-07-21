namespace Calc.Repl;

/// <summary>
/// Pure state machine for shell-style Up/Down history navigation. Entries are ordered
/// oldest to newest, and walking back down past the newest entry restores the draft
/// that was present before navigation began.
/// </summary>
public sealed class HistoryNavigator
{
    private readonly List<string> _entries;
    private int _index;
    private string _draft = string.Empty;

    /// <summary>Creates a navigator over retained entries ordered oldest to newest.</summary>
    /// <param name="entries">Initial retained entries.</param>
    public HistoryNavigator(IEnumerable<string> entries)
    {
        _entries = entries.Where(entry => entry.Length > 0).ToList();
        _index = _entries.Count;
    }

    /// <summary>Moves to the previous (older) entry.</summary>
    /// <param name="currentText">Current editable text, retained as the draft when
    /// navigation begins.</param>
    /// <returns>The older entry, or <see langword="null"/> when history is empty.</returns>
    public string? Previous(string currentText)
    {
        if (_entries.Count == 0)
        {
            return null;
        }

        if (_index == _entries.Count)
        {
            _draft = currentText;
        }

        if (_index > 0)
        {
            _index--;
        }

        return _entries[_index];
    }

    /// <summary>Moves to the next (newer) entry, restoring the original draft after
    /// the newest history entry.</summary>
    /// <returns>The newer entry or restored draft; <see langword="null"/> when already
    /// positioned at the draft.</returns>
    public string? Next()
    {
        if (_index >= _entries.Count)
        {
            return null;
        }

        _index++;
        return _index == _entries.Count ? _draft : _entries[_index];
    }

    /// <summary>Adds a newly submitted non-empty line as the newest entry and resets
    /// navigation to the draft position.</summary>
    /// <param name="line">Submitted physical input line.</param>
    public void Commit(string line)
    {
        if (line.Length == 0)
        {
            return;
        }

        _entries.Add(line);
        _index = _entries.Count;
        _draft = string.Empty;
    }
}
