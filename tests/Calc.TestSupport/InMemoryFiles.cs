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
        _files = new Dictionary<string, string>(files);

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
    public bool Exists(string fullPath) => _files.ContainsKey(fullPath);

    /// <inheritdoc />
    public string ReadAllText(string fullPath) =>
        _files.TryGetValue(fullPath, out var content)
            ? content
            : throw new FileNotFoundException($"In-memory file not found: '{fullPath}'");

    /// <inheritdoc />
    public Stream OpenRead(string fullPath) =>
        _files.TryGetValue(fullPath, out var content)
            ? new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content), writable: false)
            : throw new FileNotFoundException($"In-memory file not found: '{fullPath}'");

    /// <inheritdoc />
    public void WriteAllText(string fullPath, string content)
    {
        var canonical = Canonical(fullPath);
        _files[canonical] = content;
        _reportedSizes.Remove(canonical);
    }

    /// <inheritdoc />
    public long GetFileSize(string fullPath) =>
        _reportedSizes.TryGetValue(fullPath, out var reported)
            ? reported
            : _files.TryGetValue(fullPath, out var content)
                ? System.Text.Encoding.UTF8.GetByteCount(content)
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
