using System.Text;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.IO;

namespace Calc.Repl;

/// <summary>
/// Stateful handler for the REPL's script-related commands:
/// <c>:load</c>, <c>:reload</c>, <c>:watch</c>, <c>:unwatch</c>, and <c>:reset</c>.
/// Holds the <see cref="ScriptLoader"/>, the currently active <see cref="IFileWatcher"/>,
/// the last-loaded path, and an output writer for watch re-run output. The REPL engine
/// owns one <see cref="ScriptCommands"/> per session and delegates the five commands to it.
/// Implements <see cref="IDisposable"/> to release the underlying <see cref="IFileWatcher"/>
/// (which holds a <see cref="System.IO.FileSystemWatcher"/> and a debounce timer) when the
/// REPL exits.
/// </summary>
public sealed class ScriptCommands : IDisposable
{
    private readonly ScriptLoader _loader;
    private readonly IFileWatcher _watcher;
    // Guards all mutations to the Session (both user-eval and background watch-reload
    // paths), preventing a race between the timer thread and the REPL main thread.
    // All callers that mutate the Session must acquire this lock.
    private readonly object _sessionLock = new();
    private TextWriter? _output;
    private TextWriter? _error;
    private string? _lastLoadedPath;

    /// <summary>
    /// Creates a <see cref="ScriptCommands"/> using the given loader and file watcher.
    /// Call <see cref="SetOutput"/> before the first command so watch re-runs can print.
    /// </summary>
    public ScriptCommands(ScriptLoader loader, IFileWatcher watcher)
    {
        _loader = loader;
        _watcher = watcher;
    }

    /// <summary>
    /// Creates a <see cref="ScriptCommands"/> with the real disk loader and the
    /// production <see cref="FileSystemWatcherAdapter"/>.
    /// </summary>
    public ScriptCommands()
        : this(new ScriptLoader(), new FileSystemWatcherAdapter())
    {
    }

    /// <summary>Sets the output and error writers for watch re-run output.</summary>
    public void SetOutput(TextWriter output, TextWriter error)
    {
        _output = output;
        _error = error;
    }

    /// <summary>
    /// Executes <paramref name="action"/> while holding the session lock.
    /// <see cref="ReplEngine"/> calls this for every user evaluation so that a concurrent
    /// watch-triggered reload (which runs on the debounce timer thread) cannot corrupt the
    /// <see cref="Session"/> state. Both code paths serialize on the same lock object.
    /// </summary>
    /// <param name="action">The session-mutating work to perform under the lock.</param>
    public void RunWithLock(Action action)
    {
        lock (_sessionLock) { action(); }
    }

    // ───────────────────────────────────────────────
    // :load PATH
    // ───────────────────────────────────────────────

    /// <summary>
    /// Executes <c>:load PATH</c>: loads the file at <paramref name="path"/> (a
    /// <c>.calc</c> script, or a <c>.csv</c>/<c>.tsv</c>/<c>.json</c> data file) into
    /// <paramref name="session"/> and returns the formatted outcome. Dispatch is by
    /// file extension via <see cref="ScriptLoader"/> — the same pipeline backs all
    /// three entry points (REPL <c>:load</c>, in-script <c>load</c>, CLI <c>-f</c>).
    /// </summary>
    public CommandOutcome Load(string path, Session session)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return CommandOutcome.Fail("Error[runtime] :load requires a file path");
        }

        try
        {
            var result = _loader.Load(path, session);
            _lastLoadedPath = path;
            return FormatLoadResult(result);
        }
        catch (CalcError err)
        {
            return CommandOutcome.Fail(ErrorFormatter.Format(err));
        }
    }

    // ───────────────────────────────────────────────
    // :reload
    // ───────────────────────────────────────────────

    /// <summary>
    /// Executes <c>:reload</c>: clears the session and re-runs the last loaded file.
    /// </summary>
    public CommandOutcome Reload(Session session)
    {
        if (_lastLoadedPath is null)
        {
            return CommandOutcome.Fail("Error[runtime] nothing to reload; use :load FILE first");
        }

        return ReloadCore(session);
    }

    // ───────────────────────────────────────────────
    // :watch PATH
    // ───────────────────────────────────────────────

    /// <summary>
    /// Executes <c>:watch PATH</c>: loads the file immediately and sets up a watcher
    /// that re-runs the file on every save.
    /// Per spec §1049, script errors (partial load) are displayed inline but do not
    /// prevent the watcher from starting — only file-level errors (file-not-found,
    /// unsupported-format, circular-load) abort the watch setup.
    /// </summary>
    public CommandOutcome Watch(string path, Session session)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return CommandOutcome.Fail("Error[runtime] :watch requires a file path");
        }

        // Attempt the initial load. CalcError (file-not-found / unsupported / circular)
        // aborts watch setup. A partial-load result (script error mid-file) is shown
        // inline but the watcher still starts so the user can fix the file and have the
        // change picked up automatically.
        LoadResult result;
        try
        {
            result = _loader.Load(path, session);
            _lastLoadedPath = path;
        }
        catch (CalcError err)
        {
            // File-level error: don't start the watcher.
            return CommandOutcome.Fail(ErrorFormatter.Format(err));
        }

        // Set up the file watcher; re-run clears and reloads every time.
        _watcher.Watch(path, () => ReloadForWatch(session));

        var loadOutcome = FormatLoadResult(result);
        var msg = new StringBuilder(loadOutcome.Output);
        if (msg.Length > 0) msg.Append('\n');
        msg.Append($"watching {path} (press :unwatch to stop)");

        // If the initial load had a script error, surface it as the error channel but
        // still return a non-exit outcome (watcher is running).
        return new CommandOutcome(msg.ToString(), loadOutcome.Error, false);
    }

    // ───────────────────────────────────────────────
    // :unwatch
    // ───────────────────────────────────────────────

    /// <summary>Executes <c>:unwatch</c>: stops the active file watcher.</summary>
    public CommandOutcome Unwatch()
    {
        var watching = _watcher.WatchedPath;
        _watcher.Stop();
        return watching is not null
            ? CommandOutcome.Ok($"stopped watching {watching}")
            : CommandOutcome.Ok("(not currently watching any file)");
    }

    // ───────────────────────────────────────────────
    // :reset
    // ───────────────────────────────────────────────

    /// <summary>
    /// Executes <c>:reset</c>: clears all user bindings and re-runs the last loaded or
    /// watched file (if any). With no loaded file, just clears.
    /// </summary>
    public CommandOutcome Reset(Session session)
    {
        session.Clear();

        if (_lastLoadedPath is null)
        {
            return CommandOutcome.Ok("reset (no file loaded)");
        }

        try
        {
            var result = _loader.Load(_lastLoadedPath, session);
            var msg = new StringBuilder("reset\n");
            msg.Append(FormatLoadResult(result).Output);
            return CommandOutcome.Ok(msg.ToString());
        }
        catch (CalcError err)
        {
            return new CommandOutcome("reset", ErrorFormatter.Format(err), false);
        }
    }

    // ───────────────────────────────────────────────
    // IDisposable
    // ───────────────────────────────────────────────

    /// <summary>
    /// Releases the underlying <see cref="IFileWatcher"/> (stops the
    /// <see cref="System.IO.FileSystemWatcher"/> and debounce timer).
    /// Called by <see cref="ReplEngine"/> when the REPL exits.
    /// </summary>
    public void Dispose() => _watcher.Dispose();

    // ───────────────────────────────────────────────
    // Internals
    // ───────────────────────────────────────────────

    // Reload helper: clear session then re-run the last loaded file.
    private CommandOutcome ReloadCore(Session session)
    {
        session.Clear();
        try
        {
            var result = _loader.Load(_lastLoadedPath!, session);
            return FormatLoadResult(result);
        }
        catch (CalcError err)
        {
            return CommandOutcome.Fail(ErrorFormatter.Format(err));
        }
    }

    // Called by the watcher callback on file change (runs on the debounce timer thread).
    // Acquires _sessionLock so it cannot race with the REPL main thread's user evaluation.
    private void ReloadForWatch(Session session)
    {
        lock (_sessionLock)
        {
            session.Clear();
            try
            {
                var result = _loader.Load(_lastLoadedPath!, session);
                var line = FormatLoadResult(result);
                if (line.Output.Length > 0) _output?.WriteLine(line.Output);
                if (line.Error.Length > 0) _error?.WriteLine(line.Error);
            }
            catch (CalcError err)
            {
                _error?.WriteLine(ErrorFormatter.Format(err));
            }
        }
    }

    // Format a LoadResult as a CommandOutcome for the REPL.
    private static CommandOutcome FormatLoadResult(LoadResult result)
    {
        // JSON binding load: render as "loaded N binding[s]: name (descriptor), ..."
        // Checked before the column path; JSON never sets Columns, CSV never sets Bindings.
        if (result.IsBindingLoad)
        {
            var n = result.SafeBindings.Length;
            var noun = n == 1 ? "binding" : "bindings";
            var list = string.Join(", ", result.SafeBindings.Select(b => $"{b.Name} ({b.Descriptor})"));
            var suffix = n > 0 ? $": {list}" : string.Empty;
            var sb = new StringBuilder($"loaded {n} {noun}{suffix}");
            foreach (var warning in result.SafeWarnings)
            {
                sb.Append('\n');
                sb.Append(warning);
            }

            return CommandOutcome.Ok(sb.ToString());
        }

        // Data load (CSV/TSV): render as "loaded N column[s]: name (k values), ..."
        // Followed by any advisory warnings (skipped non-numeric, renamed, duplicate).
        if (result.IsDataLoad)
        {
            var n = result.Columns.Length;
            var noun = n == 1 ? "column" : "columns";
            var list = string.Join(", ", result.Columns.Select(c => $"{c.Name} ({c.Count} values)"));
            var suffix = n > 0 ? $": {list}" : string.Empty;
            var sb = new StringBuilder($"loaded {n} {noun}{suffix}");
            foreach (var warning in result.SafeWarnings)
            {
                sb.Append('\n');
                sb.Append(warning);
            }

            return CommandOutcome.Ok(sb.ToString());
        }

        // Script load: render as "loaded N binding[s]: name, ..."
        var count = result.Names.Length;
        var bindingNoun = count == 1 ? "binding" : "bindings";
        var nameList = count > 0 ? $": {string.Join(", ", result.Names)}" : string.Empty;
        var diagnostics = result.SafePerformanceWarnings
            .Concat(result.SafeEvaluationWarnings)
            .Select(warning => warning.ToString())
            .ToList();

        if (result.Succeeded)
        {
            return new CommandOutcome(
                $"loaded {count} {bindingNoun}{nameList}",
                string.Join(System.Environment.NewLine, diagnostics),
                false);
        }

        // Partial load: report what loaded plus the error.
        var ok = $"loaded {count} {bindingNoun}{nameList} (stopped at first error)";
        if (result.Error is { } e)
        {
            diagnostics.Add(ErrorFormatter.Format(e));
        }

        return new CommandOutcome(ok, string.Join(System.Environment.NewLine, diagnostics), false);
    }
}
