# Implementation Plan: P1-024

## Overview
Add a REPL command dispatcher for `:quit`, `:help`, `:vars`, `:clear`, and `:undo` so the
interactive session can be inspected and steered without restarting. Commands are
intercepted in `Calc.Repl` before evaluation; `Session` grows a small, I/O-free API
(binding enumeration, clear, undo stack) to back `:vars`/`:clear`/`:undo`.

## Task Details
- **ID:** P1-024
- **Title:** REPL commands :quit, :help, :vars, :clear, :undo
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-022 | Interactive REPL loop | done |
| P1-018 | Function definitions + application | done |

## Architectural Decisions

These resolve the open questions surfaced during exploration; each is load-bearing for
the steps below.

1. **Dispatch lives in `Calc.Repl`, not `Calc.Core`.** REPL commands are an I/O/session
   concern (they print listings, exit the process loop, manipulate session state). The
   engineering design (§65) places them in a `Commands.cs` under `Calc.Repl`. `Calc.Core`
   keeps its zero-I/O boundary — it only gains *pure* state accessors/mutators on
   `Session`, no console or file dependency.
2. **`Session` owns the undo stack and exposes the state commands need.** `:vars`,
   `:clear`, and `:undo` all touch the session environment, which is private today. Rather
   than leak `Environment` out of the boundary, `Session` exposes:
   - `Bindings` — a projection of user bindings into a printable summary (name, value
     summary, function arity), **excluding `ans`**.
   - `Clear()` — reset bindings and `ans`.
   - `TryUndo()` — restore the environment that existed before the last committed change.
   The undo "snapshot" is just the previous immutable `Environment` reference — no copying
   (immutability makes this free; engineering §781).
3. **`:vars` excludes `ans`.** The spec §9 `:vars` example lists only user-defined names,
   and the task observable (`let g = 5` → `:vars` → lists `g = 5`) is taken *before* any
   bare expression sets `ans`. Excluding `ans` matches the spec example and keeps the
   listing to names the user introduced. Documented here as the deliberate choice.
4. **Undo granularity = one submission.** Each REPL unit is one `Session.Evaluate` call;
   the undo stack pushes the pre-change environment once per *successful,
   environment-changing* submission (and once per `:clear`). All six task behaviors enter
   statements on separate lines, so this granularity satisfies every behavior. A
   multi-statement single line (`let x=1; let x=2`) would undo as a unit — not contradicted
   by any behavior.
5. **`:vars` function rendering** is `function (N param)` for N=1 and `function (N params)`
   otherwise. The task asserts only the N=1 case (`h = function (1 param)`); pluralizing the
   N≠1 case reads naturally and is spec-compatible.
6. **`:vars` layout:** a 2-space indent with the name left-padded to the widest name, then
   ` = `, then the summary (spec §9 column style). For the single-var observable this
   renders `  g = 5`; the integration assertion uses `Contains("g = 5")`.
7. **Command detection is purely in `ReplEngine.Run`.** A `:`-prefixed line already
   classifies as `Completeness.Complete` (the lexer raises `CalcError` on `:`, which
   `InputCompleteness.Classify` swallows → `Complete`), so `ReadUnit` returns it as a
   single unit. No change to the lexer or `InputCompleteness` is needed — `Run` checks for
   a leading `:` before calling `session.Evaluate`.

## Implementation Steps

Ordered smallest-blast-radius first: the pure `Session` API (Step 1) underpins the
commands; the dispatcher (Step 2) consumes it; the loop wiring (Step 3) exposes it; help
text + integration (Step 4) finishes the slice.

---

### Step 1: Session undo stack + binding/clear/undo API (Calc.Core)

**Rationale:** The dispatcher cannot exist without state to inspect and mutate. This is the
load-bearing core change and the only change inside the `Calc.Core` boundary. Doing it
first lets every later step compile against a stable contract. All additions are pure (no
I/O), preserving the boundary.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add undo stack; `Bindings`, `Clear()`, `TryUndo()`; push pre-change env on success |
| `src/Calc.Core/Evaluation/Environment.cs` | modify | Add `Bindings` enumeration of `(name, value)` pairs (read-only) |
| `tests/Calc.Core.Tests/SessionTests.cs` | modify | Add undo/clear/vars-projection tests (RED first) |

#### Current Code (`Session.cs`)
```csharp
public sealed class Session
{
    private readonly Evaluator _evaluator = new();
    private Environment _environment = Environment.Empty;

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
```

#### New Code (`Session.cs`)
```csharp
public sealed class Session
{
    /// <summary>The reserved last-result name, hidden from <c>:vars</c> listings.</summary>
    private const string AnsName = "ans";

    private readonly Evaluator _evaluator = new();
    private Environment _environment = Environment.Empty;

    // Undo history: each entry is the environment that existed *before* a committed,
    // state-changing submission (or a :clear). :undo pops the most recent. Immutable
    // Environment makes a "snapshot" a free reference copy (engineering §781).
    private readonly Stack<Environment> _undo = new();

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
            var before = _environment;
            var (values, next) = _evaluator.EvaluateProgram(program, before);

            // Push the prior environment only when the submission actually changed it,
            // so blank/no-op lines never accumulate undo entries (reference compare is
            // valid: Bind returns a new record, identity differs on any real change).
            if (!ReferenceEquals(next, before))
            {
                _undo.Push(before);
            }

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

    /// <summary>
    /// The user bindings in this session as printable summaries, in name order,
    /// excluding the reserved <c>ans</c>. Backs the <c>:vars</c> command.
    /// </summary>
    public IReadOnlyList<BindingSummary> Bindings =>
        _environment.Bindings
            .Where(b => b.Name != AnsName)
            .OrderBy(b => b.Name, StringComparer.Ordinal)
            .Select(b => BindingSummary.From(b.Name, b.Value))
            .ToList();

    /// <summary>
    /// Clears all user bindings and <c>ans</c> (so referencing any prior name now
    /// raises <see cref="ErrorKind.Undefined"/>). The pre-clear environment is pushed
    /// onto the undo stack, so <c>:undo</c> restores it. Backs the <c>:clear</c> command.
    /// </summary>
    public void Clear()
    {
        if (!ReferenceEquals(_environment, Environment.Empty))
        {
            _undo.Push(_environment);
        }

        _environment = Environment.Empty;
    }

    /// <summary>
    /// Reverts the last state-changing submission (or <c>:clear</c>): restores the
    /// environment that preceded it, so a shadowed value is recovered or a fresh
    /// binding is unbound. Backs the <c>:undo</c> command.
    /// </summary>
    /// <returns><see langword="true"/> when there was something to undo.</returns>
    public bool TryUndo()
    {
        if (_undo.Count == 0)
        {
            return false;
        }

        _environment = _undo.Pop();
        return true;
    }
}
```

#### New Code (`BindingSummary` — same file, after `SessionResult`)
```csharp
/// <summary>
/// A single <c>:vars</c> row: the binding name and a short rendering of its value.
/// Functions render as <c>function (N param[s])</c>; every other value renders via
/// <see cref="ValueFormatter"/>. Computed in <c>Calc.Core</c> so the REPL needs no
/// knowledge of the value model (boundary stays one-way).
/// </summary>
/// <param name="Name">The bound name.</param>
/// <param name="Summary">The value summary text (no name, no padding).</param>
public sealed record BindingSummary(string Name, string Summary)
{
    /// <summary>Builds a summary for a name/value pair.</summary>
    public static BindingSummary From(string name, CalcValue value) => value switch
    {
        FunctionValue fn => new BindingSummary(
            name,
            $"function ({fn.Parameters.Length} {(fn.Parameters.Length == 1 ? "param" : "params")})"),
        _ => new BindingSummary(name, ValueFormatter.Format(value)),
    };
}
```

#### New Code (`Environment.cs` — add read-only enumeration of pairs)
```csharp
/// <summary>The (name, value) pairs currently bound, for listing (e.g. <c>:vars</c>).</summary>
public IEnumerable<(string Name, CalcValue Value)> Bindings =>
    _bindings.Select(kv => (kv.Key, kv.Value));
```
*(`Environment` already exposes `BoundNames`; this adds the value alongside without
breaching immutability — it only reads the dictionary.)*

#### Tests to Write FIRST (RED phase) — `SessionTests.cs`
```csharp
[Fact]
public void Undo_RestoresShadowedValue_AfterRebind()
{
    var s = new Session();
    s.Evaluate("let x = 1");
    s.Evaluate("let x = 2");
    Assert.True(s.TryUndo());
    Assert.Equal("1", s.Evaluate("x").Output);   // shadowed value restored
}

[Fact]
public void Undo_UnbindsName_AfterSingleBinding()
{
    var s = new Session();
    s.Evaluate("let y = 9");
    Assert.True(s.TryUndo());
    var r = s.Evaluate("y");
    Assert.NotNull(r.Error);
    Assert.Equal(ErrorKind.Undefined, r.Error!.Kind);
}

[Fact]
public void Undo_WithNothingToUndo_ReturnsFalse()
{
    Assert.False(new Session().TryUndo());
}

[Fact]
public void Undo_IgnoresNoOpSubmissions()
{
    var s = new Session();
    s.Evaluate("let z = 1");
    s.Evaluate("");          // blank → no env change → not pushed
    s.Evaluate("   ");       // whitespace → not pushed
    Assert.True(s.TryUndo()); // undoes the let, not a phantom blank
    var r = s.Evaluate("z");
    Assert.Equal(ErrorKind.Undefined, r.Error!.Kind);
}

[Fact]
public void Clear_RemovesBindingsAndAns()
{
    var s = new Session();
    s.Evaluate("let x = 1");
    s.Evaluate("2 + 3");      // sets ans = 5
    s.Clear();
    Assert.Equal(ErrorKind.Undefined, s.Evaluate("x").Error!.Kind);
    Assert.Equal(ErrorKind.Undefined, s.Evaluate("ans").Error!.Kind);
}

[Fact]
public void Clear_IsUndoable_RestoresBindings()
{
    var s = new Session();
    s.Evaluate("let x = 1");
    s.Clear();
    Assert.True(s.TryUndo());
    Assert.Equal("1", s.Evaluate("x").Output);
}

[Fact]
public void Bindings_ListsUserNames_ExcludingAns()
{
    var s = new Session();
    s.Evaluate("let g = 5");
    s.Evaluate("7");                         // sets ans
    var rows = s.Bindings;
    Assert.Contains(rows, b => b.Name == "g" && b.Summary == "5");
    Assert.DoesNotContain(rows, b => b.Name == "ans");
}

[Fact]
public void Bindings_RendersFunctionArity()
{
    var s = new Session();
    s.Evaluate("let h x = x + 1");
    var row = Assert.Single(s.Bindings, b => b.Name == "h");
    Assert.Equal("function (1 param)", row.Summary);
}

[Fact]
public void Bindings_RendersMultiParamFunctionPlural()
{
    var s = new Session();
    s.Evaluate("let add x y = x + y");
    var row = Assert.Single(s.Bindings, b => b.Name == "add");
    Assert.Equal("function (2 params)", row.Summary);
}
```

#### Impact on Existing Tests
- No existing `SessionTests` break: the undo stack is additive and only pushes on
  state-changing success; existing `Evaluate` assertions are unaffected (return shape
  unchanged).
- No existing `EnvironmentTests` break: `Bindings` is a new member; `BoundNames`, `Bind`,
  `Lookup`, `TryLookup` are untouched.

---

### Step 2: Command dispatcher (Calc.Repl)

**Rationale:** With the `Session` API in place, the dispatcher is a pure mapping from a
command line to an effect + rendered text + a continue/quit signal. Isolating it in its own
type (separate from the loop) keeps it unit-testable without driving the whole REPL.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` | create | `Dispatch` maps a `:`-line to an outcome; renders `:vars`/`:help`; calls `Clear`/`TryUndo` |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | create | Unit tests for each command + unknown command (RED first) |

#### New Code (`ReplCommands.cs`)
```csharp
using System.Text;
using Calc.Core.Evaluation;

namespace Calc.Repl;

/// <summary>
/// Dispatches REPL meta-commands (lines beginning with <c>:</c>) against a
/// <see cref="Session"/>. Pure with respect to I/O: it returns the text to print and a
/// signal for whether the loop should continue or exit — the loop owns the actual writing.
/// </summary>
public static class ReplCommands
{
    /// <summary>Whether the input line is a meta-command (starts with <c>:</c>).</summary>
    public static bool IsCommand(string line) => line.TrimStart().StartsWith(':');

    /// <summary>
    /// Executes a meta-command against <paramref name="session"/>.
    /// </summary>
    /// <param name="line">The raw command line (leading/trailing whitespace tolerated).</param>
    /// <param name="session">The session whose state the command may inspect or mutate.</param>
    /// <returns>The outcome: text for stdout, text for stderr, and the loop action.</returns>
    public static CommandOutcome Dispatch(string line, Session session)
    {
        var name = line.Trim();
        return name switch
        {
            ":quit" => CommandOutcome.Quit(),
            ":help" => CommandOutcome.Ok(HelpText()),
            ":vars" => CommandOutcome.Ok(RenderVars(session)),
            ":clear" => Clear(session),
            ":undo" => Undo(session),
            _ => CommandOutcome.Fail($"Error[unknown-command] '{name}' is not a REPL command; try :help"),
        };
    }

    private static CommandOutcome Clear(Session session)
    {
        session.Clear();
        return CommandOutcome.Ok("cleared all bindings");
    }

    private static CommandOutcome Undo(Session session) =>
        session.TryUndo()
            ? CommandOutcome.Ok("undone")
            : CommandOutcome.Fail("Error[undo] nothing to undo");

    // Render the :vars listing per spec §9: a 2-space indent, names left-padded to the
    // widest name, then " = ", then the value summary. Empty session → a short notice.
    private static string RenderVars(Session session)
    {
        var rows = session.Bindings;
        if (rows.Count == 0)
        {
            return "  (no bindings)";
        }

        var width = rows.Max(r => r.Name.Length);
        var sb = new StringBuilder();
        for (var i = 0; i < rows.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append("  ").Append(rows[i].Name.PadRight(width)).Append(" = ").Append(rows[i].Summary);
        }

        return sb.ToString();
    }

    // The :help listing reflects the current feature surface (the five commands shipped
    // in this slice). It grows as later slices add commands (:type, :info, :load, …).
    private static string HelpText() =>
        """
        REPL commands:
          :help    show this help
          :vars    list bound variables and functions
          :clear   remove all bindings (and ans)
          :undo    revert the last binding/clear
          :quit    exit the REPL

        Enter expressions to evaluate them; `let` bindings and `ans` persist across lines.
        """;
}
```

#### New Code (`CommandOutcome` — same file, or `CommandOutcome.cs`)
```csharp
namespace Calc.Repl;

/// <summary>What the loop should do after a meta-command, plus any text to emit.</summary>
/// <param name="Output">Text for stdout (empty when none).</param>
/// <param name="Error">Text for stderr (empty when none).</param>
/// <param name="Exit">When <see langword="true"/>, the loop should end (clean exit 0).</param>
public sealed record CommandOutcome(string Output, string Error, bool Exit)
{
    /// <summary>A successful command that prints <paramref name="output"/> and continues.</summary>
    public static CommandOutcome Ok(string output) => new(output, string.Empty, false);

    /// <summary>A failed command that prints <paramref name="error"/> to stderr and continues.</summary>
    public static CommandOutcome Fail(string error) => new(string.Empty, error, false);

    /// <summary>The <c>:quit</c> command: end the loop with a clean exit.</summary>
    public static CommandOutcome Quit() => new(string.Empty, string.Empty, true);
}
```

#### Tests to Write FIRST (RED phase) — `ReplCommandsTests.cs`
```csharp
using Calc.Core.Evaluation;
using Calc.Repl;

namespace Calc.Repl.Tests;

public class ReplCommandsTests
{
    [Theory]
    [InlineData(":vars")]
    [InlineData("  :vars  ")]
    [InlineData(":quit")]
    public void IsCommand_DetectsColonPrefix(string line) =>
        Assert.True(ReplCommands.IsCommand(line));

    [Theory]
    [InlineData("2 + 2")]
    [InlineData("let x = 1")]
    public void IsCommand_RejectsNonColonLines(string line) =>
        Assert.False(ReplCommands.IsCommand(line));

    [Fact]
    public void Dispatch_Quit_SignalsExit()
    {
        var outcome = ReplCommands.Dispatch(":quit", new Session());
        Assert.True(outcome.Exit);
    }

    [Fact]
    public void Dispatch_Help_ListsCommands()
    {
        var outcome = ReplCommands.Dispatch(":help", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains(":vars", outcome.Output);
        Assert.Contains(":undo", outcome.Output);
        Assert.Contains(":clear", outcome.Output);
        Assert.Contains(":quit", outcome.Output);
    }

    [Fact]
    public void Dispatch_Vars_RendersValueAndFunctionArity()
    {
        var s = new Session();
        s.Evaluate("let g = 5");
        s.Evaluate("let h x = x + 1");
        var outcome = ReplCommands.Dispatch(":vars", s);
        Assert.Contains("g = 5", outcome.Output);
        Assert.Contains("h = function (1 param)", outcome.Output);
    }

    [Fact]
    public void Dispatch_Vars_EmptySession_ShowsNotice()
    {
        var outcome = ReplCommands.Dispatch(":vars", new Session());
        Assert.Contains("(no bindings)", outcome.Output);
    }

    [Fact]
    public void Dispatch_Clear_RemovesBindings()
    {
        var s = new Session();
        s.Evaluate("let x = 1");
        var outcome = ReplCommands.Dispatch(":clear", s);
        Assert.False(outcome.Exit);
        Assert.Equal(ErrorKind.Undefined, s.Evaluate("x").Error!.Kind);
    }

    [Fact]
    public void Dispatch_Undo_RestoresShadowedValue()
    {
        var s = new Session();
        s.Evaluate("let x = 1");
        s.Evaluate("let x = 2");
        var outcome = ReplCommands.Dispatch(":undo", s);
        Assert.False(outcome.Exit);
        Assert.Equal("1", s.Evaluate("x").Output);
    }

    [Fact]
    public void Dispatch_Undo_NothingToUndo_FailsWithoutExit()
    {
        var outcome = ReplCommands.Dispatch(":undo", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("nothing to undo", outcome.Error);
    }

    [Fact]
    public void Dispatch_UnknownCommand_FailsAndContinues()
    {
        var outcome = ReplCommands.Dispatch(":bogus", new Session());
        Assert.False(outcome.Exit);
        Assert.Contains("unknown-command", outcome.Error);
        Assert.Empty(outcome.Output);
    }
}
```
*(`ErrorKind` is in `Calc.Core.Errors`; the test file references it via the session result.
Add `using Calc.Core.Errors;` to the test usings.)*

#### Impact on Existing Tests
- No existing tests reference `ReplCommands`/`CommandOutcome` (new types) — nothing breaks.

---

### Step 3: Wire the dispatcher into the loop (Calc.Repl)

**Rationale:** Smallest possible change to the existing `Run` loop — intercept a
`:`-prefixed unit before evaluation. This is last among the Repl changes because it depends
on both Step 1 (Session API) and Step 2 (dispatcher) already compiling.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplEngine.cs` | modify | After history append, branch to `ReplCommands.Dispatch` for `:`-lines; honor exit |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modify | Loop-level tests for `:quit`/`:vars`/`:clear`/`:undo`/unknown (RED first) |

#### Current Code (`ReplEngine.Run`, the eval block)
```csharp
            _history.Append(raw);     // history stores the verbatim user input

            // forEval is non-null whenever raw is non-null and non-empty: ...
            var result = session.Evaluate(forEval!);
            if (result.Error is { } err)
            {
                _error.WriteLine(ErrorFormatter.Format(err));
            }
            else if (result.Output.Length > 0)
            {
                _output.WriteLine(result.Output);
            }
```

#### New Code (`ReplEngine.Run`, the eval block)
```csharp
            _history.Append(raw);     // history stores the verbatim user input

            // Meta-commands (lines starting with ':') are handled by the dispatcher,
            // never sent to the evaluator. :quit ends the loop with a clean exit 0.
            if (ReplCommands.IsCommand(raw))
            {
                var outcome = ReplCommands.Dispatch(raw, session);
                if (outcome.Output.Length > 0) _output.WriteLine(outcome.Output);
                if (outcome.Error.Length > 0) _error.WriteLine(outcome.Error);
                if (outcome.Exit) return 0;
                continue;
            }

            // forEval is non-null whenever raw is non-null and non-empty: ...
            var result = session.Evaluate(forEval!);
            if (result.Error is { } err)
            {
                _error.WriteLine(ErrorFormatter.Format(err));
            }
            else if (result.Output.Length > 0)
            {
                _output.WriteLine(result.Output);
            }
```
*Note:* the dispatcher branches on `raw` (the verbatim line), not `forEval`. A command is
always a single line, so `raw == forEval` for it; using `raw` is clearest. `session` is the
loop-local `Session` already constructed at the top of `Run`.

#### Tests to Write FIRST (RED phase) — `ReplEngineTests.cs`
```csharp
[Fact]
public void Run_QuitCommand_ExitsZero()
{
    var (_, _, code, _) = Run(":quit\n");
    Assert.Equal(0, code);
}

[Fact]
public void Run_QuitCommand_StopsReadingFurtherInput()
{
    // The line after :quit must NOT be evaluated (the loop ended).
    var (output, _, code, _) = Run(":quit\n999 + 1\n");
    Assert.Equal(0, code);
    Assert.DoesNotContain("1000", output);
}

[Fact]
public void Run_VarsCommand_ListsBindings()
{
    var (output, _, code, _) = Run("let g = 5\n:vars\n");
    Assert.Equal(0, code);
    Assert.Contains("g = 5", output);
}

[Fact]
public void Run_VarsCommand_RendersFunctionArity()
{
    var (output, _, _, _) = Run("let h x = x + 1\n:vars\n");
    Assert.Contains("h = function (1 param)", output);
}

[Fact]
public void Run_ClearCommand_ThenReferenceIsUndefined()
{
    var (_, error, code, _) = Run("let x = 1\n:clear\nx\n");
    Assert.Equal(0, code);
    Assert.Contains("Error[undefined]", error);   // x is gone after :clear
}

[Fact]
public void Run_UndoCommand_RestoresShadowedValue()
{
    var (output, _, _, _) = Run("let x = 1\nlet x = 2\n:undo\nx\n");
    Assert.Contains("1", output);
}

[Fact]
public void Run_UndoCommand_UnbindsSingleBinding()
{
    var (_, error, _, _) = Run("let y = 9\n:undo\ny\n");
    Assert.Contains("Error[undefined]", error);
}

[Fact]
public void Run_UnknownCommand_PrintsErrorAndContinues()
{
    var (output, error, code, _) = Run(":bogus\n2 + 2\n");
    Assert.Equal(0, code);
    Assert.Contains("unknown-command", error);
    Assert.Contains("4", output);                 // loop continued past the bad command
}

[Fact]
public void Run_CommandsAreStoredInHistory()
{
    var (_, _, _, history) = Run("let g = 5\n:vars\n");
    Assert.Contains(":vars", history);            // commands are still history items
}
```

#### Impact on Existing Tests
- No existing `ReplEngineTests` break: the new branch only fires for `:`-prefixed lines;
  every existing test uses non-command input. The `:quit` path returns 0 like EOF, and
  EOF-based tests are untouched.

---

### Step 4: Help text + binary integration test (Calc.Cli + Integration)

**Rationale:** The completeness contract requires the help surface to mention the new
commands and at least one integration test that drives the *real* binary through scripted
`:vars`/`:clear`/`:undo` sessions (DoD items). This is last because it asserts the
end-to-end behavior the prior steps make real.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Extend the `--help` REPL section to list `:quit/:help/:vars/:clear/:undo` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Scripted `--repl` sessions for `:vars`/`:clear`/`:undo`; help mentions commands |

#### Current Code (`Program.cs` HelpText REPL paragraph)
```csharp
    REPL: run `calc --repl` (or just `calc` in a terminal) to evaluate expressions
    interactively. `let` bindings and `ans` persist across lines; errors are printed
    and the session continues. Press Ctrl-D (EOF) to exit. Input history is saved to
    $XDG_STATE_HOME/calc/history.
```

#### New Code (`Program.cs` HelpText REPL paragraph)
```csharp
    REPL: run `calc --repl` (or just `calc` in a terminal) to evaluate expressions
    interactively. `let` bindings and `ans` persist across lines; errors are printed
    and the session continues. Press Ctrl-D (EOF) to exit. Input history is saved to
    $XDG_STATE_HOME/calc/history.

    REPL commands (type at the prompt): :help (list commands), :vars (list bindings),
    :clear (remove all bindings and ans), :undo (revert the last binding or :clear),
    :quit (exit). An unknown :command prints an error and the session continues.
```

#### Tests to Write FIRST (RED phase) — `CliTests.cs`
```csharp
// --- P1-024: REPL commands ---

[Fact]
public void Cli_Repl_VarsCommand_ListsBinding_Exit0()
{
    var result = RunCliWithStdin("let g = 5\n:vars\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("g = 5", result.Stdout);
}

[Fact]
public void Cli_Repl_ClearCommand_ThenUndefined_Exit0()
{
    var result = RunCliWithStdin("let x = 1\n:clear\nx\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("Error[undefined]", result.Stderr);
}

[Fact]
public void Cli_Repl_UndoCommand_RestoresShadowedValue_Exit0()
{
    var result = RunCliWithStdin("let x = 1\nlet x = 2\n:undo\nx\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("1", result.Stdout);
}

[Fact]
public void Cli_Repl_QuitCommand_ExitsZero()
{
    var result = RunCliWithStdin(":quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
}

[Fact]
public void Cli_Repl_UnknownCommand_PrintsErrorAndContinues_Exit0()
{
    var result = RunCliWithStdin(":bogus\n2 + 2\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("unknown-command", result.Stderr);
    Assert.Contains("4", result.Stdout);
}

[Fact]
public void Cli_Help_DocumentsReplCommands()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains(":vars", result.Stdout);
    Assert.Contains(":undo", result.Stdout);
}
```

#### Impact on Existing Tests
- No existing integration tests break: the help text is appended to (existing `--help`
  assertions still match), and the new REPL session tests use distinct inputs. Existing
  `RunCliWithStdin`/`RunCli` helpers are reused as-is.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/SessionTests.cs` | (existing 7) | none | — |
| `tests/Calc.Core.Tests/SessionTests.cs` | undo/clear/Bindings (9 new) | add | new tests (Step 1) |
| `tests/Calc.Core.Tests/EnvironmentTests.cs` | (all) | none | — |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | (file new) | add | new tests (Step 2) |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | (existing 13) | none | — |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | command tests (9 new) | add | new tests (Step 3) |
| `tests/Calc.Integration.Tests/CliTests.cs` | (existing) | none | — |
| `tests/Calc.Integration.Tests/CliTests.cs` | command sessions (6 new) | add | new tests (Step 4) |

No existing test changes its assertions; all additions are net-new.

## Risks and Edge Cases

- **Risk: a `:`-line slips into multiline accumulation.** → **Mitigation:** verified
  `InputCompleteness.Classify(":vars")` returns `Complete` (the lexer's `CalcError` on `:`
  is swallowed), so `ReadUnit` returns the command as one unit. No lexer/completeness
  change needed; a regression test (`Run_VarsCommand_ListsBindings`) guards it.
- **Edge case: `:undo` with an empty undo stack.** → **Handling:** `TryUndo` returns
  `false`; the dispatcher emits `Error[undo] nothing to undo` to stderr and continues
  (sad path ships with happy path). Tested at both unit and loop level.
- **Edge case: `:clear` on an empty session.** → **Handling:** `Clear` only pushes the
  prior env when it is not `Environment.Empty`, so an empty-session `:clear` is a harmless
  no-op that does not pollute the undo stack.
- **Edge case: blank/no-op submissions polluting undo.** → **Handling:** the undo push is
  gated on `!ReferenceEquals(next, before)`, so blank lines and pure errors never push.
  Tested by `Undo_IgnoresNoOpSubmissions`.
- **Edge case: `ans` appearing in `:vars`.** → **Handling:** `Bindings` filters out the
  reserved `ans` name; tested by `Bindings_ListsUserNames_ExcludingAns`.
- **Edge case: `:vars` on an empty session.** → **Handling:** renders `  (no bindings)`
  rather than an empty string (so the command visibly did something).
- **Risk: boundary breach (I/O leaking into `Calc.Core`).** → **Mitigation:** all
  `Session`/`Environment`/`BindingSummary` additions are pure string/collection
  operations; the dispatcher and all console writes live in `Calc.Repl`. `BindingSummary`
  is computed in core (REPL needs no value-model knowledge), preserving one-way flow.
- **Risk: trailing whitespace / casing on commands** (e.g. `:Vars`, `  :quit `). →
  **Handling:** `Dispatch` trims the line; commands are matched case-sensitively
  (lowercase, matching the spec). `:Vars` is treated as unknown — acceptable and tested via
  the unknown-command path. (Whitespace tolerance is tested via `IsCommand("  :vars  ")`.)

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (from the task YAML):
```bash
printf 'let g = 5\n:vars\n:quit\n' | dotnet run --project src/Calc.Cli -- --repl     # lists "g = 5"
printf 'let x = 1\n:clear\nx\n:quit\n' | dotnet run --project src/Calc.Cli -- --repl  # "Error[undefined]" for x
```
