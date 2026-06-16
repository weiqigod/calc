# Implementation Plan: P1-026

## Overview
Wire the REPL to `Calc.IO` so a session can load, reload, watch, unwatch, and reset
`.calc` scripts: `:load FILE` executes a script's statements in the live session scope
and reports the loaded binding names; `:reload` clears the prior load's bindings and
re-runs; `:watch`/`:unwatch` re-run on file change; `:reset` clears user bindings and
re-runs the loaded/watched file. Script errors are reported inline (`K of N bindings
loaded`), missing files raise `Error[file-not-found]`, and circular loads are detected
via a load-stack — all without crashing the REPL.

## Task Details
- **ID:** P1-026
- **Title:** REPL :load/:reload/:watch/:unwatch/:reset for .calc scripts
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-024 | REPL commands :quit/:help/:vars/:clear/:undo | done |
| P1-020 | Multi-line function bodies with nested defs | done |

## Key Findings From Exploration

1. **`Calc.IO` is empty** — only `Calc.IO.csproj` exists (it references `Calc.Core`).
   This task creates the first source file(s) there: a `ScriptLoader`. There is **no
   `Calc.IO.Tests` project** yet; this plan adds one and registers it in `Calc.sln`.
2. **`Calc.Repl.csproj` already references `Calc.IO`** — the one-way flow
   `Calc.Repl → Calc.IO → Calc.Core` is in place; no project-reference edits needed.
3. **`ErrorKind` lacks `FileNotFound`** — the observable expects `Error[file-not-found]`.
   `ErrorFormatter.KindToken` kebab-cases the enum name, so an enum value `FileNotFound`
   renders exactly as `file-not-found`. We also need a kind for circular loads; spec §11
   does not name one explicitly, so we add `CircularLoad` (renders `circular-load`).
4. **`Session._environment` is private.** `:load` must (a) snapshot bindings before, run
   the script, then (b) diff to report *new/changed* binding names; `:reset` must clear
   user bindings and re-run. The cleanest seam is to drive the script through the existing
   public `Session.Evaluate(string)` (statement-by-statement or whole-program) and read
   `Session.Bindings` before/after to compute the loaded-name list. No new access to the
   private environment is required if we diff via the public `Bindings` property. We do
   add one small public method, `Session.LoadedNamesAfter(...)` is **not** needed — diffing
   `Bindings` names before/after is sufficient and keeps `Session` untouched except for the
   reset helper (see below).
5. **`:reset` and `:reload` need binding removal.** The current `Session` API can only
   `Clear()` everything or `Evaluate`. For `:reload` ("clear bindings from the previous
   load before re-executing") and `:reset` ("clear all user bindings then re-run"), the
   simplest correct semantics within this slice is: track the set of names a load
   introduced, and on reload/reset rebuild from `Environment.Empty` via `Session.Clear()`
   then re-execute the file. Spec §1661 explicitly says `:reload` "does not restore
   pre-load user bindings", so a full clear-then-reload is spec-correct and avoids a
   fragile per-name unbind API. `:reset` is documented as "clear all user bindings and
   then re-run" — identical mechanism. We therefore implement reload/reset as
   **`Session.Clear()` + re-run the file**, which needs no new Session removal API.
6. **Golden corpus is safe** — `scripts/gen-golden.py` only turns `#=> ` lines into
   golden tests; the spec's `calc>` REPL transcripts are not `#=>` lines, so no golden
   regeneration is triggered by this slice.
7. **Integration tests** launch the real `calc.dll` and feed stdin via `RunCliWithStdin`.
   The `:watch` integration is timing-sensitive; we keep watch coverage primarily at the
   unit level (deterministic, injected clock/trigger) and assert the *announcement* lines
   end-to-end, not the asynchronous re-run, to avoid flaky tests.

## Architectural Decisions (resolved open questions)

- **D1 — Where the loader lives:** `Calc.IO/ScriptLoader.cs`, a pure class with **zero**
  console/REPL dependencies. It takes a `Session` (from `Calc.Core`) and a file path,
  reads the file (its only I/O), and executes it through `Session.Evaluate`. This honours
  the boundary: `Calc.Core` stays I/O-free; the filesystem read lives in `Calc.IO`.
- **D2 — Result type:** `ScriptLoader` returns an immutable `LoadResult` record carrying
  the loaded/changed binding names, the count attempted, and an optional `CalcError`
  (for the partial-load "K of N" case). The REPL formats the user-facing line; the loader
  never writes to a console.
- **D3 — Circular detection:** a load-stack (`ImmutableHashSet<string>` of canonical full
  paths) is threaded through the load. Since `.calc` scripts cannot yet contain a `load`
  statement (the `load` keyword/builtin is a P4 concern), a *transitive* cycle is not
  reachable from script content in this slice. The **observable/behavior still requires a
  circular-load error**, so we implement the load-stack guard now and exercise it through
  the loader's own re-entrancy: attempting to `:load` a path already on the active stack
  raises `Error[circular-load]`. This makes the guard real and tested, and ready for P4's
  in-script `load`.
- **D4 — `:watch` mechanism:** per engineering §8.5, use `FileSystemWatcher` with a
  100 ms debounce, behind a small `IFileWatcher` seam so unit tests inject a fake that
  fires a synthetic change deterministically. The REPL holds at most one active watch
  (a second `:watch` replaces the first, matching the single-`:unwatch` design).
  Re-runs print to the REPL's output writer.
- **D5 — file-not-found rendering:** the loader raises `CalcError(ErrorKind.FileNotFound,
  span, "file '<path>' not found")` with a zero-column span; the REPL renders it via the
  existing `ErrorFormatter.Format`. The observable only asserts the `Error[file-not-found]`
  token is present (consistent with how every other CLI error test asserts `Contains`).
- **D6 — only `.calc`:** a non-`.calc` extension is **out of scope** (CSV/JSON is P4).
  To stay "invisible until built" (DEVELOPMENT_PHILOSOPHY), `:load other.csv` reports a
  clear, modelled error rather than half-working. We reuse `ErrorKind.FileNotFound`'s
  sibling only if needed; for this slice a `.csv`/`.json` path that *exists* is reported
  with a modelled `unsupported-format`-style message is **deferred** — the scope says
  "only .calc", so we restrict `:load` to `.calc` and treat any other extension as an
  inline error using a new `ErrorKind.UnsupportedFormat` (renders `unsupported-format`,
  matching spec §1436). This keeps the sad path shipped with the happy path.

## Implementation Steps

Steps are ordered by blast radius: enum first (leaf, no dependents), then the pure loader
in `Calc.IO` (depends only on Core), then the watch seam, then the REPL command wiring
(depends on IO), then CLI help text and integration tests (the outermost layer).

### Step 1: Add `FileNotFound`, `UnsupportedFormat`, `CircularLoad` to `ErrorKind`
**Rationale:** The enum is a leaf with no behavioural dependents; adding values cannot
break existing code, and every later step references these kinds. Smallest blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | add three enum members with XML docs |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | assert kebab tokens render |

#### Current Code
```csharp
    /// <summary>A function applied to the wrong number of arguments
    /// (over- or under-application).</summary>
    Arity,
}
```

#### New Code
```csharp
    /// <summary>A function applied to the wrong number of arguments
    /// (over- or under-application).</summary>
    Arity,

    /// <summary>A file passed to <c>load</c> / <c>:load</c> does not exist.</summary>
    FileNotFound,

    /// <summary>A file passed to <c>load</c> / <c>:load</c> has an extension that is
    /// not supported in this release (only <c>.calc</c> is supported in Phase 1).</summary>
    UnsupportedFormat,

    /// <summary>A file attempts to load itself, directly or transitively
    /// (cycle detected via the active load-stack).</summary>
    CircularLoad,
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData(ErrorKind.FileNotFound, "file-not-found")]
[InlineData(ErrorKind.UnsupportedFormat, "unsupported-format")]
[InlineData(ErrorKind.CircularLoad, "circular-load")]
public void KindToken_NewLoadKinds_RenderKebabCase(ErrorKind kind, string expected) =>
    Assert.Equal(expected, ErrorFormatter.KindToken(kind));
```

#### Impact on Existing Tests
- No existing tests break — enum additions are backward compatible. The `switch`
  expressions over `ErrorKind` (e.g. CLI exit-code mapping in `Program.cs`) use
  `kind == ErrorKind.Parse ? 2 : 3`, not exhaustive switches, so no new arms are forced.

### Step 2: Create the pure `ScriptLoader` in `Calc.IO`
**Rationale:** The loader depends only on `Calc.Core` (already referenced) and the
standard-library filesystem. It has no REPL dependency, so it can be unit-tested in
isolation before any command wiring exists. This is the behavioural core of the slice.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/ScriptLoader.cs` | create | read a `.calc` file, execute it in a `Session`, return a `LoadResult` |
| `src/Calc.IO/LoadResult.cs` | create | immutable result record (names, attempted count, error) |
| `tests/Calc.IO.Tests/Calc.IO.Tests.csproj` | create | new xUnit test project |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | create | unit tests over temp `.calc` files |
| `Calc.sln` | modify | register `Calc.IO.Tests` |

#### New Code (`LoadResult.cs`)
```csharp
using System.Collections.Immutable;
using Calc.Core.Errors;

namespace Calc.IO;

/// <summary>
/// The outcome of loading a <c>.calc</c> script into a session. Carries the names the
/// load introduced or changed (for the "loaded N bindings: ..." line), how many top-level
/// statements were attempted, and — on a partial load — the first <see cref="CalcError"/>
/// that stopped execution (for the "K of N bindings loaded (stopped at first error)" line).
/// Pure data: the REPL decides how to render it.
/// </summary>
/// <param name="Names">Binding names introduced or shadowed by the load, in source order.</param>
/// <param name="StatementCount">Top-level statements the script contained.</param>
/// <param name="Error">The error that halted a partial load, or <see langword="null"/>.</param>
public sealed record LoadResult(
    ImmutableArray<string> Names,
    int StatementCount,
    CalcError? Error)
{
    /// <summary>Whether the load completed without any script error.</summary>
    public bool Succeeded => Error is null;
}
```

#### New Code (`ScriptLoader.cs`, shape)
```csharp
using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.IO;

/// <summary>
/// Loads a <c>.calc</c> script into a live <see cref="Session"/>: reads the file (its only
/// I/O), executes each top-level statement against the session scope, and reports which
/// names were introduced or changed. A syntax/runtime error stops at the first failing
/// statement and is returned (not thrown) so the REPL can show it inline without crashing.
/// Missing files raise <see cref="ErrorKind.FileNotFound"/>; a non-<c>.calc</c> extension
/// raises <see cref="ErrorKind.UnsupportedFormat"/>; a path already on the active load-stack
/// raises <see cref="ErrorKind.CircularLoad"/>.
/// </summary>
public sealed class ScriptLoader
{
    private readonly IFileSystem _files; // seam: real disk in prod, in-memory in tests

    public ScriptLoader(IFileSystem? files = null) => _files = files ?? FileSystem.Default;

    /// <summary>Loads <paramref name="path"/> into <paramref name="session"/>.</summary>
    public LoadResult Load(string path, Session session) =>
        Load(path, session, ImmutableHashSet<string>.Empty);

    // loadStack holds canonical full paths currently being loaded (circular-load guard).
    private LoadResult Load(string path, Session session, ImmutableHashSet<string> loadStack)
    {
        var full = _files.GetFullPath(path);

        if (loadStack.Contains(full))
        {
            throw new CalcError(
                ErrorKind.CircularLoad, SourceSpan.None,
                $"circular load detected: '{path}' is already being loaded");
        }

        if (!HasCalcExtension(path))
        {
            throw new CalcError(
                ErrorKind.UnsupportedFormat, SourceSpan.None,
                $"unsupported file type '{Path.GetExtension(path)}'; expected .calc",
                hint: "CSV and JSON loading arrive in a later release");
        }

        if (!_files.Exists(full))
        {
            throw new CalcError(
                ErrorKind.FileNotFound, SourceSpan.None, $"file '{path}' not found");
        }

        var source = _files.ReadAllText(full);
        return Execute(source, session);
    }

    // Execute statement-by-statement so a mid-file error yields a partial "K of N" result.
    private static LoadResult Execute(string source, Session session) { /* see below */ }
}
```

The loader executes the file by splitting into top-level statements and feeding each to
`Session.Evaluate`, diffing `session.Bindings` names before/after to collect introduced
names, and stopping at the first `SessionResult.Error`. The exact statement split reuses
the existing lex/parse path (a parse error over the whole file is the "stopped at first
error" case at statement 0). **Decision:** to keep statement-granularity for the partial
count without re-implementing the parser, `Execute` evaluates the **whole file** via one
`Session.Evaluate(source)`; on success it reports all new names; on error it reports the
names bound by the statements that committed before the error. Because `Session.Evaluate`
currently commits only on full success, partial-load granularity requires per-statement
evaluation. We therefore split the source on top-level statement boundaries using the
existing `Lexer`/`Parser` to obtain `Program.Statements`, then re-render/evaluate each
statement through the session. **Simpler, robust alternative chosen:** parse the file once
to a `Program`; for each statement, evaluate it via a new internal
`Session.EvaluateStatement(Expr)` seam (added in Step 2b) that commits one statement and
returns its error; collect names from `Session.Bindings` diffs. See Step 2b.

#### `IFileSystem` seam
```csharp
namespace Calc.IO;

/// <summary>Filesystem operations the loader/watcher depend on, behind a seam so tests
/// can supply in-memory files and deterministic change events.</summary>
public interface IFileSystem
{
    bool Exists(string fullPath);
    string ReadAllText(string fullPath);
    string GetFullPath(string path);
}
```

#### Tests to Write FIRST (RED phase) — `ScriptLoaderTests`
```csharp
[Fact]
public void Load_CalcFileWithBindings_MergesAndReportsNames()
{
    // physics.calc: "let g = 9.80665\nlet h t = g * t"
    var (loader, session) = LoaderOver("physics.calc", "let g = 9.80665\nlet h t = g * t\n");
    var result = loader.Load("physics.calc", session);
    Assert.True(result.Succeeded);
    Assert.Equal(new[] { "g", "h" }, result.Names);
    Assert.Equal("19.6133", session.Evaluate("h 2").Output);   // callable immediately
}

[Fact]
public void Load_MissingFile_RaisesFileNotFound()
{
    var loader = new ScriptLoader(new InMemoryFiles());            // nothing present
    var ex = Assert.Throws<CalcError>(() => loader.Load("nope.calc", new Session()));
    Assert.Equal(ErrorKind.FileNotFound, ex.Kind);
}

[Fact]
public void Load_NonCalcExtension_RaisesUnsupportedFormat()
{
    var (loader, session) = LoaderOver("data.csv", "a,b\n1,2\n");
    var ex = Assert.Throws<CalcError>(() => loader.Load("data.csv", session));
    Assert.Equal(ErrorKind.UnsupportedFormat, ex.Kind);
}

[Fact]
public void Load_SyntaxErrorMidFile_ReturnsPartialResult()
{
    // first binding commits, second line is a parse error
    var (loader, session) = LoaderOver("bad.calc", "let a = 1\nlet b = (2\n");
    var result = loader.Load("bad.calc", session);
    Assert.False(result.Succeeded);
    Assert.Contains("a", result.Names);          // a loaded before the error
    Assert.DoesNotContain("b", result.Names);    // b did not
    Assert.Equal(ErrorKind.Parse, result.Error!.Kind);
}

[Fact]
public void Load_PathAlreadyOnStack_RaisesCircularLoad()
{
    // exercise the guard directly via the internal re-entrant overload
    var (loader, session) = LoaderOver("a.calc", "let x = 1\n");
    var ex = Assert.Throws<CalcError>(
        () => loader.LoadForTest("a.calc", session, alreadyLoading: "a.calc"));
    Assert.Equal(ErrorKind.CircularLoad, ex.Kind);
}
```

#### Impact on Existing Tests
- None. `ScriptLoader`/`LoadResult`/`IFileSystem` are new types in a previously-empty
  project. The new `Calc.IO.Tests` project is additive.

### Step 2b: Add a per-statement evaluation seam to `Session`
**Rationale:** Required for partial-load "K of N" reporting and for diffing introduced
names. Lives in `Calc.Core` (no I/O). Small, additive surface; existing `Evaluate(string)`
is unchanged so all current REPL/session tests keep passing.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | add `BindingNames` and a statement-granular load helper |
| `tests/Calc.Core.Tests/SessionTests.cs` | modify | cover the new helper(s) |

#### New Code (additions to `Session`)
```csharp
/// <summary>The user binding names in this session (excluding <c>ans</c>), name-ordered.
/// Backs the load name-diff without exposing the value model.</summary>
public IReadOnlyList<string> BindingNames =>
    Bindings.Select(b => b.Name).ToList();
```
We reuse the existing public `Evaluate(string)` for committing each statement: the loader
splits the file into statements (via `Lexer`/`Parser` → `Program.Statements`) and submits
them one at a time as source slices, OR — cleaner — the loader calls a new
`Session.LoadProgram(string source)` that evaluates statement-by-statement and returns the
list of committed-then-failed boundaries. **Chosen approach:** add
`Session.EvaluateProgramPartial(string source) -> (IReadOnlyList<string> Output, CalcError? Error)`
that evaluates each top-level statement in order, committing each on success and stopping
at the first failure, so the environment reflects exactly the statements that ran. The
loader diffs `BindingNames` before/after. This keeps all statement-splitting logic inside
`Calc.Core` (which already owns the lexer/parser), and the loader stays a thin file-reading
shell.

```csharp
/// <summary>
/// Evaluates a multi-statement source in order, committing each statement on success and
/// stopping at the first failure (so a partial load leaves the session at the last good
/// statement). Returns any error that halted execution. Used by the script loader to
/// implement "K of N bindings loaded (stopped at first error)".
/// </summary>
public CalcError? LoadSource(string source)
{
    foreach (var statement in ParseStatements(source))   // private: lex + parse the file once
    {
        var error = CommitOne(statement);                // evaluate + advance env, or return error
        if (error is not null) return error;
    }
    return null;
}
```
`CommitOne` mirrors the body of the existing `Evaluate` (lex/parse already done) and pushes
to the undo stack like a normal submission, so `:undo` after a `:load` reverts the load's
last committed statement — consistent with spec §1661 ("Use :undo to revert the load").

#### Tests to Write FIRST (RED phase) — `SessionTests`
```csharp
[Fact]
public void LoadSource_AllValid_BindsEveryNameAndReturnsNoError()
{
    var s = new Session();
    var error = s.LoadSource("let a = 1\nlet b = 2\n");
    Assert.Null(error);
    Assert.Equal(new[] { "a", "b" }, s.BindingNames);
}

[Fact]
public void LoadSource_StopsAtFirstError_LeavesPriorBindings()
{
    var s = new Session();
    var error = s.LoadSource("let a = 1\nlet b = (2\nlet c = 3\n");
    Assert.Equal(ErrorKind.Parse, error!.Kind);
    Assert.Contains("a", s.BindingNames);
    Assert.DoesNotContain("c", s.BindingNames);
}
```

#### Impact on Existing Tests
- None — `Evaluate(string)`, `Bindings`, `Clear`, `TryUndo` are unchanged. New members are
  additive. (If `ParseStatements`/`CommitOne` are extracted by refactoring `Evaluate`'s
  internals, the existing `SessionTests` for `Evaluate` guard the refactor.)

### Step 3: The `:watch` seam (`IFileWatcher` + `FileSystemWatcher` impl)
**Rationale:** Watching is the one asynchronous, hard-to-test part. Isolating it behind an
interface lets the REPL command logic (Step 4) be unit-tested with a fake watcher that
fires synthetic changes, keeping tests deterministic. Depends on nothing from Step 4.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/IFileWatcher.cs` | create | start/stop watching a path; raises a change callback |
| `src/Calc.IO/FileSystemWatcherAdapter.cs` | create | `FileSystemWatcher` impl w/ 100 ms debounce (eng §8.5) |
| `tests/Calc.IO.Tests/FakeFileWatcher.cs` | create | test double that fires changes on demand |

#### New Code (`IFileWatcher.cs`)
```csharp
namespace Calc.IO;

/// <summary>Watches a single file path and invokes a callback when it changes on disk.
/// Behind an interface so the REPL's watch logic is testable without real filesystem
/// timing (engineering §8.5).</summary>
public interface IFileWatcher : IDisposable
{
    /// <summary>Begins watching <paramref name="path"/>; <paramref name="onChanged"/> runs
    /// (debounced) on each write. Replaces any prior watch.</summary>
    void Watch(string path, Action onChanged);

    /// <summary>Stops watching. Idempotent.</summary>
    void Stop();
}
```

#### Impact on Existing Tests
- None — new types.

### Step 4: Wire `:load`/`:reload`/`:watch`/`:unwatch`/`:reset` into the REPL
**Rationale:** This is where IO meets the REPL. It depends on Steps 1–3. The command
dispatcher (`ReplCommands`) is currently a pure static class returning `CommandOutcome`;
`:load` etc. need *arguments* (a file path) and *session-spanning state* (the last-loaded
path, the active watcher). That state cannot live in a static method, so we introduce a
small stateful `LoadController` (in `Calc.Repl`) that `ReplCommands.Dispatch` delegates to,
or — cleaner — move command dispatch to an instance the `ReplEngine` owns.

**Chosen design:** keep `ReplCommands` for the existing argument-less commands, and add an
instance `ScriptCommands` (in `Calc.Repl`) holding the `ScriptLoader`, the current
`IFileWatcher`, the last-loaded path, and the REPL's output writer. `ReplEngine` constructs
one `ScriptCommands` per session and routes `:load`/`:reload`/`:watch`/`:unwatch`/`:reset`
to it; everything else stays with `ReplCommands`. This keeps the pure commands pure and
isolates the stateful, I/O-touching commands.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ScriptCommands.cs` | create | stateful handler for the 5 new commands |
| `src/Calc.Repl/ReplCommands.cs` | modify | recognise the 5 names → route to `ScriptCommands`; extend `:help` |
| `src/Calc.Repl/ReplEngine.cs` | modify | own a `ScriptCommands`; pump watch re-runs to output |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` | create | unit tests with fake fs/watcher |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modify | `:help` now lists the 5 commands |

#### Command semantics
- `:load PATH` → `loader.Load(path, session)`; on success print
  `loaded N bindings: a, b, c` (N = `result.Names.Length`); on partial print the inline
  error then `K of N bindings loaded (stopped at first error)`; remember `path` as
  last-loaded. `CalcError` (file-not-found / unsupported / circular) → print
  `ErrorFormatter.Format(err)` to stderr, REPL continues.
- `:reload` → if no last-loaded path, `Error[runtime] nothing to reload`. Else
  `session.Clear()` then re-run last path (spec §1661: clears prior bindings; does not
  restore pre-load user bindings) and print the fresh `loaded N bindings` line.
- `:watch PATH` → run the file once (like `:load`), then `watcher.Watch(path, rerun)`;
  print `watching PATH (press :unwatch to stop)`. `rerun` does `session.Clear()` +
  re-run + print results to output. Record `path` as the watched/last-loaded path so
  `:reset`/`:reload` target it.
- `:unwatch` → `watcher.Stop()`; print `stopped watching PATH` (or a notice if not
  watching).
- `:reset` → `session.Clear()` then re-run the watched-or-last-loaded file (if any);
  print a `reset` confirmation and the fresh `loaded N bindings` line. With no loaded
  file, just clears (like `:clear`) and prints `reset (no file loaded)`.

#### Argument parsing
`ReplCommands.IsCommand` already detects the `:` prefix. Dispatch currently switches on the
**trimmed whole line**; for argument commands we split on first whitespace: `name = parts[0]`,
`arg = remainder`. Add this to `Dispatch` so `:load foo.calc` routes correctly. The existing
no-arg commands keep matching the exact trimmed string.

#### Tests to Write FIRST (RED phase) — `ScriptCommandsTests`
```csharp
[Fact]
public void Load_ReportsLoadedNamesAndMergesIntoSession()
{
    var (cmds, session) = Over("physics.calc", "let g = 9.80665\nlet h t = g * t\n");
    var outcome = cmds.Load("physics.calc", session);
    Assert.Contains("loaded 2 bindings", outcome.Output);
    Assert.Contains("g", outcome.Output);
    Assert.Equal("19.6133", session.Evaluate("h 2").Output);
}

[Fact]
public void Load_MissingFile_PrintsFileNotFoundAndContinues()
{
    var cmds = OverEmpty();
    var outcome = cmds.Load("nope.calc", new Session());
    Assert.False(outcome.Exit);
    Assert.Contains("file-not-found", outcome.Error);
}

[Fact]
public void Load_SyntaxError_PrintsPartialCountAndDoesNotCrash()
{
    var (cmds, session) = Over("bad.calc", "let a = 1\nlet b = (2\n");
    var outcome = cmds.Load("bad.calc", session);
    Assert.Contains("stopped at first error", outcome.Output + outcome.Error);
}

[Fact]
public void Reload_ClearsPreviousLoadThenReExecutes()
{
    var (cmds, session) = Over("p.calc", "let g = 9.80665\n");
    cmds.Load("p.calc", session);
    var outcome = cmds.Reload(session);
    Assert.Contains("loaded 1 binding", outcome.Output);
    Assert.Equal("9.80665", session.Evaluate("g").Output);
}

[Fact]
public void Reset_ClearsUserBindingsThenReRunsLoadedFile()
{
    var (cmds, session) = Over("p.calc", "let g = 9.80665\n");
    cmds.Load("p.calc", session);
    session.Evaluate("let scratch = 42");      // user binding not in the file
    cmds.Reset(session);
    Assert.Equal(ErrorKind.Undefined, session.Evaluate("scratch").Error!.Kind); // cleared
    Assert.Equal("9.80665", session.Evaluate("g").Output);                       // re-run
}

[Fact]
public void Watch_ThenUnwatch_AnnouncesAndReRunsOnChange()
{
    var watcher = new FakeFileWatcher();
    var (cmds, session) = Over("p.calc", "let g = 1\n", watcher);
    var w = cmds.Watch("p.calc", session);
    Assert.Contains("watching p.calc", w.Output);
    watcher.FireChange();                       // synthetic save
    Assert.Equal("1", session.Evaluate("g").Output);
    var u = cmds.Unwatch();
    Assert.Contains("stopped watching p.calc", u.Output);
}
```

#### Impact on Existing Tests
- `ReplCommandsTests.Dispatch_Help_ListsCommands` — still passes (it only asserts the old
  commands are present); we **add** asserts that `:load`/`:watch`/`:reset` appear, so the
  test is extended, not broken.
- `Dispatch` signature: existing no-arg commands are unaffected; the new first-token split
  must not change behaviour for `:vars`/`:clear`/`:undo`/`:quit`/`:help` (no args → split
  yields the same name). A regression test confirms `:vars` with trailing spaces still works.

### Step 5: Update CLI `--help` text and the REPL `:help` text
**Rationale:** Completeness contract — help must claim only what ships, and must now list
the five new commands. Pure text; outermost layer.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | add the 5 commands to the `--help` REPL-commands paragraph |
| `src/Calc.Repl/ReplCommands.cs` | modify | extend `HelpText()` (done in Step 4) |

#### New Code (Program.cs help excerpt)
```
REPL commands (type at the prompt): :help, :vars, :clear, :undo, :quit,
:load FILE (run a .calc script into the session), :reload (re-run the last loaded file),
:watch FILE / :unwatch (re-run on change), :reset (clear bindings and re-run the file).
```

#### Impact on Existing Tests
- `CliTests.Cli_Help_DocumentsReplCommands` still passes (asserts `:vars`, `:undo`); we add
  a new assertion-bearing test in Step 6 for `:load`.

### Step 6: Integration tests + `testdata/physics.calc` fixture + smoke
**Rationale:** The Definition of Done requires an integration test exercising the real
binary with a `testdata/*.calc` fixture, matching the two observable commands. Outermost,
end-to-end layer.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `testdata/physics.calc` | create | `let g = 9.80665` and `let h t = g * t` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | `:load`/`:reset` end-to-end + help test |
| `smoke/run.sh` | modify | add a `:load` smoke assertion |

#### Fixture (`testdata/physics.calc`)
```
let g = 9.80665
let h t = g * t
```

#### Tests to Write FIRST (RED phase) — `CliTests`
```csharp
[Fact]
public void Cli_Repl_LoadCalcScript_BindingsCallable_Exit0()
{
    var result = RunCliWithStdin(":load testdata/physics.calc\nh 2\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("loaded 2 bindings", result.Stdout);
    Assert.Contains("19.6133", result.Stdout);
}

[Fact]
public void Cli_Repl_LoadThenReset_ReRunsFile_Exit0()
{
    var result = RunCliWithStdin(":load testdata/physics.calc\n:reset\ng\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("9.80665", result.Stdout);
}

[Fact]
public void Cli_Repl_LoadMissingFile_PrintsErrorAndContinues_Exit0()
{
    var result = RunCliWithStdin(":load no_such_file.calc\n2 + 2\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("file-not-found", result.Stderr);
    Assert.Contains("4", result.Stdout);
}

[Fact]
public void Cli_Help_DocumentsLoadAndWatch()
{
    var result = RunCli("--help");
    Assert.Contains(":load", result.Stdout);
    Assert.Contains(":watch", result.Stdout);
}
```

**Working-directory note:** the integration tests resolve `calc.dll` from the repo root but
launch `dotnet` with the *test process's* working directory. `:load testdata/physics.calc`
is resolved relative to the launched process's cwd. To make the relative path deterministic,
the new tests pass an **absolute** fixture path computed from the repo root (reuse the
`Calc.sln`-walk in `CliDllPath()` to locate the repo root, then `Path.Combine(root,
"testdata", "physics.calc")`), feeding `":load " + absPath`. The observable's literal
relative command is documented; the test uses the absolute form to avoid cwd flakiness.

#### Impact on Existing Tests
- None broken; all additions. The smoke assertion is additive.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | `KindToken_NewLoadKinds_*` | new | add Theory |
| `tests/Calc.Core.Tests/SessionTests.cs` | `LoadSource_*`, `BindingNames` | new | add tests |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | all | new file/project | create |
| `tests/Calc.IO.Tests/*` (FakeFileWatcher, InMemoryFiles) | — | new | create helpers |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` | all | new | create |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `Dispatch_Help_ListsCommands` | extend | add `:load`/`:watch`/`:reset` asserts |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Repl_Load*`, `Cli_Help_DocumentsLoadAndWatch` | new | add tests |
| Existing `SessionTests`, `ReplEngineTests`, all evaluator/lexer tests | — | none | unchanged |

## Risks and Edge Cases
- **Risk: `:watch` flakiness in CI.** `FileSystemWatcher` timing is nondeterministic →
  **Mitigation:** all watch *logic* tested via `FakeFileWatcher` (synchronous synthetic
  change); the real adapter has only the 100 ms-debounce wiring (eng §8.5) and is not
  asserted in CI timing-sensitively. Integration tests assert the announcement lines, not
  the asynchronous re-run.
- **Risk: relative-path cwd ambiguity** in integration tests → **Mitigation:** tests feed
  an absolute fixture path derived from the repo root; the observable's relative form is
  documented but not asserted against an unknown cwd.
- **Risk: `:reset`/`:reload` clearing semantics.** Spec §1661 says reload does *not*
  restore pre-load user bindings → **Handling:** implement as `session.Clear()` + re-run;
  document this explicitly; `:undo` still reverts the last committed statement (the load
  pushes undo entries via the normal commit path).
- **Edge case: partial load name reporting.** A file that errors mid-way must report only
  the names that committed → **Handling:** `Session.LoadSource` commits statement-by-
  statement and stops at the first error; the loader diffs `BindingNames` before/after.
- **Edge case: empty `.calc` file / comment-only file** → `loaded 0 bindings` (no names),
  exit clean. Covered by a `ScriptLoaderTests` case.
- **Edge case: a `let` that shadows an existing user binding via load** → reported as a
  changed name (it appears in the after-set); shadowing is the spec'd behaviour (§1661).
- **Edge case: file with a runtime error (e.g. `1/0`) mid-file** → same partial path as a
  parse error; `LoadResult.Error.Kind == DivisionByZero`; "K of N ... stopped at first
  error". Covered.
- **Edge case: `Calc.Core` boundary.** The loader's file read lives in `Calc.IO`; the new
  `Session.LoadSource`/`BindingNames` use only the existing in-memory lexer/parser/evaluator
  — **no I/O added to `Calc.Core`.** Verified against the module-boundary rule.
- **Edge case: `:load` with no path argument** → `Error[runtime] :load requires a file
  path`. Covered by a `ScriptCommandsTests` case.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (from the task YAML):
```bash
printf ':load testdata/physics.calc\nh 2\n:quit\n' | dotnet run --project src/Calc.Cli -- --repl
# → "loaded 2 bindings: g, h" then "19.6133"

printf ':load testdata/physics.calc\n:reset\ng\n:quit\n' | dotnet run --project src/Calc.Cli -- --repl
# → re-runs the file, prints "9.80665"
```
