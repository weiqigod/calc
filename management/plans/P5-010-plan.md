# Implementation Plan: P5-010

## Overview
Run the optional REPL startup script `$XDG_CONFIG_HOME/calc/init.calc` (spec §15) once at REPL start so its `let`-bindings and function definitions are in scope on the first prompt. A missing file is silent; a parse/runtime error prints a single non-fatal `Warning[init]` line to stderr and the REPL still opens. The startup script is REPL-only — it never runs for `-e`/`-f`/piped batch input.

## Task Details
- **ID:** P5-010
- **Title:** Startup script: run init.calc on REPL start
- **Phase:** P5: Polish and Configuration
- **Priority:** 3
- **Complexity:** low

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P5-009 | config.toml parsing (introduces XDG config-path resolver) | done |

## Architectural Decisions

1. **Hook location: `Calc.Repl.ReplEngine.Run()`, not `Calc.Cli/Program.cs`.** The live `Session` is created and owned inside `ReplEngine.Run()` (line 90); `Program.RunRepl` only builds the engine and never touches the session, so it has no seam to inject init.calc bindings. Running init.calc inside `ReplEngine.Run()` (immediately after `ApplySettings`, before the loop) is the only place the live session exists.
2. **Module boundaries preserved.** File I/O for init.calc lives in `Calc.IO`: path resolution via a new `ConfigLoader.ResolveInitScriptPath()`, file reading + evaluation via the existing `ScriptLoader.Load(path, session)`. `Calc.Core` stays zero-I/O. `Calc.Repl` orchestrates (it already references `Calc.IO`). `Calc.Cli` stays the thin entry point (docs change only).
3. **REPL-only gating is structural, not a branch.** Only `ReplEngine.Run()` runs init.calc, and only `RunRepl`/`RunReplWithSettings` build a `ReplEngine`. Batch paths (`-e`/`-f`/piped) never construct a `ReplEngine`, so init.calc is structurally impossible in batch (behavior 6) with no extra conditional.
4. **Failure UX:** reuse `ScriptLoader`'s evaluation path. A script error returned in `LoadResult.Error`, plus file-level `CalcError` throws and `IOException`/`UnauthorizedAccessException`, all collapse to one `Warning[init] init.calc: <ErrorFormatter.Format(err)>` line on stderr. The REPL always opens; exit code is unchanged. Silent on success (no startup noise — completeness contract).
5. **`:reset`/`:clear` semantics are PINNED, not changed (task OUT-of-scope).** init.calc bindings are ordinary session bindings: `:clear` and `:reset` both remove them; `:reset` does **not** re-run init.calc (it only re-runs a path set by `:load`/`:watch`, which init.calc bypasses). Locked by tests; documented in `--help`.

## Authoritative Behaviour (spec §15)

`calc-unified-spec.md:1851-1852`:
```
- Config: `$XDG_CONFIG_HOME/calc/config.toml`
- Startup: `$XDG_CONFIG_HOME/calc/init.calc` (runs on REPL start)
```
The spec pins the path and "runs on REPL start." Non-fatal-failure, REPL-only gating, and silent-on-success are specified by the task behaviors (3/4/6) and the completeness contract ("starts without errors … does not emit warnings about missing configuration"). `calc-engineering-design.md` adds no further init.calc detail.

## Code Exploration Findings

- **XDG resolver (P5-009):** `Calc.IO.ConfigLoader.ResolvePath()` (`src/Calc.IO/ConfigLoader.cs:16-27`) hard-codes the `"config.toml"` segment. It exposes no reusable dir primitive, so the `…/calc` directory logic must be extracted and an `init.calc` sibling added.
- **ScriptLoader:** `public LoadResult Load(string path, Session session)` (`src/Calc.IO/ScriptLoader.cs:38`). For `.calc` it runs statement-by-statement, committing each on success and stopping at the first error, returning that error in `LoadResult.Error` (NOT thrown). It **throws** `CalcError` only for file-level conditions: `CircularLoad`, `UnsupportedFormat`, `FileNotFound`. Constructor `ScriptLoader(IFileSystem? files = null)`.
- **LoadResult:** `sealed record LoadResult(ImmutableArray<string> Names, CalcError? Error, …)` (`src/Calc.IO/LoadResult.cs:37`). `Error` is the first error that halted a partial load, or `null`. `Succeeded => Error is null`.
- **Session:** bindings/functions persist in `_environment`; `let` survives across calls. No separate provenance for init.calc bindings (they land in the same environment as user `let`s). `Clear()` wipes everything.
- **ReplEngine:** `Session` created inside `Run()` (`src/Calc.Repl/ReplEngine.cs:90-91`). `_fileSystem` (`IFileSystem`, defaults to `FileSystem.Default`) already available (line 84). Insert hook after line 91.
- **`:reset`/`:clear` actual semantics:** `:clear` → `session.Clear()` (wipes all incl. init.calc). `:reset` → `session.Clear()` then re-runs `_lastLoadedPath` only if a `:load`/`:watch` set it; init.calc bypasses that, so `:reset` prints `"reset (no file loaded)"` and does not re-run init.calc.
- **`ErrorFormatter.Format(CalcError)`** exists at `src/Calc.Core/Errors/ErrorFormatter.cs:26`. `CalcWarning(string Kind, string Message)` → `ToString()` = `Warning[{Kind}] {Message}` (`src/Calc.Core/Errors/CalcWarning.cs`).
- **Test seam:** `Calc.TestSupport.InMemoryFiles : IFileSystem` (`Add(path,content)`, `Exists`, `ReadAllText`, `GetFullPath`) is already used in `ReplEngineTests.cs:293`. An empty `InMemoryFiles()` makes init.calc structurally absent (its real-disk path is not in the map → `Exists` false → silent no-op).
- **Integration harness:** `tests/Calc.Integration.Tests/CliTests.cs` — `RunCliWithConfig(...)` (line 3761) writes `$tmp/calc/config.toml`, sets `XDG_CONFIG_HOME=$tmp`, launches `calc.dll`, cleans up in `finally`. Needs a sibling that writes `init.calc`. Fixture `testdata/physics.calc` already contains `let g = 9.80665` and `let h t = g * t`.

## Implementation Steps

### Step 1: Add `ConfigLoader.ResolveInitScriptPath()` (Calc.IO)
**Rationale:** Smallest blast radius — a pure path helper with no callers yet. One source of truth for the calc config dir; init.calc resolves identically to config.toml.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/ConfigLoader.cs` | modify | Extract `…/calc` dir into a private helper; add public `ResolveInitScriptPath()` |
| `tests/Calc.IO.Tests/ConfigLoaderTests.cs` | modify | Add resolver tests (RED) |

#### Current Code
```csharp
public static string ResolvePath()
{
    // Fully-qualified to avoid clash with Calc.Core.Evaluation.Environment.
    var configHome = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
    if (string.IsNullOrEmpty(configHome))
    {
        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        configHome = System.IO.Path.Combine(home, ".config");
    }

    return System.IO.Path.Combine(configHome, "calc", "config.toml");
}
```

#### New Code
```csharp
public static string ResolvePath() =>
    System.IO.Path.Combine(ResolveCalcConfigDir(), "config.toml");

/// <summary>Resolves <c>$XDG_CONFIG_HOME/calc/init.calc</c> (the REPL startup script,
/// spec §15) with the same <c>~/.config</c> fallback as <see cref="ResolvePath"/>.</summary>
public static string ResolveInitScriptPath() =>
    System.IO.Path.Combine(ResolveCalcConfigDir(), "init.calc");

// "$XDG_CONFIG_HOME/calc" with the ~/.config fallback. Shared by ResolvePath and
// ResolveInitScriptPath so config.toml and init.calc always resolve in the same dir.
private static string ResolveCalcConfigDir()
{
    // Fully-qualified to avoid clash with Calc.Core.Evaluation.Environment.
    var configHome = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
    if (string.IsNullOrEmpty(configHome))
    {
        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        configHome = System.IO.Path.Combine(home, ".config");
    }

    return System.IO.Path.Combine(configHome, "calc");
}
```

#### Tests to Write FIRST (RED phase)
Mirror the existing env save/restore pattern in `ConfigLoaderTests.cs`.
```csharp
[Fact]
public void ResolveInitScriptPath_UsesXdgConfigHome_WhenSet()
{
    var prev = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
    try
    {
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine("custom", "cfg"));
        var path = ConfigLoader.ResolveInitScriptPath();
        Assert.Equal(Path.Combine("custom", "cfg", "calc", "init.calc"), path);
    }
    finally { Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", prev); }
}

[Fact]
public void ResolveInitScriptPath_FallsBackToHomeConfig_WhenUnset()
{
    var prev = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
    try
    {
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", null);
        var path = ConfigLoader.ResolveInitScriptPath();
        Assert.EndsWith(Path.Combine(".config", "calc", "init.calc"), path);
    }
    finally { Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", prev); }
}

[Fact]
public void ResolvePath_Unchanged_StillReturnsConfigToml()  // regression for the refactor
{
    var prev = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
    try
    {
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine("custom", "cfg"));
        Assert.Equal(Path.Combine("custom", "cfg", "calc", "config.toml"), ConfigLoader.ResolvePath());
    }
    finally { Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", prev); }
}
```

#### Impact on Existing Tests
- None. `ResolvePath()` output is byte-identical after the refactor.

---

### Step 2: Isolate existing REPL unit tests from real disk
**Rationale:** Must land BEFORE Step 3's behaviour, or adding the init.calc probe to `Run()` makes every existing `ReplEngineTests` case read a developer's real `~/.config/calc/init.calc`. Injecting an empty `InMemoryFiles()` into the shared helper keeps existing assertions byte-identical (empty map → `Exists` false → silent no-op).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modify | Inject `InMemoryFiles()` into the shared `Run(string)` helper |

#### Current Code (`ReplEngineTests.cs:14-21`)
```csharp
private static (string Out, string Err, int Code, List<string> History) Run(string input)
{
    var output = new StringWriter();
    var error = new StringWriter();
    var history = new RecordingHistory();
    var code = new ReplEngine(new StringReader(input), output, error, history).Run();
    return (output.ToString(), error.ToString(), code, history.Lines);
}
```

#### New Code
```csharp
private static (string Out, string Err, int Code, List<string> History) Run(string input)
{
    var output = new StringWriter();
    var error = new StringWriter();
    var history = new RecordingHistory();
    // P5-010: inject an empty in-memory filesystem so the new init.calc probe in
    // ReplEngine.Run() never reads a developer's real ~/.config/calc/init.calc.
    var code = new ReplEngine(new StringReader(input), output, error, history,
        CalcSettings.Default, interactive: false, fileSystem: new InMemoryFiles()).Run();
    return (output.ToString(), error.ToString(), code, history.Lines);
}
```
(`InMemoryFiles` is already available in this assembly via `TestHelpers.cs` global using; `CalcSettings` via `Calc.Core.Evaluation`.)

#### Impact on Existing Tests
- Every existing `ReplEngineTests` case keeps byte-identical output (empty FS → no init.calc). Verify during execution that no other `Calc.Repl.Tests` path constructs `ReplEngine` with `FileSystem.Default`; `ScriptCommandsTests`/`ReplCommandsTests` mostly call command methods directly and are unaffected.

---

### Step 3: Add `RunInitScript` to `ReplEngine` and wire it into `Run()` (Calc.Repl)
**Rationale:** The core behaviour. Depends on Step 1 (resolver) and Step 2 (test isolation). The hook lives where the live session is, and structurally gates batch out.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplEngine.cs` | modify | Add private `RunInitScript(Session)`; call it after `ApplySettings` |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modify | Add init-script unit tests (RED) |

#### Current Code (`ReplEngine.cs:88-92`)
```csharp
public int Run()
{
    var session = new Session();
    session.ApplySettings(_initialSettings);   // seed config-derived defaults (P5-009)
```

#### New Code
```csharp
public int Run()
{
    var session = new Session();
    session.ApplySettings(_initialSettings);   // seed config-derived defaults (P5-009)

    RunInitScript(session);                     // P5-010: run $XDG_CONFIG_HOME/calc/init.calc
```

New private method (placed near the other private helpers in the class):
```csharp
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
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        // Unreadable/permission-denied init.calc must never crash the REPL.
        _error.WriteLine(new CalcWarning("init", $"init.calc: {ex.Message}"));
    }
}
```
Imports: `Calc.Core.Errors` (line 2, for `CalcWarning`/`ErrorFormatter`/`CalcError`), `Calc.IO` (line 6, for `ConfigLoader`/`ScriptLoader`), `Calc.Core.Evaluation` (line 3, for `Session`) are all already present. `System.IO` types (`IOException`) are in scope via the implicit usings already used elsewhere (line 1 `using System.Text;`); add `using System.IO;` only if the build flags it.

#### Tests to Write FIRST (RED phase)
init.calc resolves via `ConfigLoader.ResolveInitScriptPath()` (env-driven), so unit tests set `XDG_CONFIG_HOME` to a temp dir, write `calc/init.calc`, run the engine with `FileSystem.Default`, and restore env + delete tmp in `finally`. New helper:
```csharp
// Writes $tmp/calc/init.calc, sets XDG_CONFIG_HOME=$tmp, runs the engine with the real
// filesystem, restores env + deletes tmp in finally.
private static (string Out, string Err, int Code) RunWithInit(string input, string initContents)
{
    var tmp = Path.Combine(Path.GetTempPath(), "calc-init-" + Guid.NewGuid().ToString("N"));
    var prev = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
    try
    {
        Directory.CreateDirectory(Path.Combine(tmp, "calc"));
        File.WriteAllText(Path.Combine(tmp, "calc", "init.calc"), initContents);
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", tmp);
        var output = new StringWriter();
        var error = new StringWriter();
        var code = new ReplEngine(new StringReader(input), output, error, new RecordingHistory(),
            CalcSettings.Default, interactive: false, fileSystem: FileSystem.Default).Run();
        return (output.ToString(), error.ToString(), code);
    }
    finally
    {
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", prev);
        try { Directory.Delete(tmp, recursive: true); } catch { /* best effort */ }
    }
}
```
Cases:
```csharp
[Fact] Run_InitScriptBindsG_GResolvesOnFirstPrompt();
    // init "let g = 9.80665"; input "g\n" → output Contains "9.80665" (behavior 1)
[Fact] Run_InitScriptDefinesFunction_CallableOnFirstPrompt();
    // init "let dbl x = x * 2"; input "dbl 5\n" → output Contains "10" (behavior 2)
[Fact] Run_NoInitScript_NoWarning_StartsNormally();
    // XDG_CONFIG_HOME set to empty dir (no init.calc); input "2 + 2\n" → output "4", err empty (behavior 3)
[Fact] Run_InitScriptParseError_WarnsOnceAndReplOpens();
    // init "let ="; input "2 + 2\n" → output Contains "4", err Contains "Warning[init]" (behavior 4)
[Fact] Run_InitScriptRuntimeError_WarnsOnceAndReplOpens();
    // init "1 / 0"; → err Contains "Warning[init]" + division-by-zero, REPL still evaluates "2 + 2"
[Fact] Run_InitScriptPartialError_EarlierBindingsPersist();
    // init "let a = 1\nbogus(\nlet b = 2"; input "a\n" → output Contains "1" (a survives; b does not)
[Fact] Run_InitScriptThenClear_GBecomesUndefined();  // pins behavior 5 (see Step 4)
```

#### Impact on Existing Tests
- None beyond Step 2's helper change (which keeps them byte-identical). The new tests are additive.

---

### Step 4: Pin `:reset`/`:clear` semantics (tests only, no production change)
**Rationale:** behavior 5 requires the chosen semantics be locked. Current behaviour: init.calc bindings are ordinary session bindings; `:clear`/`:reset` remove them, and `:reset` does not re-run init.calc.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modify | Pin `:clear` after init.calc |
| `tests/Calc.Repl.Tests/ScriptCommandsTests.cs` (or ReplEngineTests) | modify | Pin `:reset` after init.calc (no re-run) |

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Run_InitScriptThenClear_GBecomesUndefined()
{
    // init binds g; after :clear, g is gone.
    var (output, error, _) = RunWithInit("g\n:clear\ng\n:quit\n", "let g = 9.80665");
    Assert.Contains("9.80665", output);                 // first 'g' resolves
    Assert.Contains("undefined", output + error);        // second 'g' → Error[undefined]
}

[Fact]
public void Run_InitScriptThenReset_NoLoadedFile_GBecomesUndefined_NoReRun()
{
    // :reset with no prior :load → "reset (no file loaded)"; init.calc is NOT re-run, g is gone.
    var (output, error, _) = RunWithInit("g\n:reset\ng\n:quit\n", "let g = 9.80665");
    Assert.Contains("9.80665", output);
    Assert.Contains("reset", output);                    // "reset (no file loaded)"
    Assert.Contains("undefined", output + error);        // g not re-bound
}
```
(Assertion against `output + error` because the `:quit`/EOF and error routing differ; the executor pins the exact stream during RED. If `:quit` is not a recognized command, replace with EOF — input ending without `:quit` — and drop that token.)

#### Impact on Existing Tests
- None — additive, asserts current behaviour.

---

### Step 5: Documentation (`--help` + CHANGELOG)
**Rationale:** Completeness contract — the binary must describe what it does. DoD requires `--help`/docs note the init.calc startup path (REPL-only).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Extend the `HelpText()` Configuration block with an init.calc paragraph |
| `CHANGELOG.md` | modify | Add a P5-010 entry mirroring P5-009 style |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add `Cli_Help_DocumentsInitScript` (RED) |

#### New Code (help text addition, Configuration block)
```
    Startup script: at REPL start calc runs $XDG_CONFIG_HOME/calc/init.calc (falling
    back to ~/.config/calc/init.calc) if present, so its let-bindings and function
    definitions are available on the first prompt. A parse or runtime error in the
    script prints one Warning[init] line to stderr and the REPL still opens. The
    startup script runs only in the REPL — never for -e, -f, or piped batch input.
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] Cli_Help_DocumentsInitScript();   // --help stdout Contains "init.calc"
```

#### Impact on Existing Tests
- `--help` assertions use `Assert.Contains` → adding text is safe.

---

### Step 6: Integration tests against the real binary (+ fixture wiring)
**Rationale:** DoD requires an integration test with `XDG_CONFIG_HOME` pointed at a fixture init.calc, and a fixture test for first-prompt availability. Largest blast radius (real process), so last.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add `RunCliWithInitScript(...)` helper + behavior tests |

#### New Code (test helper, mirrors `RunCliWithConfig` at line 3761)
```csharp
private static (string Stdout, string Stderr, int ExitCode) RunCliWithInitScript(
    string? initCalcContent, string? stdinContent, params string[] args)
{
    var tempDir = Path.Combine(Path.GetTempPath(), "calc-init-it-" + Guid.NewGuid().ToString("N"));
    try
    {
        if (initCalcContent is not null)
        {
            Directory.CreateDirectory(Path.Combine(tempDir, "calc"));
            File.WriteAllText(Path.Combine(tempDir, "calc", "init.calc"), initCalcContent);
        }
        var startInfo = /* dotnet calc.dll args, RedirectStandardOutput/Error/Input */;
        startInfo.EnvironmentVariables["XDG_CONFIG_HOME"] = tempDir;
        // launch, write stdinContent, read stdout/stderr/exit code (copy RunCliWithConfig body)
    }
    finally { try { Directory.Delete(tempDir, true); } catch { } }
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] Cli_Repl_InitScriptBindsG_GPrints_9p80665();
    // init "let g = 9.80665", stdin "g\n:quit\n", args "--repl" → stdout Contains "9.80665" (OBSERVABLE)
[Fact] Cli_Repl_InitScriptFunction_CallableFirstPrompt();
    // init "let dbl x = x * 2", stdin "dbl 21\n:quit\n", "--repl" → "42" (behavior 2)
[Fact] Cli_Repl_NoInitScript_NoWarning_Exit0();
    // no init.calc, stdin "2 + 2\n:quit\n", "--repl" → stdout "4", stderr empty, exit 0 (behavior 3)
[Fact] Cli_Repl_InitScriptError_WarnsStderr_ReplStillOpens();
    // init "1 / 0", stdin "2 + 2\n:quit\n", "--repl" → stdout "4", stderr Contains "Warning[init]", exit 0 (behavior 4)
[Fact] Cli_Repl_InitThenClear_GUndefined();
    // init binds g, stdin "g\n:clear\ng\n:quit\n", "--repl" → first "9.80665", then "undefined" (behavior 5)
[Fact] Cli_Batch_InitScriptNotRun_E_GUndefined();
    // init "let g = 9.80665", args "-e","g" (no --repl) → Error[undefined], exit 3 (behavior 6)
[Fact] Cli_Batch_InitScriptNotRun_Piped();
    // init "let g = 9.80665", stdin "g\n" (no --repl) → Error[undefined], exit 3 (behavior 6, piped)
```

#### Impact on Existing Tests
- CI has no `~/.config/calc/init.calc` and `XDG_CONFIG_HOME` is unset → existing `--repl` integration tests are unaffected. New tests set `XDG_CONFIG_HOME` explicitly.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | shared `Run(string)` helper | becomes env-sensitive once `Run()` probes init.calc | inject empty `InMemoryFiles()` (Step 2) — keeps output identical |
| `tests/Calc.Repl.Tests/*` (ScriptCommands/ReplCommands) | any direct `new ReplEngine(..., FileSystem.Default)` | env-sensitive | confirm none call `Run()` with real FS; isolate if found |
| `tests/Calc.Cli.Tests` / `Calc.Integration.Tests` | existing `--repl` tests | none (CI has no init.calc, XDG unset) | none |
| `tests/Calc.IO.Tests/ConfigLoaderTests.cs` | existing `ResolvePath` tests | none (output identical) | none |
| golden / core / P5-009 config tests | — | none | none |

## Risks and Edge Cases
- **Risk: real-disk leakage into REPL unit tests** (highest) → **Mitigation:** Step 2 injects an empty `InMemoryFiles()` into the shared helper; init.calc path is absent from the map → silent no-op.
- **Edge: `XDG_CONFIG_HOME` unset** → **Handling:** falls back to `~/.config/calc/init.calc` via `ResolveCalcConfigDir()`, matching config.toml.
- **Edge: missing file** → **Handling:** `_fileSystem.Exists` false → return immediately, no warning (behavior 3, completeness contract).
- **Edge: empty / comments-only file** → **Handling:** `LoadSource` skips blank/comment lines, returns `null` error → silent, no bindings.
- **Edge: parse error / runtime error (`1/0`, undefined name)** → **Handling:** returned in `LoadResult.Error` → one `Warning[init]` line; REPL opens (behavior 4).
- **Edge: `let` then error mid-file** → **Handling:** `LoadSource` commits each statement on success and stops at the first error; earlier `let`s persist (pinned by `Run_InitScriptPartialError_EarlierBindingsPersist`).
- **Edge: permission denied / IO error reading the file** → **Handling:** `RunInitScript` catches `IOException`/`UnauthorizedAccessException` (not just `CalcError`) and emits the same `Warning[init]` line — init.calc never crashes the REPL.
- **Edge: wrong extension** is impossible (path is always `init.calc`); the `catch (CalcError)` arm defensively covers `UnsupportedFormat`.
- **Edge: `load "x.csv"` inside init.calc** → **Handling:** works — `ScriptLoader` wires the relative-path resolver against the init.calc directory. Free, consistent with `:load`.
- **Risk: `:reset`/`:clear` semantics** → **Mitigation:** PINNED in tests (Step 4), not changed (task OUT-of-scope); documented in `--help`.
- **Edge: warning ordering** → config warnings print in `Program.RunRepl` before the engine starts, then init warnings inside `Run()`, then the prompt — clean ordering.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (from task YAML):
```bash
# Create a temp XDG config dir with init.calc, then check g resolves on first prompt.
TMP=$(mktemp -d); mkdir -p "$TMP/calc"; echo 'let g = 9.80665' > "$TMP/calc/init.calc"
printf 'g\n' | XDG_CONFIG_HOME="$TMP" dotnet run --project src/Calc.Cli -- --repl   # prints 9.80665
rm -rf "$TMP"
```
