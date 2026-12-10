using System.Security;
using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.IO;

/// <summary>
/// Persists standalone SVG plots produced by <c>Calc.Core</c> through <see cref="IFileSystem"/>,
/// resolving relative paths against the active script directory (or CWD) and mapping filesystem
/// failures to modelled <see cref="CalcError"/> (<see cref="ErrorKind.Io"/>).
/// </summary>
public sealed class PlotExporter
{
    private readonly IFileSystem _fs;

    /// <summary>Creates a plot exporter backed by <paramref name="fileSystem"/> (defaults to <see cref="FileSystem.Default"/>).</summary>
    /// <param name="fileSystem">Filesystem abstraction used to resolve and write files.</param>
    public PlotExporter(IFileSystem? fileSystem = null) =>
        _fs = fileSystem ?? FileSystem.Default;

    /// <summary>
    /// Resolves <paramref name="path"/> (against <paramref name="baseDirectory"/> when relative)
    /// and writes <paramref name="svgContent"/> as UTF-8.
    /// </summary>
    /// <param name="path">Target SVG file path (relative or absolute).</param>
    /// <param name="svgContent">Standalone SVG markup produced by <c>PlotValue.RenderSvg()</c>.</param>
    /// <param name="baseDirectory">Optional base directory for relative paths (e.g. script directory).</param>
    /// <returns>The canonical full path written.</returns>
    /// <exception cref="CalcError">Raised with <see cref="ErrorKind.Io"/> on invalid path or write failure.</exception>
    public string SaveSvg(string path, string svgContent, string? baseDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new CalcError(
                ErrorKind.Io,
                SourceSpan.None,
                "SVG output path cannot be empty");
        }

        try
        {
            var resolved = !Path.IsPathRooted(path) && !string.IsNullOrWhiteSpace(baseDirectory)
                ? Path.Combine(baseDirectory, path)
                : path;
            var fullPath = _fs.GetFullPath(resolved);
            _fs.WriteAllText(fullPath, svgContent);
            return fullPath;
        }
        catch (CalcError)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or ArgumentException
            or SecurityException)
        {
            throw new CalcError(
                ErrorKind.Io,
                SourceSpan.None,
                $"cannot write SVG to '{path}': {ex.Message}");
        }
    }
}
