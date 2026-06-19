# Implementation Plan: P5-005

## Overview

Introduce a session-owned `CalcSettings` model (precision, angle mode, integer base, plus complex/strict placeholders) and wire it into evaluation so the REPL gains `:precision`, `:angle`, and `:base` commands, angle-aware trig (`sin(90)` in degrees → `1`), integer base display (`255` → `0xff`), and a dynamic prompt (`calc(deg, p=4)> `).

## Task Details

- **ID:** P5-005
- **Title:** Session settings model: `:precision` / `:angle` / `:base` commands, angle-aware trig, base display, dynamic prompt
- **Phase:** P5: Polish and Configuration
- **Priority:** 1
- **Complexity:** high

## Dependencies

None. (`dependencies: []` in the task YAML — nothing to verify.)

| Task | Title | Status |
|------|-------|--------|
| — | — | — |

## Key Architectural Decisions

1. **`CalcSettings` and `AngleMode` live in `Calc.Core/Evaluation/`** alongside the existing `NotationMode` enum — no I/O, keeping the `Calc.Core` boundary intact (dependency flow `Calc.Cli → Calc.Repl → Calc.IO → Calc.Core`).
2. **There is no pre-existing settings object.** The current pipeline threads `precision` (int) and `notation` (`NotationMode`) as method parameters. We add `IntegerBase` the same way (a trailing optional parameter on `ValueFormatter.Format`/`FormatMagnitude`, default `10`) and thread `AngleMode` through the `Evaluator` as a readonly field reaching `BuiltinFunctions.Apply`.
3. **`Session` becomes the single settings owner** (`public CalcSettings Settings { get; private set; }`) with three mutators. A new no-arg `Evaluate(string source)` overload reads from `Settings`, so the REPL path picks up `:precision`/`:angle`/`:base` while the CLI's explicit-parameter callers stay byte-identical.
4. **Trig stays `double`-backed.** Degree/grad conversion uses `Math.PI/180.0` and `Math.PI/200.0`; the existing `FromDouble`/`FromRoot` re-tightening already collapses `Math.Sin(90°) == 1.0` to `IntegerValue(1)`, so `sin(90)` prints `1` (verified empirically). Inverse trig converts its radian result *back* to the session mode (spec §: "inverse trig returns values in current angle mode").
5. **Base display applies only to the `IntegerValue` arm** of `FormatMagnitude`. `255` parses as `IntegerValue`; `2.5` is `ScalarValue{IsFloat:true}` and never hits that arm, giving the required decimal fallback for free. Negatives are sign-then-magnitude (`-0xff`), NOT .NET's two's-complement `Convert.ToString`; octal prefix is `0o`.
6. **Prompt is centralized** in a static `ReplEngine.PromptFor(CalcSettings)` → `calc({label}, p={precision})> `. Default settings render `calc(rad, p=12)> ` byte-identically, so existing CLI regression assertions keep passing. Base is not shown in the prompt (spec: prompt shows angle + precision only).

## Open Questions Resolved

| Question | Decision | Evidence |
|----------|----------|----------|
| Default precision / angle / base | `12` / `rad` / `10` | `ValueFormatter.DefaultPrecision = 12`; spec prompt `calc(rad, p=12)>`; `:base 10` "restores decimal" |
| Octal prefix | `0o` | Task scope names "0x/0b/0o prefixes" |
| Prompt exact format | `calc({rad\|deg\|grad}, p={n})> ` (trailing space) | Task observables lines 10, 13 |
| Precision = sig digits or fixed decimals | Significant digits (no semantic change, only plumbing) | `FormatFloat`: `places = max(0, precision - magnitude - 1)`; `1/3 @ p=4` → `0.3333` |
| `:precision 0` | Reject; require integer ≥ 1 | Behavior 6 names `:precision 0` as invalid; mirrors `--precision` `p < 1` rejection |
| Negative integer base display | Sign + magnitude (`-0xff`), custom conversion | `.NET Convert.ToString(long,16)` emits two's-complement for negatives — wrong for a calculator |
| Zero under base | `0x0` / `0b0` / `0o0` | Consistency; documented design choice |
| Inverse-trig output | Convert radian result back to mode (`asin(1)` in deg → `90`) | Spec: inverse trig returns values in current angle mode |
| Explicit unit override (`sin(1 rad)`) | **OUT of scope** — current trig discards units; no observable requires it | Flagged as a deliberate scope cut / follow-up |

## Implementation Steps

Ordered by smallest blast radius first.

---

### Step 1: Add `AngleMode` enum and `CalcSettings` record

**Rationale:** New files with zero inbound references — establishes the vocabulary types both `Calc.Core` and `Calc.Repl` will depend on before any wiring.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/AngleMode.cs` | create | The angle-mode enum |
| `src/Calc.Core/Evaluation/CalcSettings.cs` | create | The session settings record |
| `tests/Calc.Core.Tests/Evaluation/CalcSettingsTests.cs` | create | Default + label + immutability tests |

#### New Code

```csharp
// AngleMode.cs
namespace Calc.Core.Evaluation;

/// <summary>The angle interpretation mode for trigonometric functions.</summary>
public enum AngleMode { Radians, Degrees, Gradians }
```

```csharp
// CalcSettings.cs
namespace Calc.Core.Evaluation;

/// <summary>Immutable snapshot of session-level evaluation settings.</summary>
public sealed record CalcSettings
{
    /// <summary>Significant digits for decimal display.</summary>
    public int Precision { get; init; } = ValueFormatter.DefaultPrecision; // 12

    /// <summary>Angle interpretation for trig functions.</summary>
    public AngleMode AngleMode { get; init; } = AngleMode.Radians;

    /// <summary>Display radix for integer scalars (2, 8, 10, or 16).</summary>
    public int IntegerBase { get; init; } = 10;

    /// <summary>Placeholder for complex-mode toggle (P5-007).</summary>
    public bool Complex { get; init; } = true;

    /// <summary>Placeholder for strict-mode toggle (P5-007).</summary>
    public bool Strict { get; init; }

    /// <summary>The default settings (rad, precision 12, base 10).</summary>
    public static CalcSettings Default { get; } = new();

    /// <summary>The short angle-mode label used in the prompt.</summary>
    public string AngleLabel => AngleMode switch
    {
        AngleMode.Radians => "rad",
        AngleMode.Degrees => "deg",
        AngleMode.Gradians => "grad",
        _ => "rad",
    };
}
```

#### Tests to Write FIRST (RED phase)

```csharp
[Fact]
public void Default_IsRadiansPrecision12Base10()
{
    var s = CalcSettings.Default;
    Assert.Equal(AngleMode.Radians, s.AngleMode);
    Assert.Equal(12, s.Precision);
    Assert.Equal(10, s.IntegerBase);
}

[Theory]
[InlineData(AngleMode.Radians, "rad")]
[InlineData(AngleMode.Degrees, "deg")]
[InlineData(AngleMode.Gradians, "grad")]
public void AngleLabel_MapsMode_Expected(AngleMode mode, string expected) =>
    Assert.Equal(expected, (CalcSettings.Default with { AngleMode = mode }).AngleLabel);

[Fact]
public void With_Precision_LeavesOtherFieldsUnchanged()
{
    var s = CalcSettings.Default with { Precision = 4 };
    Assert.Equal(4, s.Precision);
    Assert.Equal(AngleMode.Radians, s.AngleMode);
    Assert.Equal(10, s.IntegerBase);
}
```

#### Impact on Existing Tests
- None — new files, no inbound references yet.

---

### Step 2: Integer base display in `ValueFormatter`

**Rationale:** The formatter is a pure leaf function; proving base display in isolation (no plumbing) de-risks every later step.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | Add `integerBase` param; new `FormatInteger` helper |
| `tests/Calc.Core.Tests/Evaluation/ValueFormatterTests.cs` | modify | Base-display + float-fallback theory |

#### Current Code

```csharp
public static string Format(CalcValue value, int precision = DefaultPrecision,
    NotationMode mode = NotationMode.Auto)
{
    var text = FormatMagnitude(value, precision, mode);
    // ...
}

internal static string FormatMagnitude(CalcValue value, int precision,
    NotationMode mode = NotationMode.Auto) => value switch
    {
        IntegerValue i => mode == NotationMode.Auto
            ? i.Value.ToString(CultureInfo.InvariantCulture)
            : FormatNumber((decimal)i.Value, precision, mode, isFloat: false),
        // ...
```

#### New Code

```csharp
public static string Format(CalcValue value, int precision = DefaultPrecision,
    NotationMode mode = NotationMode.Auto, int integerBase = 10)
{
    var text = FormatMagnitude(value, precision, mode, integerBase);
    // ... unit suffix logic unchanged
}

internal static string FormatMagnitude(CalcValue value, int precision,
    NotationMode mode = NotationMode.Auto, int integerBase = 10) => value switch
    {
        // Base display applies to integers only, and only in auto notation.
        IntegerValue i => mode == NotationMode.Auto
            ? FormatInteger(i.Value, integerBase)
            : FormatNumber((decimal)i.Value, precision, mode, isFloat: false),
        // ... other arms unchanged (callers below FormatMagnitude pass integerBase through)
    };

// Sign-then-magnitude radix formatter. Avoids Convert.ToString's two's-complement
// rendering of negatives, and handles long.MinValue without overflow.
private static string FormatInteger(long value, int integerBase)
{
    if (integerBase == 10)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    var (prefix, radix) = integerBase switch
    {
        16 => ("0x", 16UL),
        2 => ("0b", 2UL),
        8 => ("0o", 8UL),
        _ => ("", 10UL), // defensive: settings layer validates 2/8/10/16
    };
    if (radix == 10UL)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    var negative = value < 0;
    var magnitude = negative ? (ulong)(-(value + 1)) + 1UL : (ulong)value;
    if (magnitude == 0UL)
    {
        return prefix + "0";
    }

    const string Digits = "0123456789abcdef";
    var sb = new StringBuilder();
    while (magnitude > 0UL)
    {
        sb.Insert(0, Digits[(int)(magnitude % radix)]);
        magnitude /= radix;
    }
    return (negative ? "-" : "") + prefix + sb;
}
```

> Note: the recursive `FormatMagnitude` calls inside vector/matrix/complex arms must forward `integerBase`. Verify each internal call site after editing (`FormatVector`, `FormatComplex`, etc. take `precision, mode` today — add `integerBase` or accept default 10; base-in-collections is not an observable, so passing the default is acceptable but threading it is cleaner).

#### Tests to Write FIRST (RED phase)

```csharp
[Theory]
[InlineData(255, 16, "0xff")]
[InlineData(255, 2, "0b11111111")]
[InlineData(255, 8, "0o377")]
[InlineData(255, 10, "255")]
[InlineData(0, 16, "0x0")]
[InlineData(-255, 16, "-0xff")]
public void Format_IntegerWithBase_PrintsPrefixed(long v, int b, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(new IntegerValue(v), integerBase: b));

[Fact]
public void Format_FloatUnderBase16_FallsBackToDecimal() =>
    Assert.Equal("2.5", ValueFormatter.Format(new ScalarValue(2.5m, IsFloat: true), integerBase: 16));
```

> Confirm the exact `IntegerValue` / `ScalarValue` constructor shapes against `Calc.Core/Types` during RED (positional vs `init`).

#### Impact on Existing Tests
- All existing `ValueFormatter.Format(...)` and `FormatMagnitude(...)` callers: **no change** — new trailing optional `integerBase = 10` is source-compatible and default 10 preserves all current output (`JsonValueFormatter`, `Session`, `Interpreter`, existing formatter tests).

---

### Step 3: Angle-aware trig + thread `AngleMode` through `Evaluator`

**Rationale:** The deepest change; isolating it after the leaf formatter keeps the diff reviewable, and trig conversion is unit-testable at the `BuiltinFunctions.Apply` boundary.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add `AngleMode` to `Apply` + delegate shape; convert trig in/out |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `_angleMode` field, `WithAngleMode` copy, pass to `Apply` |
| `tests/Calc.Core.Tests/Functions/BuiltinFunctionsTests.cs` | modify | Forward/inverse trig conversion theory |
| `tests/Calc.Core.Tests/Evaluation/EvaluatorTests.cs` | modify | `WithAngleMode` end-to-end |

#### Current Code

```csharp
// BuiltinFunctions.cs:219
public static CalcValue Apply(string name, ImmutableArray<CalcValue> args, SourceSpan calleeSpan) =>
    Table.TryGetValue(name, out var fn)
        ? fn(args, calleeSpan)
        : throw new InvalidOperationException($"'{name}' is not a built-in function");

private static Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue> Unary(
    string name, Func<CalcValue, SourceSpan, CalcValue> fn) =>
    (args, span) => { /* arity check */ ... };

// ["sin"] = Unary("sin", Sin), etc.  (P1-010: "angle-mode flag is a P5 concern")
private static CalcValue Sin(CalcValue arg, SourceSpan span) =>
    FromDouble(Math.Sin((double)ToDecimal(arg, span)));

// Evaluator.cs:~790, inside EvaluateApplication
return BuiltinFunctions.Apply(callee.Name, builder.MoveToImmutable(), app.CalleeSpan);
```

#### New Code

```csharp
// BuiltinFunctions.cs — delegate shape gains AngleMode
public static CalcValue Apply(string name, ImmutableArray<CalcValue> args,
    SourceSpan calleeSpan, AngleMode angle = AngleMode.Radians) =>
    Table.TryGetValue(name, out var fn)
        ? fn(args, calleeSpan, angle)
        : throw new InvalidOperationException($"'{name}' is not a built-in function");

// Adapters thread AngleMode through; non-trig builtins ignore it.
private static Func<ImmutableArray<CalcValue>, SourceSpan, AngleMode, CalcValue> Unary(
    string name, Func<CalcValue, SourceSpan, AngleMode, CalcValue> fn) =>
    (args, span, angle) => { /* arity check */ ... fn(args[0], span, angle); };

// Forward trig converts INPUT; inverse trig converts OUTPUT.
private static double ToRadians(double v, AngleMode m) => m switch
{
    AngleMode.Degrees => v * Math.PI / 180.0,
    AngleMode.Gradians => v * Math.PI / 200.0,
    _ => v,
};
private static double FromRadians(double r, AngleMode m) => m switch
{
    AngleMode.Degrees => r * 180.0 / Math.PI,
    AngleMode.Gradians => r * 200.0 / Math.PI,
    _ => r,
};

private static CalcValue Sin(CalcValue arg, SourceSpan span, AngleMode m) =>
    FromDouble(Math.Sin(ToRadians((double)ToDecimal(arg, span), m)));
private static CalcValue Cos(CalcValue arg, SourceSpan span, AngleMode m) =>
    FromDouble(Math.Cos(ToRadians((double)ToDecimal(arg, span), m)));
private static CalcValue Tan(CalcValue arg, SourceSpan span, AngleMode m) =>
    FromDouble(Math.Tan(ToRadians((double)ToDecimal(arg, span), m)));

private static CalcValue Asin(CalcValue arg, SourceSpan span, AngleMode m)
{
    var x = ToDecimal(arg, span);
    if (x < -1m || x > 1m)
        throw new CalcError(ErrorKind.Domain, span, "asin is defined only for arguments in [-1, 1]");
    return FromDouble(FromRadians(Math.Asin((double)x), m));
}
// acos analogous; atan, atan2 wrap their result in FromRadians(..., m)

// Evaluator.cs
private readonly AngleMode _angleMode; // default Radians via ctor

internal Evaluator WithAngleMode(AngleMode mode) =>
    new(_units, _importResolver, _mergeAction, _cancellation, mode); // preserve other fields

// call site:
return BuiltinFunctions.Apply(callee.Name, builder.MoveToImmutable(), app.CalleeSpan, _angleMode);
```

> Adjust the exact `WithAngleMode` constructor argument list to match the real private ctor; ensure `WithCancellation`/`WithImportResolver` also carry `_angleMode` forward.

#### Tests to Write FIRST (RED phase)

```csharp
[Theory]
[InlineData("sin", 90, AngleMode.Degrees, "1")]
[InlineData("sin", 100, AngleMode.Gradians, "1")]
[InlineData("cos", 0, AngleMode.Degrees, "1")]
public void Apply_ForwardTrig_ConvertsInput(string fn, double arg, AngleMode mode, string expected)
{
    var result = BuiltinFunctions.Apply(fn,
        ImmutableArray.Create<CalcValue>(/* arg as IntegerValue/ScalarValue */), default, mode);
    Assert.Equal(expected, ValueFormatter.Format(result));
}

[Fact]
public void Apply_AsinOne_InDegrees_ReturnsNinety()
{
    var result = BuiltinFunctions.Apply("asin",
        ImmutableArray.Create<CalcValue>(new IntegerValue(1)), default, AngleMode.Degrees);
    Assert.Equal("90", ValueFormatter.Format(result));
}

// EvaluatorTests.cs
[Fact]
public void Evaluate_SinNinety_WithDegreesMode_ReturnsOne() // build env, WithAngleMode(Degrees), eval "sin(90)"
```

#### Impact on Existing Tests
- Existing direct `BuiltinFunctions.Apply(name, args, span)` test calls: **no change** — new trailing optional `angle = Radians` keeps them compiling and radian-mode-equivalent.
- Existing radian trig goldens / CLI trig tests (`sin(pi/6)` etc.): **no change** — `AngleMode.Radians` path is identical to today.

---

### Step 4: `Session` owns `CalcSettings`

**Rationale:** `Session` is the single state object the REPL talks to; wiring settings here connects the formatter (Step 2) and evaluator (Step 3) to mutable session state.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | `Settings` property, 3 mutators, no-arg `Evaluate` overload, settings-aware eval/format |
| `tests/Calc.Core.Tests/Evaluation/SessionTests.cs` | modify | Settings round-trip through `Evaluate` |

#### New Code

```csharp
public CalcSettings Settings { get; private set; } = CalcSettings.Default;

public void SetPrecision(int precision) => Settings = Settings with { Precision = precision };
public void SetAngleMode(AngleMode mode) => Settings = Settings with { AngleMode = mode };
public void SetIntegerBase(int integerBase) => Settings = Settings with { IntegerBase = integerBase };

/// <summary>Evaluate using the session's current settings (the REPL entry point).</summary>
public SessionResult Evaluate(string source) =>
    Evaluate(source, Settings.Precision, NotationMode.Auto, default);
```

In the existing 4-arg `Evaluate`, make the per-call evaluator and the format call settings-aware:

```csharp
var evaluator = _evaluator.WithCancellation(cancellation).WithAngleMode(Settings.AngleMode);
// ...
string.Join('\n', values.Select(v => ValueFormatter.Format(v, precision, notation, Settings.IntegerBase)))
```

> The no-arg overload (not a default parameter, since `Settings.Precision` is not a compile-time constant) lets the REPL pick up `:precision` while CLI callers passing explicit precision are unchanged. `AngleMode` and `IntegerBase` are read from `Settings` inside the 4-arg method, so both REPL and CLI paths respect them (CLI flags are P5-006, so CLI never changes them yet — `Settings` stays `Default`).

#### Tests to Write FIRST (RED phase)

```csharp
[Fact]
public void Settings_Default_IsRadiansP12Base10()
{
    var s = new Session();
    Assert.Equal(CalcSettings.Default, s.Settings);
}

[Fact]
public void Evaluate_AfterSetAngleDegrees_SinNinety_ReturnsOne()
{
    var s = new Session(); s.SetAngleMode(AngleMode.Degrees);
    Assert.Equal("1", s.Evaluate("sin(90)").Output);
}

[Fact]
public void Evaluate_AfterSetBase16_PrintsHex()
{
    var s = new Session(); s.SetIntegerBase(16);
    Assert.Equal("0xff", s.Evaluate("255").Output);
}

[Fact]
public void Evaluate_AfterSetPrecision4_OneThird_PrintsFourSigDigits()
{
    var s = new Session(); s.SetPrecision(4);
    Assert.Equal("0.3333", s.Evaluate("1/3").Output);
}
```

> Confirm `SessionResult`'s result-text property name (`Output`) against the real type during RED.

#### Impact on Existing Tests
- Existing `Session.Evaluate(source, precision, notation, ct)` callers: **no change** — overload addition is non-breaking; the 4-arg method now reads `Settings` (default = rad/base 10) so behavior is unchanged for default sessions.

---

### Step 5: `:precision` / `:angle` / `:base` commands + `:help` update

**Rationale:** The Session mutators now exist, so the REPL command layer can call them; this is the user-facing surface.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` | modify | Three new switch arms + handlers + `HelpText()` lines |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modify | Valid/invalid arg + help-text assertions |

#### Current Code

```csharp
return name switch
{
    ":quit" => CommandOutcome.Quit(),
    ":help" => CommandOutcome.Ok(HelpText()),
    // ...
    ":info" => Info(arg),
    // ...
    _ => CommandOutcome.Fail($"Error[unknown-command] '{trimmed}' is not a REPL command; try :help"),
};
```

#### New Code

```csharp
    ":info" => Info(arg),
    ":precision" => SetPrecision(arg, session),
    ":angle" => SetAngle(arg, session),
    ":base" => SetBase(arg, session),
    // ...

private static CommandOutcome SetAngle(string arg, Session session) => arg.Trim() switch
{
    "rad" => AckAngle(session, AngleMode.Radians, "rad"),
    "deg" => AckAngle(session, AngleMode.Degrees, "deg"),
    "grad" => AckAngle(session, AngleMode.Gradians, "grad"),
    _ => CommandOutcome.Fail("Error[usage] :angle expects one of rad, deg, grad"),
};

private static CommandOutcome AckAngle(Session session, AngleMode mode, string label)
{
    session.SetAngleMode(mode);
    return CommandOutcome.Ok($"angle mode set to {label}");
}

private static CommandOutcome SetBase(string arg, Session session)
{
    if (int.TryParse(arg.Trim(), out var b) && b is 2 or 8 or 10 or 16)
    {
        session.SetIntegerBase(b);
        return CommandOutcome.Ok($"base set to {b}");
    }
    return CommandOutcome.Fail("Error[usage] :base expects one of 2, 8, 10, 16");
}

private static CommandOutcome SetPrecision(string arg, Session session)
{
    if (int.TryParse(arg.Trim(), out var p) && p >= 1)
    {
        session.SetPrecision(p);
        return CommandOutcome.Ok($"precision set to {p}");
    }
    return CommandOutcome.Fail("Error[usage] :precision expects a positive integer");
}
```

Add to `HelpText()` (alongside the existing command list):

```
  :precision <n>   set significant digits (e.g. :precision 4)
  :angle <mode>    set angle mode: rad | deg | grad
  :base <radix>    set integer display base: 2 | 8 | 10 | 16
```

> The `CommandOutcome.Ok(...)` acknowledgement satisfies the observable's "after the `:angle deg` acknowledgement" wording. Invalid args call `Fail(...)` *without* invoking a mutator, so the setting is unchanged (behavior 6).

#### Tests to Write FIRST (RED phase)

```csharp
[Theory]
[InlineData(":angle deg", AngleMode.Degrees)]
[InlineData(":angle grad", AngleMode.Gradians)]
[InlineData(":angle rad", AngleMode.Radians)]
public void Dispatch_AngleValid_UpdatesSetting(string line, AngleMode expected)
{
    var s = new Session();
    var o = ReplCommands.Dispatch(line, s);
    Assert.False(o.Exit);
    Assert.Equal(string.Empty, o.Error);
    Assert.Equal(expected, s.Settings.AngleMode);
}

[Theory]
[InlineData(":angle bogus")]
[InlineData(":base 7")]
[InlineData(":precision 0")]
public void Dispatch_InvalidArg_UsageErrorAndUnchanged(string line)
{
    var s = new Session();
    var before = s.Settings;
    var o = ReplCommands.Dispatch(line, s);
    Assert.NotEqual(string.Empty, o.Error);
    Assert.Equal(before, s.Settings); // setting unchanged
}

[Fact]
public void Dispatch_Base16_ThenFormatsHex()
{
    var s = new Session();
    ReplCommands.Dispatch(":base 16", s);
    Assert.Equal("0xff", s.Evaluate("255").Output);
}

[Fact]
public void Dispatch_Help_ListsSettingsCommands()
{
    var o = ReplCommands.Dispatch(":help", new Session());
    Assert.Contains(":precision", o.Output);
    Assert.Contains(":angle", o.Output);
    Assert.Contains(":base", o.Output);
}
```

> Confirm `CommandOutcome` field names (`Output`/`Error`/`Exit`) against the real record during RED. Reuse the existing usage-error string convention `Error[usage] ...`.

#### Impact on Existing Tests
- `Dispatch_Help_ListsCommands` (existing): **extend** — add `:precision`/`:angle`/`:base` assertions (also in `CliTests` if it duplicates the help list). Not a break, an extension.

---

### Step 6: Dynamic prompt in `ReplEngine`

**Rationale:** Last engine change, because it depends on `Session` exposing `Settings`, and it touches an existing test that references the prompt constant.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplEngine.cs` | modify | Replace `Prompt` const with `PromptFor(CalcSettings)`; print per-line |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modify | Fix prompt reference; add dynamic-prompt tests |

#### Current Code

```csharp
/// <summary>The fixed prompt for this slice (rad angle mode, precision 12).</summary>
public const string Prompt = "calc(rad, p=12)> ";

public const string ContinuationPrompt = "....> ";

// inside ReadUnit():
_output.Write(first ? Prompt : ContinuationPrompt);
```

#### New Code

```csharp
/// <summary>Renders the prompt for the given settings, e.g. "calc(deg, p=4)> ".</summary>
public static string PromptFor(CalcSettings settings) =>
    $"calc({settings.AngleLabel}, p={settings.Precision})> ";

public const string ContinuationPrompt = "....> ";

// ReadUnit() must receive the live Session so the prompt reflects mid-session changes:
_output.Write(first ? PromptFor(session.Settings) : ContinuationPrompt);
```

> Plumb the `Session` (created in `Run()`) into `ReadUnit()`. `PromptFor(CalcSettings.Default)` == `"calc(rad, p=12)> "` byte-identically, preserving CLI regression assertions.

#### Tests to Write FIRST (RED phase)

```csharp
[Fact]
public void Run_AfterAngleDeg_PromptShowsDegAndSin90IsOne()
{
    var output = RunRepl(":angle deg\nsin(90)\n");
    Assert.Contains("calc(deg, p=12)>", output);
    Assert.Contains("1", output);
}

[Fact]
public void Run_AfterPrecision4_PromptShowsP4AndOneThird()
{
    var output = RunRepl(":precision 4\n1/3\n");
    Assert.Contains("calc(rad, p=4)>", output);
    Assert.Contains("0.3333", output);
}

[Fact]
public void Run_AfterBase16_Prints255AsHex()
{
    var output = RunRepl(":base 16\n255\n");
    Assert.Contains("0xff", output);
}
```

#### Impact on Existing Tests
- `Run_EachLineIsPromptPrefixed` (`ReplEngineTests.cs:43`) references `ReplEngine.Prompt`: **must change** to `ReplEngine.PromptFor(CalcSettings.Default)` or the literal `"calc(rad, p=12)>"`. Mechanical, behavior-preserving.
- `CliTests` literal `"calc(rad, p=12)>"` assertions (default-state piped REPL): **no change** — default prompt is byte-identical.

---

### Step 7: Golden + integration tests

**Rationale:** Lock the observable end-to-end last, once all units pass.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/CalcRunner.cs` | modify | `EvaluateWithSettings` seam |
| `tests/Calc.Golden.Tests/AngleBaseGoldenTests.cs` | create | Angle-mode trig + base-display goldens |
| `tests/Calc.Cli.Tests/CliTests.cs` | modify | Piped-REPL integration tests toggling `:angle`/`:base`/`:precision` |

> The auto-generated golden corpus (`scripts/gen-golden.py`) only extracts `#=>` examples from spec ```calc fences under default settings (rad, p=12), so the deg-mode `sin(90)=1` golden cannot be auto-extracted — it goes in a hand-written class modeled on `NotationGoldenTests`.

#### New Code

```csharp
// CalcRunner.cs
public static string EvaluateWithSettings(string input, CalcSettings settings)
{
    var s = new Session();
    s.SetAngleMode(settings.AngleMode);
    s.SetIntegerBase(settings.IntegerBase);
    s.SetPrecision(settings.Precision);
    return s.Evaluate(input).Output;
}

// AngleBaseGoldenTests.cs
[Fact]
public void Trig_SinNinety_InDegrees_IsOne() =>
    Assert.Equal("1", CalcRunner.EvaluateWithSettings(
        "sin(90)", CalcSettings.Default with { AngleMode = AngleMode.Degrees }));

[Theory]
[InlineData("255", 16, "0xff")]
[InlineData("255", 2, "0b11111111")]
public void Integer_BaseDisplay(string input, int b, string expected) =>
    Assert.Equal(expected, CalcRunner.EvaluateWithSettings(
        input, CalcSettings.Default with { IntegerBase = b }));
```

```csharp
// CliTests.cs — real-binary integration via RunCliWithStdin(input, "--repl")
[Fact]
public void Cli_Repl_AngleDegThenSin90_PrintsOneAndPromptShowsDeg()
{
    var r = RunCliWithStdin(":angle deg\nsin(90)\n:quit\n", "--repl");
    Assert.Equal(0, r.ExitCode);
    Assert.Contains("calc(deg, p=12)>", r.Stdout);
    Assert.Contains("1", r.Stdout);
}

[Fact]
public void Cli_Repl_ToggleBase_PrintsHexThenDecimal()
{
    var r = RunCliWithStdin(":base 16\n255\n:base 10\n255\n:quit\n", "--repl");
    Assert.Contains("0xff", r.Stdout);
}

[Fact]
public void Cli_Repl_Precision4_PromptAndResult()
{
    var r = RunCliWithStdin(":precision 4\n1/3\n:quit\n", "--repl");
    Assert.Contains("calc(rad, p=4)>", r.Stdout);
    Assert.Contains("0.3333", r.Stdout);
}
```

> Confirm `RunCliWithStdin` signature and `--repl` flag (CliTests already forces the REPL on piped stdin) during RED. Match the project's `RunResult` field names (`Stdout`/`ExitCode`).

#### Impact on Existing Tests
- None — new test class + new test methods + a new `CalcRunner` method.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | `Run_EachLineIsPromptPrefixed` (~line 43) | breaks (uses `ReplEngine.Prompt` const) | Replace with `PromptFor(CalcSettings.Default)` / literal |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `Dispatch_Help_ListsCommands` | extend | Add `:precision`/`:angle`/`:base` assertions |
| `tests/Calc.Cli.Tests/CliTests.cs` | help-list assertion (if present) | extend | Add new command lines |
| `tests/Calc.Cli.Tests/CliTests.cs` | piped-REPL default-prompt assertions (~578, ~708) | none | Default prompt byte-identical |
| `ValueFormatter.Format` callers (all) | — | none | New trailing optional `integerBase = 10` |
| `BuiltinFunctions.Apply` callers (tests + Evaluator) | — | none / 1 call site | New trailing optional `angle = Radians`; Evaluator call site updated |
| `Session.Evaluate` callers (CLI, golden) | — | none | Overload addition; 4-arg method reads `Settings` (default unchanged) |
| Radian trig goldens / CLI trig | — | none | `AngleMode.Radians` path unchanged |

## Risks and Edge Cases

- **Risk:** `sin(90 deg)` not exactly `1`. → **Mitigation:** convert with `Math.PI/180.0` (verified `Math.Sin(90°) == 1.0`); rely on existing `FromRoot` integer re-tightening. Golden + integration tests lock it.
- **Risk:** `Convert.ToString(long, base)` renders negatives as two's-complement and rejects bases ≠ {2,8,10,16}. → **Mitigation:** custom sign-then-magnitude `FormatInteger`; `long.MinValue` handled via `(ulong)(-(value+1))+1`.
- **Edge case:** non-integer under `:base 16` (`2.5`). → **Handling:** `ScalarValue{IsFloat:true}` never reaches the `IntegerValue` arm → decimal fallback for free; test asserts `2.5`.
- **Edge case:** base display of zero. → **Handling:** `0x0` / `0b0` / `0o0` (documented choice); tested.
- **Edge case:** invalid args (`:angle bogus`, `:base 7`, `:precision 0`, non-numeric). → **Handling:** handler returns `Fail(...)` without calling a mutator; test asserts `Settings` unchanged + error names valid values.
- **Edge case:** NaN through trig. → **Handling:** `ToDecimal` already type-errors on `NaNValue`; conversion is applied to the post-`ToDecimal` double, so behavior is unchanged (no regression). Out of scope to alter.
- **Risk:** prompt format drift (trailing space, comma-space). → **Mitigation:** centralize in `PromptFor`; assert the exact literal in tests; default renders byte-identical to the old const.
- **Risk:** mid-session settings change not reflected in the next prompt. → **Mitigation:** `ReadUnit` reads `session.Settings` at the moment it writes the prompt (settings mutated under the existing dispatch lock; prompt read on the main loop thread between locked sections — no new race).
- **Scope cut:** explicit angle-unit override (`sin(1 rad)`) is ignored — current trig discards units; no observable requires it. **Flagged** as an additive follow-up. JSON angle reporting (`Interpreter.TryRunJson` hardcodes `"rad"`) is left as-is (P5-006/JSON concern).
- **Edge case:** precision interaction with base — base display ignores precision (integers are exact). When base ≠ 10, the result renders via `FormatInteger` regardless of precision. Correct and tested.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
./scripts/gen-golden.py --check
```

Observable verification (exact commands from the task YAML):

```bash
printf ':angle deg\nsin(90)\n' | dotnet run --project src/Calc.Cli -- --repl
# prints the :angle deg acknowledgement, then 1; prompt reads "calc(deg, p=12)> "

printf ':base 16\n255\n' | dotnet run --project src/Calc.Cli -- --repl
# prints 0xff

printf ':precision 4\n1/3\n' | dotnet run --project src/Calc.Cli -- --repl
# prints 0.3333; prompt reads "calc(rad, p=4)> "
```
