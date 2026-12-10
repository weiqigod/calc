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

    /// <inheritdoc />
    public Stream OpenRead(string fullPath) => File.OpenRead(fullPath);

    /// <inheritdoc />
    public void WriteAllText(string fullPath, string content) =>
        File.WriteAllText(fullPath, content, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    /// <inheritdoc />
    public long GetFileSize(string fullPath) => new FileInfo(fullPath).Length;

    /// <inheritdoc />
    public bool DirectoryExists(string fullPath) => Directory.Exists(fullPath);

    /// <inheritdoc />
    public IEnumerable<string> EnumerateEntries(string directoryFullPath)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(directoryFullPath).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException
            or DirectoryNotFoundException)
        {
            return [];
        }
    }
}
