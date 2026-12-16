using Calc.IO;

namespace Calc.TestSupport;

/// <summary>
/// In-memory filesystem for tests: maps canonical (absolute) paths to content.
/// Paths that are not present are treated as non-existent.
/// </summary>
public sealed class InMemoryFiles : IFileSystem
{
    private readonly Dictionary<string, string> _files;
    private readonly Dictionary<string, long> _reportedSizes = [];

    /// <summary>Creates an empty in-memory filesystem.</summary>
    public InMemoryFiles() => _files = [];

    /// <summary>Creates an in-memory filesystem pre-seeded with <paramref name="files"/>.</summary>
    public InMemoryFiles(IEnumerable<KeyValuePair<string, string>> files) =>
        _files = files.ToDictionary(kv => Canonical(kv.Key), kv => kv.Value, StringComparer.Ordinal);

    /// <summary>Adds or replaces a file in the in-memory filesystem.</summary>
    public void Add(string path, string content, long? reportedSize = null)
    {
        var canonical = Canonical(path);
        _files[canonical] = content;
        if (reportedSize is { } size)
        {
            _reportedSizes[canonical] = size;
        }
        else
        {
            _reportedSizes.Remove(canonical);
        }
    }

    /// <inheritdoc />
    public string GetFullPath(string path) => Canonical(path);

    /// <inheritdoc />
    public bool Exists(string fullPath) => _files.ContainsKey(Canonical(fullPath));

    /// <inheritdoc />
    public string ReadAllText(string fullPath)
    {
        var canonical = Canonical(fullPath);
        return _files.TryGetValue(canonical, out var content)
            ? content
            : throw new FileNotFoundException($"In-memory file not found: '{fullPath}'");
    }

    /// <inheritdoc />
    public Stream OpenRead(string fullPath)
    {
        var canonical = Canonical(fullPath);
        return _files.TryGetValue(canonical, out var content)
            ? new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content), writable: false)
            : throw new FileNotFoundException($"In-memory file not found: '{fullPath}'");
    }

    /// <inheritdoc />
    public void WriteAllText(string fullPath, string content)
    {
        var canonical = Canonical(fullPath);
        _files[canonical] = content;
        _reportedSizes.Remove(canonical);
    }

    /// <inheritdoc />
    public long GetFileSize(string fullPath)
    {
        var canonical = Canonical(fullPath);
        return _reportedSizes.TryGetValue(canonical, out var reported)
            ? reported
            : _files.TryGetValue(canonical, out var content)
                ? System.Text.Encoding.UTF8.GetByteCount(content)
                : throw new FileNotFoundException($"In-memory file not found: '{fullPath}'");
    }

    /// <inheritdoc />
    public bool DirectoryExists(string fullPath)
    {
        // A directory is considered to exist when at least one file lives under it.
        var prefix = Canonical(fullPath).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return _files.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal));
    }

    /// <inheritdoc />
    public IEnumerable<string> EnumerateEntries(string directoryFullPath)
    {
        // Return the canonical paths of files directly under directoryFullPath.
        var prefix = Canonical(directoryFullPath).TrimEnd(Path.DirectorySeparatorChar)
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

    // Normalise to a platform-canonical absolute path so relative refs and Unix-style
    // test paths (e.g. "/scripts/a.calc") resolve consistently on Windows and Unix.
    private static string Canonical(string path) => Path.GetFullPath(path);
}
