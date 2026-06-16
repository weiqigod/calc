namespace Calc.IO;

/// <summary>
/// Watches a single file path and invokes a callback when it changes on disk.
/// Behind an interface so the REPL's watch logic is testable without real filesystem
/// timing (engineering §8.5).
/// </summary>
public interface IFileWatcher : IDisposable
{
    /// <summary>
    /// Begins watching <paramref name="path"/>; <paramref name="onChanged"/> is invoked
    /// (debounced) on each file-write event. Replaces any prior watch on this instance.
    /// </summary>
    /// <param name="path">The file to watch.</param>
    /// <param name="onChanged">The callback to invoke when the file changes.</param>
    void Watch(string path, Action onChanged);

    /// <summary>Stops watching. Idempotent.</summary>
    void Stop();

    /// <summary>The path currently being watched, or <see langword="null"/> if not watching.</summary>
    string? WatchedPath { get; }
}
