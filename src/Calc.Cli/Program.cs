using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using Calc.Core;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Functions;
using Calc.Core.Presentation;
using Calc.IO;
using Calc.Lsp;

return ExecuteOnCliThread(args);

// The language contract permits 1,000 active calls. Host defaults vary (and some
// platforms exhaust their main-thread stack before calc's modeled guard at call 1,001),
// so the CLI runs once on an explicitly sized stack. This is one thread per process,
// not per expression; batch/REPL state and cancellation remain on that same thread.
static int ExecuteOnCliThread(string[] args)
{
    var exitCode = 3;
    Exception? captured = null;
    var thread = new Thread(() =>
    {
        try
        {
            exitCode = Execute(args);
        }
        catch (Exception error)
        {
            captured = error;
        }
    }, maxStackSize: 32 * 1024 * 1024);

    thread.Start();
    thread.Join();
    if (captured is not null)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
    }

    return exitCode;
}

// Dispatch the command-line arguments. Returns the process exit code:
// 0 ok, 2 parse error / bad usage, 3 runtime error, 4 IO error (spec §3 line 119).
static int Execute(string[] args)
{
    try
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }
        catch (IOException)
        {
            // Non-UTF8 / closed console handle fallback: ignore safely.
        }

        // Guard: no-args dispatch first (avoids args[0] IndexOutOfRange below).
        if (args.Length == 0)
        {
            // Bare `calc`: at an interactive terminal, open the REPL. When stdin is
            // redirected (a pipe, `<file`, or heredoc), treat the piped input as a
            // script — equivalent to `-f -` (spec section 3): the whole stream is one
            // program, evaluated in a single shared scope, not line-by-line.
            return Console.IsInputRedirected ? RunStdinScript() : RunRepl();
        }

        if (args[0] is "--help" or "-h")
        {
            return PrintHelp();
        }

        if (args.Length == 1 && args[0] == "--lsp")
        {
            return new LspServer(Console.OpenStandardInput(), Console.OpenStandardOutput()).Run();
        }

        // Parse structured options; all other flags (including --repl in any position)
        // are dispatched from the request.
        var (request, parseError, configWarnings) = ParseArgs(args);
        if (parseError is { } msg)
        {
            Console.Error.WriteLine(msg);
            return 2;
        }
        foreach (var w in configWarnings)
        {
            Console.Error.WriteLine(w);
        }

        if (request.Repl)
        {
            return RunReplWithSettings(request.Settings, request.ShowExpr);
        }

        // No -e and no -f: fall back to existing no-args / stdin behaviour.
        if (request.Expr is null && request.Files.Count == 0)
        {
            // Parsed flags must remain active for piped stdin, so route it through the
            // normal batch Session rather than the flag-free one-shot interpreter path.
            if (Console.IsInputRedirected)
            {
                return RunBatch(request);
            }

            // Config was already loaded by ParseArgs and warnings already printed above;
            // pass the derived settings so RunRepl does not load config a second time.
            return RunReplWithSettings(request.Settings, request.ShowExpr);
        }

        return RunBatch(request);
    }
    catch (OperationCanceledException)
    {
        // Belt-and-suspenders: most cancellations are converted to CalcError(Timeout) at
        // the Session/Interpreter seam before reaching here. This arm handles any that leak
        // through (e.g. a SIGINT that fires before the session catches it).
        // We don't have access to the sigintRequested flag here (it lives in RunBatch),
        // so we can only return 5 as a safe fallback. The SIGINT-130 discriminator is
        // exercised via RunBatch's dedicated OperationCanceledException handling.
        Console.Error.WriteLine("Error[timeout] evaluation timed out");
        return 5;
    }
    catch (Exception ex)
    {
        // Safety net: never dump a stack trace. Modelled failures are caught as
        // CalcError well before here; anything else maps to a clean runtime error.
        Console.Error.WriteLine($"Error[runtime] {ex.Message}");
        return 3;
    }
}

// ─── Argument parser ─────────────────────────────────────────────────────────

static (CliRequest Request, string? Error, IReadOnlyList<CalcWarning> ConfigWarnings) ParseArgs(string[] args)
{
    string? expr = null;
    var files = new List<string>();
    var format = OutputFormat.Text;
    int? precisionOpt = null;          // set only when --precision is passed
    NotationMode? notationOpt = null;  // set only when --notation is passed
    var showExpr = false;
    var cont = false;
    string? output = null;
    int? timeoutMs = null;
    AngleMode? angleOpt = null;        // set only when --angle is passed
    var integerBase = 10;
    var complex = true;
    var unitsEnabled = true;
    var useFloat64 = false;
    var strict = false;
    var logLevel = LogLevel.Info;
    string? langVersionOpt = null;   // --lang-version; null = not explicitly pinned (→ latest)
    var repl = false;
    var openInBrowser = false;

    for (var i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "-e":
                expr = args.Length > i + 1 ? args[++i] : string.Empty;
                break;

            case "-f":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for -f; try --help", Array.Empty<CalcWarning>());
                }

                files.Add(args[++i]);
                break;

            case "--format":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --format; try --help", Array.Empty<CalcWarning>());
                }

                var fmtArg = args[++i];
                if (fmtArg == "json")
                {
                    format = OutputFormat.Json;
                }
                else if (fmtArg == "text")
                {
                    format = OutputFormat.Text;
                }
                else if (fmtArg == "csv")
                {
                    format = OutputFormat.Csv;
                }
                else if (fmtArg == "html")
                {
                    format = OutputFormat.Html;
                }
                else if (fmtArg is "markdown" or "md")
                {
                    format = OutputFormat.Markdown;
                }
                else
                {
                    return (default, $"unknown --format value '{fmtArg}'; valid values: text, json, csv, html, markdown", Array.Empty<CalcWarning>());
                }

                break;

            case "--notation":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --notation; try --help", Array.Empty<CalcWarning>());
                }

                var notArg = args[++i];
                if (notArg == "auto")
                {
                    notationOpt = NotationMode.Auto;
                }
                else if (notArg == "scientific")
                {
                    notationOpt = NotationMode.Scientific;
                }
                else if (notArg == "engineering")
                {
                    notationOpt = NotationMode.Engineering;
                }
                else
                {
                    return (default,
                        $"unknown --notation value '{notArg}'; valid values: auto, scientific, engineering",
                        Array.Empty<CalcWarning>());
                }

                break;

            case "--precision":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --precision; try --help", Array.Empty<CalcWarning>());
                }

                if (!int.TryParse(args[++i], out var p) || p < 1)
                {
                    return (default, $"--precision must be a positive integer", Array.Empty<CalcWarning>());
                }

                precisionOpt = p;
                break;

            case "--show-expr":
                showExpr = true;
                break;

            case "--continue":
                cont = true;
                break;

            case "-o":
            case "--output":
                if (args.Length <= i + 1)
                {
                    return (default, $"missing argument for {args[i]}; try --help", Array.Empty<CalcWarning>());
                }

                output = args[++i];
                break;

            case "--open":
                openInBrowser = true;
                break;

            case "--timeout":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --timeout; try --help", Array.Empty<CalcWarning>());
                }

                if (!int.TryParse(args[++i], out var ms) || ms < 1)
                {
                    return (default, "--timeout must be a positive integer", Array.Empty<CalcWarning>());
                }

                timeoutMs = ms;
                break;

            case "--angle":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --angle; try --help", Array.Empty<CalcWarning>());
                }

                var angleArg = args[++i];
                if (angleArg == "rad")
                {
                    angleOpt = AngleMode.Radians;
                }
                else if (angleArg == "deg")
                {
                    angleOpt = AngleMode.Degrees;
                }
                else if (angleArg == "grad")
                {
                    angleOpt = AngleMode.Gradians;
                }
                else
                {
                    return (default, $"unknown --angle value '{angleArg}'; valid values: rad, deg, grad",
                        Array.Empty<CalcWarning>());
                }

                break;

            case "--base":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --base; try --help", Array.Empty<CalcWarning>());
                }

                var baseArg = args[++i];
                if (!int.TryParse(baseArg, out var radix) || radix is not (2 or 8 or 10 or 16))
                {
                    return (default, $"unknown --base value '{baseArg}'; valid values: 2, 8, 10, 16", Array.Empty<CalcWarning>());
                }

                integerBase = radix;
                break;

            case "--complex":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --complex; try --help", Array.Empty<CalcWarning>());
                }

                var complexArg = args[++i];
                if (complexArg == "on")
                {
                    complex = true;
                }
                else if (complexArg == "off")
                {
                    complex = false;
                }
                else
                {
                    return (default, $"unknown --complex value '{complexArg}'; valid values: on, off", Array.Empty<CalcWarning>());
                }

                break;

            case "--units":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --units; try --help", Array.Empty<CalcWarning>());
                }

                var unitsArg = args[++i];
                if (unitsArg == "on")
                {
                    unitsEnabled = true;
                }
                else if (unitsArg == "off")
                {
                    unitsEnabled = false;
                }
                else
                {
                    return (default, $"unknown --units value '{unitsArg}'; valid values: on, off", Array.Empty<CalcWarning>());
                }

                break;

            case "--strict":
                // P5-007: enable strict evaluation mode (no boolean arg needed).
                strict = true;
                break;

            case "--repl":
                repl = true;
                break;

            case "--float64":
                useFloat64 = true;
                break;

            case "--log-level":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --log-level; try --help", Array.Empty<CalcWarning>());
                }

                var levelArg = args[++i];
                if (levelArg == "debug")
                {
                    logLevel = LogLevel.Debug;
                }
                else if (levelArg == "info")
                {
                    logLevel = LogLevel.Info;
                }
                else if (levelArg == "warn")
                {
                    logLevel = LogLevel.Warn;
                }
                else if (levelArg == "error")
                {
                    logLevel = LogLevel.Error;
                }
                else
                {
                    return (default, $"unknown --log-level value '{levelArg}'; valid values: debug, info, warn, error", Array.Empty<CalcWarning>());
                }

                break;

            case "--lang-version":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --lang-version; try --help", Array.Empty<CalcWarning>());
                }

                var langArg = args[++i];
                if (!LanguageVersion.IsSupported(langArg))
                {
                    // Usage error (exit 2). Render through ErrorFormatter so the prefix is
                    // byte-identical to the pragma path: "Error[unsupported] <message>".
                    var langErr = new CalcError(
                        ErrorKind.Unsupported,
                        Calc.Core.Ast.SourceSpan.None,
                        LanguageVersion.UnsupportedMessage(langArg));
                    return (default, ErrorFormatter.Format(langErr), Array.Empty<CalcWarning>());
                }

                langVersionOpt = langArg;
                break;

            default:
                return (default, $"unknown option '{args[i]}'; try --help", Array.Empty<CalcWarning>());
        }
    }

    if (openInBrowser && format != OutputFormat.Html)
    {
        return (default, "--open requires --format html", Array.Empty<CalcWarning>());
    }

    var config = ConfigLoader.Load();   // best-effort; never throws
    var precision = precisionOpt ?? config.Precision ?? ValueFormatter.DefaultPrecision;
    var notation = notationOpt ?? config.Notation ?? NotationMode.Auto;
    var angle = angleOpt ?? config.AngleMode ?? AngleMode.Radians;
    var historySize = config.HistorySize ?? 1000;

    var settings = CalcSettings.Default with
    {
        Precision = precision,
        AngleMode = angle,
        IntegerBase = integerBase,
        Complex = complex,
        Strict = strict,
        UnitsEnabled = unitsEnabled,
        UseFloat64 = useFloat64,
        Notation = notation,
        HistorySize = historySize,
    };
    return (new CliRequest(expr, files, format, precision, notation, showExpr, cont, output, timeoutMs, settings, logLevel, langVersionOpt, repl, openInBrowser),
        null, config.Warnings);
}

// ─── Central exit-code contract ──────────────────────────────────────────────

// Central exit-code contract (spec §3): parse → 2, IO-family → 4, timeout → 5, else → 3.
static int ExitCodeFor(ErrorKind kind) => kind switch
{
    ErrorKind.Parse or ErrorKind.Unsupported => 2,
    ErrorKind.FileNotFound or ErrorKind.UnsupportedFormat
        or ErrorKind.CsvParse or ErrorKind.JsonParse or ErrorKind.CircularLoad or ErrorKind.Io => 4,
    ErrorKind.Timeout => 5,
    _ => 3,
};

// Map kebab-case diagnostic codes from Presentation CellDiagnostic back to the CLI exit-code contract.
static int ExitCodeForDiagnosticCode(string code) => code switch
{
    "parse" or "unsupported" => 2,
    "file-not-found" or "unsupported-format"
        or "csv-parse" or "json-parse" or "circular-load" or "io" => 4,
    "timeout" => 5,
    _ => 3,
};

// Pure, unit-testable discriminator: SIGINT wins (130); otherwise an expired --timeout (5).
// Exposed as internal so integration tests can cover the 130 path without a flaky real signal.
static int MapCancellation(bool sigintRequested) => sigintRequested ? 130 : 5;

// Reconcile a script's declared #!calc lang= pragma with the (possibly flag-pinned)
// request version (spec §12). Returns a fully-formatted "Error[unsupported] ..." stderr
// message (a usage error, exit 2) or null when there is nothing to report.
// Precedence: an explicit --lang-version flag wins; a pragma that disagrees is a conflict.
static string? ReconcilePragma(string source, string? flagVersion)
{
    var declared = Calc.Core.Lexing.LanguagePragma.Detect(source).DeclaredVersion;
    if (declared is null)
    {
        return null;                                   // no pragma → nothing to do
    }

    if (!LanguageVersion.IsSupported(declared))
    {
        var err = new CalcError(
            ErrorKind.Unsupported,
            Calc.Core.Ast.SourceSpan.None,
            LanguageVersion.UnsupportedMessage(declared));
        return ErrorFormatter.Format(err);
    }

    if (flagVersion is not null && declared != flagVersion)
    {
        var err = new CalcError(
            ErrorKind.Unsupported,
            Calc.Core.Ast.SourceSpan.None,
            $"language version conflict: --lang-version '{flagVersion}' but script declares lang={declared}");
        return ErrorFormatter.Format(err);
    }

    return null;
}

// ─── Batch execution (stateful session model) ─────────────────────────────────

// Drive one shared Session through each -f file in argument order, then apply -e
// (or piped stdin) last in the same scope (spec §3, §14). Default: fail-fast — the
// first error stops the batch. With --continue: collect errors and keep evaluating.
// Resolves the output TextWriter from req.Output (null = Console.Out) and maps
// file-open failures to exit code 4.
static int RunBatch(in CliRequest req)
{
    // Set up the cancellation token source: auto-fires after TimeoutMs (if set), or never.
    using var cts = req.TimeoutMs is int ms
        ? new CancellationTokenSource(ms)
        : new CancellationTokenSource();

    // SIGINT / Ctrl-C: set a flag so we can distinguish signal (130) from timeout (5).
    // Written by the CancelKeyPress handler (a different thread) and read on the main
    // thread; Volatile.Write/Read provide the required cross-thread visibility barrier
    // without the overhead of Interlocked (a one-way latch — never reset).
    var sigintRequested = false;
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;   // we own the exit code, not the runtime
        Volatile.Write(ref sigintRequested, true);
        cts.Cancel();
    };

    var targetPath = req.Output ?? (req.Open ? BuildPreviewTempPath(req.Files) : null);
    var autoCreatedTemp = req.Output is null && req.Open;

    if (targetPath is null)
    {
        var exit = RunBatchTo(req, Console.Out, cts.Token, ref sigintRequested);
        // If the evaluation was cancelled (exit 5 from a Timeout CalcError), and
        // the cancellation came from SIGINT rather than --timeout, remap to 130.
        var sigint = Volatile.Read(ref sigintRequested);
        return exit == 5 && sigint ? MapCancellation(sigint) : exit;
    }

    StreamWriter writer;
    try
    {
        writer = new StreamWriter(
            targetPath,
            append: false,
            encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
    catch (Exception ex) when (ex is DirectoryNotFoundException
        or UnauthorizedAccessException or IOException
        or NotSupportedException or System.Security.SecurityException)
    {
        Console.Error.WriteLine($"Error[io] cannot write to '{targetPath}': {ex.Message}");
        return 4;
    }

    int fileExit;
    using (writer)                               // flush + dispose before launching browser
    {
        fileExit = RunBatchTo(req, writer, cts.Token, ref sigintRequested);
    }

    if (req.Open)
    {
        var info = new FileInfo(targetPath);
        if (info.Exists && info.Length > 0)
        {
            var fullPath = Path.GetFullPath(targetPath);
            Console.Error.WriteLine($"Opened {fullPath}");
            TryOpenInBrowser(fullPath);
        }
        else if (autoCreatedTemp && info.Exists)
        {
            try
            {
                File.Delete(targetPath);
            }
            catch (IOException)
            {
                // Best-effort cleanup of empty preview temp file.
            }
        }
    }

    var fileSigint = Volatile.Read(ref sigintRequested);
    return fileExit == 5 && fileSigint ? MapCancellation(fileSigint) : fileExit;
}

static string BuildPreviewTempPath(IReadOnlyList<string> files)
{
    string? rawStem = null;
    foreach (var f in files)
    {
        if (DataImporter.Classify(f) == DataImporter.ImportKind.Calc)
        {
            rawStem = Path.GetFileNameWithoutExtension(f);
            break;
        }
    }

    rawStem ??= files.Count > 0 ? Path.GetFileNameWithoutExtension(files[0]) : null;
    var stem = SanitizeFileStem(rawStem) ?? $"notebook-{System.Environment.ProcessId}";
    return Path.Combine(Path.GetTempPath(), $"{stem}-calc-preview.html");
}

static string? SanitizeFileStem(string? stem)
{
    if (string.IsNullOrWhiteSpace(stem))
    {
        return null;
    }

    var sb = new StringBuilder(stem.Length);
    foreach (var ch in stem)
    {
        sb.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-');
    }

    var cleaned = sb.ToString().Trim('-');
    return cleaned.Length > 0 ? cleaned : null;
}

static void TryOpenInBrowser(string filePath)
{
    var noOpen = System.Environment.GetEnvironmentVariable("CALC_NO_OPEN");
    if (string.Equals(noOpen, "1", StringComparison.Ordinal)
        || string.Equals(noOpen, "true", StringComparison.OrdinalIgnoreCase))
    {
        return;
    }

    try
    {
        if (OperatingSystem.IsMacOS())
        {
            using var _ = Process.Start(new ProcessStartInfo("open")
            {
                UseShellExecute = false,
                ArgumentList = { filePath },
            });
        }
        else if (OperatingSystem.IsLinux())
        {
            using var _ = Process.Start(new ProcessStartInfo("xdg-open")
            {
                UseShellExecute = false,
                ArgumentList = { filePath },
            });
        }
        else
        {
            using var _ = Process.Start(new ProcessStartInfo(filePath)
            {
                UseShellExecute = true,
            });
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Warning[open] could not launch browser for '{filePath}': {ex.Message}");
    }
}

// Batch body: processes -f files and the trailing -e/stdin, writing results through `output`.
// Errors and warnings always go to Console.Error (not `output`).
static int RunBatchTo(in CliRequest req, TextWriter output,
    CancellationToken cancellation, ref bool sigintRequested)
{
    var loader = new ScriptLoader();       // real filesystem
    var plotExporter = new PlotExporter();
    var session = new Session();
    session.ApplySettings(req.Settings);   // seed --angle/--base/--complex into the session; --precision flows via req.Precision to RunSessionText (spec §3, §12)
    session.SetSvgWriter((svgPath, svgContent) => plotExporter.SaveSvg(svgPath, svgContent));
    var accumulated = new StringBuilder(); // JSON/CSV/HTML/Markdown mode: accumulates .calc file texts
    string? defaultTitle = null;           // fallback notebook title from first -f .calc filename
    var batchExit = 0;                     // --continue: remembers the first non-zero exit

    foreach (var path in req.Files)
    {
        var kind = DataImporter.Classify(path);

        if (kind == DataImporter.ImportKind.Unsupported)
        {
            // Route through ErrorFormatter so the message is byte-identical to the
            // ScriptLoader / REPL / in-script paths (spec §11, no colon for None-span).
            var unsupErr = new CalcError(
                ErrorKind.UnsupportedFormat,
                Calc.Core.Ast.SourceSpan.None,
                $"unsupported file type '{Path.GetExtension(path)}'; expected .calc, .csv, .tsv, or .json");
            Console.Error.WriteLine(ErrorFormatter.Format(unsupErr));
            return 4;
        }

        if (kind == DataImporter.ImportKind.Calc)
        {
            string text;
            try
            {
                loader.ValidateFileSize(path);
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (CalcError error)
            {
                Console.Error.WriteLine(ErrorFormatter.Format(error));
                return ExitCodeFor(error.Kind);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                var fnfErr = new CalcError(
                    ErrorKind.FileNotFound,
                    Calc.Core.Ast.SourceSpan.None,
                    $"file '{path}' not found");
                Console.Error.WriteLine(ErrorFormatter.Format(fnfErr));
                return 4;
            }
            catch (IOException ex)
            {
                var ioErr = new CalcError(
                    ErrorKind.FileNotFound,
                    Calc.Core.Ast.SourceSpan.None,
                    $"cannot read '{path}': {ex.Message}");
                Console.Error.WriteLine(ErrorFormatter.Format(ioErr));
                return 4;
            }

            // Spec §12: a #!calc lang= pragma in the file must agree with the build and
            // any --lang-version flag, else a usage error before evaluation.
            if (ReconcilePragma(text, req.LangVersion) is { } pragmaError)
            {
                Console.Error.WriteLine(pragmaError);
                return 2;
            }

            // Spec §11: in-script `load "data.csv"` resolves relative to the script's
            // directory. Wire the same resolver the REPL :load and ScriptLoader.Load use
            // so `calc -f analysis.calc` can contain `load "readings.csv"` without error.
            var scriptDir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
            loader.WireImportResolver(session, scriptDir, Path.GetFullPath(path));
            session.SetSvgWriter((svgPath, svgContent) => plotExporter.SaveSvg(svgPath, svgContent, scriptDir));
            defaultTitle ??= Path.GetFileName(path);

            // P5-011: emit file-size advisory before evaluating the script text.
            EmitWarnings(ScriptLoader.PerfWarningFor(Path.GetFullPath(path), text), req.LogLevel);

            if (req.Format == OutputFormat.Text)
            {
                // Text mode: evaluate + print each .calc file as it runs in the shared session.
                var exit = req.Continue
                    ? RunSessionTextContinue(session, text, req.Precision, req.Notation, output, req.ShowExpr, cancellation, req.LogLevel)
                    : RunSessionScriptText(session, text, output, req.ShowExpr, cancellation, req.LogLevel);
                if (!req.Continue && exit != 0) return exit;              // fail-fast (default)
                if (req.Continue && exit != 0 && batchExit == 0) batchExit = exit; // first error
            }
            else
            {
                // JSON/CSV mode: accumulate .calc text for the single structured pass at the end.
                // The resolver is already wired on the session and persists for the accumulated
                // structured evaluation at the end.
                if (accumulated.Length > 0) accumulated.Append('\n');
                accumulated.Append(text);
            }
        }
        else
        {
            // Data file (.csv/.tsv/.json): bindings/columns only, no stdout, via the IO pipeline.
            // ALWAYS fatal even under --continue (structural batch failure — decision §6).
            try
            {
                var result = loader.Load(path, session);
                if (result.Error is { } scriptErr)
                {
                    Console.Error.WriteLine(ErrorFormatter.Format(scriptErr));
                    return ExitCodeFor(scriptErr.Kind);
                }

                foreach (var w in result.SafeWarnings)
                {
                    Console.Error.WriteLine(w);
                }
                // P5-011: emit file-size advisory (gated by --log-level).
                EmitWarnings(result.SafePerformanceWarnings, req.LogLevel);
            }
            catch (CalcError e)   // FileNotFound, CsvParse, JsonParse, CircularLoad
            {
                // ErrorFormatter now renders None-span errors without the colon (spec §11),
                // so every IO kind routes through one path.
                Console.Error.WriteLine(ErrorFormatter.Format(e));
                return ExitCodeFor(e.Kind);
            }
        }
    }

    // Apply -e (or piped stdin) last, in the shared scope (spec §3).
    var trailing = TrailingSource(req);

    // Spec §12: only stdin scripts carry a pragma; a -e expression is not a script
    // (decision 6). Guard applies only when trailing came from stdin (req.Expr is null).
    if (req.Expr is null && trailing is not null
        && ReconcilePragma(trailing, req.LangVersion) is { } trailingPragmaError)
    {
        Console.Error.WriteLine(trailingPragmaError);
        return 2;
    }

    if (req.Format == OutputFormat.Json)
    {
        // JSON mode: one envelope over (accumulated .calc text + trailing -e/stdin).
        var jsonProgram = CombineForJson(accumulated, trailing);
        return req.Continue
            ? RunSessionJsonContinue(session, jsonProgram, req.Precision, req.ShowExpr, req.Notation, output, cancellation)
            : RunSessionJson(session, jsonProgram, req.ShowExpr, output, cancellation);
    }

    if (req.Format == OutputFormat.Csv)
    {
        var csvProgram = CombineForJson(accumulated, trailing);
        return req.Continue
            ? RunSessionCsvContinue(session, csvProgram, req.Precision, req.ShowExpr, req.Notation, output, cancellation, req.LogLevel)
            : RunSessionCsv(session, csvProgram, req.ShowExpr, output, cancellation, req.LogLevel);
    }

    if (req.Format is OutputFormat.Html or OutputFormat.Markdown)
    {
        var docProgram = CombineForJson(accumulated, trailing);
        if (defaultTitle is null && req.Files.Count > 0)
        {
            defaultTitle = Path.GetFileName(req.Files[0]);
        }

        return RunSessionDocument(session, docProgram, req.Format, req.Settings, defaultTitle, output, cancellation);
    }

    if (req.Files.Count > 0)
    {
        session.SetSvgWriter((svgPath, svgContent) => plotExporter.SaveSvg(svgPath, svgContent));
    }

    if (trailing is null) return req.Continue ? batchExit : 0; // bare -f data file(s)

    var trailingExit = req.Continue
        ? RunSessionTextContinue(session, trailing, req.Precision, req.Notation, output, req.ShowExpr, cancellation, req.LogLevel)
        : RunSessionText(session, trailing, req.Precision, req.Notation, output, req.ShowExpr, cancellation, req.LogLevel);
    return req.Continue ? (batchExit != 0 ? batchExit : trailingExit) : trailingExit;
}

/// <summary>
/// P5-011: Route a sequence of <see cref="CalcWarning"/> values to <see cref="Console.Error"/>
/// only when the configured log level includes warnings (Debug / Info / Warn).
/// LogLevel.Error suppresses all advisory output without affecting exit codes.
/// </summary>
static void EmitWarnings(IEnumerable<CalcWarning> warnings, LogLevel level)
{
    if (level > LogLevel.Warn) return; // Error suppresses
    foreach (var w in warnings)
        Console.Error.WriteLine(w.ToString());
}

// Evaluate a fragment against the shared session, print output, map outcome to
// exit code (Parse→2, IO-family→4, timeout→5, else→3). Warnings → stderr (non-fatal).
static int RunSessionText(Session session, string source, int precision, NotationMode notation,
    TextWriter output, bool showExpr = false, CancellationToken cancellation = default,
    LogLevel logLevel = LogLevel.Info)
{
    var r = session.Evaluate(source, precision, notation, cancellation, showExpr);
    if (r.Error is { } err)
    {
        Console.Error.WriteLine(ErrorFormatter.Format(err, source));
        return ExitCodeFor(err.Kind);
    }

    EmitWarnings(r.SafeWarnings, logLevel);

    if (r.Output.Length > 0)
    {
        output.WriteLine(r.Output);
    }

    return 0;
}

// Evaluate a .calc batch script statement by statement so setting directives can
// affect subsequent expressions. Stops at the first error, preserving prior bindings.
static int RunSessionScriptText(
    Session session,
    string source,
    TextWriter output,
    bool showExpr = false,
    CancellationToken cancellation = default,
    LogLevel logLevel = LogLevel.Info)
{
    var result = session.EvaluateScript(source, cancellation, showExpr);
    EmitWarnings(result.SafeWarnings, logLevel);
    foreach (var item in result.Outputs)
    {
        if (item.Length > 0)
        {
            output.WriteLine(item);
        }
    }

    if (!result.Errors.IsDefaultOrEmpty)
    {
        var error = result.Errors[0];
        Console.Error.WriteLine(ErrorFormatter.Format(error, source));
        return ExitCodeFor(error.Kind);
    }

    return 0;
}

// Evaluate the trailing program in JSON mode against the shared session and emit
// one spec §10 envelope. Exit code mirrors the captured error kind.
static int RunSessionJson(Session session, string source, bool showExpr,
    TextWriter output, CancellationToken cancellation = default)
{
    var jr = session.EvaluateJsonScript(source, showExpr, cancellation);
    output.WriteLine(JsonOutputFormatter.Format(jr));
    return jr.Error is { } e ? ExitCodeFor(e.Kind) : 0;
}

// Continue mode (text): evaluate every statement, print each success to stdout in
// source order, print each error to stderr; return ExitCodeFor(firstError), else 0.
static int RunSessionTextContinue(Session session, string source, int precision, NotationMode notation,
    TextWriter output, bool showExpr = false, CancellationToken cancellation = default,
    LogLevel logLevel = LogLevel.Info)
{
    var r = session.EvaluateContinue(source, precision, notation, cancellation, showExpr);
    EmitWarnings(r.SafeWarnings, logLevel);
    foreach (var o in r.Outputs)
    {
        if (o.Length > 0) output.WriteLine(o);
    }

    foreach (var e in r.Errors) Console.Error.WriteLine(ErrorFormatter.Format(e, source));
    return r.Errors.IsDefaultOrEmpty ? 0 : ExitCodeFor(r.Errors[0].Kind);
}

// Continue mode (JSON): one spec §10 envelope carrying all results AND the multi-error
// array; exit code from the first collected error, or 0.
static int RunSessionJsonContinue(Session session, string source, int precision, bool showExpr,
    NotationMode notation, TextWriter output, CancellationToken cancellation = default)
{
    var jr = session.EvaluateJsonContinue(source, precision, showExpr, notation, cancellation);
    output.WriteLine(JsonOutputFormatter.Format(jr));
    return jr.SafeErrors.IsDefaultOrEmpty ? 0 : ExitCodeFor(jr.SafeErrors[0].Kind);
}

static int RunSessionCsv(Session session, string source, bool showExpr,
    TextWriter output, CancellationToken cancellation = default, LogLevel logLevel = LogLevel.Info)
{
    var jr = session.EvaluateJsonScript(source, showExpr, cancellation);
    EmitWarnings(jr.SafeWarnings, logLevel);
    if (jr.Error is { } err)
    {
        Console.Error.WriteLine(ErrorFormatter.Format(err, source));
        return ExitCodeFor(err.Kind);
    }

    var csv = CsvOutputFormatter.Format(jr);
    if (csv.Length > 0)
    {
        output.WriteLine(csv);
    }

    return 0;
}

static int RunSessionCsvContinue(Session session, string source, int precision, bool showExpr,
    NotationMode notation, TextWriter output, CancellationToken cancellation = default,
    LogLevel logLevel = LogLevel.Info)
{
    var jr = session.EvaluateJsonContinue(source, precision, showExpr, notation, cancellation);
    EmitWarnings(jr.SafeWarnings, logLevel);
    var csv = CsvOutputFormatter.Format(jr);
    if (csv.Length > 0)
    {
        output.WriteLine(csv);
    }

    foreach (var err in jr.SafeErrors)
    {
        Console.Error.WriteLine(ErrorFormatter.Format(err, source));
    }

    return jr.SafeErrors.IsDefaultOrEmpty ? 0 : ExitCodeFor(jr.SafeErrors[0].Kind);
}

// Build an evaluated CalcDocument from the combined source and render it as a
// standalone interactive HTML5 notebook or GitHub-Flavored Markdown with LaTeX.
// Preserves inline error callouts in the rendered document while still returning
// the appropriate non-zero exit code when any cell failed.
static int RunSessionDocument(
    Session session,
    string source,
    OutputFormat format,
    CalcSettings settings,
    string? defaultTitle,
    TextWriter output,
    CancellationToken cancellation)
{
    var doc = DocumentBuilder.Build(
        source,
        existingSession: session,
        settings: settings,
        cancellation: cancellation);

    if (doc.Title is null && !string.IsNullOrWhiteSpace(defaultTitle))
    {
        doc = doc with { Title = defaultTitle };
    }

    var rendered = format == OutputFormat.Html
        ? HtmlDocumentRenderer.Render(doc)
        : MarkdownDocumentRenderer.Render(doc);

    output.Write(rendered);

    if (cancellation.IsCancellationRequested)
    {
        return 5;
    }

    foreach (var block in doc.Blocks)
    {
        if (block is CellBlock { Error: { } err })
        {
            return ExitCodeForDiagnosticCode(err.Code);
        }
    }

    return 0;
}

// The trailing program applied after all -f files: -e if present; else piped
// stdin treated as `-f -` when files are present and stdin is redirected; else null.
// With --continue or --timeout and no files, bare piped stdin is also consumed here.
static string? TrailingSource(in CliRequest req)
{
    if (req.Expr is not null) return req.Expr;
    if (Console.IsInputRedirected)
    {
        return Console.In.ReadToEnd();
    }

    return null;
}

// Combine accumulated .calc text with the trailing -e / stdin program for JSON mode.
// Returns empty when both are empty (→ empty-results envelope).
static string CombineForJson(StringBuilder accumulated, string? trailing)
{
    if (accumulated.Length == 0 && trailing is null) return string.Empty;
    if (accumulated.Length == 0) return trailing!;
    if (trailing is null) return accumulated.ToString();
    return accumulated.ToString() + '\n' + trailing;
}

// ─── Execution helpers ────────────────────────────────────────────────────────

static int PrintHelp()
{
    Console.Out.WriteLine(HelpText());
    return 0;
}

// Entry point for bare `calc` and `--repl` paths (no ParseArgs ran; load config here).
static int RunRepl()
{
    var config = ConfigLoader.Load();
    foreach (var w in config.Warnings)
    {
        Console.Error.WriteLine(w);
    }

    var settings = CalcSettings.Default with
    {
        Precision = config.Precision ?? ValueFormatter.DefaultPrecision,
        Notation = config.Notation ?? NotationMode.Auto,
        AngleMode = config.AngleMode ?? AngleMode.Radians,
        HistorySize = config.HistorySize ?? 1000,
    };

    return RunReplWithSettings(settings);
}

// Entry point for the ParseArgs fall-through path (config already loaded and warnings
// already printed by Execute; settings already derived with flag precedence applied).
static int RunReplWithSettings(CalcSettings settings, bool showExpr = false)
{
    var engine = new Calc.Repl.ReplEngine(
        Console.In, Console.Out, Console.Error,
        new Calc.Repl.HistoryFile(settings.HistorySize), settings,
        interactive: !Console.IsInputRedirected, fileSystem: Calc.IO.FileSystem.Default,
        showExpr: showExpr);
    return engine.Run();
}

// Read all of stdin and evaluate it as a single script (the `-f -` / piped-input
// semantics, spec section 3). Outcome maps via the shared RunSource.
static int RunStdinScript(string? langVersion = null) => RunSource(Console.In.ReadToEnd(), langVersion);

// Run a source program through the shared text pipeline and map the outcome to
// an exit code via the central ExitCodeFor contract: 0 success, 2 parse error,
// 4 IO-family error, 5 timeout, 3 any other runtime error.
// Output (one result per line) goes to stdout; a modelled error goes to stderr.
// Non-fatal warnings (e.g. built-in shadowing) also go to stderr without
// affecting the exit code (spec §"Reserved Words").
// Used only by the bare-stdin-no-files path (RunStdinScript).
static int RunSource(string source, string? langVersion = null)
{
    // Spec §12: a #!calc lang= pragma in the script must agree with the build and
    // any --lang-version flag, else a usage error before evaluation.
    if (ReconcilePragma(source, langVersion) is { } pragmaError)
    {
        Console.Error.WriteLine(pragmaError);
        return 2;
    }

    var result = Interpreter.TryRun(source);
    if (result.Error is { } error)
    {
        Console.Error.WriteLine(ErrorFormatter.Format(error, source));
        return ExitCodeFor(error.Kind);
    }

    foreach (var warning in result.SafeWarnings)
    {
        Console.Error.WriteLine(warning.ToString());
    }

    if (result.Output.Length > 0)
    {
        Console.Out.WriteLine(result.Output);
    }

    return 0;
}

static string HelpText()
{
    var functions = RenderFunctionsSection();
    var units = RenderUnitsSection();
    return $$"""
    calc - a command-line calculator

    Usage:
      calc -e <expression>    Evaluate <expression> and print the result
      calc -f FILE            Load a .calc/.csv/.tsv/.json file (repeatable; shared scope)
      calc -o, --output FILE  Write results to FILE instead of stdout
      calc --repl             Start the interactive REPL (reads expressions until EOF)
      calc --lsp              Start the Language Server Protocol (LSP) server over stdio
      calc                    Start the REPL at an interactive terminal
      echo "..." | calc       Evaluate piped stdin as a script (one shared scope)
      calc --help, -h         Show this help

    Options:
      -e <expression>         Expression to evaluate (may follow -f files)
      -f FILE                 Load a .calc script or .csv/.tsv/.json data file; repeat to
                              chain files in one shared scope (data files add named columns/
                              bindings; -e and piped stdin run last in that scope)
      -o, --output FILE       Write results to FILE instead of stdout (text, JSON, CSV,
                              HTML, or Markdown per --format); warnings and errors still go
                              to stderr
      --format text|json|csv|html|markdown
                              Output format: 'text' (default), 'json', 'csv', 'html'
                              (standalone interactive notebook with MathML & inline SVG),
                              or 'markdown' (alias 'md', GFM + LaTeX) (spec §10)
      --open                  Open rendered HTML notebook in the default browser (requires
                              --format html; writes to -o FILE or a temp file; set
                              CALC_NO_OPEN=1 to skip launching the browser)
      --notation MODE         Number notation: 'auto' (default), 'scientific', or
                              'engineering' (exponents in multiples of 3) (spec §10)
      --precision N           Significant digits for decimal output (default: 12)
      --float64              Use IEEE-754 binary64 real arithmetic (15-17 digits),
                              useful for large vectors and matrices; default is exact decimal.
      --angle MODE            Trig angle mode: 'rad' (default), 'deg', or 'grad'
      --base N                Integer display base: 2, 8, 10 (default), or 16
      --units on|off          Unit system (default: on). With 'off', unit syntax remains
                              valid but annotations and conversions are dimensionless.
      --complex on|off        Complex-number support (default: on). With 'off', operations
                              that would promote to complex (e.g. sqrt(-1)) raise Error[domain].
      --strict                Stricter domain/unit rules: no implicit complex promotion;
                              exp/log/trig require dimensionless input (trig also accepts an
                              angle unit); float underflow to zero emits Warning[underflow]
                              (result still printed, exit 0).
      --log-level LEVEL       Diagnostic verbosity: debug, info (default), warn, error.
                              Use '--log-level error' to suppress performance warnings.
                              Performance warnings (spec §17) are emitted to stderr (exit 0):
                                - vectors/lists over 10,000 elements
                                - data files over 10 MB
                                - function call chains over 500 levels deep
      --lang-version X.Y      Pin the language version for reproducibility (default: latest,
                              1.0; supported: 1.0). A script may instead declare a first-line
                              pragma '#!calc lang=X.Y'; an explicit --lang-version flag wins
                              and a conflicting pragma is an error (exit 2).
      --show-expr             Label text results as 'expr = value' and show value let
                              bindings; in JSON mode, also emit non-function let bindings
      --continue              Continue after an error in a batch (-f files or piped
                              stdin): evaluate every statement, print results to stdout
                              and errors to stderr; exit code reflects the first error.
      --timeout MS            Abort evaluation after MS milliseconds (default: no limit;
                              bounds non-interactive -e / -f / piped evaluation). On
                              expiry prints Error[timeout] and exits 5.
      --lsp                   Run the LSP 3.17 language server over stdin/stdout (for
                              VS Code and other LSP-capable editors)

    Examples:
      calc -e "2 + 3 * 4"            # prints 14
      calc -e "(2 + 3) * 4"          # prints 20
      calc -e "1 + 1; 2 + 2"         # prints 2 then 4 (one result per line)
      calc -e "let x = 5; x ^ 2"     # prints 25 (let bindings are silent)
      calc -e "if true then 1 else 2" # prints 1 (if/then/else is an expression)
      calc -e "pi"                    # prints 3.14159265359 (built-in constant)
      calc -e "sqrt 49"               # prints 7 (built-in math function)
      calc -e "abs -42"               # prints 42 (space-separated argument)
      calc -e "3 < 5"                 # prints true (comparison operator)
      calc -e "let f x y = x + y; f 2 3"  # prints 5 (user-defined function)
      calc -e "[1, 2, 3]" --format json   # prints JSON envelope with value:[1,2,3]
      calc -f sample/linear-algebra.calc  # runs a script file
      calc -f model.calc -e "result"      # chain a file with a follow-up expression
      calc -f params.json -e "g * t^2"    # load JSON bindings, evaluate expression
      calc -f analysis.calc --format html --open          # render HTML notebook & preview in browser
      calc -f analysis.calc --format markdown -o report.md # export GFM + LaTeX Markdown report

    Separate statements with ';' or a newline; '#' starts a comment.
    Use 'let name = expr' to bind a name; later bindings shadow earlier ones.
    Define functions with 'let name params = body'; call them 'f x y' or 'f(x)'.
    A function body may also span multiple indented lines (use consistent spaces):
        let f x =
            let y = x * 2     # local let binding — scoped to the body
            let g z = z + 1   # nested function definition — also scoped to the body
            g y
    Conditionals require both branches: 'if cond then expr else expr'.

    Comparisons: ==  !=  <  <=  >  >=  (yield true/false; feed an 'if' condition)
    Constants:  pi  tau  e  phi
    Special values: NaN (not-a-number; propagates through arithmetic; NaN != NaN)
    Functions (run :info NAME in the REPL for full signature + description):
    {{functions}}
    (Function application: f x  or  f(x) — binds tighter than operators)

    Units: attach a unit to a number with a space — `<number> <unit>` (e.g. 5 m,
    9.8 m/s^2, 30 km/h). Compound units use * / and ^. Unknown units error (exit 3).
    Built-in units by category (run :units in the REPL to list these, plus any you define):
    {{units}}
    Unit arithmetic: operators combine dimensions (10 m * 5 s → 50 m*s,
    10 m / 5 s → 2.0 m/s, (5 m)^2 → 25 m^2, 10 m / 2 m → 5.0 dimensionless).
    Adding mismatched dimensions (e.g. 3 m + 2 s) is an error (exit 3).
    Unit conversion: use => to convert between compatible units (e.g. 10 ft => m
    prints 3.048 m). Converting incompatible dimensions (e.g. 10 m => kg) is an
    error (exit 3). Example: `calc -e "10 ft => m"` prints 3.048 m.

    Temperature: Celsius and Fahrenheit are offset scales, so '=>' cannot convert
    them (20 degC => degF is an error, exit 3). Use toK, toCelsius, or toFahrenheit
    instead (e.g. `calc -e "toK(20 degC)"` prints 293.15 K).
    Supported: K  degC  degF  deltaC  deltaF

    Custom units: define your own with `unit NAME = [coefficient] <unit-expr>` at the
    top level (e.g. `unit min2 = 60 s`, `unit myforce = kg*m/s^2`). User units then work
    in arithmetic and '=>' conversions. Definitions are top-level only (not inside a
    function body) and cannot redefine a built-in unit or an existing user unit.

    Attach a unit to a dimensionless value with `withUnit <unit> <value>` (e.g.
    `withUnit K 20.1` prints 20.1 K, `withUnit kg*m/s^2 5` prints 5 N). withUnit
    asserts the value is already in that unit — it does NOT convert the magnitude.
    Attaching a unit to a value that already has one is an error (exit 3).

    Piped input: when stdin is not a terminal (a pipe, '<file', or heredoc), the
    whole stream is evaluated as one script in a shared scope — e.g.
    'echo "sqrt(144)" | calc' prints 12 and 'printf "let x=5\nx^2\n" | calc' prints 25.
    Use '--repl' to force the interactive REPL even when stdin is piped.
    A first-line '#!calc lang=X.Y' pragma pins the language version (currently only
    1.0 is valid). A generic '#!/...' shebang is treated as a comment and ignored.

    Exit codes: 0 success, 2 parse/usage error, 3 runtime error,
                4 IO error (file not found, unsupported format, csv/json parse),
                5 timeout (--timeout exceeded), 130 interrupted (SIGINT / Ctrl-C).

    Configuration: on startup calc reads $XDG_CONFIG_HOME/calc/config.toml (falling
    back to ~/.config/calc/config.toml). Recognised keys:
      [display]  precision (integer >= 1), notation (auto|scientific|engineering),
                 angle (rad|deg|grad)
      [behavior] history_size (integer in [1, 1000000])
    CLI flags override config; config overrides built-in defaults. A malformed or
    unknown key prints a Warning[config] to stderr and is ignored (config is
    never fatal).

    Startup script: at REPL start calc runs $XDG_CONFIG_HOME/calc/init.calc (falling
    back to ~/.config/calc/init.calc) if present, so its let-bindings and function
    definitions are available on the first prompt. A parse or runtime error in the
    script prints one Warning[init] line to stderr and the REPL still opens. The
    startup script runs only in the REPL — never for -e, -f, or piped batch input.

    REPL: run `calc --repl` (or just `calc` in a terminal) to evaluate expressions
    interactively. `let` bindings and `ans` persist across lines; errors are printed
    and the session continues. Press Ctrl-D (EOF) to exit. Input history is saved to
    $XDG_STATE_HOME/calc/history.

    REPL commands (type at the prompt): :help (list commands), :vars (list bindings),
    :type EXPR (show an expression's type), :info NAME (show a built-in's signature/arity/description),
    :clear (remove all bindings and ans), :undo (revert the last binding or :clear),
    :quit (exit), :load FILE (run a .calc script into the session),
    :reload (re-run the last loaded file), :watch FILE (re-run on save),
    :unwatch (stop watching), :reset (clear bindings and re-run the file).
    An unknown :command prints an error and the session continues.

    Multiline input: when a line is incomplete — an unclosed '(', a 'let name … ='
    header, an 'if … then …' without 'else', or a trailing operator — the prompt
    changes to '....>' and reading continues. A trailing '\' forces the next line
    even when the line is otherwise complete. Inside an indented function body, a
    blank line submits the block; at any other '....>' prompt a blank line cancels
    the input and returns to the main prompt. A multiline entry is one history item.

    Vectors: [1, 2, 3] is a vector; index with [i] (0-based): [1, 2, 3][0] is 1.
    The empty vector is []. An out-of-range or non-integer index is an error (exit 3).
    Vectors support elementwise + - (same length) and scalar broadcasting for + - * /
    ([1, 2, 3] * 2 gives [2, 4, 6]). Length mismatches are a dimension-mismatch error.

    Ranges: [1..5] is [1, 2, 3, 4, 5] (inclusive). Step ranges: [0..2..10] gives
    [0, 2, 4, 6, 8, 10]. Bare form: 1..5 is also valid. [5..1] gives [] (empty when
    start > end with positive step). Descending: [10..-2..0] gives [10, 8, 6, 4, 2, 0].
    Zero step is a domain error; over 1,000,000 elements is an overflow error (exit 3).

    Matrices: [1, 2; 3, 4] is a 2×2 matrix (';' separates rows); index with [i, j];
    transpose, shape, length.
    Linear algebra: det M, inv M (square matrices), norm v (Euclidean), dot v w,
    cross v w (3-vectors), solve A b (solves A x = b). A singular matrix is an error.

    Statistics: sum v, mean v (float-promoted), count v (non-NaN count) over a vector;
      min and max take a vector (min [3,1,4] is 1) or two scalars (min 3 7 is 3).
      sum [] is 0; mean [] is an empty-collection error; sum/mean propagate NaN.
      median v, variance v (sample, n-1), stdev v (= sqrt variance); variance/stdev
      need >= 2 elements (single element is an error); all three propagate NaN.
      nansum/nanmean/nanmedian/nanstdev skip NaN elements then apply the base stat
      (nansum [1, NaN, 3] is 4); nanmean/nanmedian/nanstdev on an all-NaN vector are
      empty-collection errors. any v / all v aggregate a boolean vector (any [] is
      false, all [] is true; a non-boolean element is a type error).

    Construction: zeros n and ones n build length-n vectors ([0,...] / [1,...]);
      identity n is the n*n identity matrix; linspace a b n gives n evenly-spaced
      points from a to b (linspace 0 1 5 is [0, 0.25, 0.5, 0.75, 1]). n must be a
      non-negative integer; a vector over 1,000,000 elements or a matrix over
      1000x1000 is an error (exit 3).

    Collection ops: length v, first v / last v, reverse v, take n v, drop n v,
      sort v, unique v, zip a b, flatten c, contains v x
      (first/last on [] errors; take/drop clamp: take 10 [1,2,3] is [1, 2, 3],
       drop 10 [1,2,3] is []; a negative or non-integer count is an error (exit 3);
       sort/unique on [] is []; zip needs equal lengths (else dimension-mismatch, exit 3);
       flatten concatenates a vector-of-vectors or a matrix; contains tests membership)

    Higher-order: map, filter, reduce, zipWith, and sortBy apply a function to a collection.
    The function may be a lambda (map (x -> x * 2) [1, 2, 3]), an underscore form (map (_ * 2) v),
    or a named function (let double x = x * 2; map double v). filter keeps elements whose
    predicate is true (filter (_ > 0) [-1, 0, 1] is [1]); no matches gives [].
    map on a matrix applies the function element-wise (map (_ * 2) [1, 2; 3, 4] is [2, 4; 6, 8]).
    reduce folds a 2-argument function over a vector with an initial accumulator
      (reduce (x y -> x + y) 0 [1, 2, 3, 4] is 10; reduce f init [] is init).
    zipWith combines two equal-length vectors element-by-element
      (zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6] is [5, 7, 9]); unequal lengths are an error.
    sortBy orders a vector ascending by a computed key
      (sortBy (_ * -1) [3, 1, 4] is [4, 3, 1]).

    Safety limits: callable depth is capped at 1,000; delimiter nesting is capped at 512.
    Exceeding either limit returns a modeled error instead of overflowing the host stack.
    """;
}

// One line per category: "      <category>: sig1, sig2, ..." (6-space indent,
// mirrors the :units rendering style). Return hint included for --help context.
static string RenderFunctionsSection()
{
    var sb = new StringBuilder();
    var first = true;
    foreach (var (category, signatures) in BuiltinFunctions.Catalog)
    {
        if (!first) sb.Append('\n');
        first = false;
        sb.Append("      ").Append(category).Append(": ").Append(string.Join(", ", signatures));
    }
    return sb.ToString();
}

// One line per unit category: "      <category>: u1, u2, ..." (6-space indent,
// mirrors RenderFunctionsSection). Sourced from the live catalog so the help can
// never drift from the units that actually resolve (the bug that listed only
// "m km s h ft kg" while ~70 units shipped).
static string RenderUnitsSection()
{
    var sb = new StringBuilder();
    var first = true;
    foreach (var (category, members) in new Session().UnitCategories)
    {
        if (!first) sb.Append('\n');
        first = false;
        sb.Append("      ").Append(category).Append(": ").Append(string.Join(", ", members));
    }
    return sb.ToString();
}

// ─── Option types (must follow all top-level code in a top-level-statements file) ──

/// <summary>The requested output format for evaluation results.</summary>
enum OutputFormat { Text, Json, Csv, Html, Markdown }

/// <summary>Diagnostic verbosity (spec §3, default <see cref="Info"/>).
/// Parsed and validated in P5-006; no log output is emitted on the happy path.
/// Routing diagnostics to stderr at/above this level is delivered in P5-011.</summary>
enum LogLevel { Debug, Info, Warn, Error }

/// <summary>Structured parsed options for a single CLI invocation.</summary>
readonly record struct CliRequest(
    string? Expr,
    List<string> Files,
    OutputFormat Format,
    int Precision,
    NotationMode Notation,
    bool ShowExpr,
    bool Continue,
    string? Output,          // -o target; null = stdout
    int? TimeoutMs,          // --timeout N; null = no limit (spec §3 default)
    CalcSettings Settings,   // angle/base/complex/precision seeded into the batch Session
    LogLevel LogLevel,       // --log-level; parsed + validated (routing is P5-011)
    string? LangVersion,     // --lang-version; null = not explicitly pinned (→ latest)
    bool Repl = false,       // --repl; force interactive REPL even on piped stdin
    bool Open = false);      // --open; open rendered HTML notebook in default browser
