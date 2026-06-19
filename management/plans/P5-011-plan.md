# Implementation Plan: P5-011

## Overview
Add the three spec §17 performance warnings — collections over 10,000 elements, files over 10 MB, and recursion over 500 call levels — emitted as `CalcWarning("performance", ...)` through the existing warnings channel, routed to stderr without changing the exit code, and gated by `--log-level`.

## Task Details
- **ID:** P5-011
- **Title:** Performance warnings: large collections, large files, deep recursion
- **Phase:** P5: Polish and Configuration
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P5-006 | CLI settings flags (incl. `--log-level`) | done |

## Key Architectural Decisions (resolved open questions)

These decisions were reasoned through during planning and are documented here so `/execute` does not re-litigate them.

1. **`CalcWarning.Kind` is a free-form string, not an enum.** Confirmed in `src/Calc.Core/Errors/CalcWarning.cs`: `record CalcWarning(string Kind, string Message)`, rendering `Warning[{Kind}] {Message}`. The "performance" category is simply `new CalcWarning("performance", ...)`. No new type/enum is needed. The render exactly matches the observable's `Warning[performance] ...` text.

2. **Dedup policy:** dedup by exact warning **message text**, once per top-level evaluation. The evaluator's `_warnings` builder is already cleared at the start of every top-level program run; a sibling `HashSet<string>` of seen messages resets alongside it. So `sum(zeros(20000)) + sum(zeros(20000))` warns once; `zeros(20000); zeros(30000)` warns twice (distinct messages). Spec §17 mandates no specific dedup rule, so this is the chosen, defensible policy.

3. **Collection-threshold hook:** a private `WarnIfLargeCollection(CalcValue)` helper in `Evaluator`, called at the *result* of the value-producing nodes (`EvaluateApplication` after `BuiltinFunctions.Apply`, plus `EvalRange`, `EvalVector`, `EvalMatrix`, `EvalComprehension`). NOT the `VectorValue` constructor (no warning channel, would spam on transient intermediates), and NOT inside the static `BuiltinFunctions` (no evaluator reference; would force a signature change through every builtin). This placement keeps `Calc.Core` I/O-free and avoids re-checking the same vector every time it is re-evaluated as a sub-expression.

4. **Recursion "once" semantics:** maintain an instance `int _callDepth` incremented on entry to `ApplyUserFunction` and decremented in a `finally`; emit the stack warning exactly once, the first time `_callDepth` crosses 500 within a single top-level evaluation, latched by `bool _stackWarned`. Both reset alongside `_warnings.Clear()`. (Note: true self-recursion is impossible in calc — a function's closure captures the environment before its own name is bound, raising `Error[undefined]`; the only reachable deep case is a chain of distinct functions. The threshold still fires correctly for such chains, satisfying behavior 4.)

5. **`--log-level` gating location:** `--log-level` was parsed/validated in P5-006 but routing was explicitly deferred to this task (the code comments in `Program.cs` say verbatim "delivered in P5-011"). Warnings are level "Warn". A single CLI helper `EmitWarnings(IEnumerable<CalcWarning>, LogLevel)` prints to `Console.Error` only when `level <= LogLevel.Warn` (Debug/Info/Warn show; Error suppresses). All three thresholds plus the existing shadow/underflow/config warnings get gating for free. `Calc.Core` stays unaware of log levels — warnings are always *collected*, only *display* is gated.

6. **Warning text** (collection text fixed by the observable; spec §17 gives prose only):
   - Collection (vector): `vector has {n} elements (over 10000); operations may be slow`
   - Collection (matrix): `matrix has {rows}×{cols} elements (over 10000); operations may be slow`
   - File: `file '{name}' is {mb} MB (over 10 MB); loading may use significant memory`
   - Recursion: `recursion depth exceeded 500 levels (hard limit 1000); deep call chains may be slow`

7. **Out of scope (per task):** the hard limits themselves (1,000,000 elements / 100 MB / 1000-call recursion). NOTE: the 1000-call hard recursion limit (spec §17 line 2070) is not actually enforced in code today; this is a pre-existing gap and remains OUT of scope here — this task only adds the *soft* 500-level advisory.

## Implementation Steps

Ordering rationale: smallest blast radius first. Steps 1 and 2 live entirely in `Calc.Core` with no public-signature changes and deliver the observable; step 3 touches one IO record + method; step 4 wires CLI routing/gating; step 5 is docs + golden.

---

### Step 1: Collection-size warning (Calc.Core)
**Rationale:** Lowest blast radius — one private helper plus five internal call sites in `Evaluator`, no public signature changes. Delivers the task's observable (`sum(zeros(20000))`).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add threshold const, dedup set, `WarnIfLargeCollection` helper; call at 5 producing sites; clear dedup set on each top-level reset |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add `[Theory]` cases for above/below threshold, boundary, matrix, dedup |

#### Current Code
```csharp
// Evaluator.cs ~ line 26 (warnings builder field)
private readonly ImmutableArray<CalcWarning>.Builder _warnings = ...;

// ~ line 195, 251, 320 (three top-level reset sites)
_warnings.Clear();

// ~ line 863 (builtin result)
return BuiltinFunctions.Apply(callee.Name, builder.MoveToImmutable(), app.CalleeSpan, _angleMode, _complex, _strict);

// EvalRange ~2802, EvalVector ~2690, EvalMatrix ~2890, EvalComprehension ~2923
// each builds and returns a VectorValue/MatrixValue
```

#### New Code
```csharp
// fields near _warnings
/// <summary>Spec §17: collections over this size get an advisory performance note (P5-011).
/// Distinct from the 1,000,000-element HARD limit enforced in construction built-ins / EvalRange.</summary>
private const int PerfCollectionThreshold = 10_000;

/// <summary>Dedup set for performance warnings, scoped to one top-level evaluation
/// (cleared alongside _warnings). Same message text → emitted once.</summary>
private readonly HashSet<string> _seenPerfWarnings = new(StringComparer.Ordinal);

private void WarnIfLargeCollection(CalcValue value)
{
    string? message = value switch
    {
        VectorValue v when v.Elements.Length > PerfCollectionThreshold
            => $"vector has {v.Elements.Length} elements (over {PerfCollectionThreshold}); operations may be slow",
        MatrixValue m when (long)m.Rows * m.Cols > PerfCollectionThreshold
            => $"matrix has {m.Rows}×{m.Cols} elements (over {PerfCollectionThreshold}); operations may be slow",
        _ => null,
    };
    if (message is null) return;
    if (_seenPerfWarnings.Add(message))
        _warnings.Add(new CalcWarning("performance", message));
}
```
Call-site wrapping (capture the result, warn, return). At line 863:
```csharp
var result = BuiltinFunctions.Apply(callee.Name, builder.MoveToImmutable(), app.CalleeSpan, _angleMode, _complex, _strict);
WarnIfLargeCollection(result);
return result;
```
Same pattern at the return of `EvalRange`, `EvalVector`, `EvalMatrix`, `EvalComprehension`.

Reset (at each of the three `_warnings.Clear();` sites):
```csharp
_warnings.Clear();
_seenPerfWarnings.Clear();
```

> NOTE: `MatrixValue` exposes `Rows` and `Cols` (confirmed in `src/Calc.Core/Types/MatrixValue.cs`: `record MatrixValue(int Rows, int Cols, ImmutableArray<CalcValue> Elements)`). Use `m.Cols`, not `m.Columns`.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("zeros(20000)")]
[InlineData("ones(10001)")]
[InlineData("1..20000")]
[InlineData("[i for i in 1..15000]")]
public void Eval_LargeVector_EmitsPerformanceWarning(string src)
{
    var r = /* Session.Evaluate(src) */;
    Assert.Null(r.Error);
    Assert.Contains(r.SafeWarnings, w => w.Kind == "performance" && w.Message.Contains("over 10000"));
}

[Fact]
public void Eval_LargeVector_WarningTextMatchesObservable() =>
    // zeros(20000) ⇒ message exactly "vector has 20000 elements (over 10000); operations may be slow"

[Theory]
[InlineData("zeros(10000)")]   // boundary: no warn
[InlineData("zeros(5000)")]
[InlineData("[1,2,3]")]
public void Eval_BelowThreshold_NoPerformanceWarning(string src) =>
    // assert no w.Kind == "performance"

[Fact] public void Eval_Exactly10001_Warns() => /* zeros(10001) */ ;
[Fact] public void Eval_Exactly10000_NoWarn() => /* zeros(10000) */ ;
[Fact] public void Eval_LargeMatrix_EmitsPerformanceWarning() => /* identity(120) ⇒ 14400 elems, matrix-variant text */ ;
[Fact] public void Eval_SameLargeVectorTwice_WarnsOnce() => /* sum(zeros(20000)) + sum(zeros(20000)) ⇒ Single perf warning */ ;
[Fact] public void Eval_TwoDifferentLargeSizes_WarnsTwice() => /* zeros(20000); zeros(30000) ⇒ two perf warnings */ ;
[Fact] public void Eval_SumOfLargeVector_StillComputesResult() => /* sum(zeros(20000)) ⇒ Output "0", warning present */ ;
```

#### Impact on Existing Tests
- No existing test breaks: the helper only *adds* `performance` entries; existing warning assertions filter by `"shadow"`/`"underflow"`/`Assert.Single` on inputs that never exceed 10,000 elements.

---

### Step 2: Recursion-depth warning (Calc.Core)
**Rationale:** Also Core-only, no public surface change — two new fields plus instrumentation of one method (`ApplyUserFunction`). Independent of step 1.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `_callDepth`/`_stackWarned`; increment/decrement in `ApplyUserFunction`; emit once on crossing 500; reset on top-level |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add deep-chain / shallow-chain / reset tests |

#### Current Code
```csharp
// Evaluator.cs ~ line 897
private CalcValue ApplyUserFunction(
    FunctionValue fn, ImmutableArray<CalcValue> args, SourceSpan calleeSpan, Environment env)
{
    // arity check (~900-903), then arg binding + body evaluation
    ...
}
```

#### New Code
```csharp
// fields near _warnings
private const int PerfRecursionThreshold = 500;
private int _callDepth;
private bool _stackWarned;
```
Inside `ApplyUserFunction`, after the arity check, wrap body evaluation:
```csharp
_callDepth++;
if (_callDepth > PerfRecursionThreshold && !_stackWarned)
{
    _stackWarned = true;
    _warnings.Add(new CalcWarning(
        "performance",
        $"recursion depth exceeded {PerfRecursionThreshold} levels (hard limit 1000); deep call chains may be slow"));
}
try
{
    // existing body-evaluation + return
}
finally
{
    _callDepth--;
}
```
Reset (at each `_warnings.Clear();` site, together with the step-1 line):
```csharp
_warnings.Clear();
_seenPerfWarnings.Clear();
_callDepth = 0;
_stackWarned = false;
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] public void Eval_DeepCallChain_Over500_EmitsStackWarningOnce()
{
    // Build "let f0 x = x\nlet f1 x = f0 x\n...\nlet f600 x = f599 x\nf600 0"
    // assert exactly one w.Kind == "performance" with message Contains("500 levels")
}
[Fact] public void Eval_ShallowCallChain_Under500_NoStackWarning() => /* 100-deep chain ⇒ no perf stack warning */ ;
[Fact] public void Eval_DeepChain_StillReturnsResult() => /* r.Error == null, Output is the computed value */ ;
[Fact] public void Eval_DepthCounterResetsAcrossStatements() =>
    /* "f600 0; f100 0" ⇒ exactly one stack warning total; a later separate shallow Session.Evaluate ⇒ none */ ;
```

#### Impact on Existing Tests
- None break. `EvaluateProgram_RecursiveCall_ThrowsUndefined` (EvaluatorTests.cs ~563) still passes — self-recursion still raises `Error[undefined]` before any depth instrumentation matters.
- Test-flakiness note: keep the deep chain comfortably above 500 but well below CLR stack exhaustion (≈600). Do not test near 1000.

---

### Step 3: File-size warning (Calc.IO)
**Rationale:** Adds a typed `CalcWarning` channel to `LoadResult` and emits in `ScriptLoader.Load`. File size is computed from the already-read text (UTF-8 byte count) — no new `IFileSystem` seam, works with the `InMemoryFiles` test seam.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/LoadResult.cs` | modify | Add `PerformanceWarnings` parameter + `SafePerformanceWarnings` accessor |
| `src/Calc.IO/ScriptLoader.cs` | modify | Add `PerfFileSizeBytes` const + `PerfWarningFor` helper; thread `with { PerformanceWarnings = ... }` into each branch |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | modify | Add over/under/boundary tests for data and `.calc` files |

#### Current Code
```csharp
// LoadResult.cs ~37
public sealed record LoadResult(
    ImmutableArray<string> Names,
    CalcError? Error,
    ImmutableArray<ImportedColumn> Columns = default,
    ImmutableArray<string> Warnings = default,
    ImmutableArray<ImportedBinding> Bindings = default)
{ /* Safe* accessors */ }

// ScriptLoader.cs ~84
var text = _files.ReadAllText(full);
return kind switch
{
    DataImporter.ImportKind.Calc => Execute(text, full, session),
    DataImporter.ImportKind.Json => ExecuteJson(text, full, session),
    _ => ExecuteData(text, kind, full, session),
};
```

#### New Code
```csharp
// LoadResult.cs
public sealed record LoadResult(
    ImmutableArray<string> Names,
    CalcError? Error,
    ImmutableArray<ImportedColumn> Columns = default,
    ImmutableArray<string> Warnings = default,
    ImmutableArray<ImportedBinding> Bindings = default,
    ImmutableArray<CalcWarning> PerformanceWarnings = default)
{
    // existing Safe* accessors ...
    /// <summary>Advisory §17 performance notes (file-size). Never affects exit code.</summary>
    public ImmutableArray<CalcWarning> SafePerformanceWarnings =>
        PerformanceWarnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : PerformanceWarnings;
}

// ScriptLoader.cs
private const long PerfFileSizeBytes = 10L * 1024 * 1024; // 10 MB

internal static ImmutableArray<CalcWarning> PerfWarningFor(string path, string text)
{
    var bytes = System.Text.Encoding.UTF8.GetByteCount(text);
    if (bytes <= PerfFileSizeBytes) return ImmutableArray<CalcWarning>.Empty;
    var mb = (bytes / (1024.0 * 1024.0)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
    var name = Path.GetFileName(path);
    return ImmutableArray.Create(new CalcWarning(
        "performance",
        $"file '{name}' is {mb} MB (over 10 MB); loading may use significant memory"));
}

// in Load(), after reading text:
var text = _files.ReadAllText(full);
var perf = PerfWarningFor(full, text);
return kind switch
{
    DataImporter.ImportKind.Calc => Execute(text, full, session) with { PerformanceWarnings = perf },
    DataImporter.ImportKind.Json => ExecuteJson(text, full, session) with { PerformanceWarnings = perf },
    _ => ExecuteData(text, kind, full, session) with { PerformanceWarnings = perf },
};
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] public void Load_LargeDataFile_Over10MB_CarriesPerformanceWarning() =>
    // seed InMemoryFiles with data.csv whose UTF-8 size > 10 MB; assert SafePerformanceWarnings has a
    // Kind=="performance" warning Containing "over 10 MB" and result still Succeeded
[Fact] public void Load_SmallDataFile_NoPerformanceWarning() => /* tiny CSV ⇒ none */ ;
[Fact] public void Load_FileExactly10MB_NoWarning() => /* boundary */ ;
[Fact] public void Load_FileJustOver10MB_Warns() => /* boundary */ ;
[Fact] public void Load_LargeCalcScript_Over10MB_CarriesPerformanceWarning() =>
    /* .calc file > 10 MB through ScriptLoader.Load ⇒ warning + Succeeded */ ;
```

#### Impact on Existing Tests
- `LoadResult` gains a 6th positional parameter with a `default`; all existing constructions (ScriptLoader.cs ~210, 230, 254, 268; tests) remain valid. Confirm no test constructs `LoadResult` positionally in a way that shifts arguments — they use short/named forms.

---

### Step 4: `--log-level` gating + warning routing (Calc.Cli)
**Rationale:** Central CLI helper; route every warning print site through it; also close the `.calc -f` file-size gap. Depends on steps 1–3 producing the warnings to route.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add `EmitWarnings` helper; thread `LogLevel` into batch session methods; route all warning prints; emit `SafePerformanceWarnings` on data loads; add inline size check on the `.calc -f` path |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add P5-011 integration cases (stderr/exit/log-level/large file) |

#### Current Code
```csharp
// Program.cs ~625 (and ~654 continue path, ~569 data-load loop)
foreach (var w in r.SafeWarnings)
    Console.Error.WriteLine(w.ToString());

// enum (~1005)
enum LogLevel { Debug, Info, Warn, Error }
// CliRequest.LogLevel parsed in P5-006 but never consulted at print time

// .calc -f branch (~503)
text = File.ReadAllText(path, ...);   // bypasses ScriptLoader.Load
```

#### New Code
```csharp
/// <summary>P5-011: route a CalcWarning to stderr only at/above the configured verbosity.
/// Warnings are level "Warn": shown for Debug/Info/Warn, suppressed for Error.</summary>
static void EmitWarnings(IEnumerable<CalcWarning> warnings, LogLevel level)
{
    if (level > LogLevel.Warn) return;       // Error suppresses
    foreach (var w in warnings)
        Console.Error.WriteLine(w.ToString());
}
```
- Add a `LogLevel logLevel` parameter to `RunBatchTo` / `RunSessionText` / `RunSessionTextContinue` (and JSON variants if they surface warnings), threaded from `req.LogLevel`.
- Replace each `foreach (var w in ...SafeWarnings) Console.Error.WriteLine(...)` with `EmitWarnings(..., logLevel)`.
- On data loads, additionally route the new typed channel: `EmitWarnings(result.SafePerformanceWarnings, req.LogLevel);` (keep the existing bare-string `result.SafeWarnings` raw-print path unchanged so data-load warning tests still pass).
- `.calc -f` gap: after `text = File.ReadAllText(path, ...)`, call `EmitWarnings(ScriptLoader.PerfWarningFor(path, text), req.LogLevel)` so a `.calc` file > 10 MB also warns. (`PerfWarningFor` is promoted to `internal static` in step 3 and shared; `Calc.Cli` already references `Calc.IO`.)

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] public void Cli_SumZeros20000_WarnsToStderr_Exit0() =>
    // RunCli("-e","sum(zeros(20000))") ⇒ Stdout.Trim()=="0",
    //   Stderr Contains "Warning[performance] vector has 20000 elements (over 10000); operations may be slow", ExitCode==0
[Fact] public void Cli_SumZeros5000_NoWarning() => /* stdout "0", Stderr empty, exit 0 */ ;
[Fact] public void Cli_LargeVector_LogLevelError_SuppressesWarning() =>
    /* --log-level error ⇒ stdout "0", stderr empty, exit 0 */ ;
[Fact] public void Cli_LargeVector_LogLevelWarn_ShowsWarning() => /* warning present */ ;
[Fact] public void Cli_LargeVector_LogLevelInfo_ShowsWarning() => /* warning present */ ;
[Fact] public void Cli_LargeDataFile_WarnsToStderr_Exit0() =>
    /* real temp .csv > 10 MB, RunCli("-f",path,"-e","1") ⇒ stdout "1", stderr Contains "over 10 MB", exit 0 */ ;
[Fact] public void Cli_LargeCalcScript_WarnsToStderr() => /* .calc -f > 10 MB ⇒ warning */ ;
```

#### Impact on Existing Tests
- `Cli_LogLevel_Valid_NoOutputOnHappyPath` (CliTests.cs ~3687) still passes — `-e "2+2"` produces no warning under any level.
- Existing data-load warning tests still pass — the bare-string path is untouched; only an additional typed-channel emission is added.

---

### Step 5: Docs, spec `#=>` example, golden tests
**Rationale:** Completeness contract — help text and spec must describe the shipped behavior, and the golden corpus must stay fresh (CI runs `gen-golden.py --check`).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` (HelpText ~813) | modify | Add a "Performance warnings" note describing the three thresholds and `--log-level error` suppression |
| `calc-unified-spec.md` (§17) | modify | Add a ` ```calc ` fence with `sum(zeros(20000))  #=> 0` and `sum(zeros(5000))  #=> 0` |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` after editing the spec |
| `tests/Calc.Golden.Tests/PerformanceWarningGoldenTests.cs` | create | Hand-written golden locking the oversized-collection warning text + below-threshold no-warning case |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | `Cli_Help_DocumentsPerformanceWarnings` asserting `--help` mentions performance / 10,000 |

#### Tests to Write FIRST (RED phase)
```csharp
// PerformanceWarningGoldenTests.cs (modeled on StrictComplexGoldenTests.cs,
//   using CalcRunner.EvaluateResultWithSettings(src, CalcSettings.Default) → SessionResult.SafeWarnings)
[Fact] public void Golden_OversizedVector_WarningText() =>
    // zeros(20000) ⇒ single performance warning, message exactly
    //   "vector has 20000 elements (over 10000); operations may be slow"
[Fact] public void Golden_BelowThreshold_NoWarning() =>
    // zeros(5000) ⇒ no performance warning, output unaffected

// CliTests.cs
[Fact] public void Cli_Help_DocumentsPerformanceWarnings() =>
    // RunCli("--help").Stdout Contains "performance" and "10,000"
```

#### Impact on Existing Tests
- Adding spec `#=>` lines requires regenerating `golden-examples.tsv`; `gen-golden.py --check` passes once regenerated and committed. The new `#=>` lines lock stdout only (`Interpreter.Run` discards warnings), so they cannot assert the warning text — that is why the hand-written `PerformanceWarningGoldenTests` exists.
- Existing help-text tests still pass; only a new substring assertion is added.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new perf/recursion cases | add | new `[Theory]`/`[Fact]` (step 1, 2) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `EvaluateProgram_RecursiveCall_ThrowsUndefined` | none | still passes |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | new file-size cases | add | new `[Fact]`s (step 3) |
| `tests/Calc.IO.Tests/*` | existing `LoadResult` constructions | none | new param is defaulted |
| `tests/Calc.Integration.Tests/CliTests.cs` | new P5-011 cases + help doc | add | step 4, 5 |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_LogLevel_Valid_NoOutputOnHappyPath` | none | still passes (`2+2` warns nothing) |
| `tests/Calc.Golden.Tests/PerformanceWarningGoldenTests.cs` | warning-text + no-warning | create | step 5 |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | spec `#=>` regen | regenerate | `python3 scripts/gen-golden.py` |

## Risks and Edge Cases
- **Boundary off-by-one (10,000 vs 10,001):** strict `>` (no warning at exactly 10,000). Pinned by `Eval_Exactly10000_NoWarn`/`Eval_Exactly10001_Warns`. Files use `<= PerfFileSizeBytes` ⇒ no warning at exactly 10 MB.
- **Matrix vs vector:** `identity(n)` / matrix literals produce `MatrixValue` (use `Rows * Cols`); `zeros`/`ones`/`linspace`/range/comprehension/vector-literal produce `VectorValue`. Helper switches on both; covered by `Eval_LargeMatrix_*`.
- **Empty / NaN elements:** length-based check is value-agnostic; behaves correctly for `[]` and a 20000-element NaN vector.
- **Dedup vs distinct sizes:** dedup is by message text — identical repeats warn once, different sizes warn separately.
- **Recursion hard-limit interaction:** true self-recursion is impossible (raises `Error[undefined]`), so a runaway never reaches the 1000 ceiling; a 600-chain warns once at 501 and completes. The unenforced 1000 hard limit is a pre-existing gap, OUT of scope. Keep the deep-chain test ≈600 to avoid CLR stack exhaustion → mitigation against flakiness.
- **REPL surfacing:** REPL prints `SafeWarnings`, so collection/recursion `performance` warnings flow there automatically. Data-load file-size warnings in the REPL: route `result.SafePerformanceWarnings` next to the existing `SafeWarnings` loop in `ScriptCommands` (optional; add a REPL test if surfaced). The REPL has no `--log-level` setting — gating is a CLI/batch concern per the task; acceptable.
- **In-script `load "big.csv"` size warning:** the in-script `load` path drops advisory warnings today (the typed channel is not carried through `ImportResult`). Documented as a known limitation, consistent with the existing advisory-drop note; outside the observable's scope.
- **Cross-stream ordering:** stdout (result) and stderr (warning) are separate streams; integration tests assert on each stream independently — no interleave assertion.
- **Performance of instrumentation:** `WarnIfLargeCollection` is O(1) per producing node; the recursion counter is two int ops per user-call. Negligible; spec §18 targets unaffected.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
python3 scripts/gen-golden.py --check   # golden corpus freshness
```

Observable verification:
```bash
# warning to stderr, result to stdout, exit 0
dotnet run --project src/Calc.Cli -- -e "sum(zeros(20000))"
#   stdout: 0
#   stderr: Warning[performance] vector has 20000 elements (over 10000); operations may be slow

# below threshold: no warning
dotnet run --project src/Calc.Cli -- -e "sum(zeros(5000))"
#   stdout: 0   (no stderr)
```
