# Implementation Plan: P1-022

## Overview
Build the interactive read-eval-print loop in `Calc.Repl`: print the
`calc(rad, p=12)>` prompt, evaluate each line against a **shared, persistent
session** (so `let` bindings and `ans` carry across lines), print bare-expression
results, catch and print errors without exiting, persist input history to
`$XDG_STATE_HOME/calc/history`, and exit cleanly (code 0) at EOF. `Calc.Cli`
launches the REPL via a new `--repl` flag (forces the REPL, used to drive scripted
piped sessions in tests) and when invoked with no arguments at an interactive TTY.

## Task Details
- **ID:** P1-022
- **Title:** Interactive REPL loop: prompt, evaluate, history, `--repl` flag
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-005 | `ans` holds the last bare-expression result | done |

(P1-001..P1-006, P1-009 are all `done`; the evaluation pipeline, `ans`/`let`
semantics, and error formatting this slice reuses are all in place.)

---

## Architectural Decisions (resolved up front)

1. **Persistent session lives in `Calc.Core` (zero I/O).** `Interpreter.Run`/
   `TryRun` are *stateless* — each call builds a fresh `Evaluator` + `Environment`,
   so `ans` and `let` bindings do **not** survive across calls. The REPL needs them
   to persist line-to-line. The `let`/`ans` threading currently lives in the
   **private** `Evaluator.EvaluateProgram`, which discards the environment when it
   returns. **Decision:** add an environment-threading overload to `Evaluator` and a
   new `Session` type in `Calc.Core.Evaluation` that owns a mutable `Environment`
   field and exposes `Evaluate(string source) → SessionResult`. `Calc.Core` keeps
   its zero-I/O boundary — `Session` does string-in / value-out only.

2. **The loop and all I/O live in `Calc.Repl`.** `Console`, the history file, and
   the prompt rendering are in `Calc.Repl` (which already references
   `Calc.IO → Calc.Core`). `Calc.Core` never touches the console or filesystem.

3. **No line-editor NuGet dependency this slice.** The engineering design (§8.1)
   *suggests* `Spectre.Console`/`ReadLine` for arrow-key editing "if/when needed",
   but every **observable and testable** behavior in this task — prompt, evaluate,
   persistent `ans`, errors-continue, EOF→exit 0, history-file-written — is
   achievable with `Console.In.ReadLine()` + a small history file, and all of it is
   driveable via **piped stdin** (the only thing an integration test can exercise).
   Interactive arrow-key navigation cannot be piped-tested and is not in the
   `observable` field. Per the *Always Runnable* rule ("features not yet built are
   invisible"), this slice ships **history persistence** (required by a behavior and
   testable) and relies on the terminal's own line discipline for in-line editing;
   it does **not** advertise arrow-key recall it cannot test. A NuGet line editor is
   deferred to a later REPL slice (P1-023+) where multiline continuation lands.
   This keeps the sanctioned-dependency set unchanged and the slice self-contained.

4. **`--repl` vs no-args dispatch.** `--repl` *always* runs the REPL (forced; this
   is the scripted-pipe entry point the tests use). Bare `calc` (no args) runs the
   REPL **only when stdin is an interactive TTY** (`!Console.IsInputRedirected`);
   when stdin is redirected/closed it keeps the existing behaviour of printing help
   (preserving the `Cli_NoArgs_PrintsHelpExit0` integration test, which does not
   redirect stdin and must not hang). Full stdin-as-script semantics and the
   complete exit-code map land in P1-027 (per the task's own note).

5. **Prompt is fixed `calc(rad, p=12)>` this slice.** Angle mode and precision are
   not yet configurable (no `:angle`/`:precision` until P1-023+), so the prompt
   renders the literal defaults from the spec (§9 "Prompt"): `rad` and `p=12`
   (`ValueFormatter.DefaultPrecision`). The prompt is written to **stdout** so a
   piped transcript shows it (matching the `observable`'s "prompt-prefixed
   transcript"); results follow on the same logical flow. EOF prints a trailing
   newline and exits 0.

---

## Implementation Steps

Ordered by blast radius: the `Calc.Core` session seam first (smallest, pure,
fully unit-testable), then the `Calc.Repl` engine (I/O, testable with string
readers/writers), then the `Calc.Cli` wiring + help text (thin), then the real-
binary integration + smoke tests last.

### Step 1: Persistent evaluation session in `Calc.Core`

**Rationale:** Smallest, purest change with zero I/O. Everything else depends on a
session that carries `ans`/`let` across lines, so it comes first and is unit-tested
in isolation. No existing public API changes — only additions.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | add an env-threading overload of `EvaluateProgram` |
| `src/Calc.Core/Evaluation/Session.cs` | create | stateful per-line evaluation seam holding a mutable `Environment` |
| `tests/Calc.Core.Tests/SessionTests.cs` | create | unit tests for cross-line `ans`/`let` persistence, errors, empty input |

#### Current Code (`Evaluator.EvaluateProgram`)
```csharp
public ImmutableArray<CalcValue> EvaluateProgram(Ast.Program program)
{
    var results = ImmutableArray.CreateBuilder<CalcValue>(program.Statements.Length);
    var env = Environment.Empty;
    foreach (var statement in program.Statements)
    {
        var value = EvaluateStatement(statement, ref env);
        if (value is not null)
        {
            results.Add(value);
        }
    }

    return results.ToImmutable();
}
```

#### New Code (add an overload; keep the existing zero-arg-env one delegating to it)
```csharp
/// <summary>
/// Evaluates every statement in <paramref name="program"/> starting from
/// <paramref name="env"/>, returning one value per non-binding statement and the
/// final environment (so a caller can carry <c>let</c> bindings and <c>ans</c>
/// into the next program — the REPL session seam).
/// </summary>
public (ImmutableArray<CalcValue> Values, Environment Environment) EvaluateProgram(
    Ast.Program program, Environment env)
{
    var results = ImmutableArray.CreateBuilder<CalcValue>(program.Statements.Length);
    foreach (var statement in program.Statements)
    {
        var value = EvaluateStatement(statement, ref env);
        if (value is not null)
        {
            results.Add(value);
        }
    }

    return (results.ToImmutable(), env);
}

/// <summary>
/// Evaluates a whole program from an empty environment, discarding the final
/// environment. Used by the one-shot <see cref="Interpreter"/> path.
/// </summary>
public ImmutableArray<CalcValue> EvaluateProgram(Ast.Program program) =>
    EvaluateProgram(program, Environment.Empty).Values;
```

#### New File: `src/Calc.Core/Evaluation/Session.cs`
```csharp
using Calc.Core.Errors;
using Calc.Core.Lexing;
using Calc.Core.Parsing;

namespace Calc.Core.Evaluation;

/// <summary>
/// A stateful evaluation session: evaluates source lines against a persistent
/// environment so <c>let</c> bindings and <c>ans</c> survive across calls. This is
/// the REPL's evaluation seam. It has zero I/O dependencies (Calc.Core boundary);
/// reading input and printing output belong to Calc.Repl.
/// </summary>
public sealed class Session
{
    private readonly Evaluator _evaluator = new();
    private Environment _environment = Environment.Empty;

    /// <summary>
    /// Evaluates one source fragment against this session's environment, advancing
    /// it (bindings/<c>ans</c>) on success. On a modelled failure the environment is
    /// left unchanged and the error is returned rather than thrown.
    /// </summary>
    /// <param name="source">The line (or multi-statement fragment) to evaluate.</param>
    /// <returns>The formatted output (one result per line, empty for binding-only
    /// or blank input) and, on failure, the captured <see cref="CalcError"/>.</returns>
    public SessionResult Evaluate(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return new SessionResult(string.Empty, null);
        }

        try
        {
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens).ParseProgram();
            var (values, next) = _evaluator.EvaluateProgram(program, _environment);
            _environment = next; // commit only on success
            return new SessionResult(
                string.Join('\n', values.Select(v => ValueFormatter.Format(v))),
                null);
        }
        catch (CalcError error)
        {
            return new SessionResult(string.Empty, error);
        }
    }
}

/// <summary>The outcome of <see cref="Session.Evaluate"/>.</summary>
/// <param name="Output">Formatted result, or empty for binding-only/blank input.</param>
/// <param name="Error">The captured failure, or <see langword="null"/> on success.</param>
public readonly record struct SessionResult(string Output, CalcError? Error);
```

#### Tests to Write FIRST (RED phase) — `tests/Calc.Core.Tests/SessionTests.cs`
```csharp
public class SessionTests
{
    [Fact]
    public void Evaluate_AnsPersistsAcrossLines_ReturnsUpdatedResult()
    {
        var session = new Session();
        Assert.Equal("5", session.Evaluate("2 + 3").Output);
        Assert.Equal("50", session.Evaluate("ans * 10").Output);
    }

    [Fact]
    public void Evaluate_LetBindingPersistsAcrossLines_ResolvesLater()
    {
        var session = new Session();
        var bind = session.Evaluate("let x = 5");
        Assert.Equal(string.Empty, bind.Output);   // bindings are silent
        Assert.Null(bind.Error);
        Assert.Equal("25", session.Evaluate("x ^ 2").Output);
    }

    [Fact]
    public void Evaluate_BindingOnlyLine_ProducesNoOutput()
    {
        var session = new Session();
        var result = session.Evaluate("let y = 7");
        Assert.Equal(string.Empty, result.Output);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("# just a comment")]
    public void Evaluate_BlankOrCommentLine_ProducesNoOutputNoError(string line)
    {
        Assert.Equal(new SessionResult(string.Empty, null), new Session().Evaluate(line));
    }

    [Fact]
    public void Evaluate_DivisionByZero_ReturnsErrorAndLeavesSessionUsable()
    {
        var session = new Session();
        var failed = session.Evaluate("1 / 0");
        Assert.NotNull(failed.Error);
        Assert.Equal(ErrorKind.DivisionByZero, failed.Error!.Value.Kind);
        // session still works after an error
        Assert.Equal("3", session.Evaluate("1 + 2").Output);
    }

    [Fact]
    public void Evaluate_ErrorDoesNotCorruptAns_PriorAnsStillResolves()
    {
        var session = new Session();
        session.Evaluate("10");                 // ans = 10
        session.Evaluate("1 / 0");              // error: env must not advance
        Assert.Equal("10", session.Evaluate("ans").Output);
    }

    [Fact]
    public void Evaluate_UndefinedAnsBeforeAnyExpression_ReturnsUndefinedError()
    {
        var result = new Session().Evaluate("ans");
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Undefined, result.Error!.Value.Kind);
    }
}
```
(`CalcError` is a struct — confirm `.Value` access via `Error!.Value`; if `CalcError`
is a class the `?`/`.Value` usage adjusts accordingly. Verified during RED.)

#### Impact on Existing Tests
- `EvaluatorTests` — **no break**: the new `EvaluateProgram(program, env)` is an
  overload; the existing zero-env `EvaluateProgram(program)` keeps its signature and
  now delegates to the overload. All current evaluator tests pass unchanged.
- `Interpreter.Run` — **no break**: still calls the one-arg `EvaluateProgram`.
- No existing test references `Session` (new type).

### Step 2: REPL engine in `Calc.Repl`

**Rationale:** Depends on Step 1's `Session`. Contains the loop and all console/
history I/O. Testable with injected `TextReader`/`TextWriter` (no real process), so
it is unit-tested here before the heavier real-binary integration test.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplEngine.cs` | create | the read→eval→print loop over injected reader/writer + a `Session` |
| `src/Calc.Repl/HistoryFile.cs` | create | resolve `$XDG_STATE_HOME/calc/history`, append inputs, create dirs |
| `tests/Calc.Repl.Tests/Calc.Repl.Tests.csproj` | create | new test project for the engine |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | create | loop behaviour via StringReader/StringWriter |
| `tests/Calc.Repl.Tests/HistoryFileTests.cs` | create | history path resolution + append, using a temp `XDG_STATE_HOME` |
| `Calc.sln` | modify | add `Calc.Repl.Tests` to the solution |

#### New File: `src/Calc.Repl/ReplEngine.cs`
```csharp
using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Repl;

/// <summary>
/// The interactive read-eval-print loop. Reads a line, evaluates it against a
/// persistent <see cref="Session"/>, writes any result to <c>output</c> and any
/// error to <c>error</c>, and continues until end-of-input (EOF / Ctrl-D), which
/// returns exit code 0. Errors never end the loop.
/// </summary>
public sealed class ReplEngine
{
    /// <summary>The fixed prompt for this slice (rad angle mode, precision 12).</summary>
    public const string Prompt = "calc(rad, p=12)> ";

    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly TextWriter _error;
    private readonly IHistorySink _history;

    /// <summary>Creates a REPL engine over the given streams and history sink.</summary>
    public ReplEngine(TextReader input, TextWriter output, TextWriter error, IHistorySink history)
    {
        _input = input;
        _output = output;
        _error = error;
        _history = history;
    }

    /// <summary>Runs the loop until EOF. Returns process exit code 0.</summary>
    public int Run()
    {
        var session = new Session();
        while (true)
        {
            _output.Write(Prompt);
            _output.Flush();

            var line = _input.ReadLine();
            if (line is null)
            {
                _output.WriteLine();   // tidy newline after the dangling prompt at EOF
                return 0;              // EOF / Ctrl-D → clean exit
            }

            if (!string.IsNullOrWhiteSpace(line))
            {
                _history.Append(line); // persist non-blank inputs only
            }

            var result = session.Evaluate(line);
            if (result.Error is { } err)
            {
                _error.WriteLine(ErrorFormatter.Format(err));
            }
            else if (result.Output.Length > 0)
            {
                _output.WriteLine(result.Output);
            }
        }
    }
}

/// <summary>Append-only sink for REPL input history (file-backed in production).</summary>
public interface IHistorySink
{
    /// <summary>Records one input line in history.</summary>
    void Append(string line);
}
```

#### New File: `src/Calc.Repl/HistoryFile.cs`
```csharp
namespace Calc.Repl;

/// <summary>
/// File-backed REPL history at <c>$XDG_STATE_HOME/calc/history</c> (falling back to
/// <c>~/.local/state/calc/history</c> when <c>XDG_STATE_HOME</c> is unset, per the
/// XDG Base Directory spec and calc spec §15). Each input is one appended line.
/// Failures to write history are swallowed — history is a convenience, never a
/// reason to break the REPL.
/// </summary>
public sealed class HistoryFile : IHistorySink
{
    private readonly string _path;

    /// <summary>Resolves the history file path from the environment.</summary>
    public HistoryFile() : this(ResolvePath()) { }

    /// <summary>Creates a history file at an explicit path (for tests).</summary>
    public HistoryFile(string path) => _path = path;

    /// <summary>The resolved history file path.</summary>
    public string Path => _path;

    /// <summary>Resolves <c>$XDG_STATE_HOME/calc/history</c> with the XDG fallback.</summary>
    public static string ResolvePath()
    {
        var stateHome = System.Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        if (string.IsNullOrEmpty(stateHome))
        {
            var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
            stateHome = System.IO.Path.Combine(home, ".local", "state");
        }

        return System.IO.Path.Combine(stateHome, "calc", "history");
    }

    /// <inheritdoc/>
    public void Append(string line)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
            {
                System.IO.Directory.CreateDirectory(dir);
            }

            System.IO.File.AppendAllText(_path, line + System.Environment.NewLine);
        }
        catch (IOException) { /* history is best-effort; never break the REPL */ }
        catch (UnauthorizedAccessException) { /* idem */ }
    }
}
```
(`System.Environment` is fully qualified to avoid the name clash with
`Calc.Core.Evaluation.Environment` pulled in elsewhere in the assembly. Confirmed
during GREEN.)

#### Tests to Write FIRST (RED phase)

`tests/Calc.Repl.Tests/ReplEngineTests.cs`:
```csharp
public class ReplEngineTests
{
    private sealed class RecordingHistory : IHistorySink
    {
        public List<string> Lines { get; } = new();
        public void Append(string line) => Lines.Add(line);
    }

    private static (string Out, string Err, int Code, List<string> History) Run(string input)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var history = new RecordingHistory();
        var code = new ReplEngine(new StringReader(input), output, error, history).Run();
        return (output.ToString(), error.ToString(), code, history.Lines);
    }

    [Fact]
    public void Run_EvaluatesAndKeepsAnsAcrossLines()
    {
        var (output, _, code, _) = Run("2 + 3\nans * 10\n");
        Assert.Equal(0, code);
        Assert.Contains("5", output);
        Assert.Contains("50", output);
    }

    [Fact]
    public void Run_LetBindingIsSilentThenResolves()
    {
        var (output, _, _, _) = Run("let x = 5\nx ^ 2\n");
        Assert.Contains("25", output);
        Assert.DoesNotContain("let x", output); // only the prompt + 25, no echo of binding result
    }

    [Fact]
    public void Run_EachLineIsPromptPrefixed()
    {
        var (output, _, _, _) = Run("2 + 3\n");
        Assert.Contains(ReplEngine.Prompt, output);
    }

    [Fact]
    public void Run_ErrorIsPrintedAndLoopContinues()
    {
        var (output, error, code, _) = Run("1 / 0\n1 + 2\n");
        Assert.Equal(0, code);
        Assert.Contains("Error[division-by-zero]", error);
        Assert.Contains("3", output);           // loop continued past the error
    }

    [Fact]
    public void Run_EofExitsZero()
    {
        var (_, _, code, _) = Run("");           // immediate EOF
        Assert.Equal(0, code);
    }

    [Fact]
    public void Run_NonBlankInputsAppendedToHistory_BlanksSkipped()
    {
        var (_, _, _, history) = Run("2 + 3\n\n   \nlet x = 1\n");
        Assert.Equal(new[] { "2 + 3", "let x = 1" }, history);
    }
}
```

`tests/Calc.Repl.Tests/HistoryFileTests.cs`:
```csharp
public class HistoryFileTests
{
    [Fact]
    public void ResolvePath_UsesXdgStateHome_WhenSet()
    {
        var tmp = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var prior = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        try
        {
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", tmp);
            Assert.Equal(Path.Combine(tmp, "calc", "history"), HistoryFile.ResolvePath());
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", prior);
        }
    }

    [Fact]
    public void Append_CreatesDirsAndPersistsLines()
    {
        var dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var path = Path.Combine(dir, "calc", "history");
        try
        {
            var history = new HistoryFile(path);
            history.Append("2 + 3");
            history.Append("ans * 10");
            var lines = File.ReadAllLines(path);
            Assert.Equal(new[] { "2 + 3", "ans * 10" }, lines);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Append_OnUnwritablePath_DoesNotThrow()
    {
        // A path whose parent cannot be created (a file used as a directory segment).
        var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        File.WriteAllText(file, "x");
        try
        {
            var history = new HistoryFile(Path.Combine(file, "calc", "history"));
            history.Append("noop");          // must swallow, not throw
        }
        finally
        {
            File.Delete(file);
        }
    }
}
```

#### New File: `tests/Calc.Repl.Tests/Calc.Repl.Tests.csproj`
Mirror `Calc.Core.Tests.csproj` (xunit + coverlet + Microsoft.NET.Test.Sdk,
`<Using Include="Xunit"/>`, global usings for `System.IO`/`System.Collections.Generic`
via `ImplicitUsings`), with a `<ProjectReference>` to `src/Calc.Repl/Calc.Repl.csproj`.
Add the project to `Calc.sln` (`dotnet sln add`).

#### Impact on Existing Tests
- None. New project + new types; nothing references them yet.

### Step 3: Wire `--repl` and TTY no-args into `Calc.Cli`

**Rationale:** Thin dispatch change on top of the now-tested engine. Comes after the
engine exists so the entry point can simply construct and run it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | dispatch `--repl` (and TTY no-args) to `ReplEngine`; update help text |

#### Current Code (`Execute` dispatch + help)
```csharp
if (args.Length == 0 || args[0] is "--help" or "-h")
{
    Console.Out.WriteLine(HelpText());
    return 0;
}

if (args[0] == "-e")
{
    return EvaluateExpression(args.Length > 1 ? args[1] : string.Empty);
}

Console.Error.WriteLine($"unknown option '{args[0]}'; try --help");
return 2;
```

#### New Code
```csharp
if (args[0] is "--help" or "-h")
{
    Console.Out.WriteLine(HelpText());
    return 0;
}

if (args[0] == "-e")
{
    return EvaluateExpression(args.Length > 1 ? args[1] : string.Empty);
}

if (args[0] == "--repl")
{
    return RunRepl();
}

if (args.Length == 0)
{
    // Bare `calc`: open the REPL at an interactive terminal; otherwise (stdin
    // redirected/closed) print help. Full stdin-as-script semantics land in P1-027.
    return Console.IsInputRedirected ? PrintHelp() : RunRepl();
}

Console.Error.WriteLine($"unknown option '{args[0]}'; try --help");
return 2;
```
with new helpers:
```csharp
static int PrintHelp()
{
    Console.Out.WriteLine(HelpText());
    return 0;
}

static int RunRepl()
{
    var engine = new Calc.Repl.ReplEngine(
        Console.In, Console.Out, Console.Error, new Calc.Repl.HistoryFile());
    return engine.Run();
}
```
Note: `args.Length == 0` is checked *after* the `args[0]` branches, so guard the
indexing — restructure so the no-args case is handled before any `args[0]` access:
```csharp
if (args.Length == 0)
{
    return Console.IsInputRedirected ? PrintHelp() : RunRepl();
}

if (args[0] is "--help" or "-h") { ... }
if (args[0] == "-e") { ... }
if (args[0] == "--repl") { return RunRepl(); }
// unknown option ...
```

#### Help text additions
Add to `HelpText()`:
```
  calc --repl             Start the interactive REPL (reads expressions until EOF)
  calc                    Start the REPL at an interactive terminal
```
and a short REPL paragraph:
```
REPL: run `calc --repl` (or just `calc` in a terminal) to evaluate expressions
interactively. `let` bindings and `ans` persist across lines; errors are printed
and the session continues. Press Ctrl-D (EOF) to exit. Input history is saved to
$XDG_STATE_HOME/calc/history.
```

#### Impact on Existing Tests
- `Cli_NoArgs_PrintsHelpExit0` — **must stay green.** That test launches `calc`
  with no args and **does not redirect stdin** in `ProcessStartInfo`
  (`RedirectStandardInput` is not set). Under .NET, a non-redirected stdin attached
  to a non-interactive test host reports `Console.IsInputRedirected == false` only
  when a real console is attached; in the test harness stdin is **not** a console,
  so `IsInputRedirected` is `true` → the `PrintHelp()` branch runs → test passes.
  **Verification action (RED for this risk):** before implementing, run the existing
  test against the new dispatch; if the harness reports `IsInputRedirected == false`
  (REPL path, would hang on no input), change the no-args integration test to
  explicitly close/redirect stdin (`RedirectStandardInput = true` then close it) so
  the help path is deterministic, and document it. Either way the *observable*
  ("no args at a TTY opens the REPL") is satisfied by the `IsInputRedirected` check.
- `Cli_Help_AdvertisesEFlag` / `Cli_UnknownOption_*` — unaffected (still match).

### Step 4: Integration + smoke tests against the real binary

**Rationale:** Last — exercises the shipped binary end-to-end via piped `--repl`
sessions, locking the `observable`. Largest blast radius (spawns the process), so
it runs after the units are green.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | add piped `--repl` session tests |
| `smoke/run.sh` | modify | add a piped `--repl` smoke assertion |

#### New integration tests (extend `CliTests`)
Add a `RunCliWithStdin(string stdin, params string[] args)` helper (sets
`RedirectStandardInput = true`, writes `stdin`, closes the stream), then:
```csharp
[Fact]
public void Cli_Repl_PipedSession_EvaluatesAndKeepsAns_Exit0()
{
    var result = RunCliWithStdin("2 + 3\nans * 10\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("5", result.Stdout);
    Assert.Contains("50", result.Stdout);
    Assert.Contains("calc(rad, p=12)>", result.Stdout); // prompt-prefixed transcript
}

[Fact]
public void Cli_Repl_PipedSession_LetBindingPersists_Exit0()
{
    var result = RunCliWithStdin("let x = 5\nx ^ 2\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("25", result.Stdout);
}

[Fact]
public void Cli_Repl_ErrorContinuesSession_Exit0()
{
    var result = RunCliWithStdin("1 / 0\n1 + 2\n", "--repl");
    Assert.Equal(0, result.ExitCode);                    // error does not end the session
    Assert.Contains("Error[division-by-zero]", result.Stderr);
    Assert.Contains("3", result.Stdout);
}

[Fact]
public void Cli_Repl_EofExitsZero()
{
    var result = RunCliWithStdin("", "--repl");          // immediate EOF
    Assert.Equal(0, result.ExitCode);
}
```

#### New smoke assertion (`smoke/run.sh`)
```bash
check "repl: piped 2+3 then ans*10" "50" \
  "$(printf '2 + 3\nans * 10\n' | dotnet run --project "${CLI_PROJECT}" --no-build -- --repl | tr -d '[:space:]' | grep -o '50$' )"
```
(Use a tolerant extraction — the transcript includes the prompt; assert the final
`50` is present. Refine the exact pipeline during GREEN so it is robust to prompt
text; an `... | grep -q 50` style check is acceptable if the equality form is
brittle.)

#### Impact on Existing Tests
- The existing `RunCli` (no stdin redirect) helper is unchanged; the new
  `RunCliWithStdin` is additive. No existing assertions change.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | all | none | one-arg `EvaluateProgram` overload preserved |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | all | none | `Interpreter.Run` path unchanged |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_NoArgs_PrintsHelpExit0` | at-risk | verify `IsInputRedirected==true` under harness; if not, redirect+close stdin in that test |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Help_*`, `Cli_UnknownOption_*` | none | help text only grows |
| `tests/Calc.Golden.Tests/*` | all | none | REPL section has no `#=>` lines; corpus unchanged |
| `tests/Calc.Core.Tests/SessionTests.cs` | new | adds | written in Step 1 (RED) |
| `tests/Calc.Repl.Tests/*` | new | adds | new project, written in Step 2 (RED) |

---

## Risks and Edge Cases
- **Risk: stateless→stateful regression of `ans`/`let`.** → **Mitigation:** the new
  `Session` reuses the exact private `EvaluateStatement` logic via the env-threading
  overload; the one-shot `Interpreter` path is untouched. Session unit tests cover
  cross-line persistence and the error-does-not-advance-env invariant.
- **Risk: an error mid-session corrupts `ans` or leaves a partial binding.** →
  **Mitigation:** `Session.Evaluate` commits `_environment = next` **only** inside the
  success branch; a thrown `CalcError` leaves `_environment` unchanged. Covered by
  `Evaluate_ErrorDoesNotCorruptAns_*`.
- **Risk: no-args REPL hangs the existing no-args help test.** → **Mitigation:** gate
  the bare-`calc` REPL on `!Console.IsInputRedirected`; verify the harness value and,
  if needed, make the no-args help test explicitly close stdin (documented in Step 3).
- **Risk: `Calc.Core` boundary breach.** → **Mitigation:** `Session` is string-in /
  value-out, no `Console`/filesystem. All I/O (`ReplEngine`, `HistoryFile`) lives in
  `Calc.Repl`. `Calc.Core.csproj` gains no package/project reference.
- **Edge case: blank / whitespace / comment-only lines.** → **Handling:** `Session`
  returns empty output (no error); `ReplEngine` prints just the next prompt and does
  **not** append blanks to history. Covered by `Session` theory + history test.
- **Edge case: EOF immediately at first prompt.** → **Handling:** `ReadLine()` returns
  null → write a newline, return 0. Covered by `Run_EofExitsZero` and the integration
  EOF test.
- **Edge case: `ans` referenced before any expression in a session.** → **Handling:**
  resolves to `Error[undefined]`, printed to stderr, loop continues. Covered.
- **Edge case: `Environment` name clash with `System.Environment`** in `Calc.Repl`. →
  **Handling:** fully-qualify `System.Environment` in `HistoryFile` (the assembly may
  pull in `Calc.Core.Evaluation.Environment`). Noted in the file.
- **Risk: `TreatWarningsAsErrors`.** → **Mitigation:** XML docs on all new public
  types/members; no unused usings; no null-forgiving without justification.

---

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (from the task `observable` field):
```bash
printf '2 + 3\nans * 10\n' | dotnet run --project src/Calc.Cli -- --repl   # transcript prints 5 then 50, exit 0
printf 'let x = 5\nx ^ 2\n'  | dotnet run --project src/Calc.Cli -- --repl   # second line prints 25
```
