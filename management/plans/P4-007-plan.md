# Implementation Plan: P4-007

## Overview

Add a `--continue` batch flag that, instead of stopping at the first `CalcError`,
evaluates every statement of a `.calc` script / piped stdin program, collecting all
results (to stdout) and all errors (to stderr in text mode, into the §10 `errors`
array in JSON mode), and exits non-zero when any error was collected. Default
(no flag) preserves today's fail-fast semantics byte-for-byte.

## Task Details

- **ID:** P4-007
- **Title:** --continue batch mode: collect results and errors instead of fail-fast
- **Phase:** P4: I/O, Batch, and Data Import
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P4-005 | CLI `-f` for data files + shared-scope multi-file batch | done |

## Key Architectural Decisions

1. **The continue-on-error loop lives in `Session`** (new `EvaluateContinue` /
   `EvaluateJsonContinue`), reusing the chunk-splitting strategy already proven by
   `Session.LoadSource` (split on `\n`, accumulate until
   `InputCompleteness.Classify == Complete`, evaluate each chunk via the existing
   `Evaluate` / `EvaluateJson`, which commit `_environment` on success). The only
   difference from `LoadSource` is: do **not** `break` on the first error — collect
   and continue. This keeps Core's zero-I/O boundary intact and isolates parse errors
   per chunk (the parser is all-or-nothing per program, so each chunk's failure is
   local). An `Evaluator`-level collect-and-continue entry point was rejected (it would
   require resuming with a partially-mutated environment and would not isolate parse
   errors).

2. **Exit-code policy when errors were collected:** `ExitCodeFor(firstError.Kind)` —
   deterministic, source-order, consistent with the existing central `ExitCodeFor`
   contract (Parse→2, IO-family→4, else→3). The observable only requires "non-zero";
   this satisfies it while staying spec-consistent. Exit codes stay in `Program.cs`;
   the Core continue methods return errors as data.

3. **`JsonRunResult` carries multiple errors** via a new trailing
   `ImmutableArray<CalcError> Errors = default` field and a `SafeErrors` accessor that
   falls back to the single `Error` (or empty) when the new array is default/empty.
   This keeps the fail-fast happy path **byte-identical**: old callers set only `Error`
   and get `[Error]` / `[]` exactly as today; new continue callers set `Errors`.

4. **DoD "golden test"** is a hand-written locked-output test in
   `tests/Calc.Golden.Tests` (the spec §10 "Batch Error Handling" section is prose-only
   with no `#=>` example, and `gen-golden.py` cannot express a multi-statement JSON
   envelope). It runs through the same Core path the CLI uses, via a
   `CalcRunner.EvaluateJsonContinue` seam.

5. **Routing:** `--continue` reaches `-f .calc` files, piped stdin, and bare
   `--continue` + piped stdin (no `-e`/`-f`) by adding `bool Continue` to `CliRequest`
   and routing the bare-continue-stdin case through `RunBatch` instead of the fail-fast
   `RunStdinScript`. Every new branch is gated on `req.Continue`; default is unchanged.

6. **`-f` data-file (.csv/.tsv/.json) load IO errors stay FATAL** even under
   `--continue` (a missing/malformed declared data source is a structural batch
   failure, not a per-statement evaluation error). `--continue` only changes how
   `.calc` script statements and the trailing `-e`/stdin program are handled. An
   in-script `load "missing.csv"` surfaces as a per-statement `CalcError` and IS
   collected/continued past — intentional, because that is mid-script evaluation.

## Implementation Steps

### Step 1: `JsonRunResult.Errors` + multi-error `JsonOutputFormatter`

**Rationale:** Smallest blast radius — a pure, unit-testable Core leaf with no
dependents that need to change. Establishes the multi-error envelope shape the later
JSON continue path produces.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Interpreter.cs` | modify | Add `Errors` field + `SafeErrors` to `JsonRunResult` |
| `src/Calc.Core/Evaluation/JsonOutputFormatter.cs` | modify | Iterate `SafeErrors` (comma-separated) instead of at-most-one `Error` |
| `tests/Calc.Core.Tests/JsonOutputFormatterTests.cs` | modify | Add multi-error / fallback / byte-identical tests (RED first) |

#### Current Code (`Interpreter.cs`)

```csharp
public readonly record struct JsonRunResult(
    ImmutableArray<JsonResultItem> Results,
    CalcError? Error,
    int Precision,
    string Angle,
    ImmutableArray<CalcWarning> Warnings = default)
{
    public ImmutableArray<CalcWarning> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : Warnings;

    public ImmutableArray<JsonResultItem> SafeResults =>
        Results.IsDefault ? ImmutableArray<JsonResultItem>.Empty : Results;
}
```

#### New Code (`Interpreter.cs`)

```csharp
public readonly record struct JsonRunResult(
    ImmutableArray<JsonResultItem> Results,
    CalcError? Error,
    int Precision,
    string Angle,
    ImmutableArray<CalcWarning> Warnings = default,
    ImmutableArray<CalcError> Errors = default)
{
    public ImmutableArray<CalcWarning> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : Warnings;

    public ImmutableArray<JsonResultItem> SafeResults =>
        Results.IsDefault ? ImmutableArray<JsonResultItem>.Empty : Results;

    /// <summary>
    /// Every collected error. In fail-fast mode this is the single <see cref="Error"/>
    /// (or empty); in --continue mode it carries all errors collected across statements.
    /// </summary>
    public ImmutableArray<CalcError> SafeErrors =>
        !Errors.IsDefaultOrEmpty ? Errors
        : Error is { } e ? ImmutableArray.Create(e)
        : ImmutableArray<CalcError>.Empty;
}
```

`Errors` is added **last** (after the already-defaulted `Warnings`) so every existing
positional construction (4- and 5-arg) keeps compiling.

#### Current Code (`JsonOutputFormatter.cs`)

```csharp
sb.Append(",\"errors\":[");
if (result.Error is { } err)
{
    sb.Append("{\"kind\":")
      .Append(JsonValueFormatter.FormatValue(new StringValue(ErrorFormatter.KindToken(err.Kind))))
      .Append(",\"message\":")
      .Append(JsonValueFormatter.FormatValue(new StringValue(err.Message)))
      .Append('}');
}
sb.Append("]}");
```

#### New Code (`JsonOutputFormatter.cs`)

```csharp
sb.Append(",\"errors\":[");
var firstErr = true;
foreach (var err in result.SafeErrors)
{
    if (!firstErr) sb.Append(',');
    firstErr = false;
    sb.Append("{\"kind\":")
      .Append(JsonValueFormatter.FormatValue(new StringValue(ErrorFormatter.KindToken(err.Kind))))
      .Append(",\"message\":")
      .Append(JsonValueFormatter.FormatValue(new StringValue(err.Message)))
      .Append('}');
}
sb.Append("]}");
```

(Update the class XML doc to note the `errors` array may now carry multiple objects
under `--continue`.)

#### Tests to Write FIRST (RED phase)

```csharp
[Fact]
public void Format_MultipleErrors_EmitsEveryErrorObject()
{
    var err1 = new CalcError(ErrorKind.Undefined, default, "undefined name 'a'");
    var err2 = new CalcError(ErrorKind.DivisionByZero, default, "division by zero");
    var result = new JsonRunResult(
        ImmutableArray<JsonResultItem>.Empty, null, 12, "rad",
        default, ImmutableArray.Create(err1, err2));
    var json = JsonOutputFormatter.Format(result);
    Assert.Contains("\"kind\":\"undefined\"", json);
    Assert.Contains("\"kind\":\"division-by-zero\"", json);
    Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(json, "\"kind\":").Count);
}

[Fact]
public void Format_SingleErrorField_StillEmitsOneObject()
{
    var err = new CalcError(ErrorKind.Undefined, default, "undefined name 'x'");
    var result = new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, err, 12, "rad");
    var json = JsonOutputFormatter.Format(result);
    Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(json, "\"kind\":").Count);
}

[Fact]
public void Format_NoErrors_StaysByteIdentical()
{
    var result = new JsonRunResult(ImmutableArray<JsonResultItem>.Empty, null, 12, "rad");
    var json = JsonOutputFormatter.Format(result);
    Assert.EndsWith("\"angle\":\"rad\",\"errors\":[]}", json);
}
```

#### Impact on Existing Tests

- All existing `JsonOutputFormatterTests` cases pass unchanged: `SafeErrors` falls back
  to `[Error]`/`[]`, so the five empty-errors `[InlineData]` strings and
  `Format_Error_PopulatesErrorsArray` stay byte-identical.

### Step 2: `Session.EvaluateContinue` + `EvaluateJsonContinue`

**Rationale:** Core, pure, Calc.Core-boundary-safe, unit-testable in isolation. Builds
on Step 1's multi-error `JsonRunResult`. Must land before the CLI wiring that consumes it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add `SessionBatchResult` record + `EvaluateContinue` + `EvaluateJsonContinue`; optionally extract a shared `SplitStatements` helper |
| `tests/Calc.Core.Tests/SessionContinueTests.cs` | create | RED unit tests for both methods |

#### New Code (`Session.cs`)

```csharp
/// <summary>
/// The outcome of a continue-on-error batch run: every successful statement's
/// formatted output (in source order) plus every collected error (in source order).
/// Unlike <see cref="SessionResult"/>, evaluation does not stop at the first error.
/// </summary>
public sealed record SessionBatchResult(
    ImmutableArray<string> Outputs,
    ImmutableArray<CalcError> Errors,
    ImmutableArray<CalcWarning> Warnings = default)
{
    public ImmutableArray<CalcWarning> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : Warnings;
}
```

```csharp
/// <summary>
/// Evaluates a multi-statement source in order, committing each statement on success
/// and CONTINUING past failures, collecting each statement's output and every error.
/// Statement granularity is newline/completeness-based (same chunking as
/// <see cref="LoadSource"/>): a parse error in one chunk is isolated to that chunk, so
/// statements before and after still evaluate. Bindings committed by a successful chunk
/// remain in scope for later chunks. Used by the CLI <c>--continue</c> text path.
/// </summary>
public SessionBatchResult EvaluateContinue(string source)
{
    var outputs = ImmutableArray.CreateBuilder<string>();
    var errors  = ImmutableArray.CreateBuilder<CalcError>();
    var warnings = ImmutableArray.CreateBuilder<CalcWarning>();

    foreach (var chunk in SplitStatements(source))
    {
        var r = Evaluate(chunk);              // commits env on success
        if (r.Error is { } err) { errors.Add(err); continue; }
        warnings.AddRange(r.SafeWarnings);
        if (r.Output.Length > 0) outputs.Add(r.Output);
    }

    return new SessionBatchResult(
        outputs.ToImmutable(),
        errors.ToImmutable(),
        warnings.Count == 0 ? default : warnings.ToImmutable());
}
```

```csharp
/// <summary>
/// JSON-mode counterpart of <see cref="EvaluateContinue"/>: drives the same chunking,
/// merges every chunk's result items and errors into one <see cref="JsonRunResult"/>
/// (multi-error <c>errors</c> array), and continues past failures. Used by the CLI
/// <c>--continue --format json</c> path.
/// </summary>
public JsonRunResult EvaluateJsonContinue(
    string source,
    int precision = ValueFormatter.DefaultPrecision,
    bool showExpr = false)
{
    var items    = ImmutableArray.CreateBuilder<JsonResultItem>();
    var errors   = ImmutableArray.CreateBuilder<CalcError>();
    var warnings = ImmutableArray.CreateBuilder<CalcWarning>();

    foreach (var chunk in SplitStatements(source))
    {
        var jr = EvaluateJson(chunk, precision, showExpr);  // commits env on success
        items.AddRange(jr.SafeResults);
        warnings.AddRange(jr.SafeWarnings);
        if (jr.Error is { } err) errors.Add(err);
    }

    return new JsonRunResult(
        items.ToImmutable(), null, precision, "rad",
        warnings.Count == 0 ? default : warnings.ToImmutable(),
        errors.ToImmutable());
}
```

**Shared helper (refactor during REFACTOR phase):** extract the chunk loop inlined in
`LoadSource` (split on `\n`, skip leading blank/comment lines, accumulate until
`InputCompleteness.Classify == Complete`, yield the complete chunk; yield the trailing
remainder if non-blank) into:

```csharp
private static IEnumerable<string> SplitStatements(string source)
```

`SplitStatements` only yields chunk strings; the stop-vs-continue policy stays in each
caller (`LoadSource` breaks on first error; the continue methods do not). If extraction
risks regressing `LoadSource`'s existing tests, duplicate the loop into the continue
methods instead (lower risk; the refactor is not required by the DoD).

#### Tests to Write FIRST (RED phase) — `SessionContinueTests.cs`

```csharp
[Fact] // observable shape: results before+after the error survive
public void EvaluateContinue_StatementBeforeAndAfterError_CollectsBothOutputsAndError()
{
    var r = new Session().EvaluateContinue("1 + 1\nundefined_name\n3 + 3\n");
    Assert.Contains("2", r.Outputs);
    Assert.Contains("6", r.Outputs);
    Assert.Single(r.Errors);
    Assert.Equal(ErrorKind.Undefined, r.Errors[0].Kind);
}

[Fact]
public void EvaluateContinue_NoErrors_OutputsInSourceOrder_EmptyErrors()
{
    var r = new Session().EvaluateContinue("1+1\n2+2\n3+3");
    Assert.Equal(new[] { "2", "4", "6" }, r.Outputs);
    Assert.Empty(r.Errors);
}

[Fact]
public void EvaluateContinue_MultipleErrors_CollectsAllInOrder()
{
    var r = new Session().EvaluateContinue("undef1\n2+2\nundef2");
    Assert.Contains("4", r.Outputs);
    Assert.Equal(2, r.Errors.Length);
    Assert.All(r.Errors, e => Assert.Equal(ErrorKind.Undefined, e.Kind));
}

[Fact]
public void EvaluateContinue_ParseErrorMidScript_IsolatedToChunk()
{
    var r = new Session().EvaluateContinue("1+1\n)bad\n3+3");
    Assert.Contains("2", r.Outputs);
    Assert.Contains("6", r.Outputs);
    Assert.Single(r.Errors);
    Assert.Equal(ErrorKind.Parse, r.Errors[0].Kind);
}

[Fact]
public void EvaluateContinue_BindingPersistsAcrossChunksAfterError()
{
    var r = new Session().EvaluateContinue("let x = 5\nundefined_name\nx + 1");
    Assert.Contains("6", r.Outputs);
    Assert.Single(r.Errors);
}

[Theory]
[InlineData("")]
[InlineData("   \n  ")]
public void EvaluateContinue_BlankSource_NoOutputsNoErrors(string source)
{
    var r = new Session().EvaluateContinue(source);
    Assert.Empty(r.Outputs);
    Assert.Empty(r.Errors);
}

[Fact]
public void EvaluateJsonContinue_CollectsResultsAndErrors()
{
    var jr = new Session().EvaluateJsonContinue("1+1\nundefined_name\n3+3");
    Assert.Equal(2, jr.SafeResults.Length);
    Assert.Single(jr.SafeErrors);
}

[Fact]
public void EvaluateJsonContinue_NoErrors_MatchesShape()
{
    var jr = new Session().EvaluateJsonContinue("1+1\n2+2");
    Assert.Equal(2, jr.SafeResults.Length);
    Assert.Empty(jr.SafeErrors);
}

[Fact]
public void EvaluateJsonContinue_ShowExpr_BindingsEmitted()
{
    var jr = new Session().EvaluateJsonContinue("let x = 5\nundef\nx+1", showExpr: true);
    Assert.Contains(jr.SafeResults, i => i.Name == "x");
    Assert.Single(jr.SafeErrors);
}
```

#### Impact on Existing Tests

- None. `LoadSource` keeps its stop-at-first-error semantics; if extracting
  `SplitStatements`, run the existing `LoadSource`/script-loader tests to confirm no
  regression.

### Step 3: CLI wiring — flag, routing, continue-aware run helpers

**Rationale:** Integration layer; consumes the Core methods from Steps 1-2. Highest
blast radius (touches dispatch + arg parsing), so it comes last among code changes.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | `--continue` parse, `CliRequest.Continue`, routing, `RunSessionTextContinue`/`RunSessionJsonContinue`, `RunBatch` continue branches |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | RED integration tests against the real binary |

#### Changes (`Program.cs`)

**(a) `ParseArgs`** — declare `var cont = false;` with the other locals; add a case:

```csharp
case "--continue":
    cont = true;
    break;
```

and change the construction to
`new CliRequest(expr, files, format, precision, showExpr, cont)`.

**(b) `CliRequest`** — add trailing field:

```csharp
readonly record struct CliRequest(
    string? Expr,
    List<string> Files,
    OutputFormat Format,
    int Precision,
    bool ShowExpr,
    bool Continue);
```

**(c) `Execute`** — route bare `--continue` + piped stdin through the batch path.

Before:
```csharp
if (request.Expr is null && request.Files.Count == 0)
{
    return Console.IsInputRedirected ? RunStdinScript() : RunRepl();
}
return RunBatch(request);
```
After:
```csharp
if (request.Expr is null && request.Files.Count == 0)
{
    if (request.Continue && Console.IsInputRedirected)
    {
        return RunBatch(request);   // continue-aware; stdin is the trailing source
    }
    return Console.IsInputRedirected ? RunStdinScript() : RunRepl();
}
return RunBatch(request);
```

**(d) `TrailingSource`** — make stdin available in the bare-continue case.

Before:
```csharp
if (req.Files.Count > 0 && Console.IsInputRedirected) return Console.In.ReadToEnd();
```
After:
```csharp
if (Console.IsInputRedirected
    && (req.Files.Count > 0 || (req.Continue && req.Expr is null)))
{
    return Console.In.ReadToEnd();
}
```

**(e) `RunBatch`** — when `req.Continue`, route `.calc` text (text mode) and the
trailing source through continue variants, and do **not** early-return on a non-zero
file exit; remember the first non-zero in `int batchExit = 0;` (declared at the top).

In the `.calc` text-mode branch:
```csharp
if (req.Format != OutputFormat.Json)
{
    var exit = req.Continue
        ? RunSessionTextContinue(session, text)
        : RunSessionText(session, text);
    if (!req.Continue && exit != 0) return exit;             // fail-fast (default)
    if (req.Continue && exit != 0 && batchExit == 0) batchExit = exit;  // first error wins
}
```

Data-file branch is **unchanged** (its `return ExitCodeFor(...)` stays fatal even under
`--continue` — decision 6).

At the trailing / JSON tail:
```csharp
if (req.Format == OutputFormat.Json)
{
    var jsonProgram = CombineForJson(accumulated, trailing);
    return req.Continue
        ? RunSessionJsonContinue(session, jsonProgram, req.Precision, req.ShowExpr)
        : RunSessionJson(session, jsonProgram, req.Precision, req.ShowExpr);
}

if (trailing is null) return req.Continue ? batchExit : 0;
var trailingExit = req.Continue
    ? RunSessionTextContinue(session, trailing)
    : RunSessionText(session, trailing);
return req.Continue ? (batchExit != 0 ? batchExit : trailingExit) : trailingExit;
```

**(f) New helpers:**

```csharp
// Continue mode (text): evaluate every statement, print each success to stdout in
// source order, print each error to stderr; return ExitCodeFor(firstError), else 0.
static int RunSessionTextContinue(Session session, string source)
{
    var r = session.EvaluateContinue(source);
    foreach (var w in r.SafeWarnings) Console.Error.WriteLine(w.ToString());
    foreach (var o in r.Outputs) if (o.Length > 0) Console.Out.WriteLine(o);
    foreach (var e in r.Errors) Console.Error.WriteLine(ErrorFormatter.Format(e));
    return r.Errors.IsDefaultOrEmpty ? 0 : ExitCodeFor(r.Errors[0].Kind);
}

// Continue mode (JSON): one §10 envelope carrying all results AND the multi-error
// array; exit code from the first collected error, or 0.
static int RunSessionJsonContinue(Session session, string source, int precision, bool showExpr)
{
    var jr = session.EvaluateJsonContinue(source, precision, showExpr);
    Console.Out.WriteLine(JsonOutputFormatter.Format(jr));
    return jr.SafeErrors.IsDefaultOrEmpty ? 0 : ExitCodeFor(jr.SafeErrors[0].Kind);
}
```

#### Tests to Write FIRST (RED phase) — `CliTests.cs`

```csharp
[Fact] // the observable
public void Cli_ContinuePipedStdin_PrintsResultsAndErrorNonZeroExit()
{
    var r = RunCliWithStdin("1 + 1\nundefined_name\n3 + 3\n", "--continue");
    Assert.Equal("2\n6", r.Stdout.Replace("\r\n", "\n").Trim());
    Assert.Contains("undefined", r.Stderr);
    Assert.Contains("undefined_name", r.Stderr);
    Assert.Equal(3, r.ExitCode);
}

[Fact] // behavior 1
public void Cli_ContinueFile_ErrorOnLine2_EvaluatesBeforeAndAfter()
{
    var tmp = WriteTemp("1 + 1\nundefined_name\n3 + 3\n", ".calc");
    try
    {
        var r = RunCli("--continue", "-f", tmp);
        Assert.Equal("2\n6", r.Stdout.Replace("\r\n", "\n").Trim());
        Assert.Contains("undefined", r.Stderr);
        Assert.Equal(3, r.ExitCode);
    }
    finally { File.Delete(tmp); }
}

[Fact] // behavior 6
public void Cli_ContinueNoErrors_IdenticalToNormalRunExit0()
{
    var cont   = RunCliWithStdin("1+1\n2+2\n", "--continue");
    var normal = RunCliWithStdin("1+1\n2+2\n");
    Assert.Equal(0, cont.ExitCode);
    Assert.Equal("2\n4", cont.Stdout.Replace("\r\n", "\n").Trim());
    Assert.Equal(string.Empty, cont.Stderr.Trim());
    Assert.Equal(normal.Stdout.Replace("\r\n", "\n").Trim(),
                 cont.Stdout.Replace("\r\n", "\n").Trim());
}

[Fact] // behavior 4 — default fail-fast unchanged
public void Cli_NoContinue_FailFastUnchanged()
{
    var r = RunCliWithStdin("1 + 1\nundefined_name\n3 + 3\n");
    Assert.Equal(3, r.ExitCode);
    Assert.DoesNotContain("6", r.Stdout);
}

[Fact] // behavior 3
public void Cli_ContinueJson_PopulatesErrorsArrayAlongsideResults()
{
    var r = RunCliWithStdin("1 + 1\nundefined_name\n3 + 3\n", "--continue", "--format", "json");
    Assert.Contains("\"value\":2", r.Stdout);
    Assert.Contains("\"value\":6", r.Stdout);
    Assert.Contains("\"errors\":[{", r.Stdout);
    Assert.Contains("\"kind\":\"undefined\"", r.Stdout);
    Assert.Equal(3, r.ExitCode);
}

[Fact] // parse error mid-script under --continue → exit 2 (first error is Parse)
public void Cli_ContinueParseErrorMidScript_ContinuesPastIt()
{
    var r = RunCliWithStdin("1+1\n)bad\n3+3\n", "--continue");
    Assert.Equal("2\n6", r.Stdout.Replace("\r\n", "\n").Trim());
    Assert.Equal(2, r.ExitCode);
}

[Fact] // DoD help item
public void Cli_Help_DocumentsContinue()
{
    var r = RunCli("--help");
    Assert.Equal(0, r.ExitCode);
    Assert.Contains("--continue", r.Stdout);
}
```

#### Impact on Existing Tests

- None. All new branches gate on `req.Continue`; `RunStdinScript`, `RunSource`,
  `RunSessionText`, `RunSessionJson`, and the data-file branch are untouched, so the
  default path is byte-identical. The `default:` "unknown option" arm in `ParseArgs` no
  longer fires for `--continue` (intended).

### Step 4: `--help` text

**Rationale:** Documentation is part of the completeness contract; depends on the flag
existing (Step 3).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add `--continue` to the `Options:` block in `HelpText()` |

Add after `--show-expr`:
```
  --continue              Continue after an error in a batch (-f files or piped
                          stdin): evaluate every statement, print results to stdout
                          and errors to stderr; exit code reflects the first error.
```

Covered by `Cli_Help_DocumentsContinue` (Step 3).

### Step 5: Golden test for the spec §10 batch-error-handling JSON example

**Rationale:** DoD item; depends on the Core continue path (Step 2) and the multi-error
formatter (Step 1).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/CalcRunner.cs` | modify | Add `EvaluateJsonContinue` seam |
| `tests/Calc.Golden.Tests/JsonContinueGoldenTests.cs` | create | Locked-output golden test |

#### New Code (`CalcRunner.cs`)

```csharp
/// <summary>
/// Evaluates a multi-statement program in --continue JSON mode and returns the
/// spec §10 envelope with the multi-error <c>errors</c> array. Locks the batch
/// error-handling example (spec §10).
/// </summary>
public static string EvaluateJsonContinue(string input) =>
    JsonOutputFormatter.Format(new Session().EvaluateJsonContinue(input));
```

#### New Code (`JsonContinueGoldenTests.cs`)

```csharp
namespace Calc.Golden.Tests;

/// <summary>
/// Hand-written golden test for the spec §10 "Batch Error Handling" example:
/// --continue collects all results AND every error in one JSON envelope. The spec
/// gives no #=> example (multi-statement JSON cannot be expressed in the single-line
/// corpus), so this locks the canonical shape directly via the Core continue path.
/// </summary>
public class JsonContinueGoldenTests
{
    [Fact]
    public void ContinueJson_ResultsAndErrorsArray_MatchesSpec10()
    {
        var json = CalcRunner.EvaluateJsonContinue("1 + 1\nundefined_name\n3 + 3");
        Assert.Equal(
            "{\"results\":[{\"expr\":\"1 + 1\",\"value\":2},{\"expr\":\"3 + 3\",\"value\":6}]," +
            "\"precision\":12,\"angle\":\"rad\"," +
            "\"errors\":[{\"kind\":\"undefined\",\"message\":\"<CAPTURE VERBATIM>\"}]}",
            json);
    }
}
```

**Action for the executing agent:** the `message` text for the undefined name is
produced by the evaluator's `Undefined` error. Capture the literal string once (run the
test, read the actual assertion failure, paste it verbatim) to lock the golden. The
`kind` token is `undefined`; the `results`/`precision`/`angle` portions are fully
determined by the existing formatter.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/JsonOutputFormatterTests.cs` | existing 5 envelope + error cases | none (byte-identical via `SafeErrors` fallback) | add 3 new tests |
| `tests/Calc.Core.Tests/SessionContinueTests.cs` | (new file) | new | create |
| `tests/Calc.Integration.Tests/CliTests.cs` | existing CLI suite | none (gated on `Continue`) | add 7 new tests |
| `tests/Calc.Golden.Tests/JsonOutputGoldenTests.cs`, `JsonLoadGoldenTests.cs` | existing | none | — |
| `tests/Calc.Golden.Tests/JsonContinueGoldenTests.cs` | (new file) | new | create |
| script-loader / `LoadSource` tests | existing | none (only if `SplitStatements` extracted — verify) | run to confirm |

## Risks and Edge Cases

- **Risk:** Adding `Errors`/`Continue` as positional record fields breaks existing
  constructions. → **Mitigation:** both are added **last** (after an already-defaulted
  param) with `= default`/declared default, so every existing call compiles; confirm by
  building.
- **Edge case:** empty stdin + `--continue` → `SplitStatements("")` yields nothing →
  text prints nothing, exit 0; JSON prints `{"results":[],"precision":12,"angle":"rad","errors":[]}`,
  exit 0. → **Handling:** `EvaluateContinue_BlankSource_*` test.
- **Edge case:** `--continue` with zero errors (behavior 6) → outputs in source order,
  exit 0, output identical to a normal run. → **Handling:** `Cli_ContinueNoErrors_IdenticalToNormalRunExit0`
  asserts parity.
- **Edge case:** parse error mid-script under `--continue` → isolated per chunk;
  neighbors evaluate; exit `ExitCodeFor(Parse)` = 2. → **Handling:**
  `EvaluateContinue_ParseErrorMidScript_IsolatedToChunk`, `Cli_ContinueParseErrorMidScript_ContinuesPastIt`.
  Documented limitation: a `;`-separated **single line** (`a; )bad; b`) fails as one
  chunk — not in scope/observable.
- **Edge case:** multiple errors of different kinds → exit code from the first
  collected error via `ExitCodeFor`. Deterministic, source-order. → **Handling:**
  `EvaluateContinue_MultipleErrors_CollectsAllInOrder` + CLI exit assertions.
- **Edge case:** `-f` data file (.csv/.tsv/.json) load IO error under `--continue` →
  stays FATAL (structural batch failure). → **Handling:** data-file branch of `RunBatch`
  is left unchanged; documented in decision 6.
- **Edge case:** in-script `load "missing.csv"` under `--continue` → surfaces as a
  per-statement `CalcError` and IS collected/continued past (mid-script evaluation).
  Intentional and consistent.
- **Risk:** default (no-flag) path drift. → **Mitigation:** every new branch gated on
  `req.Continue`; `Cli_NoContinue_FailFastUnchanged` + the full existing `CliTests`
  suite guard it.
- **Edge case:** warnings emitted per chunk (e.g. builtin shadowing) → emitted once per
  triggering chunk, same as today's per-fragment behavior; exit-code-neutral.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:
```bash
printf '1 + 1\nundefined_name\n3 + 3\n' | dotnet run --project src/Calc.Cli -- --continue
# expect: stdout "2" then "6"; stderr a runtime error for undefined_name; exit code non-zero (3)
```
