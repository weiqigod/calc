namespace Calc.IO;

/// <summary>
/// The real <see cref="IFileSystem"/> implementation that delegates to
/// <see cref="System.IO"/>. Used in production; tests inject <c>InMemoryFiles</c>.
/// </summary>
public sealed class FileSystem : IFileSystem
{
    /// <summary>The singleton default instance.</summary>
    public static readonly FileSystem Default = new();

    private FileSystem() { }

    /// <inheritdoc />
    public string GetFullPath(string path) => Path.GetFullPath(path);

    /// <inheritdoc />
    public bool Exists(string fullPath) => File.Exists(fullPath);

    /// <inheritdoc />
    public string ReadAllText(string fullPath) => File.ReadAllText(fullPath);
}
