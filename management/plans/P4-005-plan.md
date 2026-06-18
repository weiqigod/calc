# Implementation Plan: P4-005

## Overview
Re-plumb the CLI `-f` flag so a single shared `Session` drives each `-f` file in argument order — routing `.csv/.tsv/.json` through the existing `Calc.IO` import pipeline (producing bindings/columns) and `.calc` through `Session.Evaluate` (preserving its printed output) — then applies `-e` (and piped stdin) last in the same scope. IO-family `CalcError` kinds map to exit code 4, and the unsupported/file-not-found messages and `--help` text adopt the spec wording.

## Task Details
- **ID:** P4-005
- **Title:** CLI `-f` for .csv/.tsv/.json data files + shared-scope multi-file batch
- **Phase:** P4: I/O, Batch, and Data Import
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P4-001 | CSV import (`:load`) | done |
| P4-004 | JSON vars-seed + units | done |

## Key Architectural Decisions

1. **Stateless-concat → stateful-session.** Replace `TryLoadSources` (which concatenated raw file text and ran it through `Interpreter.TryRun`) with a per-file pass over one shared `Calc.Core.Evaluation.Session`. This is what makes "files share state in order" (spec §14) true for mixed file types.

2. **`.calc` routes through `Session.Evaluate`, data files through `ScriptLoader.Load`.** This is load-bearing. `ScriptLoader.Load` for a `.calc` file returns only the *names* it bound (`LoadResult.Names`), discarding bare-expression output. The existing tests `Cli_RunFile_LinearAlgebraSample_Exit0` and `Cli_RunFile_CollectionsSample_Exit0` assert that a `.calc` file's trailing expression prints to stdout — so `.calc` files must go through `Session.Evaluate(fileText)` (which returns formatted output and persists bindings into the same session). Data files (`.csv/.tsv/.json`) go through `ScriptLoader.Load(path, session)`, which merges bindings/columns into the shared session and produces no stdout (per spec §14, data files are scope-setup, not results). Both share the one `Session`, so a later `.calc` or `-e` sees the imported columns/bindings.

3. **Central `ErrorKind → exit` mapper.** Today the 0/2/3/4 mapping is scattered (`RunSource`, `RunJson`, inline in `TryLoadSources`). Introduce one private `ExitCodeFor(ErrorKind)` so every path agrees: `Parse → 2`; `FileNotFound | UnsupportedFormat | CsvParse | JsonParse | CircularLoad → 4`; everything else `→ 3` (spec §3 line 119).

4. **Behavior-5 message is CLI-owned.** `ScriptLoader` throws `UnsupportedFormat` with a two-line render (`Error[unsupported-format] unsupported file type '.png'` + `\n  hint: supported: .calc, .csv, .tsv, .json`). The task requires the single-line form `Error[unsupported-format] unsupported file type '.png'; expected .calc, .csv, .tsv, or .json`. So the CLI classifies the extension *itself* (via `DataImporter.Classify`) and emits its own message for the unsupported case, rather than letting the `ScriptLoader` exception's hint render. Behavior-4 (`file-not-found`) already matches `ErrorFormatter.Format` output for `SourceSpan.None`, so that one is rendered via `ErrorFormatter`.

5. **JSON-mode (`--format json`) preserves the single-envelope contract.** In JSON mode, data files are merged first (bindings only), then the concatenation of `.calc` file texts + `-e` is evaluated once via a new `Session.EvaluateJson(...)` and emitted as one envelope. This preserves `Cli_RunFile_JsonFormat_EmitsJsonEnvelopeExit0` (single `.calc` file → one envelope with `[2,4,6,8,10]`). Text mode prints per-`.calc`-file output as it runs; JSON mode accumulates and emits once. This asymmetry is deliberate and spec-aligned (§10 wants one envelope).

6. **Piped stdin = `-f -`, applied last (spec §3 line 121).** When `-f` files are present and stdin is redirected and there is no `-e`, the stdin stream is read and evaluated last in the shared session. The existing bare-stdin-no-files path (`RunStdinScript`) is unchanged. Combining `-e` *and* piped stdin is not exercised by any observable; `-e` takes precedence and the stdin-combining case is deferred — documented as a known limitation.

### Decisions on open questions (pipeline mode — resolved by judgment)
- **Bare `-f data.csv` with no `-e`/stdin prints nothing** to stdout, exit 0 (data files are scope-setup). CSV/JSON advisory warnings go to stderr (non-fatal, do not change exit code).
- **Fail-fast** is the only mode (spec §10; `--continue` is P4-007): the first error in argument order prints and returns its exit code immediately, without running later files or `-e`.
- **Name collisions across files:** last file wins (existing `Session.MergeImport`/`Environment.Bind` semantics; no special handling).
- **In-script `load` inside a CLI `-f .calc` file is NOT wired** (only `ScriptLoader.Execute` wires the resolver; `Session.Evaluate` does not). A `load "x.csv"` inside a `-f .calc` file raises `UnsupportedFormat` ("load resolver unset"). No P4-005 observable needs it; documented as a deferred limitation.

## Implementation Steps

### Step 1: Add `Session.EvaluateJson` (Calc.Core, pure, additive)
**Rationale:** Smallest blast radius — a purely additive public method on `Session` with zero existing callers, needed by the CLI's JSON path (Step 4). Lands first so the CLI can call it. Calc.Core stays I/O-free.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add `public JsonRunResult EvaluateJson(string, int, bool)` — mirrors `Interpreter.TryRunJson` but evaluates against the live `_environment`/`_units` and commits like `Evaluate`. |
| `tests/Calc.Core.Tests/Evaluation/SessionTests.cs` | modify/create | Unit tests for `EvaluateJson` against a session with pre-seeded bindings. |

#### New Code (sketch — final form mirrors `Interpreter.TryRunJson` lines 56–101)
```csharp
/// <summary>
/// Evaluates a trailing fragment in JSON mode against this session's live
/// environment and unit registry, committing bindings/<c>ans</c> on success
/// (the CLI <c>-f</c> data + <c>-e</c> --format json path). Mirrors
/// <see cref="Interpreter.TryRunJson"/> but uses the session's persistent state
/// instead of a fresh environment, so imported bindings are in scope. Errors are
/// captured into the returned <see cref="JsonRunResult"/>, not thrown.
/// </summary>
/// <param name="source">The fragment to evaluate.</param>
/// <param name="precision">Significant digits for decimal scalars.</param>
/// <param name="showExpr">When true, emit let/function bindings as items.</param>
/// <returns>A <see cref="JsonRunResult"/> ready for JSON serialisation.</returns>
public JsonRunResult EvaluateJson(
    string source,
    int precision = ValueFormatter.DefaultPrecision,
    bool showExpr = false)
{
    if (string.IsNullOrWhiteSpace(source))
    {
        return new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, null, precision, "rad");
    }

    try
    {
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens, _units).ParseProgram();
        var before = _environment;
        var items = ImmutableArray.CreateBuilder<JsonResultItem>();
        // Use the same item-walk as Interpreter, but seed with `before` and commit `next`.
        // (Reuse evaluator.EvaluateProgramItems; capture the resulting environment so
        //  bindings persist — match Evaluate's commit-on-success contract.)
        ...
        _environment = next; // commit only on success
        return new JsonRunResult(items.ToImmutable(), null, precision, "rad", warnings);
    }
    catch (CalcError error)
    {
        return new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, error, precision, "rad");
    }
}
```
**Note:** `JsonRunResult`, `JsonResultItem` live in `Calc.Core` (defined in `Interpreter.cs`); `EvaluateProgramItems` is the evaluator method `Interpreter.TryRunJson` already uses. If `EvaluateProgramItems` does not expose the post-evaluation environment, evaluate via `EvaluateProgramWithWarnings` to get `next` and walk items in a second pass, or extend the evaluator minimally — confirm during RED/GREEN which path keeps the commit correct.

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void EvaluateJson_BareExpression_ProducesResultItem()
{
    var s = new Session();
    var jr = s.EvaluateJson("[1,2,3]");
    Assert.Null(jr.Error);
    Assert.Single(jr.Results);          // one bare-expression item
}

[Fact]
public void EvaluateJson_SeesPriorBindings_AndCommits()
{
    var s = new Session();
    s.Evaluate("let x = 5");
    var jr = s.EvaluateJson("x * 2");   // x must be in scope
    Assert.Null(jr.Error);
    // assert the item value formats to 10
}

[Fact]
public void EvaluateJson_ParseError_CapturedNotThrown()
{
    var jr = new Session().EvaluateJson("1 +");
    Assert.NotNull(jr.Error);
    Assert.Equal(ErrorKind.Parse, jr.Error!.Kind);
}
```

#### Impact on Existing Tests
- None. Purely additive public member; no existing caller of `Session` changes. `Interpreter.TryRunJson` stays untouched (still used by the `-e`-only JSON path indirectly via the session now — see Step 4 note).

---

### Step 2: Add `ExitCodeFor` and rewrite the file loop into `RunBatch` (text mode)
**Rationale:** The heart of the task. Everything downstream depends on the stateful model. Do text mode first (JSON deferred to Step 4) so the bulk of the behaviors land with the simplest output path.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add `using Calc.IO;`. Add `ExitCodeFor`, `RunBatch`, `RunSessionText`, `TrailingSource`. Delete `TryLoadSources`. Change `Execute` to call `RunBatch(request)`. Keep `RunStdinScript`/`RunSource` for the bare-stdin-no-files path. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add the batch integration tests (text-mode subset of §"Tests to Write FIRST"). |

#### Current Code (Program.cs lines 50–58, 148–209)
```csharp
// Load file sources and concatenate with -e (if any).
if (!TryLoadSources(request, out var source, out var ioExit))
{
    return ioExit;
}

return request.Format == OutputFormat.Json
    ? RunJson(source, request.Precision, request.ShowExpr)
    : RunSource(source);
```
(plus the whole `TryLoadSources` body, lines 148–209, which does the extension-then-existence checks and `File.ReadAllText` concatenation.)

#### New Code
`Execute` dispatch:
```csharp
return RunBatch(request);
```

New helpers (top-level static functions in Program.cs):
```csharp
// Central exit-code contract (spec §3 line 119): IO-family kinds → 4, parse → 2,
// everything else → 3. CircularLoad cannot arise from CLI -f but is IO-family.
static int ExitCodeFor(ErrorKind kind) => kind switch
{
    ErrorKind.Parse => 2,
    ErrorKind.FileNotFound or ErrorKind.UnsupportedFormat
        or ErrorKind.CsvParse or ErrorKind.JsonParse or ErrorKind.CircularLoad => 4,
    _ => 3,
};

// Drive one shared Session through each -f file in argument order, then apply -e
// (or piped stdin) last in the same scope (spec §3, §14). Fail-fast: the first
// error stops the batch and maps to its exit code (--continue is P4-007).
static int RunBatch(in CliRequest req)
{
    var loader = new ScriptLoader();       // real filesystem
    var session = new Session();

    foreach (var path in req.Files)
    {
        var kind = DataImporter.Classify(path);

        if (kind == DataImporter.ImportKind.Unsupported)
        {
            Console.Error.WriteLine(
                $"Error[unsupported-format] unsupported file type "
                + $"'{Path.GetExtension(path)}'; expected .calc, .csv, .tsv, or .json");
            return 4;
        }

        if (kind == DataImporter.ImportKind.Calc)
        {
            string text;
            try
            {
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                Console.Error.WriteLine($"Error[file-not-found] file '{path}' not found");
                return 4;
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine($"Error[file-not-found] cannot read '{path}': {ex.Message}");
                return 4;
            }

            // JSON mode defers .calc evaluation to the trailing-source pass (Step 4);
            // text mode evaluates + prints each .calc file as it runs.
            if (req.Format != OutputFormat.Json)
            {
                var exit = RunSessionText(session, text);
                if (exit != 0) return exit;          // fail-fast
            }
            else
            {
                // accumulate .calc text for the single-envelope JSON pass (Step 4)
            }
        }
        else
        {
            // Data file: bindings/columns only, no stdout, via the shared IO pipeline.
            try
            {
                var result = loader.Load(path, session);
                if (result.Error is { } scriptErr)   // shouldn't happen for data, defensive
                {
                    Console.Error.WriteLine(ErrorFormatter.Format(scriptErr));
                    return ExitCodeFor(scriptErr.Kind);
                }
                foreach (var w in result.SafeWarnings)
                {
                    Console.Error.WriteLine(w);
                }
            }
            catch (CalcError e)   // FileNotFound, CsvParse, JsonParse, CircularLoad
            {
                Console.Error.WriteLine(ErrorFormatter.Format(e));
                return ExitCodeFor(e.Kind);
            }
        }
    }

    // Apply -e (or piped stdin) last, in the shared scope (spec §3).
    var trailing = TrailingSource(req);
    if (trailing is null) return 0;        // bare -f data file: nothing to print

    return req.Format == OutputFormat.Json
        ? RunSessionJson(session, trailing, req.Precision, req.ShowExpr)  // Step 4
        : RunSessionText(session, trailing);
}

// Evaluate a fragment against the shared session, print output, map outcome to
// exit code (Parse→2, else→3). Warnings → stderr (non-fatal).
static int RunSessionText(Session session, string source)
{
    var r = session.Evaluate(source);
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

// The trailing program applied after all -f files: -e if present; else piped
// stdin treated as `-f -` when files are present and stdin is redirected; else null.
static string? TrailingSource(in CliRequest req)
{
    if (req.Expr is not null) return req.Expr;
    if (req.Files.Count > 0 && Console.IsInputRedirected) return Console.In.ReadToEnd();
    return null;
}
```

**Note on the no-files `-e`-only path:** when `req.Files.Count == 0`, `RunBatch` skips the loop and `TrailingSource` returns `req.Expr`, which is evaluated via `RunSessionText` (text) or `RunSessionJson` (JSON). This must produce output identical to the old `RunSource`/`RunJson` path. `Session.Evaluate` and `Interpreter.TryRun` share `Evaluator`/`ValueFormatter`, so multi-statement output (`let x=5; x^2` → `25`) is byte-identical. Verified by regression tests below.

#### Tests to Write FIRST (RED) — text mode
```csharp
// OBSERVABLE 1: json params seed an expression, distance prints with unit m.
[Fact]
public void Cli_BatchJsonParamsThenExpr_PrintsDistanceWithUnit_Exit0()
{
    var json = "{\"vars\":{\"g\":{\"value\":9.80665,\"unit\":\"m/s^2\"}," +
               "\"t\":{\"value\":2.5,\"unit\":\"s\"}}}";
    var tmp = WriteTemp(json, ".json");
    try
    {
        var r = RunCli("-f", tmp, "-e", "g * t^2");
        Assert.Equal(0, r.ExitCode);
        Assert.Contains("m", r.Stdout);              // unit present
        Assert.Contains("61.29", r.Stdout);          // 9.80665 * 6.25 = 61.2915625
        Assert.Equal(string.Empty, r.Stderr.Trim());
    }
    finally { File.Delete(tmp); }
}

// OBSERVABLE 2 / behavior 4: missing file → file-not-found, exit 4.
[Fact]
public void Cli_BatchMissingFile_FileNotFound_Exit4()
{
    var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".csv");
    var r = RunCli("-f", missing);
    Assert.Equal(4, r.ExitCode);
    Assert.Contains($"Error[file-not-found] file '{missing}' not found", r.Stderr);
    Assert.Equal(string.Empty, r.Stdout.Trim());
}

// behavior 5: unsupported extension → single-line message, exit 4.
[Fact]
public void Cli_BatchUnsupportedExtension_Exit4()
{
    var tmp = WriteTemp("not calc", ".png");
    try
    {
        var r = RunCli("-f", tmp);
        Assert.Equal(4, r.ExitCode);
        Assert.Contains(
            "Error[unsupported-format] unsupported file type '.png'; expected .calc, .csv, .tsv, or .json",
            r.Stderr);
        Assert.Equal(string.Empty, r.Stdout.Trim());
    }
    finally { File.Delete(tmp); }
}

// behavior 6: malformed csv → csv-parse, exit 4.
[Fact]
public void Cli_BatchMalformedCsv_CsvParseExit4()
{
    var tmp = WriteTemp("a,b,c\n1,2\n", ".csv");   // ragged
    try
    {
        var r = RunCli("-f", tmp);
        Assert.Equal(4, r.ExitCode);
        Assert.Contains("Error[csv-parse]", r.Stderr);
    }
    finally { File.Delete(tmp); }
}

// behavior 6: malformed json → json-parse, exit 4.
[Fact]
public void Cli_BatchMalformedJson_JsonParseExit4()
{
    var tmp = WriteTemp("{ not json", ".json");
    try
    {
        var r = RunCli("-f", tmp);
        Assert.Equal(4, r.ExitCode);
        Assert.Contains("Error[json-parse]", r.Stderr);
    }
    finally { File.Delete(tmp); }
}

// behavior 1: csv columns visible to a following .calc analysis script.
[Fact]
public void Cli_BatchCsvThenCalc_SharedScope_Exit0()
{
    var csv = FixturePath("sensor_data.csv");
    var analysis = WriteTemp("mean temp_celsius", ".calc");
    try
    {
        var r = RunCli("-f", csv, "-f", analysis);
        Assert.Equal(0, r.ExitCode);
        Assert.Contains("20.725", r.Stdout);
    }
    finally { File.Delete(analysis); }
}

// behavior 2 also covered by OBSERVABLE 1 (params.json -e).

// spec §3: piped stdin sees prior -f file bindings.
[Fact]
public void Cli_BatchFileThenStdin_SharedScope_Exit0()
{
    // physics.calc binds g = 9.80665
    var r = RunCliWithStdin("g * 2\n", "-f", FixturePath("physics.calc"));
    Assert.Equal(0, r.ExitCode);
    Assert.Contains("19.6133", r.Stdout);
}

// R3: bare data file, no -e, prints nothing.
[Fact]
public void Cli_BatchDataFileOnly_NoStdout_Exit0()
{
    var r = RunCli("-f", FixturePath("sensor_data.csv"));
    Assert.Equal(0, r.ExitCode);
    Assert.Equal(string.Empty, r.Stdout.Trim());
}

// R5: later file wins on name collision.
[Fact]
public void Cli_BatchLastFileWins_NameCollision_Exit0()
{
    var a = WriteTemp("let x = 1", ".calc");
    var b = WriteTemp("let x = 2", ".calc");
    try
    {
        var r = RunCli("-f", a, "-f", b, "-e", "x");
        Assert.Equal(0, r.ExitCode);
        Assert.Equal("2", r.Stdout.Trim());
    }
    finally { File.Delete(a); File.Delete(b); }
}

// Regression: -e-only path preserved by the session model.
[Theory]
[InlineData("2 + 2", "4")]
[InlineData("let x = 5; x ^ 2", "25")]
public void Cli_EvalExpression_SessionModel_Regression(string expr, string expected)
{
    var r = RunCli("-e", expr);
    Assert.Equal(0, r.ExitCode);
    Assert.Equal(expected, r.Stdout.Trim());
}
```
A small `WriteTemp(string content, string ext)` helper (writes to `Path.Combine(Path.GetTempPath(), Guid + ext)`) is added to `CliTests.cs` if one does not already exist.

#### Impact on Existing Tests
- `Cli_RunFile_LinearAlgebraSample_Exit0` (line 2495) — **preserved**: `.calc` now routes through `Session.Evaluate(fileText)`, which prints the trailing expression. Output (`-2.0`, `[5, -6]`) unchanged.
- `Cli_RunFile_CollectionsSample_Exit0` (line 2504) — **preserved** (same reason; `[2, 4, 6, 8, 10]`).
- `Cli_RunFile_Missing_Exit4` (line 2511) — **still passes** (FileNotFound → 4); message changes from `Error[io] file not found` to `Error[file-not-found] file '...' not found`, but the test only asserts the exit code.
- `Cli_RunFile_NonCalcExtension_Exit4` (line 2540) — **BREAKS** (see Step 3).
- All `-e`-only / `Cli_EvalExpression_*` / `Cli_PipedScript_*` tests — **preserved** (no `-f`; bare-stdin-no-files still routes via the guard at Program.cs lines 45–48 → `RunStdinScript`).

---

### Step 3: Rewrite the broken `Cli_RunFile_NonCalcExtension_Exit4` test
**Rationale:** This existing test relies on `.csv` being rejected as unsupported — exactly the behavior we are removing. It is the only test that breaks and must be replaced, not deleted (behavior-5 coverage moves into the new `Cli_BatchUnsupportedExtension_Exit4` added in Step 2).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Delete `Cli_RunFile_NonCalcExtension_Exit4` (lines 2540–2549) — its intent (unsupported extension → exit 4) is now covered by `Cli_BatchUnsupportedExtension_Exit4` (a real `.png`, new wording). |

#### Current Code (lines 2540–2549)
```csharp
[Fact]
public void Cli_RunFile_NonCalcExtension_Exit4()
{
    // The extension check runs before the existence check, so any non-.calc
    // path is rejected with Error[unsupported] and exit 4.
    var r = RunCli("-f", SamplePath("data.csv"));
    Assert.Equal(4, r.ExitCode);
    Assert.Contains("Error[unsupported]", r.Stderr);
    Assert.Equal(string.Empty, r.Stdout.Trim());
}
```
(`sample/data.csv` does not exist, and `.csv` is now supported — both reasons this test is obsolete.)

#### New Code
Removed; replaced by `Cli_BatchUnsupportedExtension_Exit4` (Step 2), which asserts the new `unsupported-format` single-line wording on a genuinely unsupported `.png`.

#### Impact on Existing Tests
- This is the impact. No other test asserts `Error[unsupported]` (verified via grep — the only hit is this test).

---

### Step 4: Wire JSON mode (`--format json`) into the session, single envelope
**Rationale:** JSON output is the last output path; isolating it after text mode keeps the high-blast-radius refactor (Step 2) verifiable on its own. Uses `Session.EvaluateJson` from Step 1.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add `RunSessionJson`. In `RunBatch`, accumulate `.calc` file texts in JSON mode (instead of evaluating per-file), then evaluate `accumulated + trailing` once via `RunSessionJson`. Remove the now-unused `RunJson(source,...)`/`TryRunJson` text path if no longer referenced (or keep `RunJson` only if still used by a no-files path — it is not; the no-files JSON path now also goes through the session). |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add JSON-mode batch tests. |

#### New Code
```csharp
// Evaluate the trailing program in JSON mode against the shared session and emit
// one spec §10 envelope. Exit code mirrors the captured error kind.
static int RunSessionJson(Session session, string source, int precision, bool showExpr)
{
    var jr = session.EvaluateJson(source, precision, showExpr);
    Console.Out.WriteLine(JsonOutputFormatter.Format(jr));
    return jr.Error is { } e ? ExitCodeFor(e.Kind) : 0;
}
```
In `RunBatch`'s `.calc` branch, JSON mode appends `text` to a `StringBuilder accumulated` (with `\n` separators) rather than printing; after the loop, the trailing program for JSON mode is `accumulated + (req.Expr or stdin)`, evaluated once via `RunSessionJson`. Concretely, in JSON mode the final dispatch becomes:
```csharp
// JSON mode: one envelope over (accumulated .calc text + trailing -e/stdin),
// after data-file bindings have been merged.
var jsonProgram = CombineForJson(accumulated, TrailingSource(req));
return RunSessionJson(session, jsonProgram, req.Precision, req.ShowExpr);
```
where `CombineForJson` joins the non-empty parts with `\n` (and returns empty when both empty → still emits an empty-results envelope, matching the current `-e ""`-style behavior).

#### Tests to Write FIRST (RED)
```csharp
// behavior 2 + json: params.json bindings visible to -e in a single envelope.
[Fact]
public void Cli_BatchJsonParamsThenExpr_JsonEnvelope_Exit0()
{
    var tmp = WriteTemp(
        "{\"vars\":{\"g\":{\"value\":9.80665,\"unit\":\"m/s^2\"},"
        + "\"t\":{\"value\":2.5,\"unit\":\"s\"}}}", ".json");
    try
    {
        var r = RunCli("-f", tmp, "-e", "g * t^2", "--format", "json");
        Assert.Equal(0, r.ExitCode);
        Assert.Contains("\"results\":[", r.Stdout);
        Assert.Contains("\"unit\":\"m\"", r.Stdout);
        Assert.Contains("\"errors\":[]", r.Stdout);
    }
    finally { File.Delete(tmp); }
}
```

#### Impact on Existing Tests
- `Cli_RunFile_JsonFormat_EmitsJsonEnvelopeExit0` (line 2528) — **preserved**: single `.calc` file, no `-e`, JSON mode → `.calc` text accumulated → evaluated once via `EvaluateJson` → one envelope with `[2,4,6,8,10]` and `"errors":[]`. Verified that `EvaluateJson` produces a bare-expression result item for `collections.calc`'s trailing expression (same item-walk as `Interpreter.TryRunJson`).
- `Cli_JsonFormat_ShowExpr_FunctionDef_DoesNotCrash` (line 2516) — `-e`-only JSON; **preserved** (now routes through `EvaluateJson`, which must skip `FunctionValue` items exactly as `TryRunJson` does — replicate that guard).
- The empty-results JSON test near line 2490 — **preserved** by `CombineForJson` returning an empty program → empty-results envelope.

---

### Step 5: Update `--help` text
**Rationale:** Completeness contract + DoD; pure string change, lowest risk, done last so the wording reflects the final behavior.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | In `HelpText()`: update the `-f` usage/option lines to list `.calc, .csv, .tsv, .json`; add a line noting data files contribute named bindings/columns to the shared scope; update the exit-code line to mention unsupported-format and csv/json-parse under exit 4. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add `Cli_Help_DocumentsDataFileExtensions`. |

#### Current Code (Program.cs lines 280, 288, 354)
```
  calc -f FILE            Run a .calc script file (repeatable; sources share scope)
...
  -f FILE                 Run a .calc script; repeat to chain files in one scope
...
    Exit codes: 0 success, 2 parse error, 3 runtime error, 4 IO error (file not found).
```

#### New Code
```
  calc -f FILE            Load a .calc/.csv/.tsv/.json file (repeatable; shared scope)
...
  -f FILE                 Load a .calc script or .csv/.tsv/.json data file; repeat to
                          chain files in one shared scope (data files add named columns/
                          bindings; -e and piped stdin run last in that scope)
...
    Exit codes: 0 success, 2 parse error, 3 runtime error,
                4 IO error (file not found, unsupported format, csv/json parse).
```

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void Cli_Help_DocumentsDataFileExtensions()
{
    var r = RunCli("--help");
    Assert.Equal(0, r.ExitCode);
    Assert.Contains(".csv", r.Stdout);
    Assert.Contains(".tsv", r.Stdout);
    Assert.Contains(".json", r.Stdout);
}
```

#### Impact on Existing Tests
- Existing `Cli_Help_*` tests assert tokens like `-e`, `:vars`, `Exit codes` are present — **preserved** (those tokens remain; we only extend the `-f` and exit-code lines).

---

### Step 6: §14 golden test (hand-written)
**Rationale:** DoD requires a golden for the §14 mixed-`-f` workflow. `scripts/gen-golden.py` only supports single-line `#=>` examples and cannot express multi-file `-f`, so this is a hand-written golden driving `ScriptLoader` + a shared `Session` directly (the established pattern in `JsonLoadGoldenTests.cs` / `CsvLoadGoldenTests.cs`).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/MultiFileWorkflowGoldenTests.cs` | create | Reproduce the three §14 examples end-to-end: data file → bindings → expression result, in one `Session`. |

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void Golden_Spec14_ParamsJsonThenExpr_DistanceWithUnit()
{
    var session = new Session();
    new ScriptLoader().Load(FixturePath("params.json"), session);
    var r = session.Evaluate("g * t^2");
    Assert.Null(r.Error);
    Assert.Equal("61.2915625 m", r.Output);   // confirm exact formatting during GREEN
}

[Fact]
public void Golden_Spec14_CsvThenAnalysis_Mean()
{
    var session = new Session();
    new ScriptLoader().Load(FixturePath("sensor_data.csv"), session);
    var r = session.Evaluate("mean temp_celsius");
    Assert.Null(r.Error);
    Assert.Equal("20.725", r.Output);
}

[Fact]
public void Golden_Spec14_FilesShareStateInOrder()
{
    var session = new Session();
    new ScriptLoader().Load(FixturePath("sensor_data.csv"), session);
    var r = session.Evaluate("let avg = mean temp_celsius; avg");  // references imported column
    Assert.Null(r.Error);
    Assert.Equal("20.725", r.Output);
}
```
(`FixturePath` helper mirrors the one in the golden test project; reuse the existing `testdata/` fixtures `params.json` and `sensor_data.csv`. The exact expected strings are confirmed during GREEN by running the assertions.)

#### Impact on Existing Tests
- None. New file; reuses existing fixtures and the established golden-test pattern.

---

### Step 7: Update CHANGELOG
**Rationale:** Project convention / quality gate.

| File | Action | Description |
|------|--------|-------------|
| `CHANGELOG.md` | modify | Add a P4-005 entry: CLI `-f` now loads `.csv/.tsv/.json` data files and shares one scope across multiple `-f` files; IO errors exit 4; `--help` updated. |

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_RunFile_NonCalcExtension_Exit4` | breaks | delete; replaced by `Cli_BatchUnsupportedExtension_Exit4` (new wording, real `.png`) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_RunFile_Missing_Exit4` | passes | none (asserts exit 4 only; message wording changes but not asserted) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_RunFile_LinearAlgebraSample_Exit0` | passes | none (`.calc` via `Session.Evaluate` preserves stdout) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_RunFile_CollectionsSample_Exit0` | passes | none (same) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_RunFile_JsonFormat_EmitsJsonEnvelopeExit0` | passes | none (JSON single-envelope path preserved) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_JsonFormat_ShowExpr_FunctionDef_DoesNotCrash` | passes | none (replicate `FunctionValue`-skip guard in `EvaluateJson`) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_EvalExpression_*`, `Cli_PipedScript_*`, REPL tests | passes | none (no `-f`; paths preserved) |
| `tests/Calc.Core.Tests/...`, `tests/Calc.IO.Tests/...`, `tests/Calc.Repl.Tests/...`, `tests/Calc.Golden.Tests/CsvLoadGoldenTests.cs`, `JsonLoadGoldenTests.cs` | all | passes | none (`ScriptLoader`/`Session` signatures unchanged; `EvaluateJson` is additive) |

## Risks and Edge Cases
- **Risk: `.calc` output lost if routed through `ScriptLoader.Load`.** → **Mitigation:** route `.calc` through `Session.Evaluate(fileText)` (prints output, persists bindings); only data files go through `ScriptLoader.Load`. Both share the one `Session`. Covered by the preserved `Cli_RunFile_*Sample*` tests.
- **Risk: JSON multi-source must yield ONE envelope.** → **Mitigation:** merge data-file bindings first, accumulate `.calc` texts + `-e` and evaluate once via `Session.EvaluateJson`. Covered by `Cli_RunFile_JsonFormat_EmitsJsonEnvelopeExit0` (preserved) and `Cli_BatchJsonParamsThenExpr_JsonEnvelope_Exit0` (new).
- **Risk: `EvaluateJson` must not commit `FunctionValue` JSON items / must skip them.** → **Mitigation:** replicate `Interpreter.TryRunJson`'s guard (skip `FunctionValue`, only emit under `showExpr`). Covered by `Cli_JsonFormat_ShowExpr_FunctionDef_DoesNotCrash`.
- **Risk: `Session.EvaluateJson` commit semantics drift from `Evaluate`.** → **Mitigation:** commit `_environment = next` only on success, mirroring `Evaluate`; unit test `EvaluateJson_SeesPriorBindings_AndCommits`.
- **Edge: bare `-f data.csv` (no `-e`/stdin).** → **Handling:** prints nothing, exit 0; warnings → stderr. Test `Cli_BatchDataFileOnly_NoStdout_Exit0`.
- **Edge: fail-fast ordering.** → **Handling:** first error returns immediately; later files/`-e` never run. Implicitly covered by `Cli_BatchMissingFile_*` and `Cli_BatchMalformedCsv_*`.
- **Edge: name collision across files.** → **Handling:** last wins (`Session` semantics). Test `Cli_BatchLastFileWins_NameCollision_Exit0`.
- **Edge: units/NaN from imported bindings.** → **Handling:** evaluator already handles; `g * t^2 → m` pinned by `Cli_BatchJsonParamsThenExpr_*`.
- **Edge: relative paths / CWD in integration tests.** → **Handling:** use absolute paths (`FixturePath`, temp `Guid` paths). New temp files cleaned up in `finally`.
- **Edge: `-e` + piped stdin both present.** → **Handling:** `-e` wins (`TrailingSource`); stdin-combining deferred (no observable requires it). Documented.
- **Edge: in-script `load` inside a `-f .calc` file.** → **Handling:** raises `UnsupportedFormat` (resolver unset under `Session.Evaluate`); no P4-005 observable needs it; documented as deferred.
- **Risk: DoD zero-warnings.** → **Mitigation:** XML doc on the new public `Session.EvaluateJson`; no unused usings; run `dotnet format --verify-no-changes`.
- **Risk: coverage of the `IOException`-other-than-not-found arm.** → **Mitigation:** that arm maps to exit 4 like file-not-found; covered transitively by the missing-file test (or fold a permissions case in if coverage dips).

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (from the task YAML):
```bash
printf '{"vars":{"g":{"value":9.80665,"unit":"m/s^2"},"t":{"value":2.5,"unit":"s"}}}' > /tmp/p.json
dotnet run --project src/Calc.Cli -- -f /tmp/p.json -e "g * t^2"
# expect: 61.2915625 m   (exit 0)

dotnet run --project src/Calc.Cli -- -f /tmp/missing.csv
# expect stderr: Error[file-not-found] file '/tmp/missing.csv' not found   (exit 4)
```
