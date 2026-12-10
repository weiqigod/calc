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

    /// <summary>Opens a read-only UTF-8 byte stream for <paramref name="fullPath"/>.</summary>
    Stream OpenRead(string fullPath);

    /// <summary>Writes UTF-8 text <paramref name="content"/> to <paramref name="fullPath"/>.</summary>
    void WriteAllText(string fullPath, string content);

    /// <summary>Returns the file size in bytes for <paramref name="fullPath"/>.</summary>
    long GetFileSize(string fullPath);

    /// <summary>Returns <see langword="true"/> if a directory exists at <paramref name="fullPath"/>.</summary>
    bool DirectoryExists(string fullPath);

    /// <summary>
    /// Returns the names of all entries (files and subdirectories) directly under
    /// <paramref name="directoryFullPath"/>; returns an empty sequence when the directory
    /// is missing or inaccessible.
    /// </summary>
    IEnumerable<string> EnumerateEntries(string directoryFullPath);
}
