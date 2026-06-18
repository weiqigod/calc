# Implementation Plan: P4-011

## Overview
Add the `--timeout MS` flag (cancellation-bounded evaluation → `Error[timeout]` / exit 5), a SIGINT handler (exit 130), the `ErrorKind.Timeout` value, and consolidate every data-import error site so file-not-found / unsupported-format / csv-parse / json-parse render identically and map to exit 4 across `-e`, `-f`, in-script `load`, and piped stdin.

## Task Details
- **ID:** P4-011
- **Title:** --timeout flag, exit codes 4/5/130, and cross-cutting IO error audit
- **Phase:** P4: I/O, Batch, and Data Import
- **Priority:** 3
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P4-005 | CLI -f for .csv/.tsv/.json data files + shared-scope multi-file batch | done |
| P4-007 | --continue batch mode | done |

## Architectural Decisions (open questions resolved)

These were ambiguous in the task/spec; resolved here for the implementer.

| Question | Decision | Rationale |
|----------|----------|-----------|
| `--timeout 0` semantics | `0` and negatives are a **usage error → exit 2** (`--timeout must be a positive integer`). Absence of the flag = no limit (spec §3 default `none`). | "0 ms" instant-timeout is useless; "0 = no limit" duplicates the default. Mirrors the existing `--precision` rule (`p < 1` → usage error). Behavior 3 already requires negatives → exit 2; folding `0` in is internally consistent. Documented in `--help`. |
| Distinguish timeout (5) vs SIGINT (130) — both cancel the token | One `CancellationTokenSource` + a `volatile bool sigintRequested` flag set inside the `Console.CancelKeyPress` handler. On `OperationCanceledException`: `sigintRequested ? 130 : 5`. | A bare token cannot say *why* it fired; a flag set by the signal handler is the simplest reliable discriminator and avoids racing two timers. |
| Timeout message text (spec gives none) | `Error[timeout] evaluation timed out`. Behaviors only require the `Error[timeout]` token + exit 5, so the exact text is implementation-chosen and locked by our own golden/integration assertion on the `Error[timeout]` prefix. | No canonical string in spec §3/§11/§13. |
| REPL `--timeout` scope | `--timeout` applies to the **batch / `-e` / piped-stdin path** (the required observable). REPL plumbing is NOT in scope for this slice; the REPL is launched via a separate path that does not parse `--timeout` today. Documented in `--help` that `--timeout` bounds non-interactive evaluation. | Keeps blast radius small; the observable and all behaviors target the batch path. Wiring per-line REPL timeout is a future slice. |
| Timeout during data import vs pure eval | The token is checked **inside the evaluator**; file reads are fast and synchronous. A timeout while *evaluating* maps to `Timeout`→5; a genuine IO failure stays its IO kind →4. If an IO `CalcError` is already thrown, it wins (it propagates before the timer matters). | Spec frames timeout as "evaluation exceeds the limit"; import I/O is not the long-running part. |
| `OperationCanceledException` must not leak as `Error[runtime]`/3 | Caught explicitly: converted to `CalcError(Timeout)` at the Interpreter/Session seams, AND a dedicated `catch (OperationCanceledException)` arm in `Program.Execute` placed **before** the generic `catch (Exception)` net (the SIGINT-130 discriminator path). | CLAUDE.md: a modelled cancellation is a user-facing outcome and must map cleanly, not fall into the runtime safety net. |
| `--continue` + timeout | A timeout is process-fatal (out of time budget): it stops the `--continue` batch with exit 5, it is NOT collected-and-continued. `OperationCanceledException` propagates out of `EvaluateContinue` (not caught-and-continued) → seam converts to Timeout → 5. | Out of time is not a per-statement error. |

### IO-error consolidation decision (the capstone audit)
Root cause of the cross-cutting inconsistency: `ErrorFormatter.Format` renders **every** error as `Error[{kind}]{location}: {message}` — so a `SourceSpan.None` (file-level) error gets `Error[file-not-found]: file '...' not found` **with a colon**, which diverges from spec §11 (`Error[file-not-found] file 'missing.csv' not found`, **no colon**). Today the CLI works around this with a `FileNotFound` special-case in `Program.cs` (lines 313-329), while the REPL `:load` path renders the colon form, and `ScriptLoader` emits a divergent unsupported-format message + a hint the spec does not show.

**Fix at the single source of truth:** change `ErrorFormatter.Format` so a `None`-span error uses a **space** separator (`Error[{kind}] {message}`) instead of `": "`. The colon stays only when a location is present (`at col N: …`). This matches spec §11 exactly and lets every caller (`ScriptCommands` `:load`, `Program` `-f`, `RunSessionText*`) render uniformly. Then:
- Delete the `FileNotFound` colon special-case in `Program.cs` (now redundant).
- Unify `ScriptLoader` unsupported-format wording to the spec §11 form and drop the divergent `supported: …` hint.
- Route the CLI `-f .calc` unsupported-extension / missing-file cases through the same formatter seam (remove hand-rolled inline strings).

This satisfies behavior 5 (consistent message + exit 4 across all entry points).

## Implementation Steps

Ordered by smallest blast radius first: leaf enum → additive Core threading (defaulted params, no caller breaks) → riskier cross-project IO audit → CLI assembly (depends on all above).

---

### Step 1: Add `ErrorKind.Timeout`
**Rationale:** Zero blast radius — a new enum member; `ErrorFormatter.KindToken` auto-kebab-cases `Timeout` → `timeout` with no formatter change. Unblocks every later step that references the kind.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Append `Timeout` member with XML doc |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Add `[InlineData(ErrorKind.Timeout, "timeout")]` to the kind-token theory (line ~47) |

#### Current Code
```csharp
    /// <summary>A JSON data file that is not syntactically valid JSON during
    /// <c>load</c>. Renders as <c>json-parse</c> (spec §11). Carries the offending
    /// 1-based line number and a trailing-comma hint in its message.</summary>
    JsonParse,
}
```

#### New Code
```csharp
    /// <summary>A JSON data file that is not syntactically valid JSON during
    /// <c>load</c>. Renders as <c>json-parse</c> (spec §11). Carries the offending
    /// 1-based line number and a trailing-comma hint in its message.</summary>
    JsonParse,

    /// <summary>Evaluation exceeded the <c>--timeout</c> budget (spec §3, §13).
    /// Renders as <c>timeout</c>; the CLI maps it to exit code 5.</summary>
    Timeout,
}
```

#### Tests to Write FIRST (RED phase)
```csharp
// tests/Calc.Core.Tests/ErrorFormatterTests.cs — added to existing [Theory]
[InlineData(ErrorKind.Timeout, "timeout")]
public void KindToken_RendersKebabCase(ErrorKind kind, string expectedTag) { /* existing body */ }
```

#### Impact on Existing Tests
- No existing tests break (additive enum member).

---

### Step 2: Thread `CancellationToken` into the Evaluator (Core, I/O-free)
**Rationale:** Core-internal and additive. The single `Evaluate(Expr, Environment)` dispatch (line 388) is the chokepoint every recursive hot path (reduce/map/filter/zipWith/comprehension/user-functions via `ApplyCallable`) funnels through. `CancellationToken` is a `System.Threading` primitive, **not I/O** — it respects the Calc.Core boundary. All new params are defaulted, so no caller breaks.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `_cancellation` field; carry it through the full ctor + `WithImportResolver`; add `WithCancellation`; add `ThrowIfCancellationRequested` at top of `Evaluate` and a throttled check in `EvalRange` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add cancellation unit tests |

#### Current Code
```csharp
    public Evaluator(
        UnitRegistry units,
        Func<string, ImportResult>? importResolver,
        Func<Environment, string, ImmutableArray<(string Name, CalcValue Value)>, Environment>? mergeAction)
    {
        _units = units;
        _importResolver = importResolver;
        _mergeAction = mergeAction;
    }

    internal Evaluator WithImportResolver(
        Func<string, ImportResult> resolver,
        Func<Environment, string, ImmutableArray<(string Name, CalcValue Value)>, Environment> mergeAction) =>
        new(_units, resolver, mergeAction);
```
```csharp
    public CalcValue Evaluate(Expr expr, Environment env) => expr switch
    {
        NumberLiteral { IsOverflow: true } n => throw new CalcError(/*...*/),
        // ...
    };
```
```csharp
        var builder = ImmutableArray.CreateBuilder<CalcValue>((int)count);
        var value = start;
        for (var k = 0L; k < count; k++)
        {
            builder.Add(new IntegerValue(value));
            value += step;
        }
```

#### New Code
```csharp
    private readonly CancellationToken _cancellation;

    public Evaluator(
        UnitRegistry units,
        Func<string, ImportResult>? importResolver,
        Func<Environment, string, ImmutableArray<(string Name, CalcValue Value)>, Environment>? mergeAction,
        CancellationToken cancellation = default)
    {
        _units = units;
        _importResolver = importResolver;
        _mergeAction = mergeAction;
        _cancellation = cancellation;
    }

    internal Evaluator WithImportResolver(
        Func<string, ImportResult> resolver,
        Func<Environment, string, ImmutableArray<(string Name, CalcValue Value)>, Environment> mergeAction) =>
        new(_units, resolver, mergeAction, _cancellation);   // preserve token across the resolver copy

    /// <summary>Returns a copy of this evaluator bound to <paramref name="cancellation"/>,
    /// preserving the unit registry and any wired import resolver.</summary>
    internal Evaluator WithCancellation(CancellationToken cancellation) =>
        new(_units, _importResolver, _mergeAction, cancellation);
```
```csharp
    public CalcValue Evaluate(Expr expr, Environment env)
    {
        // Cancellation chokepoint: every recursive hot path (reduce/map/filter/zipWith/
        // comprehension/user-function body, via ApplyCallable) funnels through here, so one
        // check gives per-operation granularity. On the default (no --timeout) path this is a
        // single non-volatile field read + branch — free.
        _cancellation.ThrowIfCancellationRequested();
        return expr switch
        {
            NumberLiteral { IsOverflow: true } n => throw new CalcError(/*...*/),
            // ... (unchanged)
        };
    }
```
```csharp
        var builder = ImmutableArray.CreateBuilder<CalcValue>((int)count);
        var value = start;
        for (var k = 0L; k < count; k++)
        {
            // Throttled check: EvalRange materializes without re-entering Evaluate, so it needs
            // its own observation point. Check every 16384 elements to keep cancellation
            // responsive (≤ a few ms at 1M elements) without per-element overhead.
            if ((k & 0x3FFF) == 0) _cancellation.ThrowIfCancellationRequested();
            builder.Add(new IntegerValue(value));
            value += step;
        }
```

#### Tests to Write FIRST (RED phase)
```csharp
// tests/Calc.Core.Tests/EvaluatorTests.cs
[Fact]
public void Evaluate_WithAlreadyCanceledToken_ThrowsOperationCanceled()
{
    using var cts = new CancellationTokenSource();
    cts.Cancel();
    var evaluator = new Evaluator(new UnitRegistry(), null, null, cts.Token);
    var program = Parser.Parse("1 + 1").Value;   // match existing parse helper in tests
    Assert.Throws<OperationCanceledException>(() => evaluator.EvaluateProgram(program));
}

[Fact]
public void Evaluate_FastExpression_NotCanceled_Succeeds()
{
    var evaluator = new Evaluator(new UnitRegistry(), null, null, CancellationToken.None);
    var program = Parser.Parse("2 + 2").Value;
    var values = evaluator.EvaluateProgram(program);
    Assert.Equal("4", values[0].ToString());   // adapt to existing value-assert convention
}

[Fact]
public void EvalRange_LongRange_WithCanceledToken_ObservesCancellation()
{
    using var cts = new CancellationTokenSource();
    cts.Cancel();
    var evaluator = new Evaluator(new UnitRegistry(), null, null, cts.Token);
    var program = Parser.Parse("[1..1000000]").Value;
    Assert.Throws<OperationCanceledException>(() => evaluator.EvaluateProgram(program));
}
```
(Adapt parse/assert helpers to the existing `EvaluatorTests` conventions discovered during execution.)

#### Impact on Existing Tests
- No existing tests break — every new parameter is defaulted (`= default` / `CancellationToken.None`), so existing `Evaluator` construction and `Evaluate` calls compile and behave unchanged. Repo-wide grep confirmed there are zero existing `CancellationToken` call sites to migrate.

---

### Step 3: `Interpreter` token overloads (Core)
**Rationale:** The one-shot facade (`Run`, `TryRun`, `TryRunJson`) is used by `-e`/stdin and the golden harness. Additive defaulted token; converts a leaked `OperationCanceledException` into a modelled `CalcError(Timeout)` at the boundary so it never escapes Core as a raw exception.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Interpreter.cs` | modify | Add `CancellationToken cancellation = default` to `Run`, `TryRun`, `TryRunJson`; build the evaluator via `.WithCancellation(cancellation)`; add `catch (OperationCanceledException) when (cancellation.IsCancellationRequested)` → `CalcError(Timeout)` |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | modify | Add `TryRun_WithCanceledToken_ReturnsTimeoutError` |

#### New Code (pattern, applied to each method)
```csharp
public static RunResult TryRun(
    string source,
    int precision = ValueFormatter.DefaultPrecision,
    NotationMode notation = NotationMode.Auto,
    CancellationToken cancellation = default)
{
    try
    {
        // ... existing parse + new Evaluator(units).WithCancellation(cancellation) eval ...
    }
    catch (CalcError error)
    {
        return new RunResult(string.Empty, error);   // existing arm
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
    {
        return new RunResult(string.Empty,
            new CalcError(ErrorKind.Timeout, Ast.SourceSpan.None, "evaluation timed out"));
    }
}
```
`Run` (which throws rather than returns) gets the same `catch (OperationCanceledException) when (...)` re-thrown as `throw new CalcError(ErrorKind.Timeout, SourceSpan.None, "evaluation timed out")`. `TryRunJson` returns a `JsonRunResult` carrying the `Timeout` error.

#### Tests to Write FIRST (RED phase)
```csharp
// tests/Calc.Core.Tests/InterpreterTests.cs
[Fact]
public void TryRun_WithCanceledToken_ReturnsTimeoutError()
{
    using var cts = new CancellationTokenSource();
    cts.Cancel();
    var result = Interpreter.TryRun("[1..1000000]", cancellation: cts.Token);
    Assert.NotNull(result.Error);
    Assert.Equal(ErrorKind.Timeout, result.Error!.Kind);
}
```

#### Impact on Existing Tests
- No breaks — defaulted token; the golden `CalcRunner` and all existing `Interpreter.*` callers compile unchanged.

---

### Step 4: `Session` token plumbing (Core)
**Rationale:** The stateful seam the CLI batch path calls. Additive defaulted token on each eval method; uses `_evaluator.WithCancellation(token)` for that call (a copy — does NOT mutate the persistent `_evaluator`, preserving the import-resolver wiring). Converts leaked cancellation to `CalcError(Timeout)`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add `CancellationToken cancellation = default` to `Evaluate`, `EvaluateJson`, `EvaluateContinue`, `EvaluateJsonContinue`, `LoadSource`; evaluate via `_evaluator.WithCancellation(cancellation)`; add `catch (OperationCanceledException) when (cancellation.IsCancellationRequested)` arms returning the `Timeout` error in each method's existing error shape |
| `tests/Calc.Core.Tests/SessionTests.cs` | modify | Add `Evaluate_WithCanceledToken_ReturnsTimeoutError` |

#### New Code (pattern)
```csharp
public SessionResult Evaluate(
    string source,
    int precision = ValueFormatter.DefaultPrecision,
    NotationMode notation = NotationMode.Auto,
    CancellationToken cancellation = default)
{
    try
    {
        var evaluator = _evaluator.WithCancellation(cancellation);
        // ... existing body using `evaluator` instead of `_evaluator` for the eval call ...
    }
    catch (CalcError err) { /* existing */ }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
    {
        return /* SessionResult carrying new CalcError(ErrorKind.Timeout, SourceSpan.None, "evaluation timed out") */;
    }
}
```
`EvaluateContinue`/`EvaluateJsonContinue`: the per-statement loop shares the token; a cancellation is process-fatal and propagates out (it is NOT collected like a per-statement `CalcError`) — caught at the method boundary and returned as a single `Timeout` error so the CLI exits 5 even under `--continue`.

> Note: the persistent `_environment` must remain consistent — only swap the evaluator for the eval call; do not persist the cancellation-bound copy into `_evaluator`.

#### Tests to Write FIRST (RED phase)
```csharp
// tests/Calc.Core.Tests/SessionTests.cs
[Fact]
public void Evaluate_WithCanceledToken_ReturnsTimeoutError()
{
    using var cts = new CancellationTokenSource();
    cts.Cancel();
    var session = new Session();
    var result = session.Evaluate("[1..1000000]", cancellation: cts.Token);
    Assert.NotNull(result.Error);
    Assert.Equal(ErrorKind.Timeout, result.Error!.Kind);
}
```

#### Impact on Existing Tests
- No breaks — defaulted token; all existing `Session.*` callers compile unchanged.

---

### Step 5: Cross-cutting IO-error unification (Calc.Core formatter + Calc.IO + Calc.Cli)
**Rationale:** The capstone audit. Highest blast radius (three projects), so it lands after the additive Core timeout work is green and isolated. Fixing `ErrorFormatter` is the single-source-of-truth change that lets all entry points converge.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorFormatter.cs` | modify | `None`-span errors render `Error[{kind}] {message}` (space, no colon); keep `": "` only with a location |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Update line ~148 expectation to the no-colon form (deliberate spec §11 correction) |
| `src/Calc.IO/ScriptLoader.cs` | modify | Unify unsupported-format message to spec §11 wording; drop the divergent `supported: …` hint (3 sites: lines ~70, ~123, ~139) |
| `src/Calc.Cli/Program.cs` | modify | Delete the `FileNotFound` colon special-case (lines ~313-329) → call `ErrorFormatter.Format(e)` uniformly; route the `-f` unsupported-extension / missing-`.calc` cases through a `CalcError` + `ErrorFormatter.Format` instead of hand-rolled strings (lines ~245-269) |

#### Current Code (formatter)
```csharp
        var message = $"Error[{KindToken(error.Kind)}]{location}: {error.Message}";
```

#### New Code (formatter)
```csharp
        // Location present → "Error[kind] at col N: message". No location (SourceSpan.None,
        // file-level errors like file-not-found / unsupported-format) → "Error[kind] message"
        // with a single space, matching spec §11 (no colon without a location).
        var separator = span.Line == 0 ? " " : ": ";
        var message = $"Error[{KindToken(error.Kind)}]{location}{separator}{error.Message}";
```

#### Current Code (ScriptLoader, representative site)
```csharp
            throw new CalcError(
                ErrorKind.UnsupportedFormat,
                Calc.Core.Ast.SourceSpan.None,
                $"unsupported file type '{Path.GetExtension(path)}'",
                hint: "supported: .calc, .csv, .tsv, .json");
```

#### New Code (ScriptLoader)
```csharp
            throw new CalcError(
                ErrorKind.UnsupportedFormat,
                Calc.Core.Ast.SourceSpan.None,
                $"unsupported file type '{Path.GetExtension(path)}'; expected .calc, .csv, .tsv, or .json");
```
(The nested-`.calc`-from-script site keeps its distinct message but adopts the no-hint/spec separator via the formatter automatically; verify its message remains clear without the hint or keep a short hint if needed — implementer's judgment, but it must not be a file-not-found/unsupported wording the spec §11 goldens assert on.)

#### Current Code (Program.cs `-f` data-file catch)
```csharp
            catch (CalcError e)   // FileNotFound, CsvParse, JsonParse, CircularLoad
            {
                if (e.Kind == ErrorKind.FileNotFound)
                {
                    Console.Error.WriteLine($"Error[file-not-found] {e.Message}");
                }
                else
                {
                    Console.Error.WriteLine(ErrorFormatter.Format(e));
                }
                return ExitCodeFor(e.Kind);
            }
```

#### New Code (Program.cs)
```csharp
            catch (CalcError e)   // FileNotFound, CsvParse, JsonParse, CircularLoad
            {
                // ErrorFormatter now renders None-span errors without the colon (spec §11),
                // so every IO kind routes through one path.
                Console.Error.WriteLine(ErrorFormatter.Format(e));
                return ExitCodeFor(e.Kind);
            }
```
For the `-f` unsupported-extension and missing-`.calc` cases (lines ~245-269), construct the matching `CalcError(UnsupportedFormat | FileNotFound, SourceSpan.None, …)` and render via `ErrorFormatter.Format`, removing the hand-rolled `Console.Error.WriteLine($"Error[...]")` strings, so the message is byte-identical to the `ScriptLoader` / REPL / in-script paths.

#### Tests to Write FIRST (RED phase)
```csharp
// tests/Calc.Core.Tests/ErrorFormatterTests.cs — replaces the colon expectation
[Fact]
public void Format_NoLocation_OmitsColon()  // spec §11: no colon without a location
{
    var error = new CalcError(ErrorKind.FileNotFound, SourceSpan.None, "file 'x.calc' not found");
    Assert.Equal("Error[file-not-found] file 'x.calc' not found", ErrorFormatter.Format(error));
}
```
Plus a new golden test (Step 6) locking the four spec §11 strings end-to-end.

#### Impact on Existing Tests
- `tests/Calc.Core.Tests/ErrorFormatterTests.cs` line ~148 (`Format_NoLocation_OmitsLocationClause`) — **breaks**: currently asserts the colon form `Error[file-not-found]: file 'x.calc' not found`. Fix: update to the no-colon form (this is the one load-bearing, spec-driven assertion change; flag in the commit message).
- `tests/Calc.Integration.Tests/CliTests.cs` line ~2604 (`Error[file-not-found] file '{missing}' not found`, no colon) and line ~2618 (unsupported-format spec wording) — **stay green** (already the target spec form).
- REPL `:load` tests (`CliTests` ~992) and CSV/JSON load-error goldens — assert via `Contains("file-not-found")` / `Contains("json-parse")` → **stay green**.
- Search `tests/Calc.IO.Tests` and `tests/Calc.Repl.Tests` for any exact-string assertion on the old `supported: .calc, .csv, .tsv, .json` hint or the colon file-not-found form during execution; update to the unified spec wording where found.

---

### Step 6: CLI — `--timeout` parse, timer, SIGINT handler, exit codes, help (Calc.Cli)
**Rationale:** Last — it assembles everything above into user-visible behaviour. Depends on `ErrorKind.Timeout`, the Session token, and the unified formatter.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add `--timeout` to `ParseArgs`; add `int? TimeoutMs` to `CliRequest`; thread token through `RunBatch`/`RunBatchTo`/`RunSession*`; create `CancellationTokenSource(ms)` + `Console.CancelKeyPress` SIGINT handler; add `Timeout => 5` to `ExitCodeFor`; add `MapCancellation`; `catch (OperationCanceledException)` arm; update `--help` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add timeout / invalid-arg / data-import-consistency / help integration tests |
| `tests/Calc.Cli.Tests` (if present) or unit-test `MapCancellation` | add | Unit-test the 130-vs-5 mapping (covers SIGINT path without a flaky real signal) |

#### New Code (ParseArgs — mirrors `--precision`)
```csharp
            case "--timeout":
                if (args.Length <= i + 1)
                {
                    return (default, "missing argument for --timeout; try --help");
                }

                if (!int.TryParse(args[++i], out var ms) || ms < 1)
                {
                    return (default, "--timeout must be a positive integer");
                }

                timeoutMs = ms;
                break;
```

#### New Code (CliRequest)
```csharp
readonly record struct CliRequest(
    string? Expr, List<string> Files, OutputFormat Format, int Precision,
    NotationMode Notation, bool ShowExpr, bool Continue, string? Output,
    int? TimeoutMs);   // null = no limit (spec §3 default)
```

#### New Code (exit-code map + cancellation mapping)
```csharp
static int ExitCodeFor(ErrorKind kind) => kind switch
{
    ErrorKind.Parse => 2,
    ErrorKind.FileNotFound or ErrorKind.UnsupportedFormat
        or ErrorKind.CsvParse or ErrorKind.JsonParse or ErrorKind.CircularLoad => 4,
    ErrorKind.Timeout => 5,
    _ => 3,
};

// Pure, unit-testable: SIGINT wins (130); otherwise an expired --timeout (5).
static int MapCancellation(bool sigintRequested) => sigintRequested ? 130 : 5;
```

#### New Code (timer + SIGINT wiring, in `RunBatch`/`Execute`)
```csharp
using var cts = req.TimeoutMs is int ms
    ? new CancellationTokenSource(ms)   // auto-cancels after ms
    : new CancellationTokenSource();     // never auto-fires (no --timeout)
var sigintRequested = false;
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;          // we own the exit code, not the runtime
    sigintRequested = true;
    cts.Cancel();
};
// ... thread cts.Token into RunBatchTo → RunSessionText* → session.Evaluate*(... cts.Token) ...
```
And the catch arm, placed **before** the generic `catch (Exception)` in `Execute`:
```csharp
catch (OperationCanceledException)
{
    if (!sigintRequested)
    {
        Console.Error.WriteLine("Error[timeout] evaluation timed out");
    }
    return MapCancellation(sigintRequested);   // 130 or 5
}
```
> Most timeouts already surface as `CalcError(Timeout)` from the Session seam (Step 4) → `ExitCodeFor` → 5 with the message printed by `RunSessionText`. The `OperationCanceledException` arm is the belt-and-suspenders path (and the SIGINT-130 discriminator) for cancellation that escapes the seam.

#### New Code (`--help`)
Add to Options:
```
  --timeout MS            Abort evaluation after MS milliseconds (default: no limit;
                          bounds non-interactive -e / -f / piped evaluation). On expiry
                          prints Error[timeout] and exits 5.
```
Replace the exit-code block (lines ~577-578):
```
Exit codes: 0 success, 2 parse/usage error, 3 runtime error,
            4 IO error (file not found, unsupported format, csv/json parse),
            5 timeout (--timeout exceeded), 130 interrupted (SIGINT / Ctrl-C).
```

#### Tests to Write FIRST (RED phase)
```csharp
// tests/Calc.Integration.Tests/CliTests.cs

[Fact]  // THE OBSERVABLE
public void Cli_Timeout_ExpiredEvaluation_Exit5()
{
    var r = RunCli("--timeout", "1", "-e", "reduce (x y -> x + y) 0 [1..1000000]");
    Assert.Equal(5, r.ExitCode);
    Assert.Contains("Error[timeout]", r.Stderr);
    Assert.Empty(r.Stdout.Trim());
}

[Fact]
public void Cli_Timeout_FastExpression_Exit0()
{
    var r = RunCli("--timeout", "500", "-e", "2 + 2");
    Assert.Equal(0, r.ExitCode);
    Assert.Equal("4", r.Stdout.Trim());
}

[Theory]
[InlineData("0")]
[InlineData("-5")]
[InlineData("abc")]
public void Cli_Timeout_InvalidArg_Exit2(string value)
{
    var r = RunCli("--timeout", value, "-e", "1");
    Assert.Equal(2, r.ExitCode);
    Assert.Contains("--timeout must be a positive integer", r.Stderr);
}

[Fact]
public void Cli_Help_DocumentsTimeoutAndFullExitCodeTable()
{
    var r = RunCli("--help");
    Assert.Equal(0, r.ExitCode);
    Assert.Contains("--timeout", r.Stdout);
    Assert.Contains("5 timeout", r.Stdout);
    Assert.Contains("130", r.Stdout);
}

// Data-import error consistency across entry points (behavior 5) — exit 4, identical message.
[Theory]
[InlineData("file-not-found")]
[InlineData("unsupported-format")]
[InlineData("csv-parse")]
[InlineData("json-parse")]
public void Cli_DataImportError_ConsistentMessageAndExit4_AcrossEntryPoints(string kind)
{
    // Build the trigger per kind; assert the SAME stderr message and exit 4 whether
    // triggered via `-f FILE` and via piped in-script `load "FILE"` (RunCliWithStdin).
    // (Construct fixtures via WriteTemp / testdata; assert exact spec §11 strings.)
}

// Unit-level SIGINT-vs-timeout mapping (covers 130 without a flaky real signal):
[Theory]
[InlineData(true, 130)]
[InlineData(false, 5)]
public void MapCancellation_DistinguishesSigintFromTimeout(bool sigint, int expected)
{
    Assert.Equal(expected, /* Program.MapCancellation(sigint) — expose as testable seam */);
}
```

#### Golden test (DoD requirement)
```csharp
// tests/Calc.Golden.Tests/DataImportErrorGoldenTests.cs (new)
// Locks the four spec §11 error strings rendered through the unified formatter seam:
//   Error[file-not-found] file 'missing.csv' not found
//   Error[unsupported-format] unsupported file type '.png'; expected .calc, .csv, .tsv, or .json
//   Error[csv-parse] at row 15: expected 4 columns, found 3
//   Error[json-parse] at line 8: unexpected token ']'  (+ hint line)
// Each asserted with exit code 4.
```

#### Impact on Existing Tests
- New CLI branches (SIGINT handler, timeout arm) covered by the timeout integration test + the `MapCancellation` unit test. No existing CLI test breaks (the unified formatter change is covered in Step 5; existing help-content asserts use `Contains`).

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | `Format_NoLocation_OmitsLocationClause` (~148) | breaks | Update expected to no-colon form `Error[file-not-found] file 'x.calc' not found` (spec §11) |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | kind-token theory (~47) | extend | Add `[InlineData(ErrorKind.Timeout, "timeout")]` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new cancellation tests | add | 3 new tests |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | `TryRun_WithCanceledToken_…` | add | 1 new test |
| `tests/Calc.Core.Tests/SessionTests.cs` | `Evaluate_WithCanceledToken_…` | add | 1 new test |
| `tests/Calc.Integration.Tests/CliTests.cs` | timeout / invalid-arg / help / data-import consistency / MapCancellation | add | ~6 new tests/theories |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_BatchMissingFile_…` (~2604), `Cli_BatchUnsupportedExtension_…` (~2618) | none | already spec form — verify still green |
| `tests/Calc.Golden.Tests/DataImportErrorGoldenTests.cs` | spec §11 four strings | add | new golden file |
| `tests/Calc.IO.Tests`, `tests/Calc.Repl.Tests` | any exact-string assert on old hint/colon form | possibly breaks | search during execution; update to unified wording |

## Risks and Edge Cases
- **Risk: SIGINT integration test flakiness.** `Process.Kill` ≠ SIGINT; sending a real `SIGINT` to a child from xUnit is OS-specific and flaky. → **Mitigation:** cover the 130-vs-5 decision via the pure `MapCancellation` unit test (satisfies coverage); the DoD-required real-binary integration tests are timeout(5) and data-import(4), both deterministic. Optionally add a POSIX-only best-effort signal test (`Skip` on Windows) but do not gate the build on it.
- **Risk: `OperationCanceledException` leaking as `Error[runtime]`/3.** → **Mitigation:** explicit `catch` arms at every Interpreter/Session seam plus the `Program.Execute` arm before the generic net; add a regression assertion that a timeout never prints `Error[runtime]`.
- **Edge case: cancellation granularity vs the no-timeout hot path.** `ThrowIfCancellationRequested()` on `CancellationToken.None` is a single field read + branch — no allocation, negligible vs the §18 <60ms startup target. → **Handling:** one check at the top of `Evaluate`; throttled (`& 0x3FFF`) in `EvalRange`. Behavior 6 (no `--timeout` → no limit) holds: a `default` token never cancels.
- **Edge case: `--timeout 1` fires before evaluation starts.** That is fine — the first `ThrowIfCancellationRequested` trips → exit 5. The observable uses a 1M-element reduce, comfortably slow enough.
- **Edge case: CTS / handler lifetime.** `using var cts`; the process exits right after batch evaluation, so the `CancelKeyPress` handler does not outlive a request. (No REPL plumbing in scope, so no per-line leak.)
- **Edge case: `--continue` + timeout.** Timeout is process-fatal → propagates out of `EvaluateContinue` (not collected) → exit 5, not the first-error exit.
- **Risk: removing the unsupported-format hint surprises users.** Spec §11 shows no hint, so removal is correct; note in CHANGELOG.

## Verification

```bash
dotnet build /Users/peterlindqvist/kod/active/Calc/Calc.sln
dotnet test  /Users/peterlindqvist/kod/active/Calc/Calc.sln
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:
```bash
# Timeout fires → Error[timeout], exit 5
dotnet run --project src/Calc.Cli -- --timeout 1 -e "reduce (x y -> x + y) 0 [1..1000000]"; echo "exit=$?"
#   expect: stderr "Error[timeout] ..." ; exit=5

# Same expression WITHOUT --timeout completes normally (exit 0)
dotnet run --project src/Calc.Cli -- -e "reduce (x y -> x + y) 0 [1..1000000]"; echo "exit=$?"

# Fast expression with a timeout → exit 0
dotnet run --project src/Calc.Cli -- --timeout 500 -e "2 + 2"; echo "exit=$?"

# Invalid --timeout → usage error exit 2
dotnet run --project src/Calc.Cli -- --timeout 0   -e "1"; echo "exit=$?"
dotnet run --project src/Calc.Cli -- --timeout -5  -e "1"; echo "exit=$?"
dotnet run --project src/Calc.Cli -- --timeout abc -e "1"; echo "exit=$?"

# Data-import errors consistent across entry points → exit 4
dotnet run --project src/Calc.Cli -- -f /tmp/does-not-exist.csv; echo "exit=$?"
echo 'load "/tmp/does-not-exist.csv"' | dotnet run --project src/Calc.Cli --

# Help shows --timeout and the full exit-code table
dotnet run --project src/Calc.Cli -- --help | grep -E "timeout|130"
```
