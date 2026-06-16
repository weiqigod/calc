namespace Calc.IO;

/// <summary>
/// Production <see cref="IFileWatcher"/> implementation backed by
/// <see cref="System.IO.FileSystemWatcher"/> with a 100 ms debounce so rapid save
/// events don't cause multiple re-runs (engineering §8.5).
/// </summary>
public sealed class FileSystemWatcherAdapter : IFileWatcher
{
    private const int DebounceMs = 100;

    private FileSystemWatcher? _watcher;
    private Timer? _debounce;
    private Action? _onChanged;
    private readonly object _lock = new();

    /// <inheritdoc />
    public string? WatchedPath { get; private set; }

    /// <inheritdoc />
    public void Watch(string path, Action onChanged)
    {
        Stop(); // dispose any prior watch

        var fullPath = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(fullPath)
            ?? throw new ArgumentException($"Cannot determine directory of path '{path}'.");
        var fileName = Path.GetFileName(fullPath);

        lock (_lock)
        {
            _onChanged = onChanged;
            WatchedPath = path;

            _watcher = new FileSystemWatcher(dir, fileName)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += OnFsEvent;
            _watcher.Created += OnFsEvent;
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (_lock)
        {
            _debounce?.Dispose();
            _debounce = null;
            if (_watcher is { } w)
            {
                w.EnableRaisingEvents = false;
                w.Dispose();
                _watcher = null;
            }

            WatchedPath = null;
            _onChanged = null;
        }
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    private void OnFsEvent(object sender, FileSystemEventArgs e)
    {
        // Debounce: reset the timer on each event; fire only after DebounceMs of quiet.
        lock (_lock)
        {
            _debounce?.Dispose();
            _debounce = new Timer(
                _ =>
                {
                    Action? callback;
                    lock (_lock) { callback = _onChanged; }
                    callback?.Invoke();
                },
                state: null,
                dueTime: DebounceMs,
                period: Timeout.Infinite);
        }
    }
}
