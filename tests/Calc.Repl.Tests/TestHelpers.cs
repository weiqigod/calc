using Calc.IO;

namespace Calc.Repl.Tests;

/// <summary>
/// In-memory filesystem for tests: maps canonical (absolute) paths to content.
/// Kept in sync with <c>Calc.IO.Tests/InMemoryFiles.cs</c> (canonical copy).
/// </summary>
internal sealed class InMemoryFiles : IFileSystem
{
    private readonly Dictionary<string, string> _files;

    /// <summary>Creates an empty in-memory filesystem.</summary>
    public InMemoryFiles() => _files = [];

    /// <summary>Creates an in-memory filesystem pre-seeded with <paramref name="files"/>.</summary>
    public InMemoryFiles(IEnumerable<KeyValuePair<string, string>> files) =>
        _files = new Dictionary<string, string>(files);

    /// <summary>Adds or replaces a file in the in-memory filesystem.</summary>
    public void Add(string path, string content) => _files[Canonical(path)] = content;

    /// <inheritdoc />
    public string GetFullPath(string path) => Canonical(path);

    /// <inheritdoc />
    public bool Exists(string fullPath) => _files.ContainsKey(fullPath);

    /// <inheritdoc />
    public string ReadAllText(string fullPath) =>
        _files.TryGetValue(fullPath, out var content)
            ? content
            : throw new FileNotFoundException($"In-memory file not found: '{fullPath}'");

    /// <inheritdoc />
    public bool DirectoryExists(string fullPath)
    {
        // A directory is considered to exist when at least one file lives under it.
        return _files.Keys.Any(k => k.StartsWith(fullPath + Path.DirectorySeparatorChar,
            StringComparison.Ordinal));
    }

    /// <inheritdoc />
    public IEnumerable<string> EnumerateEntries(string directoryFullPath)
    {
        // Return the canonical paths of files directly under directoryFullPath.
        var prefix = directoryFullPath.TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return _files.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
            .Select(k =>
            {
                var relative = k[prefix.Length..];
                // Only yield direct children (no nested dirs).
                var sep = relative.IndexOf(Path.DirectorySeparatorChar);
                return sep < 0 ? k : prefix + relative[..sep];
            })
            .Distinct(StringComparer.Ordinal);
    }

    // Normalise to an absolute path so relative refs resolve consistently.
    private static string Canonical(string path) =>
        Path.IsPathRooted(path) ? path : Path.GetFullPath(path);
}

/// <summary>
/// Synchronous <see cref="IFileWatcher"/> test double that fires change events on
/// demand via <see cref="FireChange"/>. Makes watch-logic tests deterministic without
/// real filesystem timing.
/// Kept in sync with <c>Calc.IO.Tests/FakeFileWatcher.cs</c> (canonical copy).
/// </summary>
internal sealed class FakeFileWatcher : IFileWatcher
{
    private Action? _onChanged;

    /// <inheritdoc />
    public string? WatchedPath { get; private set; }

    /// <inheritdoc />
    public void Watch(string path, Action onChanged) { WatchedPath = path; _onChanged = onChanged; }

    /// <inheritdoc />
    public void Stop() { WatchedPath = null; _onChanged = null; }

    /// <inheritdoc />
    public void Dispose() => Stop();

    /// <summary>Synchronously fires a file-changed event.</summary>
    public void FireChange() => _onChanged?.Invoke();
}
