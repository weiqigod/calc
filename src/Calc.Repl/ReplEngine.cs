using System.Text;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.IO;

namespace Calc.Repl;

/// <summary>
/// The interactive read-eval-print loop. Reads a line (or accumulates multiple
/// lines for incomplete input), evaluates against a persistent <see cref="Session"/>,
/// writes any result to <c>output</c> and any error to <c>error</c>, and continues
/// until end-of-input (EOF / Ctrl-D), which returns exit code 0. Errors never end
/// the loop. Multiline input is accumulated until <see cref="InputCompleteness.Classify"/>
/// returns <see cref="Completeness.Complete"/> (spec §8.3).
/// </summary>
public sealed class ReplEngine
{
    /// <summary>
    /// The continuation prompt shown while collecting an incomplete multiline input.
    /// Matches the spec §8.3 continuation marker.
    /// </summary>
    public const string ContinuationPrompt = "....> ";

    /// <summary>
    /// Renders the REPL prompt for the given session settings.
    /// Format: <c>calc({angle}, p={precision})> </c> (trailing space).
    /// Default settings produce <c>calc(rad, p=12)> </c>, byte-identical to the old
    /// fixed <c>Prompt</c> constant, so existing tests and CLI regressions are unaffected.
    /// </summary>
    /// <param name="settings">The current session settings.</param>
    /// <returns>The prompt string.</returns>
    public static string PromptFor(CalcSettings settings) =>
        $"calc({settings.AngleLabel}, p={settings.Precision})> ";

    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly TextWriter _error;
    private readonly IHistorySink _history;
    private readonly CalcSettings _initialSettings;
    private readonly bool _interactive;
    private readonly IFileSystem _fileSystem;
    private readonly bool _showExpr;

    /// <summary>Creates a REPL engine over the given streams and history sink with built-in default settings.</summary>
    public ReplEngine(TextReader input, TextWriter output, TextWriter error, IHistorySink history)
        : this(input, output, error, history, CalcSettings.Default) { }

    /// <summary>Creates a REPL engine seeded with config-derived initial settings (P5-009).</summary>
    public ReplEngine(TextReader input, TextWriter output, TextWriter error, IHistorySink history,
        CalcSettings initialSettings)
        : this(input, output, error, history, initialSettings, interactive: false, fileSystem: null) { }

    /// <summary>
    /// Creates a REPL engine with optional interactive (TTY) mode and filesystem for path
    /// completion. When <paramref name="interactive"/> is <see langword="true"/> and input
    /// is not redirected, an interactive line reader intercepts Tab for completion. When
    /// <see langword="false"/> (the default), the existing <see cref="ReadLineReader"/>
    /// path is used — byte-identical to the prior behavior.
    /// </summary>
    /// <param name="input">The text input stream (used in non-interactive mode).</param>
    /// <param name="output">The text output stream for results and prompts.</param>
    /// <param name="error">The text error stream for diagnostics.</param>
    /// <param name="history">The history sink (records verbatim user input).</param>
    /// <param name="initialSettings">Initial session settings (config-derived, P5-009).</param>
    /// <param name="interactive">
    /// When <see langword="true"/>, constructs an <see cref="InteractiveLineReader"/> that
    /// intercepts Tab for completion. Must only be <see langword="true"/> when
    /// <c>!Console.IsInputRedirected</c> (enforced by the caller).
    /// </param>
    /// <param name="fileSystem">
    /// Filesystem used for path completion in the interactive reader. Defaults to
    /// <see cref="FileSystem.Default"/> when <see langword="null"/>.
    /// </param>
    /// <param name="showExpr">Whether successful text results include source labels.</param>
    public ReplEngine(TextReader input, TextWriter output, TextWriter error, IHistorySink history,
        CalcSettings initialSettings, bool interactive = false, IFileSystem? fileSystem = null,
        bool showExpr = false)
    {
        _input = input;
        _output = output;
        _error = error;
        _history = history;
        _initialSettings = initialSettings;
        _interactive = interactive;
        _fileSystem = fileSystem ?? FileSystem.Default;
        _showExpr = showExpr;
    }

    /// <summary>Runs the loop until EOF. Returns process exit code 0.</summary>
    public int Run()
    {
        var session = new Session();
        session.ApplySettings(_initialSettings);   // seed config-derived defaults (P5-009)
        var plotExporter = new PlotExporter(_fileSystem);
        session.SetSvgWriter((path, svg) => plotExporter.SaveSvg(path, svg));

        RunInitScript(session);                     // P5-010: run $XDG_CONFIG_HOME/calc/init.calc

        // Build the line reader. Interactive mode uses InteractiveLineReader (Console.ReadKey
        // loop with Tab completion); non-interactive (default, piped, test) uses ReadLineReader
        // which is byte-identical to the prior `_output.Write(prompt); _input.ReadLine()` path.
        var completer = new Completer(session, _fileSystem);
        ILineReader lineReader = _interactive
            ? new InteractiveLineReader(_output, completer, _history.Load())
            : new ReadLineReader(_input, _output);

        // ScriptCommands owns an IFileWatcher (FileSystemWatcher + debounce timer);
        // dispose it when the REPL exits so the resources are released promptly.
        using var scripts = new ScriptCommands();
        scripts.SetOutput(_output, _error);

        while (true)
        {
            var (raw, forEval) = ReadUnit(session, lineReader);
            if (raw is null)
            {
                _output.WriteLine();   // tidy newline after the dangling prompt at EOF
                return 0;              // EOF / Ctrl-D → clean exit
            }

            if (raw.Length == 0)
            {
                continue;              // blank line at main prompt, or cancelled buffer
            }

            _history.Append(raw);     // history stores the verbatim user input

            // All session mutations (command dispatch and user evaluation) run under the
            // ScriptCommands session lock. This prevents a race with the watch re-run
            // callback, which fires on the debounce timer thread and also acquires the lock.
            CommandOutcome? commandOutcome = null;
            SessionResult? evalResult = null;

            // Meta-commands (lines starting with ':') are handled by the dispatcher,
            // never sent to the evaluator. :quit ends the loop with a clean exit 0.
            if (ReplCommands.IsCommand(raw))
            {
                scripts.RunWithLock(() =>
                {
                    commandOutcome = ReplCommands.Dispatch(raw, session, scripts, _fileSystem);
                });
                if (commandOutcome!.Output.Length > 0) _output.WriteLine(commandOutcome.Output);
                if (commandOutcome.Error.Length > 0) _error.WriteLine(commandOutcome.Error);
                if (commandOutcome.Exit) return 0;
                continue;
            }

            // forEval is non-null whenever raw is non-null and non-empty:
            // ReadUnit returns (null,null) for EOF and (Empty,Empty) for blank/cancelled,
            // and in all other cases both raw and forEval are non-empty string values.
            scripts.RunWithLock(() =>
            {
                evalResult = session.Evaluate(
                    forEval!,
                    session.Settings.Precision,
                    session.Settings.Notation,
                    showExpr: _showExpr);
            });
            if (evalResult!.Error is { } err)
            {
                // forEval is non-null on the eval path (see comment at lines 95-97).
                // The out-of-range fallback in CaretBlock protects the case where
                // NormaliseIfNeeded collapsed a multi-line continuation to a single line.
                _error.WriteLine(ErrorFormatter.Format(err, forEval!));
            }
            else if (evalResult.Output.Length > 0)
            {
                _output.WriteLine(evalResult.Output);
            }

            // Non-fatal warnings (e.g. shadowing a built-in) go to stderr and do
            // NOT change the exit code (spec §"Reserved Words"). This loop is placed
            // unconditionally after the if/else because SessionResult.SafeWarnings
            // returns an empty array on the error path — Evaluate catches CalcError
            // and sets Warnings to default — so no warnings leak through the error arm.
            foreach (var warning in evalResult.SafeWarnings)
            {
                _error.WriteLine(warning.ToString());
            }
        }
    }

    /// <summary>
    /// Reads lines until the accumulated buffer is a complete program (spec §8.3).
    /// Returns a tuple <c>(raw, forEval)</c>: <c>raw</c> is the verbatim user input
    /// (stored in history), <c>forEval</c> is the string sent to the evaluator (may
    /// have embedded newlines replaced with spaces for expression continuations).
    /// Both are <see langword="null"/> at EOF; both are <see cref="string.Empty"/> for
    /// a blank line at the main prompt or a cancelled continuation.
    /// </summary>
    /// <remarks>
    /// Blank-line semantics (Decision 3 in the plan):
    /// <list type="bullet">
    ///   <item>At the main prompt — ignored (both strings are empty).</item>
    ///   <item>At <c>....&gt;</c> during a <see cref="Completeness.ContinueBody"/>
    ///         (indented function body) — submits the accumulated buffer.</item>
    ///   <item>At <c>....&gt;</c> during any other continuation — cancels the buffer
    ///         (both strings are empty).</item>
    /// </list>
    /// For <see cref="Completeness.ContinueExpression"/> continuations (bracket depth,
    /// trailing operator, dangling <c>if</c>, or explicit backslash), <c>forEval</c>
    /// has embedded <c>'\n'</c> replaced with <c>' '</c> so the parser does not see
    /// statement-separator Newline tokens inside an expression.
    /// For <see cref="Completeness.ContinueBody"/> continuations the newlines are
    /// preserved in both strings — the indented-body parser requires them. This holds
    /// even when the buffer also saw an earlier or later <see cref="Completeness.ContinueExpression"/>
    /// verdict (e.g. the provisional one from a bare <c>let f x =</c> header line before
    /// the lexer has seen the indent that reclassifies it, or a following statement
    /// appended after the body dedents) — once any <see cref="Completeness.ContinueBody"/>
    /// verdict is observed, newline preservation dominates for the rest of the buffer
    /// (P1-031).
    /// </remarks>
    private (string? Raw, string? ForEval) ReadUnit(Session session, ILineReader lineReader)
    {
        var buffer = new StringBuilder();
        var first = true;
        var lastVerdict = Completeness.Complete;
        // Track whether any ContinueExpression path was taken so we can normalise
        // newlines in the for-eval string (but NOT in the raw history string).
        var hadExpressionContinuation = false;
        // P1-031: sticky once the buffer opens an indented function body. A body's
        // newlines are structural (the off-side lexer needs real Newline/Indent/
        // Dedent tokens, and a dedented trailing statement is a genuine statement
        // separator, not an expression continuation) — so once ContinueBody is
        // observed, it must dominate any earlier or later ContinueExpression verdict
        // (e.g. the provisional one from a bare `let f x =` header line, before the
        // lexer has seen the indent that reclassifies it).
        var sawBody = false;

        while (true)
        {
            // The prompt reflects the live session settings so mid-session changes to
            // :angle, :precision, or :base appear on the NEXT prompt after the command.
            // The line reader writes the prompt and reads one physical line.
            var line = lineReader.ReadLine(first ? PromptFor(session.Settings) : ContinuationPrompt);
            if (line is null)
            {
                // EOF: at the main prompt with nothing buffered → end the loop.
                // EOF mid-continuation → submit what we have (the evaluator reports any
                // parse error, but the session is never silently aborted).
                if (first) return (null, null);
                var rawEof = buffer.ToString();
                return (rawEof, NormaliseIfNeeded(rawEof, hadExpressionContinuation && !sawBody));
            }

            // Explicit backslash continuation (spec §8.3 item 5): strip a single
            // trailing '\' and force another read, bypassing the completeness check.
            var forced = line.EndsWith('\\');
            if (forced)
            {
                line = line[..^1];
                hadExpressionContinuation = true;
            }

            var blank = string.IsNullOrWhiteSpace(line);

            if (first)
            {
                if (blank && !forced) return (string.Empty, string.Empty); // blank at main prompt → ignore
                buffer.Append(line);
                first = false;
            }
            else
            {
                // Blank line while continuing:
                //   • ContinueBody  → submit the accumulated function body.
                //   • Everything else → cancel (discard buffer, return empty).
                if (blank && !forced)
                {
                    if (lastVerdict == Completeness.ContinueBody)
                    {
                        var rawBody = buffer.ToString(); // body keeps newlines — no normalisation
                        return (rawBody, rawBody);
                    }

                    return (string.Empty, string.Empty); // cancel
                }

                buffer.Append('\n').Append(line);
            }

            if (forced) continue; // '\' forces another line, skip the completeness check

            lastVerdict = InputCompleteness.Classify(buffer.ToString());
            if (lastVerdict == Completeness.ContinueExpression)
            {
                hadExpressionContinuation = true;
            }
            else if (lastVerdict == Completeness.ContinueBody)
            {
                sawBody = true;
            }

            if (lastVerdict == Completeness.Complete)
            {
                var raw = buffer.ToString();
                return (raw, NormaliseIfNeeded(raw, hadExpressionContinuation && !sawBody));
            }
        }
    }

    // When a multiline buffer was accumulated via ContinueExpression (bracket depth,
    // trailing operator, backslash, or dangling if) and never opened an indented
    // function body, replace embedded '\n' with ' ' so the evaluator does not see
    // statement-separator Newline tokens inside an expression. The raw string (for
    // history) keeps its newlines untouched. P1-031: a body's newlines are always
    // structural, so `normalise` is passed as `hadExpressionContinuation && !sawBody`
    // by the caller — sawBody dominates regardless of what happens before or after it.
    private static string NormaliseIfNeeded(string raw, bool normalise) =>
        normalise ? raw.Replace('\n', ' ') : raw;

    // P5-010: Run the optional REPL startup script ($XDG_CONFIG_HOME/calc/init.calc, spec §15)
    // so its let-bindings and function definitions are in scope on the first prompt. Best-effort:
    // a missing file is silent; a parse/runtime/file error prints one Warning[init] line to stderr
    // and the REPL still opens. ScriptLoader runs statement-by-statement and stops at the first
    // error, so bindings committed before an error persist. Never runs in batch (-e/-f/piped),
    // because only ReplEngine.Run() calls this and batch paths never build a ReplEngine.
    private void RunInitScript(Session session)
    {
        var path = ConfigLoader.ResolveInitScriptPath();
        if (!_fileSystem.Exists(_fileSystem.GetFullPath(path)))
        {
            return;   // behavior 3: no init.calc → start normally, no warning
        }

        try
        {
            var loader = new ScriptLoader(_fileSystem);
            var result = loader.Load(path, session);   // .calc → runs into the live session
            if (result.Error is { } scriptError)
            {
                // behavior 4: a parse/runtime error in init.calc → one non-fatal line, REPL still opens.
                _error.WriteLine(new CalcWarning("init", $"init.calc: {ErrorFormatter.Format(scriptError)}"));
            }
        }
        catch (CalcError fileError)
        {
            // File-level failure surfaced by ScriptLoader (unsupported ext, circular). Defensive.
            _error.WriteLine(new CalcWarning("init", $"init.calc: {ErrorFormatter.Format(fileError)}"));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // Unreadable/permission-denied init.calc must never crash the REPL.
            _error.WriteLine(new CalcWarning("init", $"init.calc: {ex.Message}"));
        }
    }
}
