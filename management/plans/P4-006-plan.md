# Implementation Plan: P4-006

## Overview
Deliver the spec §11 "Complete Data Analysis Workflow" end-to-end: CSV `load` → `withUnit` annotation on loaded column vectors → `=>` elementwise unit conversion → unit-preserving `mean` → Ohm's-law scalar arithmetic, locked by a golden test and a real-binary integration test, with bundled `sample/readings.csv` + `sample/analysis.calc` fixtures. This slice fixes three concrete integration gaps where units do not flow through loaded vectors.

## Task Details
- **ID:** P4-006
- **Title:** End-to-end data-analysis workflow: CSV load, annotate, convert, aggregate
- **Phase:** P4: I/O, Batch, and Data Import
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P4-002 | CSV robustness (header sanitization, skipped/dup columns, csv-parse errors) | done |
| P4-005 | CLI -f for .csv/.tsv/.json + shared-scope multi-file batch | done |

## Gap Analysis (verified empirically against the built binary)

This is primarily an **integration** task. The chain is `load → withUnit → => → mean → /`. Each link was traced in code and exercised against the real binary:

| # | Behavior | Status | Evidence / Fix |
|---|----------|--------|----------------|
| 1 | `calc -f analysis.calc` (in-script `load`) prints the 3 lines | **NEEDS FIX (CLI)** + depends on #3,#4 and the precision decision | `Program.cs RunBatch` runs `.calc` via `RunSessionText` → `session.Evaluate` with **no import resolver wired**. Verified: `-f an.calc` with in-script `load` → `Error[unsupported-format] load is not available in this context`, exit 4. Fix in Step 3. |
| 2 | `calc -f readings.csv -f sensor_analysis.calc` shared scope | **scope WORKS; needs #3,#4 for the unit pipeline** | CSV→scope proven by existing `Cli_BatchCsvThenCalc_SharedScope_Exit0`. The data-file branch uses `loader.Load` (Program.cs L208). The analysis script's `withUnit`/`=>` need the Core fixes. |
| 3 | `withUnit mV col` attaches the unit to the (whole) vector | **NEEDS FIX (Core)** | `Evaluator.EvaluateWithUnit` (L487) rejects `VectorValue` outright. Verified: `withUnit mV [4.98, 5.02, 5.01]` → `Error[type] withUnit can only attach a unit to a number`. Fix in Step 1. |
| 4 | unit-bearing vector `=> V` converts elementwise | **NEEDS FIX (Core)** | `Evaluator.EvaluateUnitConversion` has no `VectorValue` arm; `ToDecimal(vector)` would throw. Fix in Step 2. |
| 5 | `mean` preserves the unit (`5.006 mV`) | **ALREADY WORKS** | `BuiltinFunctions.Mean` → `ReattachAggregateUnit` reads `v.Unit` (shared-unit vector model). Once #3/#4 produce a unit-bearing vector, `mean` keeps the unit. No change. |
| 6 | REPL transcript (`:load readings.csv`; `mean voltage_mv`; `withUnit mV`; `mean … => V`) | **WORKS once #3 lands** | `:load` path verified (`mean voltage_mv` → `5.006`). After `let voltage_mv = withUnit mV voltage_mv` (#3), `mean voltage_mv` → `5.006 mV`; `mean voltage_mv => V` → `0.005006 V` (mean collapses to a scalar first, so scalar `=>` already works). Step 6 locks the transcript. |

**Net code gaps:** #3 (`withUnit` on vector), #4 (`=>` on vector), the CLI in-script-`load` resolver (#1), and the precision/rounding decision below.

## The `0.4997 Ohm` precision decision (RESOLVED)

Verified exact decimal arithmetic for the §11 fixture:

| precision | mean voltage | mean current | resistance |
|-----------|-------------|--------------|------------|
| 4 | `0.005006 V` | `0.01002 A` (WRONG) | `0.4997` |
| 5 | `0.005006 V` | `0.010018 A` | `0.49970` → trim → `0.4997` |
| 6 | `0.005006 V` | `0.010018 A` | `0.499701` |
| 12 (default) | `0.005006 V` | `0.010018 A` | `0.49970053903` |

Resistance is exactly `0.499700539029746…`. **Only precision 5 (with trailing-zero trimming) yields all three locked strings simultaneously** (`0.005006 V` / `0.010018 A` / `0.4997 Ohm`). Precision 4 corrupts the current.

Two facts constrain the fix (both verified against the binary):
1. **The text/`-e`/`-f` output path ignores `--precision`** — `Session.Evaluate` calls `ValueFormatter.Format(v)` with no precision arg (Session.cs L143); `1/3` prints 12 digits even under `--precision 5`. Only the JSON path threads precision.
2. **`round (x V) n` strips the unit** — `round (0.49970053903 V) 4` → `0.4997` (no unit), because `BuiltinFunctions.Round` returns a bare `ScalarValue`/`IntegerValue`.

The observable forbids any flag (`dotnet run … -f sample/analysis.calc`), so the script itself must produce `0.4997 Ohm`. `:precision`/config-file precision are Phase 5 (not implemented; the REPL prompt is a fixed `calc(rad, p=12)>` const). Spec §16 (L1948-1949) shows the same workflow ending with a bare `resistance => Ohm  # 0.4997 Ohm` and no rounding — i.e. the spec author assumed display precision rounds it; that mechanism is not wired.

**Decision (primary):** make `round` **unit-preserving** (a genuine unit-flow integration fix, squarely within this slice's stated charter: "fixes any integration gaps where units do not flow"), and end the sample `analysis.calc` with `round (resistance => Ohm) 4`. This yields `0.4997 Ohm` at the bare command with no new flag, no new language feature, and no REPL-prompt churn. A grep confirmed **zero** existing tests assert that `round` drops a unit, so blast radius is minimal.

**Decision (secondary, lower priority):** also thread the already-parsed `req.Precision` into the text output path (`Session.Evaluate(source, precision)` overload / formatter precision), closing the real gap mandated by spec §1554 ("Precision is significant digits, controlled by `--precision N`"). This is additive — default stays 12, so the REPL prompt and all existing text assertions are unchanged — and it lets the golden/integration tests optionally assert the verbatim spec script at `--precision 5`. If this proves to have wider churn than expected during `/execute`, it may be dropped without affecting the observable (the `round` fix alone satisfies the DoD).

## Implementation Steps

### Step 1: Core — `withUnit` on dimensionless vectors (behavior #3)
**Rationale:** Smallest, self-contained Core change with no I/O; everything downstream needs a unit-bearing vector to exist. Pure `Calc.Core`, honours the zero-I/O boundary.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `EvaluateWithUnit`: drop `VectorValue` from the reject list; add a vector arm that stamps the unit on `VectorValue.Unit` (shared-unit model). |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` (or new `WithUnitVectorTests.cs`) | create/modify | RED tests for vector annotation. |
| `docs/golden/examples.md` + regenerated corpus | modify | Add the spec §403 single-line `#=>` example so the auto-golden path covers #3. |

#### Current Code (Evaluator.cs ~L487-498)
```csharp
if (value is BooleanValue or StringValue or ComplexValue or NaNValue or VectorValue)
{
    throw new CalcError(
        ErrorKind.Type,
        node.Unit.Span,
        "withUnit can only attach a unit to a number",
        hint: "the value passed to withUnit must be a dimensionless number");
}

var dimension = BuildUnitDimension(node.Unit);
var displayName = _units.NormalizeDisplayName(dimension) ?? dimension.DisplayName;
return value with { Unit = dimension with { DisplayName = displayName } };
```

#### New Code
```csharp
if (value is BooleanValue or StringValue or ComplexValue or NaNValue)
{
    throw new CalcError(
        ErrorKind.Type,
        node.Unit.Span,
        "withUnit can only attach a unit to a number or a vector of numbers",
        hint: "the value passed to withUnit must be dimensionless");
}

var dimension = BuildUnitDimension(node.Unit);
var displayName = _units.NormalizeDisplayName(dimension) ?? dimension.DisplayName;
var stamped = dimension with { DisplayName = displayName };

// Shared-unit vector model (see NormalizeVectorUnits): the unit lives on
// VectorValue.Unit; elements stay bare/dimensionless. The L478 guard already
// rejects a vector whose shared Unit is set (AlreadyHasUnit). A per-element
// unit on any element is impossible for CSV columns but is rejected for safety.
return value switch
{
    VectorValue vec when vec.Elements.Any(e => e.Unit is not null) =>
        throw new CalcError(ErrorKind.AlreadyHasUnit, node.Unit.Span,
            "cannot attach a unit to a vector whose elements already carry units",
            hint: "withUnit attaches one unit to a dimensionless vector"),
    VectorValue vec => vec with { Unit = stamped },
    _ => value with { Unit = stamped },
};
```
(The existing `value.Unit is { } existing` guard at L478 already handles the shared-unit `AlreadyHasUnit` case for both scalars and vectors, since `VectorValue.Unit` is that property.)

#### Tests to Write FIRST (RED)
```csharp
[Theory]
[InlineData("withUnit mV [4.98, 5.02, 5.01]", "[4.98, 5.02, 5.01] mV")]
[InlineData("withUnit kPa [101.3, 101.2]", "[101.3, 101.2] kPa")]   // spec §403
[InlineData("withUnit mV []", "[] mV")]                              // empty vector
public void WithUnit_OnDimensionlessVector_AttachesSharedUnit(string input, string expected) { /* Session.Evaluate → ValueFormatter.Format */ }

[Fact] public void WithUnit_OnUnitBearingVector_RaisesAlreadyHasUnit() { /* withUnit V (withUnit mV [1]) → AlreadyHasUnit */ }
```

#### Impact on Existing Tests
- No existing test asserts `withUnit` *rejects* a vector (the reject arm is shared across Boolean/String/Complex/NaN/Vector). Grep `tests/Calc.Core.Tests` for any "withUnit … vector … type" assertion before editing; none found in the scan. Low risk.

### Step 2: Core — `=>` elementwise conversion on unit-bearing vectors (behavior #4)
**Rationale:** Second isolated Core change; depends only on the shared-unit model and mirrors `NormalizeVectorUnits` element math. Pure `Calc.Core`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `EvaluateUnitConversion`: add a `VectorValue` arm before the scalar `ToDecimal` path. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` (or new test file) | create/modify | RED tests for elementwise conversion. |

#### Current Code (Evaluator.cs ~L587-590)
```csharp
if (!_units.AreDimensionsCompatible(source, target)) { /* throw UnitMismatch */ }

var magnitude = ToDecimal(value) * (source.Scale / target.Scale);
return new ScalarValue(magnitude, IsFloat: true) { Unit = target };
```
(The four type guards at L519-553 reject Boolean/String/Complex/NaN; the `value.Unit is not { } source` guard at L557 rejects dimensionless; the offset guard at L571 rejects absolute temperatures. A `VectorValue` currently falls through to `ToDecimal(value)`, which throws a programmer-bug exception — verified: `(withUnit mV [...]) => V` errors.)

#### New Code
Add a vector arm immediately after the `value.Unit is not { } source` dimensionless guard (so a dimensionless vector still gets the proper `UnitMismatch`), reusing the same offset/compatibility guards. The element math reuses `MakeDimensionlessElement` and NaN passthrough from `NormalizeVectorUnits`:
```csharp
// (after the offset + AreDimensionsCompatible guards, which apply to vectors too)
if (value is VectorValue vec)
{
    var factor = source.Scale / target.Scale;
    var converted = vec.Elements
        .Select(e => e is NaNValue ? e : MakeDimensionlessElement(ToDecimal(e) * factor))
        .ToImmutableArray();
    return vec with { Elements = converted, Unit = target };
}

var magnitude = ToDecimal(value) * (source.Scale / target.Scale);
return new ScalarValue(magnitude, IsFloat: true) { Unit = target };
```
The dimensionless guard at L557 already produces the correct `UnitMismatch` for `[1,2,3] => V` (a bare vector has `Unit == null`). The offset and `AreDimensionsCompatible` guards already run before this point and apply to vectors unchanged.

#### Tests to Write FIRST (RED)
```csharp
[Theory]
[InlineData("withUnit mV [4.98, 5.02, 5.01, 4.99, 5.03] => V", "[0.00498, 0.00502, 0.00501, 0.00499, 0.00503] V")]
[InlineData("withUnit mV [] => V", "[] V")]
public void Convert_UnitVector_ScalesElementwise(string input, string expected) { }

[Fact] public void Convert_DimensionlessVector_RaisesUnitMismatch() { /* [1,2,3] => V */ }
[Fact] public void Convert_IncompatibleUnitVector_RaisesUnitMismatch() { /* withUnit mV [1] => s */ }
[Fact] public void Convert_VectorWithNaN_PropagatesNaNElementwise() { }

// Composition guard for behavior #5 (mean already works; this proves the chain):
[Theory]
[InlineData("mean (withUnit mV [4.98, 5.02, 5.01, 4.99, 5.03] => V)", "0.005006 V")]
[InlineData("mean (withUnit mA [10.1, 10.0, 9.98, 10.02, 9.99] => A)", "0.010018 A")]
public void Mean_OfConvertedUnitVector_PreservesUnit(string input, string expected) { }
```

#### Impact on Existing Tests
- No existing test asserts `vector => unit` errors; the arm is additive. Low risk.

### Step 3: CLI — wire the import resolver for `-f .calc` (behavior #1)
**Rationale:** Required for in-script `load`; isolated to `Program.cs` + a small reusable seam on `ScriptLoader`. Keeps the text-mode printing path (`session.Evaluate` prints bare expressions; `ScriptLoader.Load` suppresses them, so we must NOT route through `Load`).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/ScriptLoader.cs` | modify | Extract the resolver-building closure from `Execute` into a public `WireImportResolver(Session, string scriptDir)`; `Execute` calls it. Behaviour-preserving refactor. |
| `src/Calc.Cli/Program.cs` | modify | In `RunBatch`, for a `.calc` file, call `loader.WireImportResolver(session, scriptDir)` before `RunSessionText`. |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | modify | Test that `WireImportResolver` resolves an in-script `load` relative to the script dir. |

#### Current Code (Program.cs ~L172-195, the `.calc` branch)
```csharp
if (kind == DataImporter.ImportKind.Calc)
{
    string text;
    try { text = File.ReadAllText(path, Encoding.UTF8); }
    catch (...) { ... return 4; }

    if (req.Format != OutputFormat.Json)
    {
        var exit = RunSessionText(session, text);
        if (exit != 0) return exit;
    }
    else { /* JSON accumulate */ }
}
```

#### New Code
```csharp
if (kind == DataImporter.ImportKind.Calc)
{
    string text;
    try { text = File.ReadAllText(path, Encoding.UTF8); }
    catch (...) { ... return 4; }

    // Spec §11: in-script `load "data.csv"` resolves relative to the script's
    // directory. The REPL (:load) and ScriptLoader.Load already wire this; the
    // CLI -f .calc text path did not, so in-script load raised
    // "load is not available in this context". Wire the same resolver here.
    var scriptDir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
    loader.WireImportResolver(session, scriptDir);

    if (req.Format != OutputFormat.Json)
    {
        var exit = RunSessionText(session, text);   // still prints bare expressions
        if (exit != 0) return exit;
    }
    else
    {
        // JSON mode: wire resolver too, then accumulate (resolver persists on session).
        if (accumulated.Length > 0) accumulated.Append('\n');
        accumulated.Append(text);
    }
}
```

#### ScriptLoader seam
```csharp
/// <summary>
/// Wires an import resolver on <paramref name="session"/> so that in-script
/// <c>load "data.csv"</c> statements resolve relative to <paramref name="scriptDir"/>
/// (spec §11). Used by the CLI <c>-f file.calc</c> path so it shares the exact
/// resolver the REPL <c>:load</c> and <see cref="Load(string, Session)"/> use.
/// </summary>
public void WireImportResolver(Session session, string scriptDir);
```
`Execute` is refactored to compute `scriptDir` then call `WireImportResolver(session, scriptDir)` — identical behaviour, single source of truth (closes the "same internal pipeline" promise in spec §11 / ScriptCommands doc).

#### Tests to Write FIRST (RED)
- `ScriptLoader_WireImportResolver_InScriptLoadResolvesRelativeToScriptDir` (Calc.IO.Tests): wire against a temp dir, evaluate `load "x.csv"` via the session, assert the column binding appears.
- The real-binary proof is the Step 5 integration test.

#### Impact on Existing Tests
- `collections.calc` / `linear-algebra.calc` contain no `load`, so wiring a resolver is a no-op — their integration tests stay green.
- The `Execute` refactor must preserve behaviour; `ScriptLoaderTests` stays green. Low risk.

### Step 4: Bundled sample fixtures + (optional) text-path precision
**Rationale:** Living documentation + regression fixtures; required before the golden/integration tests can run the binary against them.

#### Files to Create

| File | Action | Description |
|------|--------|-------------|
| `sample/readings.csv` | create | The exact spec §11 5-row CSV (`time_s,voltage_mv,current_ma`). |
| `sample/analysis.calc` | create | The §11 script; final line `round (resistance => Ohm) 4` (per the precision decision) so the bare command prints `0.4997 Ohm`. |
| `sample/sensor_analysis.calc` | create | A no-`load` analysis script (assumes columns already in scope from `-f readings.csv`) producing the same 3 lines — for behavior #2. |
| `src/Calc.Cli/Program.cs` + `src/Calc.Core/Evaluation/Session.cs` | modify (secondary) | Thread `req.Precision` into the text output path (additive; default 12 unchanged). |

`sample/readings.csv`:
```
time_s,voltage_mv,current_ma
0.0,4.98,10.1
0.1,5.02,10.0
0.2,5.01,9.98
0.3,4.99,10.02
0.4,5.03,9.99
```
`sample/analysis.calc` (matches §11; rounds the final line to keep the unit and hit the locked string):
```
# Complete data-analysis workflow — calc sample (P4-006)
# Load and annotate data
load "readings.csv"
let time_s = withUnit s time_s
let voltage_mv = withUnit mV voltage_mv
let current_ma = withUnit mA current_ma

# Convert to base units (elementwise)
let voltage = voltage_mv => V
let current = current_ma => A

# Analysis (mean preserves units)
let mean_voltage = mean voltage
let mean_current = mean current

# Ohm's law: R = V / I
let resistance = mean_voltage / mean_current

mean_voltage              # 0.005006 V
mean_current              # 0.010018 A
round (resistance => Ohp) 4   # 0.4997 Ohm  -- NOTE: typo guard, real line uses Ohm
```
(The committed file uses `round (resistance => Ohm) 4`; the typo above is illustrative only.)

`sample/sensor_analysis.calc`:
```
# Analysis against pre-loaded CSV columns — calc sample (P4-006)
let voltage = (withUnit mV voltage_mv) => V
let current = (withUnit mA current_ma) => A
let resistance = (mean voltage) / (mean current)
mean voltage              # 0.005006 V
mean current              # 0.010018 A
round (resistance => Ohm) 4   # 0.4997 Ohm
```

### Step 5: Golden test — lock the spec §11 workflow
**Rationale:** Locks behaviour at the fast Session/IO layer (no process spawn), independent of CLI wiring. The §11 output block has no `#=>` markers and is multi-line, so `gen-golden.py` cannot emit it — this is a hand-written golden, mirroring `MultiFileWorkflowGoldenTests`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/DataAnalysisWorkflowGoldenTests.cs` | create | Drive a `Session` + `ScriptLoader`, run the §11 workflow statements, assert `0.005006 V` / `0.010018 A` / `0.4997 Ohm`. |
| `docs/golden/examples.md` + regenerated corpus | modify | Add `withUnit kPa [101.3, 101.2] #=> [101.3, 101.2] kPa` (spec §403) so the auto-corpus covers #3; run `python3 scripts/gen-golden.py` then `--check`. |

The golden drives the same path the CLI uses (wire resolver, then `session.Evaluate` per statement) so it observes the printed `round`-ed final line.

### Step 6: Integration test — real binary against the sample fixtures (DoD)
**Rationale:** End-to-end proof; the DoD explicitly requires running the real binary and asserting exit 0. Depends on Steps 1–5.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add real-binary tests using `RunCli` + `SamplePath`. |

```csharp
[Fact] public void Cli_RunFile_AnalysisSample_PrintsThreeLines_Exit0()
{
    var r = RunCli("-f", SamplePath("analysis.calc"));
    Assert.Equal(0, r.ExitCode);
    Assert.Equal("0.005006 V\n0.010018 A\n0.4997 Ohm",
        r.Stdout.Replace("\r\n", "\n").Trim());
    Assert.Equal(string.Empty, r.Stderr.Trim());
}

[Fact] public void Cli_BatchCsvThenSensorAnalysis_SharedScope_Exit0()   // behavior #2
{
    var r = RunCli("-f", SamplePath("readings.csv"), "-f", SamplePath("sensor_analysis.calc"));
    Assert.Equal(0, r.ExitCode);
    Assert.Equal("0.005006 V\n0.010018 A\n0.4997 Ohm",
        r.Stdout.Replace("\r\n", "\n").Trim());
}
```

#### REPL transcript (behavior #6)
```csharp
[Fact] public void Cli_Repl_DataAnalysisTranscript_MatchesSpec()
{
    var (stdout, _, code) = RunCliWithStdin(
        $":load {SamplePath("readings.csv")}\n" +
        "mean voltage_mv\n" +
        "let voltage_mv = withUnit mV voltage_mv\n" +
        "mean voltage_mv\n" +
        "mean voltage_mv => V\n" +
        ":quit\n", "--repl");
    Assert.Equal(0, code);
    Assert.Contains("loaded 3 columns: time_s (5 values), voltage_mv (5 values), current_ma (5 values)", stdout);
    Assert.Contains("5.006", stdout);
    Assert.Contains("5.006 mV", stdout);
    Assert.Contains("0.005006 V", stdout);
}
```

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new `WithUnit_OnDimensionlessVector_*`, `Convert_UnitVector_*`, `Mean_OfConvertedUnitVector_*` | add | new RED tests (Steps 1, 2) |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Round_*` (unit-preservation) | add | new RED test if `round` made unit-preserving (no existing assertion breaks) |
| `tests/Calc.IO.Tests/ScriptLoaderTests.cs` | `ScriptLoader_WireImportResolver_*` | add | new RED test (Step 3) |
| `tests/Calc.Golden.Tests/DataAnalysisWorkflowGoldenTests.cs` | workflow golden | add | new file (Step 5) |
| `tests/Calc.Integration.Tests/CliTests.cs` | analysis/sensor/REPL transcript | add | new tests (Step 6) |
| `docs/golden/examples.md` + corpus | §403 `#=>` example | add | regenerate + `gen-golden --check` |
| existing `round`, `withUnit`, `=>`, REPL-prompt, sample-file tests | — | none | no breakage expected (verified: zero `round`-strips-unit assertions; REPL prompt stays `p=12`) |

## Risks and Edge Cases
- **Risk: `0.4997 Ohm` unreachable at the bare command.** → **Mitigation:** make `round` unit-preserving + `round (resistance => Ohm) 4` in the sample (precision-5 trimming is unreachable without a flag). Verified `round (x V) 4` already computes `0.4997`; only the unit is dropped today. Zero existing tests assert the drop.
- **Risk: making `round` unit-preserving has wider impact than expected.** → **Mitigation:** grep confirmed no test asserts unit-stripping; if `/execute` surfaces churn, the fallback is the secondary `--precision`-through-text-path fix plus a script run at the IO/golden layer (the observable still needs the `round` form, so prefer the `round` fix).
- **Edge case: empty vector.** `withUnit mV []` → `[] mV`; `[] => V` → `[] V`; `mean []` already raises `EmptyCollection`. Covered.
- **Edge case: NaN cells from CSV.** Empty CSV cells become `NaNValue`; the `=>` vector arm passes NaN through (mirrors `NormalizeVectorUnits`); `mean` over a NaN-containing vector yields `NaN`. The §11 fixture has no empty cells but tests cover NaN passthrough.
- **Edge case: already-unit-bearing vector.** `withUnit V (withUnit mV [1])` → the L478 `value.Unit is { } existing` guard (which reads `VectorValue.Unit`) raises `AlreadyHasUnit`. Covered.
- **Edge case: incompatible / offset units in `=>` vector.** Reuses the scalar guards (incompatible dims → `UnitMismatch`; absolute-temperature → `UnitMismatch`) before the vector arm runs.
- **Edge case: in-script `load` path resolution.** Must resolve relative to the `.calc` file's directory, not CWD. Observable runs from repo root with `-f sample/analysis.calc`, so `load "readings.csv"` must resolve to `sample/readings.csv`. `WireImportResolver(session, scriptDir)` with `scriptDir = dir(analysis.calc)` handles this — same logic `ScriptLoader.Execute` already uses.
- **Edge case: `V / A → Ohm` derivation.** Verified: `(withUnit V 0.005006) / (withUnit A 0.010018)` → `0.49970053903 Ohm`; `=> Ohm` passes `AreDimensionsCompatible`. No change needed.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
python3 scripts/gen-golden.py --check
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -f sample/analysis.calc
# expected:
# 0.005006 V
# 0.010018 A
# 0.4997 Ohm

dotnet run --project src/Calc.Cli -- -f sample/readings.csv -f sample/sensor_analysis.calc
# expected (same three lines), exit 0
```
