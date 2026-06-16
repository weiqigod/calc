using Calc.IO;

namespace Calc.Repl.Tests;

/// <summary>In-memory filesystem for tests.</summary>
internal sealed class InMemoryFiles : IFileSystem
{
    private readonly Dictionary<string, string> _files = [];

    public void Add(string path, string content) => _files[Canonical(path)] = content;
    public string GetFullPath(string path) => Canonical(path);
    public bool Exists(string fullPath) => _files.ContainsKey(fullPath);
    public string ReadAllText(string fullPath) =>
        _files.TryGetValue(fullPath, out var c)
            ? c
            : throw new FileNotFoundException($"In-memory file not found: '{fullPath}'");

    private static string Canonical(string path) =>
        Path.IsPathRooted(path) ? path : Path.GetFullPath(path);
}

/// <summary>Synchronous <see cref="IFileWatcher"/> test double.</summary>
internal sealed class FakeFileWatcher : IFileWatcher
{
    private Action? _onChanged;
    public string? WatchedPath { get; private set; }

    public void Watch(string path, Action onChanged) { WatchedPath = path; _onChanged = onChanged; }
    public void Stop() { WatchedPath = null; _onChanged = null; }
    public void Dispose() => Stop();
    public void FireChange() => _onChanged?.Invoke();
}
