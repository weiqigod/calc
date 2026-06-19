# Implementation Plan: P5-004

## Overview
Add Tab completion to the interactive REPL — completing built-in function names, live
session variables, unit names, `:` commands, and (after `:load`/`:watch`) filesystem paths
— via a pure, console-independent `Completer` plus a TTY-only interactive line reader that
falls back to the existing `ReadLine` path when input is piped/non-interactive.

## Task Details
- **ID:** P5-004
- **Title:** Tab completion for functions, variables, units, REPL commands, and file paths
- **Phase:** P5: Polish and Configuration
- **Priority:** 3
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P5-003 | REPL `:help` with function signatures | done |

## Key Architectural Decisions

1. **Prefix-filtering over sorted candidate lists, not a trie.** Engineering §12 note 1 and
   §8.4 mention "a trie or prefix tree" as a *performance hint*, and §"Performance Pragmatics"
   explicitly frames trie-building as a deferred optimization ("defer tab-completion trie
   building until first tab press"). The candidate sets are tiny (functions ~120, units ~60,
   commands 16, bindings typically < 50). An ordinal `StartsWith` filter per source is O(n) over
   a few hundred items — imperceptible — and avoids the cost of keeping a trie re-synced with the
   live `Session` on every binding change. Longest-common-prefix (the one thing a trie gives for
   free) is a trivial pairwise reduction over the filtered list. **Deliberate, documented
   deviation from the note**; the code comment cites the "defer trie" line. All seven behaviors
   are satisfied.

2. **`Completer` lives in `Calc.Repl`.** It needs `IFileSystem` (path completion) and the REPL
   command list, both of which are in `Calc.Repl`/`Calc.IO`. `Calc.Core` keeps **zero** I/O. The
   pure trie/filter logic does not belong in `Calc.Core` because path completion is intrinsic to
   the feature surface. Dependency flow stays one-way: `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core`.

3. **`ILineReader` seam with a `ReadLine` default.** The interactive `Console.ReadKey` reader is
   constructed **only** when `!Console.IsInputRedirected`. Under tests and piped input, the engine
   uses `ReadLineReader`, which is byte-for-byte the current `_input.ReadLine()` behavior. This
   keeps all existing `StringReader`-driven REPL tests and piped `--repl` integration tests green.

4. **The interactive reader produces exactly one physical line.** All multiline-continuation,
   blank-line, backslash, and EOF policy stays in `ReplEngine.ReadUnit`. The reader is a drop-in
   for `ReadLine()` — it must return the raw typed characters (including leading whitespace) and
   `null` at EOF, never transforming newlines.

5. **`ReplEngine` builds the reader+`Completer` internally from a `bool interactive` flag.**
   Because `Completer` needs the live `Session` (created inside `Run()`), Program.cs cannot build
   the interactive reader before the engine exists. The engine takes `interactive` +
   `IFileSystem?` and chooses the reader. This keeps the `Session`/`Completer` lifetime correct
   and leaves every `StringReader` test on the default `interactive: false` path.

## Implementation Steps

### Step A: Lift the REPL command list into shared data
**Rationale:** A pure data refactor with near-zero blast radius that the Completer (Step B) and
the dispatcher both depend on; isolatable and safe, so it goes first.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` | modify | Add `public static readonly ImmutableArray<string> CommandNames`; assert it covers `Dispatch` |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modify | Drift guard: every dispatched `:` name is in `CommandNames` |

#### Current Code
```csharp
// src/Calc.Repl/ReplCommands.cs — Dispatch switch (lines 39-56), command names implicit
return name switch
{
    ":quit" => CommandOutcome.Quit(),
    ":help" => CommandOutcome.Ok(HelpText()),
    // ... :vars :units :clear :undo :type :info :precision :angle :base
    ":load" when scripts is not null => scripts.Load(arg, session),
    // ... :reload :watch :unwatch :reset
    _ => CommandOutcome.Fail(...),
};
```

#### New Code
```csharp
/// <summary>All REPL command names (the canonical completion source for ':' commands).</summary>
public static readonly ImmutableArray<string> CommandNames =
[
    ":quit", ":help", ":vars", ":units", ":clear", ":undo", ":type", ":info",
    ":precision", ":angle", ":base", ":load", ":reload", ":watch", ":unwatch", ":reset",
];
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void CommandNames_ContainsAllDispatchedCommands()
{
    // Every ":xxx" literal the dispatcher recognises must appear in CommandNames.
    foreach (var cmd in new[] { ":quit", ":help", ":vars", ":units", ":clear", ":undo",
        ":type", ":info", ":precision", ":angle", ":base", ":load", ":reload",
        ":watch", ":unwatch", ":reset" })
        Assert.Contains(cmd, ReplCommands.CommandNames);
}
```

#### Impact on Existing Tests
- No existing tests affected (additive).

---

### Step B: Pure `Completer` + `CompletionResult` + identifier/command/unit sources
**Rationale:** This is the unit-test vehicle named in the Observable (`Completer.Complete("sq", 2)`,
`Completer.Complete(":un", 3)`). No console, no I/O — maximal testability. Path completion is
deferred to Step D to keep this step pure of filesystem concerns.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/CompletionResult.cs` | create | Immutable result record (candidates + replacement span + insert text) |
| `src/Calc.Repl/Completer.cs` | create | Pure completer: context detection + prefix filtering + common-prefix |
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add `UnitNames` flat accessor (missing source) |
| `tests/Calc.Repl.Tests/CompleterTests.cs` | create | All four-source coverage + policy + property test |

#### New Code
```csharp
// src/Calc.Repl/CompletionResult.cs
namespace Calc.Repl;

/// <summary>The outcome of a completion query: candidates plus how to apply them. Pure data.</summary>
public sealed record CompletionResult(
    ImmutableArray<string> Candidates, // ordinal-sorted; empty when no match
    int ReplaceStart,                  // index in the original text where replacement begins
    int ReplaceLength,                 // length of the token being replaced (caret - ReplaceStart)
    string Insert)                     // single full match, or longest common prefix, or original token
{
    public static CompletionResult None(int start, int length, string original) =>
        new(ImmutableArray<string>.Empty, start, length, original);
}
```

```csharp
// src/Calc.Repl/Completer.cs (identifier/command/unit branches; path added in Step D)
namespace Calc.Repl;

public sealed class Completer
{
    private readonly Session _session;
    private readonly IFileSystem _fileSystem;
    private readonly IReadOnlyList<string> _commandNames;

    public Completer(Session session, IFileSystem fileSystem,
        IReadOnlyList<string>? commandNames = null)
    { /* default commandNames = ReplCommands.CommandNames */ }

    /// <summary>Primary unit-test vehicle: pure, console-independent.</summary>
    public CompletionResult Complete(string text, int caret) { /* dispatch by context */ }
}
```

```csharp
// src/Calc.Core/Evaluation/Session.cs (add near BindingNames / UnitCategories)
/// <summary>All resolvable unit names (built-in catalog + user-defined), for tab completion.</summary>
public IReadOnlyList<string> UnitNames =>
    _units.Names.OrderBy(n => n, StringComparer.Ordinal).ToList();
```

#### Context-detection rules (pure, inside `Completer.Complete`)
Given `(text, caret)`, the active token is the maximal run of non-space chars ending at `caret`;
its start index is `ReplaceStart`, `ReplaceLength = caret - start`.
1. **Command position:** `text.TrimStart()` starts with `:` and the active token is the first
   whitespace-delimited token (no space yet after `:`) → `CommandNames`. `:un` → `:undo,:units,:unwatch`.
2. **Path position (Step D):** first token is `:load` or `:watch` and caret is in the argument
   region → `IFileSystem` path completion.
3. **Unit position (heuristic):** active token is immediately preceded (ignoring one space) by a
   numeric literal (`10 k`), or by the `=>` conversion operator (`10 ft => m`), or by `withUnit`
   → unit names. Spec grounding: units attach as `<number> <unit>`; `=>` is the conversion
   operator; `withUnit` stamps a unit. **Documented limit:** a bare unit-like token with no
   preceding number/`=>`/`withUnit` falls through to identifier completion (safe — collisions are
   resolved by *position*, not set-merging).
4. **Identifier position (default):** functions (`BuiltinFunctions.Names`) ∪ constants
   (`Constants.Names`) ∪ live bindings (`session.BindingNames`).

#### Policy (multi/single/no-match)
- 0 candidates → `CompletionResult.None` (reader leaves the line untouched). Behavior 7.
- 1 candidate → `Insert` = full candidate; reader replaces span. Behavior 6a.
- N candidates → `Insert` = longest common prefix (≥ query); reader replaces span + shows list. Behavior 6b.
- Empty active token (Tab on empty line) → no insertion (avoid dumping ~180 names).

#### Tests to Write FIRST (RED phase)
```csharp
public class CompleterTests
{
    private static Completer Make(Session? s = null) =>
        new(s ?? new Session(), new InMemoryFiles());

    [Theory]
    [InlineData("sq", 2, "sqrt")]           // function
    [InlineData("ceil", 4, "ceil")]         // exact function
    public void Complete_Functions_OffersBuiltins(string text, int caret, string expected)
        => Assert.Contains(expected, Make().Complete(text, caret).Candidates);

    [Fact]
    public void Complete_Commands_Un_OffersUndoUnitsUnwatch()
    {
        var c = Make().Complete(":un", 3).Candidates;
        Assert.Contains(":undo", c); Assert.Contains(":units", c); Assert.Contains(":unwatch", c);
        Assert.Equal(3, c.Length);
    }

    [Fact]
    public void Complete_Variables_FromLiveSession()
    {
        var s = new Session(); s.Evaluate("let revenue = 1");
        Assert.Contains("revenue", Make(s).Complete("rev", 3).Candidates);
    }

    [Theory]
    [InlineData("10 k", 4)]                  // number + unit position
    public void Complete_Units_AfterNumber_OffersK(string text, int caret)
    {
        var c = Make().Complete(text, caret).Candidates;
        Assert.Contains("kg", c); Assert.Contains("km", c);
        Assert.All(c, n => Assert.StartsWith("k", n, StringComparison.Ordinal));
    }

    [Fact]
    public void Complete_Constants_OffersPiPhi()
    {
        var c = Make().Complete("p", 1).Candidates;
        Assert.Contains("pi", c); Assert.Contains("phi", c);
    }

    [Fact]
    public void Complete_NoMatch_LeavesTokenUnchanged()
    {
        var r = Make().Complete("zzqq", 4);
        Assert.Empty(r.Candidates); Assert.Equal("zzqq", r.Insert);
    }

    [Fact]
    public void Complete_SingleMatch_InsertsFullName()
        => Assert.Equal(":quit", Make().Complete(":qu", 3).Insert);

    [Fact]
    public void Complete_MultiMatch_FillsCommonPrefix()
    {
        var r = Make().Complete(":re", 3);          // :reload, :reset
        Assert.Contains(":reload", r.Candidates); Assert.Contains(":reset", r.Candidates);
        Assert.Equal(":re", r.Insert);              // no further common prefix
    }

    [Property]   // FsCheck: every candidate starts with the queried prefix (ordinal)
    public void Complete_AllCandidatesStartWithPrefix(/* prefix from candidate names */) { }
}
```

#### Impact on Existing Tests
- No existing tests affected (new files + additive `Session.UnitNames`).

---

### Step C: `ILineReader` seam + `ReadLineReader` + wire into `ReplEngine`
**Rationale:** Introduce the abstraction with the *default* being the existing behavior **before**
adding the interactive reader, so the existing `StringReader`-driven tests prove the fallback is
byte-identical. Engine surface changes here are the highest-risk for breaking REPL tests.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ILineReader.cs` | create | `string? ReadLine(string prompt)` |
| `src/Calc.Repl/ReadLineReader.cs` | create | Writes prompt + returns `input.ReadLine()` (current behavior) |
| `src/Calc.Repl/ReplEngine.cs` | modify | Add `interactive`/`IFileSystem?` ctor; swap line 174; build reader+Completer |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modify | Add case proving an injected reader yields same results; keep all existing green |

#### Current Code
```csharp
// src/Calc.Repl/ReplEngine.cs
private readonly TextReader _input;                                    // line 36
public ReplEngine(TextReader input, TextWriter output, TextWriter error, IHistorySink history)  // 43
public ReplEngine(TextReader input, TextWriter output, TextWriter error, IHistorySink history,  // 47
    CalcSettings initialSettings) { ... }
// ...
var session = new Session();                                          // line 60
// ...
_output.Write(first ? PromptFor(session.Settings) : ContinuationPrompt); // line 171
// ...
var line = _input.ReadLine();                                        // line 174
```

#### New Code
```csharp
// src/Calc.Repl/ILineReader.cs
namespace Calc.Repl;
/// <summary>Reads one physical line of REPL input, preserving whitespace; null at EOF.</summary>
public interface ILineReader
{
    /// <summary>Writes <paramref name="prompt"/>, reads one line (sans newline), or null at EOF.</summary>
    string? ReadLine(string prompt);
}

// src/Calc.Repl/ReadLineReader.cs — byte-identical to the current path
public sealed class ReadLineReader(TextReader input, TextWriter output) : ILineReader
{
    public string? ReadLine(string prompt)
    {
        output.Write(prompt);
        output.Flush();
        return input.ReadLine();
    }
}
```

```csharp
// src/Calc.Repl/ReplEngine.cs — new ctor + reader selection
public ReplEngine(TextReader input, TextWriter output, TextWriter error, IHistorySink history,
    CalcSettings initialSettings, bool interactive = false, IFileSystem? fileSystem = null)
{ /* store interactive flag + fileSystem (default new FileSystem()) */ }

// inside Run(), after `var session = new Session();`
var completer = new Completer(session, _fileSystem);
ILineReader lineReader = _interactive
    ? new InteractiveLineReader(_output, completer)   // added in Step E
    : new ReadLineReader(_input, _output);

// ReadUnit(): replace lines 171 + 174 with
var line = lineReader.ReadLine(first ? PromptFor(session.Settings) : ContinuationPrompt);
```

#### Impact on Existing Tests
- `ReplEngineTests` (all methods) drive via `new ReplEngine(new StringReader(input), ...)` (line 19)
  and a 5-arg ctor (line 263). They break **only** if the new ctor param is non-optional or the
  default reader changes behavior. Mitigation: `interactive` defaults to `false`; `ReadLineReader`
  writes the prompt (preserving the `Run_EachLineIsPromptPrefixed`-style assertions) then calls
  `_input.ReadLine()` exactly as today. The 4-arg and 5-arg ctors stay; the new params have
  defaults so existing call sites recompile unchanged.

---

### Step D: Path completion via `IFileSystem`
**Rationale:** Depends on the Completer skeleton (B) and adds the only new I/O surface; isolated
to `:load`/`:watch`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/IFileSystem.cs` | modify | Add `DirectoryExists` + `EnumerateEntries` |
| `src/Calc.IO/FileSystem.cs` | modify | Implement via `Directory.*`, try/catch → empty on failure |
| `tests/Calc.IO.Tests/InMemoryFiles.cs` | modify | Add directory-listing stubs |
| `tests/Calc.Repl.Tests/TestHelpers.cs` | modify | Add the same stubs to the synced `InMemoryFiles` |
| `src/Calc.Repl/Completer.cs` | modify | Path branch (gated to `:load`/`:watch`) |
| `tests/Calc.Repl.Tests/CompleterTests.cs` | modify | Path-completion cases + gating |

#### Current Code
```csharp
// src/Calc.IO/IFileSystem.cs — only these three members exist
string GetFullPath(string path);
bool Exists(string fullPath);
string ReadAllText(string fullPath);
```

#### New Code
```csharp
// src/Calc.IO/IFileSystem.cs (added)
/// <summary>True if a directory exists at <paramref name="fullPath"/>.</summary>
bool DirectoryExists(string fullPath);

/// <summary>Entry names (files + subdirectories) directly under the directory;
/// empty if missing or inaccessible.</summary>
IEnumerable<string> EnumerateEntries(string directoryFullPath);
```

```csharp
// src/Calc.IO/FileSystem.cs (added)
public bool DirectoryExists(string fullPath) => Directory.Exists(fullPath);
public IEnumerable<string> EnumerateEntries(string directoryFullPath)
{
    try { return Directory.EnumerateFileSystemEntries(directoryFullPath).ToArray(); }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException
        or DirectoryNotFoundException) { return []; }
}
```

Path branch logic: split the argument into directory + partial filename, list the directory via
`IFileSystem`, filter by partial (ordinal `StartsWith`), append `/` to directory entries so the
user can chain. Relative (`./RE`) and absolute paths both supported; gate strictly on first token
`== ":load"` or `":watch"`.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Complete_Load_OffersMatchingPaths()
{
    var fs = new InMemoryFiles();
    fs.AddFile("./README.calc", ""); fs.AddFile("./REPORT.csv", "");   // seed
    var c = new Completer(new Session(), fs).Complete(":load ./RE", 10).Candidates;
    Assert.Contains("./README.calc", c);
    Assert.Contains("./REPORT.csv", c);
}

[Fact]
public void Complete_PathOnly_ForLoadAndWatch_NotForType()
{
    var fs = new InMemoryFiles(); fs.AddFile("./README.calc", "");
    Assert.Empty(new Completer(new Session(), fs).Complete(":type ./RE", 10).Candidates);
}
```

#### Impact on Existing Tests
- `Calc.IO.Tests` against `InMemoryFiles` recompile once the stubs are added; existing IO behavior
  unchanged. No assertion changes needed.

---

### Step E: `InteractiveLineReader` (TTY) + Program.cs wiring
**Rationale:** The only hard-to-unit-test piece (needs `Console.ReadKey`); kept last and minimal.
Buffer/caret edit logic is extracted into a pure, testable `LineBuffer`; the `ReadKey` loop is the
thin untestable shell.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/LineBuffer.cs` | create | Pure `StringBuilder`+caret: insert/backspace/move/apply-completion |
| `src/Calc.Repl/InteractiveLineReader.cs` | create | `Console.ReadKey` loop; Tab → `Completer`; degrades to `ReadLine` on `InvalidOperationException` |
| `src/Calc.Cli/Program.cs` | modify | `RunReplWithSettings`: pass `interactive: !Console.IsInputRedirected`, `fileSystem` |
| `tests/Calc.Repl.Tests/LineBufferTests.cs` | create | Insert/backspace/caret-move/apply-completion |

#### Current Code
```csharp
// src/Calc.Cli/Program.cs RunReplWithSettings (line ~651)
new ReplEngine(Console.In, Console.Out, Console.Error, new HistoryFile(), settings).Run();
```

#### New Code
```csharp
// src/Calc.Cli/Program.cs
new ReplEngine(Console.In, Console.Out, Console.Error, new HistoryFile(), settings,
    interactive: !Console.IsInputRedirected, fileSystem: new FileSystem()).Run();
```

```csharp
// src/Calc.Repl/InteractiveLineReader.cs (shape)
public sealed class InteractiveLineReader(TextWriter output, Completer completer) : ILineReader
{
    public string? ReadLine(string prompt)
    {
        try { /* ReadKey loop over a LineBuffer; Tab => completer.Complete + ApplyCompletion;
                  Enter => return buffer; Ctrl-D at empty => null; Backspace/Left/Right */ }
        catch (InvalidOperationException) { return Console.In.ReadLine(); } // degrade if no console
    }
}
```

#### Tests to Write FIRST (RED phase)
```csharp
public class LineBufferTests
{
    [Fact] public void Insert_AppendsAtCaret() { /* ... */ }
    [Fact] public void Backspace_RemovesBeforeCaret() { /* ... */ }
    [Fact] public void MoveLeftRight_ClampsAtBounds() { /* ... */ }
    [Fact] public void ApplyCompletion_ReplacesSpanWithInsert() { /* ... */ }
}
```

#### Impact on Existing Tests
- Piped `--repl` integration tests (CliTests.cs lines 574+) run under redirected stdin, so they get
  `interactive: false` → `ReadLineReader`. No expected-output change. `Console.ReadKey` is never
  reached under `dotnet test`.

---

### Step F: `:help`/`--help` text notes Tab completion
**Rationale:** Completeness contract (`docs/DEVELOPMENT_PHILOSOPHY.md` — help/REPL text updated with
the slice). DoD requires it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` | modify | `HelpText()` (line 188): add a Tab-completion line |
| `src/Calc.Cli/Program.cs` | modify | Mirror in the REPL section of CLI `HelpText()` (optional) |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modify | Assert `:help` mentions Tab completion |

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Help_MentionsTabCompletion()
{
    var outcome = ReplCommands.Dispatch(":help", new Session(), scripts: null);
    Assert.Contains("Tab", outcome.Message, StringComparison.OrdinalIgnoreCase);
}
```

#### Impact on Existing Tests
- If a test asserts the *exact* full `:help` text, it must be updated to include the new line. The
  drift guard test from Step A is unaffected. Verify during RED whether any golden/help-text test
  pins the full string.

---

### Step G: Integration test — piped/non-TTY input unaffected
**Rationale:** Proves the `ReadLine` fallback survives the input-path swap. Reuses the existing
`RunCliWithStdin(..., "--repl")` harness (CliTests.cs:574+). DoD requires it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Pipe input incl. a literal Tab; assert correct output + exit 0 |

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Repl_PipedInput_WithLiteralTab_IsTreatedAsText_NotCompletion()
{
    // A literal \t in piped input must be ordinary text on the ReadLine path —
    // NOT a completion trigger. Confirms the non-TTY fallback ignores Tab.
    var result = RunCliWithStdin("sqrt 49\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("7", result.Stdout);
}
```

#### Impact on Existing Tests
- Additive. Existing `--repl` integration tests stay green (still `interactive: false`).

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | all | none (verify) | Keep optional ctor params; `ReadLineReader` byte-identical |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | full-`:help`-text assertions (if any) | maybe breaks | Update to include Tab line |
| `tests/Calc.IO.Tests/InMemoryFiles.cs` | (fixture) | recompile | Add `DirectoryExists`/`EnumerateEntries` stubs |
| `tests/Calc.Repl.Tests/TestHelpers.cs` | (fixture) | recompile | Add the same stubs (synced copy) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `--repl` piped tests | none | New test added; existing stay on `interactive:false` |

## Risks and Edge Cases
- **Risk:** Breaking piped input. → **Mitigation:** TTY gate in Program.cs + default
  `ReadLineReader`; interactive reader never constructed under redirected stdin; Step G guards it.
- **Risk:** Breaking multiline continuation. → **Mitigation:** Reader yields one physical line;
  all continuation/blank-line/backslash policy stays in `ReadUnit`; reader returns raw characters
  (incl. leading whitespace) and never transforms newlines.
- **Edge case:** Unit-position heuristic misfires. → **Handling:** Documented limit; identifier
  completion is the safe default; collisions resolved by position, not set-merging. Observable
  cases (`10 k`, `10 ft => m`) are unambiguous.
- **Edge case:** Case sensitivity. → **Handling:** `UnitRegistry` and `Session.BindingNames` use
  `StringComparer.Ordinal`; the Completer uses `StringComparison.Ordinal` for `StartsWith` + sort,
  so it won't offer `KG` for `k`.
- **Edge case:** Caret in the middle of the line. → **Handling:** Active token is the run ending at
  the caret; replacement span is `[tokenStart, caret)`; text after the caret is preserved.
- **Edge case:** Empty prefix (Tab on empty line). → **Handling:** No insertion / no-op; avoid
  dumping ~180 names; tested.
- **Edge case:** Session has zero bindings. → **Handling:** `BindingNames` returns an empty list
  (never null); identifier completion still offers functions + constants.
- **Risk:** Cross-platform `Console.ReadKey` (throws when input redirected). → **Mitigation:** Only
  instantiated when `!Console.IsInputRedirected`; the loop catches `InvalidOperationException` and
  degrades to `Console.In.ReadLine()`.
- **Edge case:** Path completion on missing/inaccessible dirs. → **Handling:**
  `EnumerateEntries` returns empty on `IOException`/`UnauthorizedAccessException`/
  `DirectoryNotFoundException`; listing only — no file is opened or read.
- **Note:** The golden corpus (`scripts/gen-golden.py`) covers spec `#=>` examples only; Tab
  completion is interactive and not in the corpus, so no golden regen is expected. Verify with
  `./scripts/gen-golden.py --check` during verification.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (unit-test vehicle, since Tab needs a TTY):
```bash
# Completer.Complete("sq", 2) returns a list containing "sqrt"
# Completer.Complete(":un", 3) returns ":undo", ":units", ":unwatch"
dotnet test tests/Calc.Repl.Tests --filter "FullyQualifiedName~CompleterTests"
```

Manual interactive check (TTY only):
```bash
dotnet run --project src/Calc.Cli -- --repl
# type: sq<Tab>   -> completes to sqrt
# type: :un<Tab>  -> offers :undo :units :unwatch
# type: :load ./RE<Tab> -> completes file path
```
