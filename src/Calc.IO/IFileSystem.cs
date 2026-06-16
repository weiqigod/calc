namespace Calc.IO;

/// <summary>
/// Filesystem operations the script loader depends on, behind a seam so tests can
/// supply in-memory files and deterministic change events without touching the disk.
/// </summary>
public interface IFileSystem
{
    /// <summary>Returns the absolute, canonical path for <paramref name="path"/>.</summary>
    string GetFullPath(string path);

    /// <summary>Returns <see langword="true"/> if the file at <paramref name="fullPath"/> exists.</summary>
    bool Exists(string fullPath);

    /// <summary>Reads and returns all text from <paramref name="fullPath"/>.</summary>
    string ReadAllText(string fullPath);
}
