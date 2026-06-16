using System.Collections.Immutable;
using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.IO;

/// <summary>
/// Loads a <c>.calc</c> script into a live <see cref="Session"/>: reads the file (its
/// only I/O), executes each top-level statement against the session scope, and reports
/// which names were introduced or changed. A syntax/runtime error stops at the first
/// failing statement and is returned (not thrown) so the REPL can show it inline.
/// Missing files throw <see cref="ErrorKind.FileNotFound"/>; a non-<c>.calc</c> extension
/// throws <see cref="ErrorKind.UnsupportedFormat"/>; a path already on the active load
/// stack throws <see cref="ErrorKind.CircularLoad"/>.
/// </summary>
public sealed class ScriptLoader
{
    private readonly IFileSystem _files;

    /// <summary>Creates a loader backed by the given <paramref name="files"/> seam.</summary>
    /// <param name="files">Filesystem seam (defaults to the real disk).</param>
    public ScriptLoader(IFileSystem? files = null) => _files = files ?? FileSystem.Default;

    /// <summary>
    /// Loads <paramref name="path"/> into <paramref name="session"/> and returns the
    /// result. Throws <see cref="CalcError"/> for file-not-found, unsupported format,
    /// or circular-load conditions; returns a non-succeeded <see cref="LoadResult"/>
    /// for script errors (so the REPL can print the error inline and continue).
    /// </summary>
    /// <param name="path">Relative or absolute path to the <c>.calc</c> file.</param>
    /// <param name="session">The session to execute the file into.</param>
    /// <returns>The result of the load.</returns>
    /// <exception cref="CalcError">File not found, unsupported format, or circular load.</exception>
    public LoadResult Load(string path, Session session) =>
        Load(path, session, ImmutableHashSet<string>.Empty);

    /// <summary>
    /// Test-only entry point that pre-populates the load stack with
    /// <paramref name="alreadyLoading"/> so the circular-load guard can be exercised.
    /// </summary>
    internal LoadResult LoadForTest(string path, Session session, string alreadyLoading)
    {
        var full = _files.GetFullPath(alreadyLoading);
        return Load(path, session, ImmutableHashSet<string>.Empty.Add(full));
    }

    // loadStack holds canonical full paths currently being loaded (circular-load guard).
    private LoadResult Load(
        string path,
        Session session,
        ImmutableHashSet<string> loadStack)
    {
        var full = _files.GetFullPath(path);

        if (loadStack.Contains(full))
        {
            throw new CalcError(
                ErrorKind.CircularLoad,
                new Calc.Core.Ast.SourceSpan(0, 0, 0),
                $"circular load detected: '{path}' is already being loaded");
        }

        if (!HasCalcExtension(path))
        {
            throw new CalcError(
                ErrorKind.UnsupportedFormat,
                new Calc.Core.Ast.SourceSpan(0, 0, 0),
                $"unsupported file type '{Path.GetExtension(path)}'; only .calc files are supported",
                hint: "CSV and JSON loading arrives in a later release");
        }

        if (!_files.Exists(full))
        {
            throw new CalcError(
                ErrorKind.FileNotFound,
                new Calc.Core.Ast.SourceSpan(0, 0, 0),
                $"file '{path}' not found");
        }

        var source = _files.ReadAllText(full);
        return Execute(source, path, session);
    }

    // Execute the script, capturing the names that were newly introduced or changed.
    private static LoadResult Execute(string source, string path, Session session)
    {
        // Snapshot binding names (and their values via BindingSummary) before the load,
        // so we can detect both newly introduced names and re-bound (shadowed) names.
        var summariesBefore = session.Bindings
            .ToDictionary(b => b.Name, b => b.Summary, StringComparer.Ordinal);

        var error = session.LoadSource(source);

        // Diff: a name was "touched by the load" if it is (a) new, or (b) its value changed.
        var namesAfter = session.Bindings;
        var loadedNames = namesAfter
            .Where(b =>
                !summariesBefore.TryGetValue(b.Name, out var before) || before != b.Summary)
            .Select(b => b.Name)
            .ToImmutableArray();

        return new LoadResult(loadedNames, error);
    }

    private static bool HasCalcExtension(string path) =>
        string.Equals(Path.GetExtension(path), ".calc", StringComparison.OrdinalIgnoreCase);
}
