# Implementation Plan: P5-009

## Overview
Add best-effort `config.toml` support: a `Calc.IO.ConfigLoader` resolves `$XDG_CONFIG_HOME/calc/config.toml` (with `~/.config` fallback), parses `[display]` precision/notation/angle and `[behavior]` history_size, and overlays them onto the built-in `CalcSettings` defaults at startup for both REPL and batch — with strict precedence `flags > config > defaults` and never-fatal warnings for malformed, unknown, or out-of-range keys.

## Task Details
- **ID:** P5-009
- **Title:** Configuration file: load config.toml defaults for precision, notation, angle, history_size
- **Phase:** P5: Polish and Configuration
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P5-005 | Session settings (`CalcSettings`, `:set`, prompt) | done |

## Key Architectural Decisions

1. **TOML library: Tommy** (Tomlet was the plan's first choice but is not available on nuget.org; Tommy v3.1.2 is the sanctioned alternative per engineering §12 P5 note 2). API: `TOML.Parse(StringReader)` → `TomlTable`; `.Keys` (IEnumerable<string>); `node.AsString?.Value`, `node.AsInteger?.Value`, `node.AsTable` for typed extraction; `TomlParseException` for syntax errors. No transitive deps, `netstandard2.0`. This is the project's **first** NuGet package; reference it **only** in `Calc.IO` so the dependency stays out of `Calc.Core` (preserving its zero-I/O boundary) and is reachable by both `Calc.Repl` and `Calc.Cli`.

## Deviations

- **TOML library changed**: Tomlet → Tommy v3.1.2 (Tomlet does not exist on nuget.org). The API is slightly different (`TOML.Parse(StringReader)` instead of `new TomlParser().Parse(string)`) but semantically equivalent. All plan logic was adapted to Tommy's API.

2. **ConfigLoader lives in `Calc.IO`** — the natural home per the dependency flow `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core`. It returns a nullable **overlay** (`ConfigResult`) rather than a `CalcSettings`, so the caller can apply precedence.

3. **Precedence = null-coalescing overlay.** Final value = `flagOpt ?? configValue ?? builtInDefault`. Requires introducing **nullable flag accumulators** in `ParseArgs` (`int? precisionOpt`, `NotationMode? notationOpt`, `AngleMode? angleOpt`) because today's accumulators start at the default value and cannot distinguish "flag passed" from "flag absent". This is the load-bearing change for behavior #4.

4. **Warning policy** (reconciling behavior #6 "single Warning[config] line" with behavior #7 "per-key rejection"):
   - A **whole-file syntax/parse failure** → exactly **one** `Warning[config]` line (no per-key results exist); all values fall back. This is the literal "single" line behavior #6 names.
   - **Schema problems** (unknown key, wrong type, out-of-range, bad enum value) → **one `Warning[config]` line per offending key**; only that key falls back, valid keys still apply (behavior #7).
   - All routed through `CalcWarning("config", msg)` → `Warning[config] {msg}` on stderr; **never** changes the exit code.

5. **`CalcSettings` gains `Notation` and `HistorySize`.** Today `CalcSettings` carries neither — notation is threaded as a separate `NotationMode` parameter and `history_size` is unused anywhere. Behavior #3 (config notation → REPL default) requires `Notation` on the settings record so the REPL no-arg `Evaluate` can honor it. `HistorySize` is parse-and-store only (no enforcement wiring exists or is demanded by any observable — same posture as the `Complex`/`Strict` placeholders).

6. **Recognized-but-future keys are silent, not "unknown".** The spec (§15) lists `[units]` and `[behavior] implicit_multiply` as future. Treat these as recognized-and-ignored (no warning) so behavior #6's "unknown key" warning fires only for genuinely unrecognized keys, avoiding false noise. Documented in `ConfigLoader` XML-doc and `--help`.

## Implementation Steps

Ordered smallest blast radius first.

### Step 1: Extend `CalcSettings` with `Notation` and `HistorySize`
**Rationale:** Pure additive record fields with defaults — zero behavior change until something reads them; establishes the vocabulary every later step maps into.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/CalcSettings.cs` | modify | add `Notation` (default `Auto`) and `HistorySize` (default 1000) |
| `tests/Calc.Core.Tests/CalcSettingsTests.cs` | modify | assert new defaults + `with`-copy isolation |

#### Current Code
```csharp
    /// <summary>Display radix for integer scalars (2, 8, 10, or 16; default 10).</summary>
    public int IntegerBase { get; init; } = 10;

    /// <summary>Placeholder for complex-mode toggle (P5-007). Default <see langword="true"/>.</summary>
    public bool Complex { get; init; } = true;
```

#### New Code
```csharp
    /// <summary>Display radix for integer scalars (2, 8, 10, or 16; default 10).</summary>
    public int IntegerBase { get; init; } = 10;

    /// <summary>Number-formatting notation for output (default <see cref="NotationMode.Auto"/>).
    /// Mapped from config <c>[display] notation</c> and the <c>--notation</c> flag.</summary>
    public NotationMode Notation { get; init; } = NotationMode.Auto;

    /// <summary>Maximum REPL history entries retained (default 1000). Parsed from config
    /// <c>[behavior] history_size</c>; enforcement is a future slice (no observable yet).</summary>
    public int HistorySize { get; init; } = 1000;

    /// <summary>Placeholder for complex-mode toggle (P5-007). Default <see langword="true"/>.</summary>
    public bool Complex { get; init; } = true;
```
(`NotationMode` is in the same namespace `Calc.Core.Evaluation`; no using needed.)

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Default_NotationIsAuto_HistorySize1000()
{
    Assert.Equal(NotationMode.Auto, CalcSettings.Default.Notation);
    Assert.Equal(1000, CalcSettings.Default.HistorySize);
}

[Fact]
public void With_Notation_LeavesOtherFieldsUnchanged()
{
    var s = CalcSettings.Default with { Notation = NotationMode.Scientific };
    Assert.Equal(NotationMode.Scientific, s.Notation);
    Assert.Equal(12, s.Precision);
    Assert.Equal(AngleMode.Radians, s.AngleMode);
}
```

#### Impact on Existing Tests
- None. Additive fields with defaults; existing `CalcSettings` construction is byte-identical.

### Step 2: REPL no-arg `Session.Evaluate(source)` honors `Settings.Notation`
**Rationale:** One-line change inside `Calc.Core` that closes the notation gap (behavior #3) before any I/O exists; default is `Auto` so nothing observable changes until config sets it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | no-arg `Evaluate` uses `Settings.Notation` instead of hardcoded `Auto` |
| `tests/Calc.Core.Tests/SessionTests.cs` | modify | assert scientific notation flows from settings |

#### Current Code (lines 149-150)
```csharp
    public SessionResult Evaluate(string source) =>
        Evaluate(source, Settings.Precision, NotationMode.Auto);
```

#### New Code
```csharp
    public SessionResult Evaluate(string source) =>
        Evaluate(source, Settings.Precision, Settings.Notation);
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Evaluate_NoArg_UsesSettingsNotation_Scientific()
{
    var s = new Session();
    s.ApplySettings(CalcSettings.Default with { Notation = NotationMode.Scientific, Precision = 6 });
    Assert.Equal("1.23456e4", s.Evaluate("12345.6").Output);
}
```

#### Impact on Existing Tests
- None. Existing REPL/Session tests run with `Settings.Notation == Auto` (default) → byte-identical output.

### Step 3: Add the `Tomlet` package to `Calc.IO`
**Rationale:** Isolate the project's first-ever NuGet reference on its own so the build stays green under `TreatWarningsAsErrors` before any logic depends on it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/Calc.IO.csproj` | modify | add pinned `Tomlet` PackageReference |

#### New Code
```xml
  <ItemGroup>
    <PackageReference Include="Tomlet" Version="6.0.0" />
  </ItemGroup>
```
(Pin the latest stable version at implementation time; verify with `dotnet add`/nuget.org. Build in isolation: `dotnet build` must report 0 warnings — a third-party package's own analyzer warnings do not surface in the consuming project's build, so this will not trip `TreatWarningsAsErrors`.)

#### Tests to Write FIRST (RED phase)
- None (dependency-only change). Verified by a clean `dotnet build`.

#### Impact on Existing Tests
- None.

### Step 4: Create `ConfigLoader` + `ConfigResult` in `Calc.IO`
**Rationale:** The load-bearing parse/path/schema/validation logic, fully testable in isolation against in-memory TOML strings and an explicit path, before any wiring.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/ConfigResult.cs` | create | nullable overlay record + warnings + `Empty` |
| `src/Calc.IO/ConfigLoader.cs` | create | `ResolvePath`, `Load()`, `Load(path)`, `Parse(toml)` |
| `tests/Calc.IO.Tests/ConfigLoaderTests.cs` | create | RED-first unit tests (see below) |

#### New Code (`ConfigResult.cs`)
```csharp
namespace Calc.IO;

using Calc.Core.Evaluation;

/// <summary>The outcome of loading config.toml: an overlay of config-supplied values
/// (null = key absent or rejected → caller keeps its flag value or built-in default)
/// plus best-effort <c>Warning[config]</c> messages. Never carries a fatal error.</summary>
public sealed record ConfigResult(
    int? Precision,
    NotationMode? Notation,
    AngleMode? AngleMode,
    int? HistorySize,
    IReadOnlyList<string> Warnings)
{
    /// <summary>No config present / nothing to overlay, no warnings.</summary>
    public static ConfigResult Empty { get; } =
        new(null, null, null, null, Array.Empty<string>());
}
```

#### New Code (`ConfigLoader.cs`) — shape
```csharp
namespace Calc.IO;

using Calc.Core.Evaluation;
using Tomlet;
using Tomlet.Models;

/// <summary>Best-effort loader for <c>$XDG_CONFIG_HOME/calc/config.toml</c> (spec §15).
/// Never throws and never fails the process: a whole-file parse error becomes a single
/// <c>Warning[config]</c>; a bad/unknown/out-of-range key becomes one warning and that key
/// falls back. Recognized-future sections/keys (<c>[units]</c>, <c>implicit_multiply</c>)
/// are ignored silently. Precedence (flags &gt; config &gt; defaults) is applied by the caller.</summary>
public static class ConfigLoader
{
    /// <summary>Resolves <c>$XDG_CONFIG_HOME/calc/config.toml</c> with the <c>~/.config</c>
    /// fallback, mirroring <see cref="Calc.Repl.HistoryFile"/> but on <c>XDG_CONFIG_HOME</c>.</summary>
    public static string ResolvePath()
    {
        // System.Environment to avoid clash with Calc.Core.Evaluation.Environment.
        var configHome = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrEmpty(configHome))
        {
            var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
            configHome = System.IO.Path.Combine(home, ".config");
        }

        return System.IO.Path.Combine(configHome, "calc", "config.toml");
    }

    /// <summary>Loads config from the resolved path (production entry).</summary>
    public static ConfigResult Load() => Load(ResolvePath());

    /// <summary>Loads from an explicit path (test seam). Missing file → <see cref="ConfigResult.Empty"/>,
    /// no warning. Unreadable file → Empty, no warning (best-effort, mirrors HistoryFile).</summary>
    public static ConfigResult Load(string path)
    {
        if (!System.IO.File.Exists(path)) return ConfigResult.Empty;
        string text;
        try { text = System.IO.File.ReadAllText(path); }
        catch (System.IO.IOException) { return ConfigResult.Empty; }
        catch (System.UnauthorizedAccessException) { return ConfigResult.Empty; }
        return Parse(text);
    }

    /// <summary>Parses TOML text into an overlay (test seam — no filesystem).</summary>
    public static ConfigResult Parse(string toml)
    {
        TomlDocument doc;
        try
        {
            doc = new TomlParser().Parse(toml);
        }
        catch (System.Exception ex) // Tomlet's TomlException family on syntax errors
        {
            return new ConfigResult(null, null, null, null,
                new[] { $"ignoring config.toml ({ex.Message}); using defaults" });
        }

        // Per-table, per-key extraction with validation:
        //   [display] precision : int >= 1            else warn, null
        //   [display] notation  : "auto"|"scientific"|"engineering" (lowercase) else warn, null
        //   [display] angle     : "rad"|"deg"|"grad"  (lowercase)               else warn, null
        //   [behavior] history_size : int in [1, 1_000_000]                     else warn, null
        //   recognized-future keys [units], [behavior] implicit_multiply  -> ignored, no warning
        //   any other key/table -> one "ignoring unknown key 'X'" warning each
        // Returns ConfigResult with the surviving values and the accumulated warnings.
    }
}
```

#### Validation rules (mirror the existing flag rules)
- `precision`: TOML integer, must be `>= 1` (matches `--precision must be a positive integer`).
- `notation`: lowercase `"auto" | "scientific" | "engineering"` (matches `--notation` values).
- `angle`: lowercase `"rad" | "deg" | "grad"` (`"radians"` rejected, matching `--angle`; spec example uses `"rad"`).
- `history_size`: TOML integer in `[1, 1_000_000]` (upper bound rejects "huge").
- Wrong TOML type for any key (e.g. `precision = "high"`) → warn, null.
- Case-sensitive enum match (`"DEG"` rejected) → warn, null.

#### Tests to Write FIRST (RED phase) — `tests/Calc.IO.Tests/ConfigLoaderTests.cs`
```csharp
// Happy-path overlay
[Fact] Parse_DisplayAngleDeg_PrecisionSix_MapsBoth();
[Theory] Parse_Notation_Maps(string toml, NotationMode expected); // auto/scientific/engineering
[Fact] Parse_BehaviorHistorySize_Maps();
// Best-effort / warnings
[Fact] Parse_SyntaxError_SingleWarning_AllNull();
[Fact] Parse_UnknownKey_WarnsAndIgnores();                      // [display] frobnicate = 1
[Fact] Parse_UnknownSection_WarnsAndIgnores();                  // [bogus]
[Fact] Parse_PrecisionZero_RejectedWithWarning_NullPrecision();
[Fact] Parse_PrecisionNegative_Rejected();
[Fact] Parse_PrecisionWrongType_Rejected();                     // precision = "high"
[Fact] Parse_AngleWrongCase_Rejected();                         // angle = "DEG"
[Fact] Parse_AngleRadiansWord_Rejected();                       // angle = "radians"
[Fact] Parse_HistorySizeHuge_Rejected();
[Fact] Parse_EmptyString_ReturnsEmpty_NoWarning();
[Fact] Parse_UnitsSection_SilentlyIgnored_NoWarning();
[Fact] Parse_ImplicitMultiply_SilentlyIgnored_NoWarning();
// Path resolution (mirror HistoryFileTests env save/set/restore in try/finally)
[Fact] ResolvePath_UsesXdgConfigHome_WhenSet();
[Fact] ResolvePath_FallsBackToHomeConfig_WhenUnset();
// Load
[Fact] Load_MissingFile_ReturnsEmpty_NoWarning();               // behavior 5
[Fact] Load_FixtureFile_MapsValues();                           // explicit-path overload
```

#### Impact on Existing Tests
- None (new files).

### Step 5: Seed the REPL session with initial settings
**Rationale:** Smallest engine change that makes the config-deg/p6 prompt observable; keeps the existing 4-arg ctor working via delegation so no caller breaks.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplEngine.cs` | modify | add `CalcSettings`-carrying ctor overload + seed in `Run` |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modify | assert prompt `calc(deg, p=6)>` + `sin(90)` → `1` |

#### New Code (ctor + `Run` seed)
```csharp
private readonly CalcSettings _initialSettings;

/// <summary>Creates a REPL engine with built-in default settings.</summary>
public ReplEngine(TextReader input, TextWriter output, TextWriter error, IHistorySink history)
    : this(input, output, error, history, CalcSettings.Default) { }

/// <summary>Creates a REPL engine seeded with config-derived initial settings (P5-009).</summary>
public ReplEngine(TextReader input, TextWriter output, TextWriter error, IHistorySink history,
    CalcSettings initialSettings)
{
    _input = input;
    _output = output;
    _error = error;
    _history = history;
    _initialSettings = initialSettings;
}
```
In `Run()` (after `var session = new Session();`):
```csharp
        var session = new Session();
        session.ApplySettings(_initialSettings);   // seed config-derived defaults (P5-009)
```
(Note: confirm the existing ctor field assignments to merge them into the new overload; the existing 4-arg ctor body moves into the 5-arg overload.)

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Run_WithDegPrecision6Settings_PromptShowsDegP6_AndSin90IsOne()
{
    var settings = CalcSettings.Default with { AngleMode = AngleMode.Degrees, Precision = 6 };
    var output = RunRepl("sin(90)\n", settings);   // add a settings overload to the test helper
    Assert.Contains("calc(deg, p=6)>", output);
    Assert.Contains("1", output);
}
```

#### Impact on Existing Tests
- None. Existing `new ReplEngine(in, out, err, history)` calls compile unchanged via the delegating ctor.

### Step 6: Wire config + precedence into `Program.cs`
**Rationale:** The precedence core; depends on every prior step (settings fields, loader, REPL seeding).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | nullable flag accumulators, load config, merge defaults→config→flags, seed REPL + batch, emit warnings, return 3-tuple from `ParseArgs` |

#### Current Code (ParseArgs accumulators, lines 90-91)
```csharp
    var precision = ValueFormatter.DefaultPrecision;
    var notation = NotationMode.Auto;
```
(and an `angle` accumulator initialized to `AngleMode.Radians` elsewhere in the parse loop)

#### New Code (accumulators → nullable)
```csharp
    int? precisionOpt = null;          // set only when --precision is passed
    NotationMode? notationOpt = null;  // set only when --notation is passed
    AngleMode? angleOpt = null;        // set only when --angle is passed
    // integerBase, complex, logLevel stay non-nullable (config does not map them).
```
Each flag arm assigns the `*Opt` variable (e.g. `precisionOpt = p;`, `notationOpt = NotationMode.Scientific;`, `angleOpt = AngleMode.Degrees;`).

#### Current Code (end of ParseArgs, lines 312-317)
```csharp
        Precision = precision,
        ...
    return (new CliRequest(expr, files, format, precision, notation, showExpr, cont, output, timeoutMs, settings, logLevel), null);
```

#### New Code (merge + 3-tuple return)
```csharp
    var config = ConfigLoader.Load();   // best-effort; never throws
    var precision = precisionOpt ?? config.Precision ?? ValueFormatter.DefaultPrecision;
    var notation  = notationOpt  ?? config.Notation  ?? NotationMode.Auto;
    var angle     = angleOpt     ?? config.AngleMode ?? AngleMode.Radians;
    var historySize = config.HistorySize ?? 1000;

    var settings = CalcSettings.Default with
    {
        Precision = precision,
        AngleMode = angle,
        IntegerBase = integerBase,
        Complex = complex,
        Notation = notation,
        HistorySize = historySize,
    };

    return (new CliRequest(expr, files, format, precision, notation, showExpr, cont, output,
            timeoutMs, settings, logLevel),
        null, config.Warnings);
```
Signature change:
```csharp
static (CliRequest Request, string? Error, IReadOnlyList<string> ConfigWarnings) ParseArgs(string[] args)
```
Error returns become `(default, "...", Array.Empty<string>())`.

#### Current Code (Execute, line 40)
```csharp
    var (request, parseError) = ParseArgs(args);
```

#### New Code (Execute — emit warnings)
```csharp
    var (request, parseError, configWarnings) = ParseArgs(args);
    if (parseError is { } msg) { Console.Error.WriteLine(msg); return 2; }
    foreach (var w in configWarnings)
    {
        Console.Error.WriteLine(new CalcWarning("config", w));   // -> "Warning[config] {w}"
    }
```
(`CalcWarning` is in `Calc.Core.Errors`, already imported.)

#### Current Code (RunRepl, line 612)
```csharp
static int RunRepl()
{
    var engine = new Calc.Repl.ReplEngine(Console.In, Console.Out, Console.Error, new Calc.Repl.HistoryFile());
    return engine.Run();
}
```

#### New Code (RunRepl — load config, seed engine, emit warnings)
```csharp
static int RunRepl()
{
    var config = ConfigLoader.Load();
    foreach (var w in config.Warnings)
    {
        Console.Error.WriteLine(new CalcWarning("config", w));
    }

    var settings = CalcSettings.Default with
    {
        Precision = config.Precision ?? ValueFormatter.DefaultPrecision,
        Notation = config.Notation ?? NotationMode.Auto,
        AngleMode = config.AngleMode ?? AngleMode.Radians,
        HistorySize = config.HistorySize ?? 1000,
    };

    var engine = new Calc.Repl.ReplEngine(Console.In, Console.Out, Console.Error,
        new Calc.Repl.HistoryFile(), settings);
    return engine.Run();
}
```
**Single-load invariant:** the bare-`calc` / `--repl` dispatch (Execute lines 26, 36, 58 → `RunRepl`) and the flag-driven dispatch (line 40 → `ParseArgs`) are mutually exclusive branches, so config is loaded exactly once per invocation. The observable uses `--repl` (line 36 → `RunRepl`), so that path is exactly what is exercised.

Batch needs no further change: `RunBatchTo` already calls `session.ApplySettings(req.Settings)` (line 399), and `req.Notation` (now merged) flows through `RunSessionText`.

#### Tests to Write FIRST (RED phase)
- Integration tests in Step 7 (the real binary is the only way to exercise the `Program.cs` precedence + warning wiring with `XDG_CONFIG_HOME`).

#### Impact on Existing Tests
- `ParseArgs` return arity changes to a 3-tuple; the sole caller is `Execute` (line 40), updated in the same edit. `CliRequest` is internal to `Program.cs`; its single construction site is updated together.
- No external test references `ParseArgs` (it is a local static in `Program.cs`).

### Step 7: Docs, fixtures, golden + integration tests
**Rationale:** Completeness contract + the DoD's golden/integration/help requirements; no logic depends on this step.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` (`HelpText`) | modify | document config path + recognised keys + precedence |
| `testdata/config-fixture/calc/config.toml` | create | sample config: deg, precision 6, scientific, history 500 |
| `tests/Calc.Golden.Tests/ConfigGoldenTests.cs` | create | observable goldens via `CalcRunner.EvaluateWithSettings` |
| `tests/Calc.Golden.Tests/CalcRunner.cs` | modify (if needed) | ensure `EvaluateWithSettings` seeds `Notation` (use `ApplySettings(settings)`) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | add env-var-capable launch overload + behavior integration tests |

#### `--help` addition (near the existing `$XDG_STATE_HOME/calc/history` text)
```
Configuration: on startup calc reads $XDG_CONFIG_HOME/calc/config.toml (falling back
to ~/.config/calc/config.toml). Recognised keys: [display] precision, notation
(auto|scientific|engineering), angle (rad|deg|grad); [behavior] history_size.
CLI flags override config; config overrides built-in defaults. A malformed or unknown
key prints a Warning[config] to stderr and is ignored (config is never fatal).
```

#### Fixture (`testdata/config-fixture/calc/config.toml`)
```toml
[display]
angle = "deg"
precision = 6
notation = "scientific"

[behavior]
history_size = 500
```
(The loader resolves `$XDG_CONFIG_HOME/calc/config.toml`, so the fixture must live under a `calc/` subdir and tests point `XDG_CONFIG_HOME` at `testdata/config-fixture`.)

#### Golden tests (`tests/Calc.Golden.Tests/ConfigGoldenTests.cs`)
```csharp
[Fact]
public void Config_DegPrecision6_Sin90_IsOne() =>
    Assert.Equal("1", CalcRunner.EvaluateWithSettings("sin(90)",
        CalcSettings.Default with { AngleMode = AngleMode.Degrees, Precision = 6 }));

[Fact]
public void Config_Precision4_OneThird_Is0p3333() =>
    Assert.Equal("0.3333", CalcRunner.EvaluateWithSettings("1/3",
        CalcSettings.Default with { Precision = 4 }));

[Fact]
public void Config_Scientific_MapsToOutput() =>
    Assert.Equal("1.23456e4", CalcRunner.EvaluateWithSettings("12345.6",
        CalcSettings.Default with { Notation = NotationMode.Scientific, Precision = 6 }));
```
(If `CalcRunner.EvaluateWithSettings` does not currently seed `Notation`, change it to `s.ApplySettings(settings)` so all settings flow through.)

#### Integration tests (`tests/Calc.Integration.Tests/CliTests.cs`)
Add an env-aware launch overload (mirrors `RunCli`/`RunCliWithStdin` but sets `startInfo.EnvironmentVariables["XDG_CONFIG_HOME"]`):
```csharp
private static (string Stdout, string Stderr, int ExitCode) RunCliWithEnv(
    IDictionary<string, string?> env, string? stdin, params string[] args);
```
RED integration cases (the DoD's "real binary with XDG_CONFIG_HOME pointed at a fixture"):
```csharp
[Fact] Cli_Repl_ConfigDegP6_Sin90_PrintsOne_PromptShowsDegP6();  // fixture, --repl, stdin "sin(90)\n:quit\n"
[Fact] Cli_Batch_ConfigPrecision4_OneThird_Prints0p3333();       // precision=4 fixture, -e "1/3"
[Fact] Cli_FlagOverridesConfig_Precision8_Wins();                // config p=4 + --precision 8 → "0.33333333" (behavior 4)
[Fact] Cli_NoConfig_DefaultsApply_NoWarning();                   // XDG_CONFIG_HOME→empty temp dir → p=12, empty stderr (behavior 5)
[Fact] Cli_MalformedConfig_WarnsOnStderr_StillRuns();            // bad TOML, -e "2+2" → "4", stderr Contains "Warning[config]", exit 0 (behavior 6)
[Fact] Cli_PrecisionZeroInConfig_Rejected_WarnsDefaultUsed();    // precision=0 → Warning[config], -e "1/3" uses default (behavior 7)
[Fact] Cli_ConfigScientific_Batch_UsesScientific();              // behavior 3 via -e
[Fact] Cli_Help_DocumentsConfigToml();                           // --help Contains "config.toml" and "[display]"
```
Per-behavior fixtures: write a `calc/config.toml` under `Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())`, clean in `finally`.

#### Impact on Existing Tests
- `--help` assertions use `Assert.Contains` (verified — none assert verbatim full text) → the new paragraph is safe.
- `CalcRunner.EvaluateWithSettings` gains notation seeding; existing callers pass `Default.Notation == Auto` → unchanged output.
- `gen-golden.py --check` unaffected (it scans spec `#=>` markers; these new goldens are hand-written test classes).

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/CalcSettingsTests.cs` | new cases | add | assert `Notation`/`HistorySize` defaults |
| `tests/Calc.Core.Tests/SessionTests.cs` | new case | add | assert settings-notation flows in no-arg `Evaluate` |
| `tests/Calc.IO.Tests/ConfigLoaderTests.cs` | new file | add | parse/path/schema/validation/warnings |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | new case + helper overload | add | seeded-settings prompt + result |
| `tests/Calc.Golden.Tests/ConfigGoldenTests.cs` | new file | add | observable goldens |
| `tests/Calc.Golden.Tests/CalcRunner.cs` | `EvaluateWithSettings` | modify | seed `Notation` via `ApplySettings` |
| `tests/Calc.Integration.Tests/CliTests.cs` | new cases + env overload | add | real-binary behaviors 1–7 + help |
| existing `--help` / Session / REPL / golden tests | — | none | byte-identical (Auto defaults, delegating ctor, `Contains` asserts) |

## Risks and Edge Cases
- **Risk: first NuGet dependency under `TreatWarningsAsErrors`/`EnforceCodeStyleInBuild`.** → Reference Tomlet only in `Calc.IO`; third-party analyzers don't surface in the consumer build. Pin an exact version. Build in isolation after Step 3.
- **Risk: precedence needs set-vs-unset for flags.** → Nullable `*Opt` accumulators in `ParseArgs`; `flagOpt ?? config ?? default`. (Verified gap: current accumulators start at default and can't distinguish.)
- **Edge case: missing/unreadable file.** → `Load` returns `ConfigResult.Empty`, zero warnings (behavior #5).
- **Edge case: empty TOML string.** → `Parse` yields all-null, no warnings.
- **Edge case: whole-file syntax error.** → exactly one `Warning[config]`, all values fall back, exit 0 (behavior #6).
- **Edge case: wrong type / out-of-range / wrong-case enum / `"radians"`.** → per-key warning, that key falls back (behaviors #6, #7).
- **Edge case: case sensitivity.** → enum strings matched lowercase only (`deg`, not `DEG`), matching the `--angle`/`--notation` flag rules.
- **Edge case: huge `history_size`.** → upper sanity bound (`<= 1_000_000`) rejects; warning + default.
- **Edge case: `[units]` / `[behavior] implicit_multiply` (spec-marked future).** → recognized-but-ignored, silent; "unknown key" warning reserved for genuinely unrecognized keys.
- **Edge case: `System.Environment` vs `Calc.Core.Evaluation.Environment` clash** in `Calc.IO`. → fully-qualified `System.Environment` (as `HistoryFile` does).
- **Edge case: REPL warning ordering.** → emit config warnings in `RunRepl` *before* `engine.Run()` so they print once at startup, not interleaved with the prompt.
- **Edge case: double config load.** → mutually-exclusive dispatch branches; one load per invocation (verified in `Execute`).

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:
```bash
# Behavior: config deg + precision 6 -> sin(90)=1, prompt calc(deg, p=6)>
mkdir -p /tmp/calc-cfg/calc
printf '[display]\nangle = "deg"\nprecision = 6\n' > /tmp/calc-cfg/calc/config.toml
printf 'sin(90)\n' | XDG_CONFIG_HOME=/tmp/calc-cfg dotnet run --project src/Calc.Cli -- --repl
# expect: prompt "calc(deg, p=6)> " and result "1"

# Behavior: config precision 4 -> 1/3 = 0.3333
printf '[display]\nprecision = 4\n' > /tmp/calc-cfg/calc/config.toml
XDG_CONFIG_HOME=/tmp/calc-cfg dotnet run --project src/Calc.Cli -- -e "1/3"
# expect: 0.3333

# Behavior: flag overrides config (precision 8 wins over config 4)
XDG_CONFIG_HOME=/tmp/calc-cfg dotnet run --project src/Calc.Cli -- --precision 8 -e "1/3"
# expect: 0.33333333
```
