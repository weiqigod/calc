# Implementation Plan: P5-006

## Overview
Add four CLI flags — `--angle`, `--base`, `--complex`, `--log-level` — to the batch entry point, validate their values with usage errors that exit 2, and seed them into the unified `CalcSettings` the batch `Session` consumes (so `--angle deg` and `--base 16` actually change output). `--precision` is verified to flow through the same model.

## Task Details
- **ID:** P5-006
- **Title:** CLI flags: --angle, --base, --complex, --log-level wired to the settings model
- **Phase:** P5: Polish and Configuration
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P5-005 | Session settings model (CalcSettings) | done |

## Key Architectural Decisions

1. **Seed the whole settings snapshot, not four scalar setters.** `CliRequest` carries a single `CalcSettings Settings` field; `RunBatchTo` applies it via one `session.ApplySettings(req.Settings)` call. This is the "unified settings model" the task names and keeps the wiring to one line.
2. **`--angle deg` and `--base 16` already work end-to-end once seeded.** Verified: `Session.Evaluate` calls `.WithAngleMode(Settings.AngleMode)` (Session.cs ~line 173) and `ValueFormatter.Format(..., Settings.IntegerBase)` (~line 188). The evaluator/trig and the formatter's `0x`/`0b` prefixes already exist (locked by `AngleBaseGoldenTests`). The ONLY gap is that `RunBatchTo` never seeds the session — it uses `CalcSettings.Default`.
3. **`--complex off` is accepted and threaded only.** It seeds `Settings.Complex = false`; the domain-error rule change is explicitly P5-007 (OUT). Current `sqrt(-1)` output is unchanged this slice.
4. **`--log-level` is parsed, validated, and stored — no log output.** "No output on the happy path" means: validate the level, store it on `CliRequest.LogLevel`, emit nothing. Diagnostic routing is P5-011 (OUT). Storing it as a record field counts as a use, avoiding the `TreatWarningsAsErrors` unused-variable failure. Valid levels: `debug, info, warn, error` (default `info`, per spec §3 CLI table; the spec fixes only the default, so the ascending-severity set is chosen and documented in help + enum XML-doc).
5. **`radians` is NOT a valid `--angle` value.** Only `rad`/`deg`/`grad` are accepted (matches the observable rejecting `radians`).
6. **Log-level routing stays CLI-private.** The `LogLevel` enum lives in `Program.cs`; `Calc.Core` keeps its zero-I/O boundary (stderr routing is a CLI concern).
7. **Style:** the existing `ParseArgs` switch uses explicit braces and `else if` chains (not compact arrow-switches). New arms follow that style to satisfy `EnforceCodeStyleInBuild=true`.

## Implementation Steps

### Step 1: Add `Session.ApplySettings` and `Session.SetComplex` (Core, zero-I/O)
**Rationale:** Pure additive change with no existing callers — unblocks the CLI seeding seam and gives `--complex` a home, with the smallest possible blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/SessionTests.cs` | modify | Add RED tests for `ApplySettings` and `SetComplex` |
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add `ApplySettings` + `SetComplex` mutators next to the `Set*` family |

#### Current Code
`src/Calc.Core/Evaluation/Session.cs` (existing `Set*` family, lines 40-50):
```csharp
public void SetPrecision(int precision) => Settings = Settings with { Precision = precision };

public void SetAngleMode(AngleMode mode) => Settings = Settings with { AngleMode = mode };

public void SetIntegerBase(int integerBase) => Settings = Settings with { IntegerBase = integerBase };
```

#### New Code
Insert after `SetIntegerBase`:
```csharp
/// <summary>Toggles complex-number support. The flag is threaded into settings here;
/// the domain-error evaluation rule it gates is delivered in P5-007.</summary>
/// <param name="enabled"><c>true</c> to allow complex results, <c>false</c> to disable.</param>
public void SetComplex(bool enabled) => Settings = Settings with { Complex = enabled };

/// <summary>Replaces the entire settings snapshot in one shot — the seam the CLI uses to
/// seed angle mode, integer base, precision, and complex support before a batch run.</summary>
/// <param name="settings">The settings snapshot to apply.</param>
public void ApplySettings(CalcSettings settings) => Settings = settings;
```

#### Tests to Write FIRST (RED phase)
`tests/Calc.Core.Tests/SessionTests.cs`:
```csharp
[Fact]
public void ApplySettings_SeedsAngleAndBase_AffectsOutput()
{
    var session = new Session();
    session.ApplySettings(CalcSettings.Default with
    {
        AngleMode = AngleMode.Degrees,
        IntegerBase = 16,
    });

    Assert.Equal("1", session.Evaluate("sin(90)").Output);
    Assert.Equal("0xff", session.Evaluate("255").Output);
}

[Fact]
public void SetComplex_TogglesFlag()
{
    var session = new Session();
    session.SetComplex(false);
    Assert.False(session.Settings.Complex);

    session.SetComplex(true);
    Assert.True(session.Settings.Complex);
}
```
(Confirm the exact shape of `Session.Evaluate(...).Output` against the existing `SessionTests.cs` accessors; adjust the property name if the result record exposes the string differently.)

#### Impact on Existing Tests
- No existing test affected — both methods are new. The REPL `:angle`/`:base`/`:precision` path (which calls the existing `Set*` mutators) is untouched.

---

### Step 2: Extend `CliRequest` and add the `LogLevel` enum
**Rationale:** A record/enum-shape change that compiles before any parsing logic; everything downstream depends on these fields existing.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add `LogLevel` enum; add `CalcSettings Settings` and `LogLevel LogLevel` fields to `CliRequest` |

#### Current Code
`src/Calc.Cli/Program.cs` lines 737-751:
```csharp
/// <summary>The requested output format for evaluation results.</summary>
enum OutputFormat { Text, Json }

/// <summary>Structured parsed options for a single CLI invocation.</summary>
readonly record struct CliRequest(
    string? Expr,
    List<string> Files,
    OutputFormat Format,
    int Precision,
    NotationMode Notation,
    bool ShowExpr,
    bool Continue,
    string? Output,          // -o target; null = stdout
    int? TimeoutMs);         // --timeout N; null = no limit (spec §3 default)
```

#### New Code
```csharp
/// <summary>The requested output format for evaluation results.</summary>
enum OutputFormat { Text, Json }

/// <summary>Diagnostic verbosity (spec §3, default <see cref="Info"/>).
/// Parsed and validated in P5-006; no log output is emitted on the happy path.
/// Routing diagnostics to stderr at/above this level is delivered in P5-011.</summary>
enum LogLevel { Debug, Info, Warn, Error }

/// <summary>Structured parsed options for a single CLI invocation.</summary>
readonly record struct CliRequest(
    string? Expr,
    List<string> Files,
    OutputFormat Format,
    int Precision,
    NotationMode Notation,
    bool ShowExpr,
    bool Continue,
    string? Output,          // -o target; null = stdout
    int? TimeoutMs,          // --timeout N; null = no limit (spec §3 default)
    CalcSettings Settings,   // angle/base/complex/precision seeded into the batch Session
    LogLevel LogLevel);      // --log-level; parsed + validated (routing is P5-011)
```
(Ensure `Calc.Core.Evaluation` — the namespace of `CalcSettings`/`AngleMode` — is in scope at the top of `Program.cs`; add the `using` if not already present.)

#### Impact on Existing Tests
- No existing test affected. `CliRequest` is internal to the top-level `Program` and is constructed only inside `ParseArgs`; the single construction site is updated in Step 3.

---

### Step 3: Add the four flag arms to `ParseArgs`
**Rationale:** This is the parsing/validation core; it depends on `CliRequest`/`LogLevel` (Step 2) and on `Session` accepting settings (Step 1, indirectly via the snapshot).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add RED integration tests for valid/invalid/missing-arg flag parsing |
| `src/Calc.Cli/Program.cs` | modify | Add local accumulators; add `--angle`/`--base`/`--complex`/`--log-level` arms; build `Settings` in the return |

#### Current Code
Local accumulators (lines 87-95):
```csharp
string? expr = null;
var files = new List<string>();
var format = OutputFormat.Text;
var precision = ValueFormatter.DefaultPrecision;
var notation = NotationMode.Auto;
var showExpr = false;
var cont = false;
string? output = null;
int? timeoutMs = null;
```
Return statement (line 213):
```csharp
return (new CliRequest(expr, files, format, precision, notation, showExpr, cont, output, timeoutMs), null);
```

#### New Code
Add to the accumulators:
```csharp
var angle = AngleMode.Radians;
var integerBase = 10;
var complex = true;
var logLevel = LogLevel.Info;
```
Insert these arms before the `default:` arm (current line 208), matching the existing brace/`else if` style:
```csharp
case "--angle":
    if (args.Length <= i + 1)
    {
        return (default, "missing argument for --angle; try --help");
    }

    var angleArg = args[++i];
    if (angleArg == "rad")
    {
        angle = AngleMode.Radians;
    }
    else if (angleArg == "deg")
    {
        angle = AngleMode.Degrees;
    }
    else if (angleArg == "grad")
    {
        angle = AngleMode.Gradians;
    }
    else
    {
        return (default, $"unknown --angle value '{angleArg}'; valid values: rad, deg, grad");
    }

    break;

case "--base":
    if (args.Length <= i + 1)
    {
        return (default, "missing argument for --base; try --help");
    }

    var baseArg = args[++i];
    if (!int.TryParse(baseArg, out var radix) || radix is not (2 or 8 or 10 or 16))
    {
        return (default, $"unknown --base value '{baseArg}'; valid values: 2, 8, 10, 16");
    }

    integerBase = radix;
    break;

case "--complex":
    if (args.Length <= i + 1)
    {
        return (default, "missing argument for --complex; try --help");
    }

    var complexArg = args[++i];
    if (complexArg == "on")
    {
        complex = true;
    }
    else if (complexArg == "off")
    {
        complex = false;
    }
    else
    {
        return (default, $"unknown --complex value '{complexArg}'; valid values: on, off");
    }

    break;

case "--log-level":
    if (args.Length <= i + 1)
    {
        return (default, "missing argument for --log-level; try --help");
    }

    var levelArg = args[++i];
    if (levelArg == "debug")
    {
        logLevel = LogLevel.Debug;
    }
    else if (levelArg == "info")
    {
        logLevel = LogLevel.Info;
    }
    else if (levelArg == "warn")
    {
        logLevel = LogLevel.Warn;
    }
    else if (levelArg == "error")
    {
        logLevel = LogLevel.Error;
    }
    else
    {
        return (default, $"unknown --log-level value '{levelArg}'; valid values: debug, info, warn, error");
    }

    break;
```
Replace the return (line 213):
```csharp
var settings = CalcSettings.Default with
{
    Precision = precision,
    AngleMode = angle,
    IntegerBase = integerBase,
    Complex = complex,
};
return (new CliRequest(expr, files, format, precision, notation, showExpr, cont, output, timeoutMs, settings, logLevel), null);
```

#### Tests to Write FIRST (RED phase)
`tests/Calc.Integration.Tests/CliTests.cs` (mirror the existing `RunCli` / exit-code assertion patterns):
```csharp
[Theory]
[InlineData("radians", "unknown --angle value 'radians'; valid values: rad, deg, grad")]
[InlineData("xyz", "unknown --angle value 'xyz'; valid values: rad, deg, grad")]
public void Cli_Angle_InvalidValue_Exits2(string value, string expected)
{
    var (_, stderr, exit) = RunCli("--angle", value, "-e", "1");
    Assert.Equal(2, exit);
    Assert.Equal(expected, stderr.Trim());
}

[Fact]
public void Cli_Base_InvalidValue_Exits2()
{
    var (_, stderr, exit) = RunCli("--base", "7", "-e", "255");
    Assert.Equal(2, exit);
    Assert.Equal("unknown --base value '7'; valid values: 2, 8, 10, 16", stderr.Trim());
}

[Fact]
public void Cli_Complex_InvalidValue_Exits2()
{
    var (_, stderr, exit) = RunCli("--complex", "maybe", "-e", "1");
    Assert.Equal(2, exit);
    Assert.Contains("valid values: on, off", stderr);
}

[Fact]
public void Cli_LogLevel_InvalidValue_Exits2()
{
    var (_, stderr, exit) = RunCli("--log-level", "loud", "-e", "1");
    Assert.Equal(2, exit);
    Assert.Contains("valid values: debug, info, warn, error", stderr);
}

[Theory]
[InlineData("--angle")]
[InlineData("--base")]
[InlineData("--complex")]
[InlineData("--log-level")]
public void Cli_Flag_MissingArgument_Exits2(string flag)
{
    var (_, stderr, exit) = RunCli(flag);
    Assert.Equal(2, exit);
    Assert.Contains("missing argument", stderr);
}

[Fact]
public void Cli_LogLevel_Valid_NoOutputOnHappyPath()
{
    var (stdout, stderr, exit) = RunCli("--log-level", "debug", "-e", "2+2");
    Assert.Equal(0, exit);
    Assert.Equal("4", stdout.Trim());
    Assert.Equal(string.Empty, stderr.Trim());
}
```
(Confirm the exact `RunCli` return-tuple member names against the existing `CliTests.cs` helper — they may be `(Stdout, Stderr, ExitCode)`.)

#### Impact on Existing Tests
- No existing test breaks — the only `new CliRequest(...)` call site is updated in the same edit. All prior flags (`-e`, `--format`, `--precision`, `--timeout`, etc.) keep their behaviour.

---

### Step 4: Seed the session in `RunBatchTo`
**Rationale:** The single line that makes `--angle`/`--base`/`--complex` take effect; deferred to here because it depends on `CliRequest.Settings` (Step 2) and `Session.ApplySettings` (Step 1).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add RED observable integration tests |
| `src/Calc.Cli/Program.cs` | modify | Seed the session from `req.Settings` |

#### Current Code
`src/Calc.Cli/Program.cs` line 293-294:
```csharp
var loader = new ScriptLoader();       // real filesystem
var session = new Session();
```

#### New Code
```csharp
var loader = new ScriptLoader();       // real filesystem
var session = new Session();
session.ApplySettings(req.Settings);   // seed --angle/--base/--complex/--precision (spec §3, §12)
```

#### Tests to Write FIRST (RED phase)
`tests/Calc.Integration.Tests/CliTests.cs`:
```csharp
[Fact]
public void Cli_AngleDeg_Sin90_PrintsOne()
{
    var (stdout, _, exit) = RunCli("--angle", "deg", "-e", "sin(90)");
    Assert.Equal(0, exit);
    Assert.Equal("1", stdout.Trim());
}

[Theory]
[InlineData("16", "0xff")]
[InlineData("2", "0b11111111")]
public void Cli_Base_255_PrintsInRadix(string radix, string expected)
{
    var (stdout, _, exit) = RunCli("--base", radix, "-e", "255");
    Assert.Equal(0, exit);
    Assert.Equal(expected, stdout.Trim());
}

[Fact]
public void Cli_Precision8_OneThird_Prints8SigDigits()
{
    var (stdout, _, exit) = RunCli("--precision", "8", "-e", "1/3");
    Assert.Equal(0, exit);
    Assert.Equal("0.33333333", stdout.Trim());
}

[Fact]
public void Cli_ComplexOff_SqrtNegOne_Accepted()
{
    // P5-006: flag accepted + threaded only; domain-error behaviour is P5-007.
    var (_, _, exit) = RunCli("--complex", "off", "-e", "sqrt(-1)");
    Assert.Equal(0, exit);
}
```
(Verify the `1/3` @ precision 8 expected string against the existing formatter — adjust `0.33333333` if the formatter trims/rounds differently.)

#### Impact on Existing Tests
- No existing test breaks. Batch runs without the new flags get `CalcSettings.Default` (radians, base 10, complex on) — identical to today's behaviour.

---

### Step 5: Update `HelpText()` Options section
**Rationale:** Documentation-only; the completeness contract requires help to describe shipped flags. Last because it has no logic dependents.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add RED test asserting `--help` documents the new flags |
| `src/Calc.Cli/Program.cs` | modify | Add four Options lines after `--precision` |

#### Current Code
`src/Calc.Cli/Program.cs` (Options block ~lines 569-577):
```
      --format text|json      Output format: 'text' (default) or 'json' (spec §10)
      --notation MODE         Number notation: 'auto' (default), 'scientific', or
                              'engineering'
      --precision N           Significant digits for decimal output (default: 12)
```

#### New Code
Insert after the `--precision N` line:
```
      --angle MODE            Trig angle mode: 'rad' (default), 'deg', or 'grad'
      --base N                Integer display base: 2, 8, 10 (default), or 16
      --complex on|off        Complex-number support (default: on)
      --log-level LEVEL       Diagnostic verbosity: debug, info (default), warn, error
```
(Match the exact indentation/column alignment used by the surrounding Options lines.)

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("--angle")]
[InlineData("--base")]
[InlineData("--complex")]
[InlineData("--log-level")]
public void Cli_Help_DocumentsNewFlags(string flag)
{
    var (stdout, _, exit) = RunCli("--help");
    Assert.Equal(0, exit);
    Assert.Contains(flag, stdout);
}
```

#### Impact on Existing Tests
- If an existing test asserts the full `--help` text verbatim, it will break and must be updated to include the new lines. Likely it only asserts `Contains(...)`; verify against `CliTests.cs` and update if needed.

---

### Step 6: Golden tests for the settings-driven angle/base path
**Rationale:** The DoD names goldens for `--angle deg -e "sin(90)"` and `--base 16 -e "255"`. The CLI golden is naturally an integration test (Steps 3-4); add explicit settings-driven goldens to lock the unified-settings path through the same helper the existing `AngleBaseGoldenTests` use.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/AngleBaseGoldenTests.cs` | modify | Add two settings-driven golden cases |

#### New Code
```csharp
[Fact]
public void Settings_AngleDeg_Sin90_IsOne() =>
    Assert.Equal("1", CalcRunner.EvaluateWithSettings(
        "sin(90)", CalcSettings.Default with { AngleMode = AngleMode.Degrees }));

[Fact]
public void Settings_Base16_255_IsHex() =>
    Assert.Equal("0xff", CalcRunner.EvaluateWithSettings(
        "255", CalcSettings.Default with { IntegerBase = 16 }));
```
(`CalcRunner.EvaluateWithSettings` already seeds angle/base/precision — confirmed at `tests/Calc.Golden.Tests/CalcRunner.cs:55`. No helper change required for these cases.)

#### Impact on Existing Tests
- None — purely additive. Existing `AngleBaseGoldenTests` continue to pass (defaults unchanged). The spec's `#=>` golden corpus is untouched, so `scripts/gen-golden.py --check` stays green (these are hand-written goldens, not spec-derived).

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/SessionTests.cs` | `ApplySettings_*`, `SetComplex_*` | new | add (Step 1) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Angle_InvalidValue_Exits2` etc. | new | add (Steps 3-5) |
| `tests/Calc.Golden.Tests/AngleBaseGoldenTests.cs` | `Settings_AngleDeg_*`, `Settings_Base16_*` | new | add (Step 6) |
| `tests/Calc.Integration.Tests/CliTests.cs` | any verbatim `--help` assertion | possibly breaks | update to include new Options lines (Step 5) |
| All other existing tests | — | none | — |

## Risks and Edge Cases
- **Risk:** `TreatWarningsAsErrors=true` + an unused parsed value (`logLevel`/`complex`) fails the build. → **Mitigation:** `complex` flows into `Settings.Complex`; `logLevel` is stored on the `CliRequest.LogLevel` record field (a field assignment counts as a use). `Cli_LogLevel_Valid_NoOutputOnHappyPath` proves the stored value is benign. If an analyzer still flags `CliRequest.LogLevel` as never-read, reference it once (e.g. a discard in `RunBatchTo`) with a one-line `// P5-011 will consume this` comment.
- **Edge case:** `--angle radians` must be rejected (only `rad`/`deg`/`grad`). → **Handling:** the `else` arm returns the exact usage string; explicit `[InlineData("radians", ...)]` integration test.
- **Edge case:** `--base 10` round-trips to plain decimal. → **Handling:** `ValueFormatter.FormatInteger` short-circuits base 10 to invariant decimal; no special-casing needed. Optionally add a `--base 10 -e "255"` → `255` assertion.
- **Edge case:** negative integers in non-decimal base (`--base 16 -e "-255"` → `-0xff`). → **Handling:** already covered by the existing `FormatInteger` sign-then-magnitude logic and locked by existing goldens; no new work.
- **Edge case:** a flag at the last position swallows nothing (`calc --base`). → **Handling:** the `args.Length <= i + 1` guard returns `missing argument for --base; try --help`, exit 2; covered by the missing-arg `[Theory]`.
- **Risk:** `--complex off` accidentally changing `sqrt(-1)` output this slice. → **Mitigation:** seed `Settings.Complex` only; add NO evaluator logic. Test asserts exit 0 (accepted), not a specific changed output.
- **Risk:** log-level valid set is under-specified by the spec. → **Mitigation:** chose ascending severity `debug, info, warn, error` (default `info` matches spec §3); documented in help + enum XML-doc. A reviewer wanting `trace`/`fatal` is a one-line enum change.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- --angle deg -e "sin(90)"     # => 1
dotnet run --project src/Calc.Cli -- --base 16 -e "255"           # => 0xff
dotnet run --project src/Calc.Cli -- --angle radians -e "1"       # => stderr: unknown --angle value 'radians'; valid values: rad, deg, grad ; exit 2
dotnet run --project src/Calc.Cli -- --base 2 -e "255"            # => 0b11111111
dotnet run --project src/Calc.Cli -- --precision 8 -e "1/3"       # => 0.33333333
dotnet run --project src/Calc.Cli -- --complex off -e "sqrt(-1)"  # => accepted, exit 0
dotnet run --project src/Calc.Cli -- --log-level debug -e "2+2"   # => 4, no stderr
dotnet run --project src/Calc.Cli -- --help                       # => Options lists --angle/--base/--complex/--log-level
```
