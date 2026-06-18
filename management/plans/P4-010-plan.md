# Implementation Plan: P4-010

## Overview
Add a `-o FILE` CLI option that routes the final formatted output (text or JSON envelope) to a named file instead of stdout, while keeping warnings and errors on stderr and mapping file-open/write failures to exit code 4. This is a CLI-side wiring slice — the formatters are unchanged.

## Task Details
- **ID:** P4-010
- **Title:** `-o FILE`: write results (text or JSON) to a file instead of stdout
- **Phase:** P4: I/O, Batch, and Data Import
- **Priority:** 3
- **Complexity:** low

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P4-005 | CLI `-f` for data files + shared-scope multi-file batch | done |
| P4-008 | JSON output completeness | done |

## Architectural Decisions

1. **Injection point — a single `TextWriter` resolved in `RunBatch`.** Output is *not* centralized today: `Console.Out.WriteLine` for results appears in four helpers (`RunSessionText`, `RunSessionJson`, `RunSessionTextContinue`, `RunSessionJsonContinue`). Each gains a `TextWriter output` parameter; the result-emitting `Console.Out.WriteLine(...)` calls become `output.WriteLine(...)`. **Warnings and errors keep their literal `Console.Error` calls** — this is what makes behaviors 3 and 6 hold for free.

2. **Open the file before evaluation; catch-and-map open failures to exit 4.** `new StreamWriter(req.Output)` is opened at the top of `RunBatch`; if it throws (`DirectoryNotFoundException`, `UnauthorizedAccessException`, `IOException`, `NotSupportedException`, `SecurityException`) we write a kebab IO error to stderr and `return 4` *before any evaluation runs* (behavior 3 — fail fast). The `StreamWriter` is wrapped in `using` so it is flushed and disposed on every exit path, while the default `Console.Out` path is never disposed.

3. **Error label `Error[io]` as a string literal in `Program.cs`.** The read side already emits IO errors as direct stderr writes with kebab tokens (`Error[file-not-found] ...`, `Error[unsupported-format] ...`) rather than routing a `CalcError` through `ExitCodeFor`. The write side mirrors this: a literal `Error[io] cannot write to '{path}': {ex.Message}`. **No new `ErrorKind` and no `Calc.Core` change** — the zero-I/O boundary is preserved and the closed `ErrorKind` enum is untouched. `file-not-found` would be semantically wrong for a write failure; `io` matches the spec's "IO error" wording (§3, line 119).

4. **`-o` does not mask evaluation exit codes.** The writer changes only *where results land*. `RunBatch`'s existing return values (0/2/3/4) flow through unchanged, so `-o` + `--continue` with errors still returns the first error's exit code (behavior 4). The only new exit-4 source is the file-open failure, which short-circuits before evaluation.

5. **File writing stays in `Calc.Cli`.** `Calc.IO`'s `IFileSystem` exposes only read operations (`GetFullPath`/`Exists`/`ReadAllText`); the existing `-f` read path calls `File.ReadAllText` directly in `Program.cs`. Per the slice scope ("CLI-side wiring"), the `StreamWriter` open belongs in `Calc.Cli`. Adding a write method to `Calc.IO` would be over-engineering for this slice and is not required by any behavior.

## Implementation Steps

### Step 1: Write failing integration tests (RED)
**Rationale:** Lock the observable contract before touching production code; this is the load-bearing slice verification and all DoD items are observable through the real binary.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Append `-o` integration tests using the existing `RunCli` / `RunCliWithStdin` / `SamplePath` / `WriteTemp` harness |

#### Tests to Write FIRST (RED phase)

Add a hermetic temp-path helper inline in each test (`Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ext)`), wrapped in `try/finally { if (File.Exists(out)) File.Delete(out); }`.

```csharp
// behavior 1, observable 1
[Fact]
public void Cli_OutputFile_TextMode_WritesFileAndEmptyStdout_Exit0()
{
    var outPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".txt");
    try
    {
        var (stdout, stderr, exit) = RunCli("-e", "2+2", "-o", outPath);
        Assert.Equal(0, exit);
        Assert.Equal("", stdout.Trim());
        Assert.Equal("", stderr.Trim());
        Assert.Equal("4", File.ReadAllText(outPath).Replace("\r\n", "\n").Trim());
    }
    finally { if (File.Exists(outPath)) File.Delete(outPath); }
}

// behavior 2, observable 2
[Fact]
public void Cli_OutputFile_JsonMode_WritesEnvelope_Exit0()
{
    var outPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
    try
    {
        var (stdout, _, exit) = RunCli("-f", SamplePath("analysis.calc"), "--format", "json", "-o", outPath);
        Assert.Equal(0, exit);
        Assert.Equal("", stdout.Trim());
        var json = File.ReadAllText(outPath);
        Assert.Contains("\"results\"", json);
        Assert.Contains("\"errors\"", json);
    }
    finally { if (File.Exists(outPath)) File.Delete(outPath); }
}

// behavior 3 — bad parent directory
[Fact]
public void Cli_OutputFile_BadDirectory_Exit4()
{
    var outPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "out.txt"); // parent missing
    var (stdout, stderr, exit) = RunCli("-e", "2+2", "-o", outPath);
    Assert.Equal(4, exit);
    Assert.Contains("io", stderr);
    Assert.False(File.Exists(outPath));
}

// behavior 3 — path is a directory
[Fact]
public void Cli_OutputFile_PathIsDirectory_Exit4()
{
    var (_, stderr, exit) = RunCli("-e", "2+2", "-o", Path.GetTempPath());
    Assert.Equal(4, exit);
    Assert.Contains("io", stderr);
}

// behavior 4 — --continue writes results to file, errors to stderr, exit reflects error
[Fact]
public void Cli_OutputFile_Continue_WritesResults_ErrorsToStderr()
{
    var outPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".txt");
    try
    {
        var (stdout, stderr, exit) = RunCliWithStdin("1+1\nundefined_name\n3+3\n", "--continue", "-o", outPath);
        Assert.Equal("", stdout.Trim());
        Assert.Equal("2\n6", File.ReadAllText(outPath).Replace("\r\n", "\n").Trim());
        Assert.Contains("undefined", stderr);
        Assert.Equal(3, exit);
    }
    finally { if (File.Exists(outPath)) File.Delete(outPath); }
}

// behavior 6 — warnings go to stderr, not the file
[Fact]
public void Cli_OutputFile_TextMode_WarningsToStderrNotFile()
{
    var outPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".txt");
    try
    {
        var (_, stderr, exit) = RunCli("-e", "let sin x = x + 1; sin 2", "-o", outPath);
        Assert.Equal(0, exit);
        var fileText = File.ReadAllText(outPath);
        Assert.Equal("3", fileText.Replace("\r\n", "\n").Trim());
        Assert.DoesNotContain("Warning", fileText);
        Assert.Contains("Warning", stderr);
    }
    finally { if (File.Exists(outPath)) File.Delete(outPath); }
}

// edge case — overwrite/truncate an existing file
[Fact]
public void Cli_OutputFile_OverwritesExistingFile()
{
    var outPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".txt");
    try
    {
        File.WriteAllText(outPath, "stale stale stale");
        var (_, _, exit) = RunCli("-e", "2+2", "-o", outPath);
        Assert.Equal(0, exit);
        Assert.Equal("4", File.ReadAllText(outPath).Replace("\r\n", "\n").Trim());
    }
    finally { if (File.Exists(outPath)) File.Delete(outPath); }
}

// edge case — binding-only program creates an (empty) file, empty stdout
[Fact]
public void Cli_OutputFile_EmptyResult_CreatesEmptyFile()
{
    var outPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".txt");
    try
    {
        var (stdout, _, exit) = RunCli("-e", "let x = 5", "-o", outPath);
        Assert.Equal(0, exit);
        Assert.Equal("", stdout.Trim());
        Assert.True(File.Exists(outPath));
        Assert.Equal("", File.ReadAllText(outPath).Trim());
    }
    finally { if (File.Exists(outPath)) File.Delete(outPath); }
}

// behavior 5 — no -o leaves stdout behavior unchanged (explicit guard)
[Fact]
public void Cli_NoOutputFlag_GoesToStdout_Unchanged()
{
    var (stdout, _, exit) = RunCli("-e", "2+2");
    Assert.Equal(0, exit);
    Assert.Equal("4", stdout.Trim());
}

// DoD — help documents -o
[Fact]
public void Cli_Help_DocumentsOutputFlag()
{
    var (stdout, _, exit) = RunCli("--help");
    Assert.Equal(0, exit);
    Assert.Contains("-o", stdout);
}

// edge — missing argument for -o
[Fact]
public void Cli_OutputFile_MissingArgument_Exit2()
{
    var (_, stderr, exit) = RunCli("-e", "2+2", "-o");
    Assert.Equal(2, exit);
    Assert.Contains("-o", stderr);
}
```

#### Impact on Existing Tests
- None. These are new test methods. The `--continue`/warning-text fixtures (`let sin x = ...`, `undefined_name`) follow patterns already used by existing continue/warning tests in `CliTests.cs`.

> Note: `Cli_OutputFile_TextMode_WarningsToStderrNotFile` assumes redefining `sin` emits a shadow warning to stderr. If the exact warning text/kind differs, the test will adjust the `Assert.Contains("Warning", ...)` token during the RED→GREEN loop; the load-bearing assertion is that the warning is on stderr and absent from the file.

### Step 2: Add `-o` to the parser and `CliRequest`
**Rationale:** A struct field plus one switch arm — isolated, compiles independently, and changes no behavior until wired in Steps 3–4.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add `-o` case to `ParseArgs`; add trailing `string? Output` field to `CliRequest`; pass it in the constructor |

#### Current Code
```csharp
// ParseArgs locals (lines 73-79)
    var showExpr = false;
    var cont = false;

// --continue case (lines 165-167)
            case "--continue":
                cont = true;
                break;

// constructor (line 174)
    return (new CliRequest(expr, files, format, precision, notation, showExpr, cont), null);

// CliRequest record (lines 611-619)
readonly record struct CliRequest(
    string? Expr,
    List<string> Files,
    OutputFormat Format,
    int Precision,
    NotationMode Notation,
    bool ShowExpr,
    bool Continue);
```

#### New Code
```csharp
// ParseArgs locals — add output
    var showExpr = false;
    var cont = false;
    string? output = null;

// new case (place after --continue)
            case "-o":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for -o; try --help");
                }

                output = args[++i];
                break;

// constructor — append output
    return (new CliRequest(expr, files, format, precision, notation, showExpr, cont, output), null);

// CliRequest record — append trailing nullable field
readonly record struct CliRequest(
    string? Expr,
    List<string> Files,
    OutputFormat Format,
    int Precision,
    NotationMode Notation,
    bool ShowExpr,
    bool Continue,
    string? Output);   // -o target; null = stdout
```

#### Impact on Existing Tests
- None. The single `new CliRequest(...)` call site is updated in the same change; all parse-error arms use `default` (a struct), unaffected by the new field.

### Step 3: Thread a `TextWriter` through the result-emitting helpers
**Rationale:** Mechanical signature change that converts scattered `Console.Out` result writes into an injected seam. Default behavior is unchanged because the caller passes `Console.Out` by default.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add `TextWriter output` parameter to the four `RunSession*` helpers; replace result-emitting `Console.Out.WriteLine` with `output.WriteLine`; leave `Console.Error` calls untouched |

#### Current Code
```csharp
static int RunSessionText(Session session, string source, int precision, NotationMode notation)
{
    var r = session.Evaluate(source, precision, notation);
    if (r.Error is { } err)
    {
        Console.Error.WriteLine(ErrorFormatter.Format(err));
        return ExitCodeFor(err.Kind);
    }

    foreach (var w in r.SafeWarnings)
    {
        Console.Error.WriteLine(w.ToString());
    }

    if (r.Output.Length > 0)
    {
        Console.Out.WriteLine(r.Output);
    }

    return 0;
}

static int RunSessionJson(Session session, string source, int precision, bool showExpr,
    NotationMode notation = NotationMode.Auto)
{
    var jr = session.EvaluateJson(source, precision, showExpr, notation);
    Console.Out.WriteLine(JsonOutputFormatter.Format(jr));
    return jr.Error is { } e ? ExitCodeFor(e.Kind) : 0;
}

static int RunSessionTextContinue(Session session, string source, int precision, NotationMode notation)
{
    var r = session.EvaluateContinue(source, precision, notation);
    foreach (var w in r.SafeWarnings) Console.Error.WriteLine(w.ToString());
    foreach (var o in r.Outputs)
    {
        if (o.Length > 0) Console.Out.WriteLine(o);
    }

    foreach (var e in r.Errors) Console.Error.WriteLine(ErrorFormatter.Format(e));
    return r.Errors.IsDefaultOrEmpty ? 0 : ExitCodeFor(r.Errors[0].Kind);
}

static int RunSessionJsonContinue(Session session, string source, int precision, bool showExpr,
    NotationMode notation = NotationMode.Auto)
{
    var jr = session.EvaluateJsonContinue(source, precision, showExpr, notation);
    Console.Out.WriteLine(JsonOutputFormatter.Format(jr));
    return jr.SafeErrors.IsDefaultOrEmpty ? 0 : ExitCodeFor(jr.SafeErrors[0].Kind);
}
```

#### New Code
```csharp
static int RunSessionText(Session session, string source, int precision, NotationMode notation,
    TextWriter output)
{
    var r = session.Evaluate(source, precision, notation);
    if (r.Error is { } err)
    {
        Console.Error.WriteLine(ErrorFormatter.Format(err));
        return ExitCodeFor(err.Kind);
    }

    foreach (var w in r.SafeWarnings)
    {
        Console.Error.WriteLine(w.ToString());
    }

    if (r.Output.Length > 0)
    {
        output.WriteLine(r.Output);
    }

    return 0;
}

static int RunSessionJson(Session session, string source, int precision, bool showExpr,
    NotationMode notation, TextWriter output)
{
    var jr = session.EvaluateJson(source, precision, showExpr, notation);
    output.WriteLine(JsonOutputFormatter.Format(jr));
    return jr.Error is { } e ? ExitCodeFor(e.Kind) : 0;
}

static int RunSessionTextContinue(Session session, string source, int precision, NotationMode notation,
    TextWriter output)
{
    var r = session.EvaluateContinue(source, precision, notation);
    foreach (var w in r.SafeWarnings) Console.Error.WriteLine(w.ToString());
    foreach (var o in r.Outputs)
    {
        if (o.Length > 0) output.WriteLine(o);
    }

    foreach (var e in r.Errors) Console.Error.WriteLine(ErrorFormatter.Format(e));
    return r.Errors.IsDefaultOrEmpty ? 0 : ExitCodeFor(r.Errors[0].Kind);
}

static int RunSessionJsonContinue(Session session, string source, int precision, bool showExpr,
    NotationMode notation, TextWriter output)
{
    var jr = session.EvaluateJsonContinue(source, precision, showExpr, notation);
    output.WriteLine(JsonOutputFormatter.Format(jr));
    return jr.SafeErrors.IsDefaultOrEmpty ? 0 : ExitCodeFor(jr.SafeErrors[0].Kind);
}
```

> The JSON helpers drop their `NotationMode notation = NotationMode.Auto` default-argument value because a non-defaulted `TextWriter` parameter cannot follow an optional one. All call sites (in `RunBatch`) already pass `req.Notation` explicitly, so removing the default is safe.

#### Impact on Existing Tests
- None. These are `static` local helpers in the top-level `Program.cs`; nothing outside `RunBatch` references them. Call sites are updated together in Step 4.

### Step 4: Resolve the writer in `RunBatch` and map open failures to exit 4
**Rationale:** `RunBatch` is the only place that knows `req.Output` and dispatches to all four helpers; centralizing the open/dispose here guarantees flush-on-every-path and confines the error mapping to one spot.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Split `RunBatch` into a thin opener (`RunBatch`) and the existing body (`RunBatchTo(in CliRequest, TextWriter)`); thread `output` into all four `RunSession*` calls |

#### Current Code
```csharp
static int RunBatch(in CliRequest req)
{
    var loader = new ScriptLoader();       // real filesystem
    var session = new Session();
    // ... existing body, with calls like:
    //   RunSessionTextContinue(session, text, req.Precision, req.Notation)
    //   RunSessionText(session, text, req.Precision, req.Notation)
    //   RunSessionJsonContinue(session, jsonProgram, req.Precision, req.ShowExpr, req.Notation)
    //   RunSessionJson(session, jsonProgram, req.Precision, req.ShowExpr, req.Notation)
}
```

#### New Code
```csharp
// Thin opener: resolve the output writer, map open failures to exit 4, ensure disposal.
static int RunBatch(in CliRequest req)
{
    if (req.Output is null)
    {
        return RunBatchTo(req, Console.Out);   // default: stdout, do NOT dispose
    }

    StreamWriter writer;
    try
    {
        writer = new StreamWriter(req.Output);   // create/truncate, UTF-8 no BOM
    }
    catch (Exception ex) when (ex is DirectoryNotFoundException
        or UnauthorizedAccessException or IOException
        or NotSupportedException or System.Security.SecurityException)
    {
        Console.Error.WriteLine($"Error[io] cannot write to '{req.Output}': {ex.Message}");
        return 4;
    }

    using (writer)                               // flush + dispose on every exit path
    {
        return RunBatchTo(req, writer);
    }
}

// Existing batch body, now writing results through `output`.
static int RunBatchTo(in CliRequest req, TextWriter output)
{
    // ... unchanged body, but every RunSession* call gains `output` as its last argument:
    //   RunSessionTextContinue(session, text, req.Precision, req.Notation, output)
    //   RunSessionText(session, text, req.Precision, req.Notation, output)
    //   RunSessionJsonContinue(session, jsonProgram, req.Precision, req.ShowExpr, req.Notation, output)
    //   RunSessionJson(session, jsonProgram, req.Precision, req.ShowExpr, req.Notation, output)
    // The data-file read errors / unsupported-format `return 4`s stay on Console.Error (they precede any result writing).
}
```

#### Impact on Existing Tests
- None. `RunBatch` keeps its public `(in CliRequest)` signature so the dispatch in `Execute` is unchanged. The four `RunSession*` call sites are updated within `RunBatchTo`.

### Step 5: Update `--help`
**Rationale:** DoD requires `-o FILE` documented; `Cli_Help_DocumentsOutputFlag` asserts it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add `-o FILE` to the `Usage:` and `Options:` sections of `HelpText()` |

#### Current Code
```
    Usage:
      calc -e <expression>    Evaluate <expression> and print the result
      calc -f FILE            Load a .calc/.csv/.tsv/.json file (repeatable; shared scope)
      ...

    Options:
      -e <expression>         Expression to evaluate (may follow -f files)
      -f FILE                 Load a .calc script or .csv/.tsv/.json data file; repeat to
                              chain files in one shared scope (data files add named columns/
                              bindings; -e and piped stdin run last in that scope)
```

#### New Code
```
    Usage:
      calc -e <expression>    Evaluate <expression> and print the result
      calc -f FILE            Load a .calc/.csv/.tsv/.json file (repeatable; shared scope)
      calc -o FILE            Write results to FILE instead of stdout
      ...

    Options:
      -e <expression>         Expression to evaluate (may follow -f files)
      -f FILE                 Load a .calc script or .csv/.tsv/.json data file; repeat to
                              chain files in one shared scope (data files add named columns/
                              bindings; -e and piped stdin run last in that scope)
      -o FILE                 Write results to FILE instead of stdout (text or JSON per
                              --format); warnings and errors still go to stderr
```

#### Impact on Existing Tests
- A help-text snapshot/contains test, if one exists, may need a new expected substring. The plan adds `Cli_Help_DocumentsOutputFlag` which asserts only `Contains("-o")`, so it is satisfied. No exact-match help test exists for the Options block (verified: existing help tests assert specific substrings, not the full block).

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | 11 new `-o` tests (Step 1) | new | add |
| `tests/Calc.Golden.Tests/*` | — | none | formatters unchanged; goldens call Session/JsonOutputFormatter directly, never the `-o` CLI path |
| `tests/Calc.Core.Tests/*` | — | none | no Core change |
| `tests/Calc.IO.Tests/*` | — | none | file writing lives in Calc.Cli, not Calc.IO |
| existing `Cli_*` non-`-o` tests | — | none | all hit the `Console.Out` default branch — identical behavior |

## Risks and Edge Cases

- **Risk:** `StreamWriter` not flushed/disposed on an early-return or error path → truncated file or leaked handle. → **Mitigation:** `using (writer) { return RunBatchTo(...); }` flushes and disposes on every path; the default `Console.Out` branch is never disposed.
- **Risk:** `TreatWarningsAsErrors=true` + `EnforceCodeStyleInBuild=true` (Directory.Build.props) fails the build on an unused local or missing dispose. → **Mitigation:** use `using` (not a bare local), keep the `catch when` exception list exhaustive-but-referenced, no unused variables.
- **Edge case:** parent directory missing / path is a directory / unwritable → `new StreamWriter` throws `DirectoryNotFoundException` / `IOException` / `UnauthorizedAccessException`; caught, `Error[io] ...` to stderr, exit 4, no evaluation runs. → **Handling:** Step 4 catch-when; tests `Cli_OutputFile_BadDirectory_Exit4`, `Cli_OutputFile_PathIsDirectory_Exit4`.
- **Edge case:** `-o` + `--continue` with errors → results to file, errors to stderr, exit reflects first error (not 4). → **Handling:** writer redirects results only; `RunBatchTo` return value unchanged. Test `Cli_OutputFile_Continue_WritesResults_ErrorsToStderr`.
- **Edge case:** warnings must not enter the file (behavior 6). → **Handling:** warnings keep literal `Console.Error` in all helpers. Test `Cli_OutputFile_TextMode_WarningsToStderrNotFile`.
- **Edge case:** binding-only program (no result output) → file is created (StreamWriter opens) but empty, stdout empty. → **Handling:** `r.Output.Length > 0` guard already skips empty writes. Test `Cli_OutputFile_EmptyResult_CreatesEmptyFile`.
- **Edge case:** existing file → overwrite/truncate (default `StreamWriter(string)` semantics; matches `>` redirection). → **Handling:** test `Cli_OutputFile_OverwritesExistingFile`.
- **Edge case:** byte-parity with stdout — `StreamWriter(string)` uses UTF-8 without BOM and `Environment.NewLine`, matching `Console.Out.WriteLine` on redirected stdout; no `Console.OutputEncoding` override exists to diverge from. Integration tests normalize `\r\n`→`\n` regardless.
- **Edge case:** evaluation error in non-continue mode with `-o` → error to stderr, file may already hold any pre-error output (same as stdout today), exit = error's code. → **Handling:** consistent with current stdout behavior; acceptable.
- **Edge case:** `-o` missing argument → `missing argument for -o; try --help`, exit 2 (parser style match). → **Handling:** Step 2 case; test `Cli_OutputFile_MissingArgument_Exit2`.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "2+2" -o /tmp/out.txt   # /tmp/out.txt contains 4; stdout empty
cat /tmp/out.txt

dotnet run --project src/Calc.Cli -- -f sample/analysis.calc --format json -o /tmp/out.json  # JSON envelope to file
cat /tmp/out.json

dotnet run --project src/Calc.Cli -- -e "2+2" -o /nonexistent_dir_xyz/out.txt ; echo "exit=$?"  # exit=4, IO error on stderr
```
