using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.IO;

/// <summary>
/// Loads a script or data file into a live <see cref="Session"/>: reads the file (its
/// only I/O), executes or parses it, and returns a <see cref="LoadResult"/>. Dispatch
/// is based on file extension via <see cref="DataImporter.Classify"/>:
/// <list type="bullet">
///   <item><description><c>.calc</c> — executed statement by statement; names are tracked.</description></item>
///   <item><description><c>.csv</c> / <c>.tsv</c> — parsed by <see cref="CsvPipeline"/>; columns are merged into scope.</description></item>
///   <item><description><c>.json</c> — parsed by <see cref="JsonPipeline"/>; named bindings (scalars, vectors, matrices, complex, boolean) are merged into scope.</description></item>
/// </list>
/// Missing files throw <see cref="ErrorKind.FileNotFound"/>; unsupported extensions throw
/// <see cref="ErrorKind.UnsupportedFormat"/>; a path already on the active load
/// stack throws <see cref="ErrorKind.CircularLoad"/>.
/// </summary>
public sealed class ScriptLoader
{
    private const long MaxFileSizeBytes = 100L * 1000 * 1000;

    private readonly IFileSystem _files;

    /// <summary>Creates a loader backed by the given <paramref name="files"/> seam.</summary>
    /// <param name="files">Filesystem seam (defaults to the real disk).</param>
    public ScriptLoader(IFileSystem? files = null) => _files = files ?? FileSystem.Default;

    /// <summary>
    /// P5-011 spec §17: files over this byte count in UTF-8 get an advisory
    /// <see cref="CalcWarning"/> of kind <c>"performance"</c>.
    /// </summary>
    private const long PerfFileSizeBytes = 10L * 1000 * 1000; // 10 MB (SI megabytes)

    /// <summary>
    /// Returns an advisory performance warning for <paramref name="path"/> when its UTF-8
    /// representation of <paramref name="text"/> exceeds 10 MB, or an empty array otherwise.
    /// Shared by the <c>.calc</c> script path (via ScriptLoader.Load) and by the CLI
    /// <c>-f file.calc</c> path (which reads the text separately and calls this directly).
    /// </summary>
    /// <param name="path">The canonical file path (used for <see cref="Path.GetFileName"/> in the message).</param>
    /// <param name="text">The already-read text content of the file.</param>
    /// <returns>A single-element array with a <c>"performance"</c> warning, or an empty array.</returns>
    public static ImmutableArray<CalcWarning> PerfWarningFor(string path, string text) =>
        PerfWarningForSize(path, Encoding.UTF8.GetByteCount(text));

    /// <summary>
    /// Returns an advisory performance warning for <paramref name="path"/> when its size
    /// <paramref name="byteCount"/> exceeds 10 MB, without reading the file into a string.
    /// </summary>
    /// <param name="path">The canonical file path (used for <see cref="Path.GetFileName"/> in the message).</param>
    /// <param name="byteCount">File size in bytes.</param>
    /// <returns>A single-element array with a <c>"performance"</c> warning, or an empty array.</returns>
    public static ImmutableArray<CalcWarning> PerfWarningForSize(string path, long byteCount)
    {
        if (byteCount <= PerfFileSizeBytes) return ImmutableArray<CalcWarning>.Empty;
        var mb = (byteCount / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture);
        var name = Path.GetFileName(path);
        return ImmutableArray.Create(new CalcWarning(
            "performance",
            $"file '{name}' is {mb} MB (over 10 MB); loading may use significant memory"));
    }

    /// <summary>
    /// Loads <paramref name="path"/> into <paramref name="session"/> and returns the
    /// result. Throws <see cref="CalcError"/> for file-not-found, unsupported format,
    /// or circular-load conditions; returns a non-succeeded <see cref="LoadResult"/>
    /// for script errors (so the REPL can print the error inline and continue).
    /// </summary>
    /// <param name="path">Relative or absolute path to the file to load.</param>
    /// <param name="session">The session to execute or merge the file into.</param>
    /// <returns>The result of the load.</returns>
    /// <exception cref="CalcError">File not found, unsupported format, or circular load.</exception>
    public LoadResult Load(string path, Session session) =>
        Load(path, session, ImmutableHashSet<string>.Empty);

    /// <summary>
    /// Enforces the spec section 17 hard 100 MB file-size limit before callers read
    /// a script or data file into memory. Missing files are left to the normal read path.
    /// </summary>
    /// <param name="path">Relative or absolute file path.</param>
    /// <exception cref="CalcError">The existing file is larger than 100 MB.</exception>
    public void ValidateFileSize(string path)
    {
        var full = _files.GetFullPath(path);
        if (_files.Exists(full))
        {
            ValidateFileSize(full, path);
        }
    }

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
                Calc.Core.Ast.SourceSpan.None,
                $"circular load detected: '{path}' is already being loaded");
        }

        var kind = DataImporter.Classify(path);
        if (kind == DataImporter.ImportKind.Unsupported)
        {
            throw new CalcError(
                ErrorKind.UnsupportedFormat,
                Calc.Core.Ast.SourceSpan.None,
                $"unsupported file type '{Path.GetExtension(path)}'; expected .calc, .csv, .tsv, or .json");
        }

        if (!_files.Exists(full))
        {
            throw new CalcError(
                ErrorKind.FileNotFound,
                Calc.Core.Ast.SourceSpan.None,
                $"file '{path}' not found");
        }

        var fileSize = ValidateFileSize(full, path);

        if (kind is DataImporter.ImportKind.Csv or DataImporter.ImportKind.Tsv)
        {
            var perfData = PerfWarningForSize(full, fileSize);
            using var stream = _files.OpenRead(full);
            return ExecuteDataStream(stream, kind, full, session) with { PerformanceWarnings = perfData };
        }

        var text = _files.ReadAllText(full);
        // P5-011 §17: compute the file-size advisory warning (empty if under 10 MB).
        var perf = PerfWarningFor(full, text);

        return kind switch
        {
            DataImporter.ImportKind.Calc => Execute(
                text,
                full,
                session,
                loadStack.Add(full)) with
            { PerformanceWarnings = perf },
            _ => ExecuteJson(text, full, session) with { PerformanceWarnings = perf },
        };
    }

    /// <summary>
    /// Wires an import resolver on <paramref name="session"/> so that in-script
    /// <c>load "data.csv"</c> statements resolve relative to <paramref name="scriptDir"/>
    /// (spec §11). Used by the CLI <c>-f file.calc</c> path so it shares the exact
    /// resolver that the REPL <c>:load</c> and <see cref="Load(string, Session)"/> use.
    /// </summary>
    /// <param name="session">The session to wire the resolver on.</param>
    /// <param name="scriptDir">
    /// The directory that relative <c>load</c> paths inside the script resolve against.
    /// Typically the directory of the <c>.calc</c> file being run.
    /// </param>
    /// <param name="scriptPath">
    /// Optional canonical path of the root script. When supplied, nested loads can
    /// detect a cycle back to that root file.
    /// </param>
    public void WireImportResolver(Session session, string scriptDir, string? scriptPath = null)
    {
        var loadStack = scriptPath is null
            ? ImmutableHashSet<string>.Empty
            : ImmutableHashSet<string>.Empty.Add(_files.GetFullPath(scriptPath));
        session.SetImportResolver(BuildImportResolver(scriptDir, loadStack, () => session.Settings.UseFloat64));
    }

    // Build the import-resolver closure that backs both WireImportResolver (CLI -f path)
    // and Execute (ScriptLoader.Load path). Extracted so both paths share one
    // implementation — the "single source of truth" for spec §11 relative-path logic.
    private Func<string, Calc.Core.Evaluation.ImportResult> BuildImportResolver(
        string scriptDir,
        ImmutableHashSet<string> loadStack,
        Func<bool> getUseFloat64) =>
        resolvedPath =>
        {
            // Honour absolute paths as-is; resolve relative paths against the script dir.
            var target = Path.IsPathRooted(resolvedPath)
                ? resolvedPath
                : Path.Combine(scriptDir, resolvedPath);
            var full = _files.GetFullPath(target);

            if (loadStack.Contains(full))
            {
                throw new Calc.Core.Errors.CalcError(
                    ErrorKind.CircularLoad,
                    Calc.Core.Ast.SourceSpan.None,
                    $"circular load detected: '{resolvedPath}' is already being loaded");
            }

            var kind = DataImporter.Classify(resolvedPath);
            if (kind == DataImporter.ImportKind.Unsupported)
            {
                throw new Calc.Core.Errors.CalcError(
                    ErrorKind.UnsupportedFormat,
                    Calc.Core.Ast.SourceSpan.None,
                    $"unsupported file type '{Path.GetExtension(resolvedPath)}'; expected .calc, .csv, .tsv, or .json");
            }

            if (!_files.Exists(full))
            {
                throw new Calc.Core.Errors.CalcError(
                    ErrorKind.FileNotFound,
                    Calc.Core.Ast.SourceSpan.None,
                    $"file '{resolvedPath}' not found");
            }

            var fileSize = ValidateFileSize(full, resolvedPath);

            if (kind is DataImporter.ImportKind.Csv or DataImporter.ImportKind.Tsv)
            {
                var perfCsv = PerfWarningForSize(full, fileSize);
                using var stream = _files.OpenRead(full);
                var parseResult = DataImporter.ProcessData(stream, kind, useFloat64: getUseFloat64());
                var csvBindings = parseResult.Columns
                    .Select(col => (col.Name, (Calc.Core.Types.CalcValue)col.Values))
                    .ToImmutableArray();
                var csvWarnings = parseResult.Warnings
                    .Select(message => new CalcWarning("import", message))
                    .Concat(perfCsv)
                    .ToImmutableArray();
                return new Calc.Core.Evaluation.ImportResult(full, csvBindings, Warnings: csvWarnings);
            }

            var text = _files.ReadAllText(full);
            var performanceWarnings = PerfWarningFor(full, text);

            if (kind == DataImporter.ImportKind.Calc)
            {
                var nestedDir = Path.GetDirectoryName(full) ?? string.Empty;
                return new Calc.Core.Evaluation.ImportResult(
                    full,
                    ImmutableArray<(string Name, Calc.Core.Types.CalcValue Value)>.Empty,
                    text,
                    BuildImportResolver(nestedDir, loadStack.Add(full), getUseFloat64),
                    performanceWarnings);
            }

            // Route JSON files through JsonPipeline.
            var stem = Path.GetFileNameWithoutExtension(resolvedPath);
            var jsonResult = DataImporter.ProcessJson(text, stem);
            // Shape 3 results carry columns; shapes 2/4 carry bindings. The in-script
            // import protocol is a flat (name, value) list, so merge both channels.
            var bindings = jsonResult.Bindings
                .Select(b => (b.Name, b.Value))
                .Concat(jsonResult.SafeColumns
                    .Select(c => (c.Name, (Calc.Core.Types.CalcValue)c.Values)))
                .ToImmutableArray();
            var importWarnings = jsonResult.Warnings;

            var warnings = importWarnings
                .Select(message => new CalcWarning("import", message))
                .Concat(performanceWarnings)
                .ToImmutableArray();
            return new Calc.Core.Evaluation.ImportResult(full, bindings, Warnings: warnings);
        };

    private long ValidateFileSize(string fullPath, string displayPath)
    {
        var size = _files.GetFileSize(fullPath);
        if (size > MaxFileSizeBytes)
        {
            throw new CalcError(
                ErrorKind.Overflow,
                Calc.Core.Ast.SourceSpan.None,
                $"file size exceeds the maximum of 100 MB: '{displayPath}' is {size} bytes");
        }

        return size;
    }

    // Execute the .calc script, capturing the names that were newly introduced or changed.
    // Wires an import resolver so that in-script `load "file.csv"` statements work.
    // scriptFullPath is the canonical (absolute) path of the .calc file being executed;
    // relative load paths inside the script are resolved against its directory (spec §11).
    private LoadResult Execute(
        string source,
        string scriptFullPath,
        Session session,
        ImmutableHashSet<string> loadStack)
    {
        // Spec §11: "relative to the script's directory (for scripts)".
        // Compute once so the closure captures the correct directory.
        var scriptDir = Path.GetDirectoryName(scriptFullPath) ?? string.Empty;

        // Wire the import resolver using the shared factory so in-script `load "file.csv"`
        // calls back through the same code path as WireImportResolver (CLI -f .calc path).
        session.SetImportResolver(BuildImportResolver(scriptDir, loadStack, () => session.Settings.UseFloat64));

        // Snapshot binding names (and their values via BindingSummary) before the load,
        // so we can detect both newly introduced names and re-bound (shadowed) names.
        var summariesBefore = session.Bindings
            .ToDictionary(b => b.Name, b => b.Summary, StringComparer.Ordinal);

        var evaluation = session.EvaluateScript(source);
        var error = evaluation.Errors.IsDefaultOrEmpty ? null : evaluation.Errors[0];

        // Diff: a name was "touched by the load" if it is (a) new, or (b) its value changed.
        var namesAfter = session.Bindings;
        var loadedNames = namesAfter
            .Where(b =>
                !summariesBefore.TryGetValue(b.Name, out var before) || before != b.Summary)
            .Select(b => b.Name)
            .ToImmutableArray();

        return new LoadResult(
            loadedNames,
            error,
            EvaluationWarnings: evaluation.Warnings);
    }

    // Stream a data file (CSV/TSV) as raw UTF-8 bytes, merge column vectors into the
    // session scope, and return a LoadResult carrying the imported columns + warnings.
    private static LoadResult ExecuteDataStream(
        Stream stream,
        DataImporter.ImportKind kind,
        string canonicalPath,
        Session session)
    {
        var parseResult = DataImporter.ProcessData(stream, kind, useFloat64: session.Settings.UseFloat64);

        // Build bindings: one VectorValue per (kept, numeric) column.
        var bindings = parseResult.Columns
            .Select(col => (col.Name, (Calc.Core.Types.CalcValue)col.Values))
            .ToImmutableArray();

        session.MergeImport(canonicalPath, bindings);

        return new LoadResult(ImmutableArray<string>.Empty, null, parseResult.Columns, parseResult.Warnings);
    }

    // Parse a JSON data file, merge bindings/columns into the session scope, and return a
    // LoadResult for the summary line. Shape 3 (tabular) uses the column path so the REPL
    // renders "loaded N columns: ..." (spec §11 — same as the equivalent CSV).
    // Shapes 2 and 4 use the bindings path.
    private static LoadResult ExecuteJson(
        string text,
        string canonicalPath,
        Session session)
    {
        var stem = Path.GetFileNameWithoutExtension(canonicalPath);
        var parsed = DataImporter.ProcessJson(text, stem);

        if (parsed.IsColumnar)
        {
            // Shape 3: tabular — route through the column channel (CSV-style summary).
            var columnBindings = parsed.Columns
                .Select(c => (c.Name, (Calc.Core.Types.CalcValue)c.Values))
                .ToImmutableArray();

            session.MergeImport(canonicalPath, columnBindings);

            return new LoadResult(
                ImmutableArray<string>.Empty,
                null,
                Columns: parsed.Columns,
                Warnings: parsed.Warnings);
        }

        // Shapes 2 and 4: binding channel.
        var bindings = parsed.Bindings
            .Select(b => (b.Name, b.Value))
            .ToImmutableArray();

        session.MergeImport(canonicalPath, bindings);

        return new LoadResult(
            ImmutableArray<string>.Empty,
            null,
            Warnings: parsed.Warnings,
            Bindings: parsed.Bindings);
    }
}
