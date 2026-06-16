using Calc.IO;

namespace Calc.IO.Tests;

/// <summary>
/// A synchronous <see cref="IFileWatcher"/> test double that fires change events on
/// demand via <see cref="FireChange"/>. Makes watch-logic tests deterministic without
/// real filesystem timing.
/// </summary>
internal sealed class FakeFileWatcher : IFileWatcher
{
    private Action? _onChanged;

    /// <inheritdoc />
    public string? WatchedPath { get; private set; }

    /// <inheritdoc />
    public void Watch(string path, Action onChanged)
    {
        WatchedPath = path;
        _onChanged = onChanged;
    }

    /// <inheritdoc />
    public void Stop()
    {
        WatchedPath = null;
        _onChanged = null;
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    /// <summary>Synchronously fires a file-changed event.</summary>
    public void FireChange() => _onChanged?.Invoke();
}
