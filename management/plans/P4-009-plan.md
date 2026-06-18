# Implementation Plan: P4-009

## Overview
Add `scientific` and `engineering` number-notation modes to `calc`, plumbed end-to-end via a new `--notation auto|scientific|engineering` CLI flag, with all modes respecting `--precision` for the mantissa and JSON output inheriting the same formatting (spec §10).

## Task Details
- **ID:** P4-009
- **Title:** Notation modes: scientific and engineering output formatting
- **Phase:** P4: I/O, Batch, and Data Import
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P4-008 | JSON output completeness | done |

## Key Design Decisions (resolved during planning)

These decisions resolve the open questions surfaced during exploration; rationale is recorded inline so `/execute` can proceed without re-litigating them.

1. **`NotationMode` enum lives in `Calc.Core` (`Calc.Core.Evaluation`).** Formatting is Core's job and Core has zero I/O dependencies. The CLI maps its string flag onto this enum; the enum itself carries no I/O.

2. **Plumb notation as a *trailing optional parameter* (`NotationMode mode = NotationMode.Auto`) on every method where `precision` already flows, and as an *appended record field with a default* on `JsonRunResult` and `CliRequest`.** Because `Auto` is the default and auto's output is held byte-identical (see Decision 4), all ~115 existing single-argument call sites compile and pass unchanged. There is no existing `FormatOptions` record to extend (precision is a bare `int`), so a new options record is *not* introduced — keeping blast radius minimal and consistent with the current parameter-threading style.

3. **Mantissa significant digits == `precision` for the explicit scientific/engineering modes.** This satisfies spec §10 ("All modes respect the `--precision` setting for significant digits"). The spec §10 table values were rendered at precision 6 (the config-file example precision); the two observables (`12.3456e3`, `1.23e-3`) are precision-independent because those literals carry ≤6 significant figures.

4. **Auto mode keeps its current 6-significant-figure scientific output (no regression).** Auto reaches scientific only at `magnitude > precision` (≥13 digits at default precision 12) and today renders 6 sig figs (`9.22337e18`, `1e26`). Retargeting auto's scientific to `precision` sig figs would break locked goldens/tests (e.g. `ValueFormatterTests.cs` `9.22337e18`, `CliTests.cs` `1e26`). The retained `private const int ScientificSignificantDigits = 6` is used **only** on the auto path; the new explicit modes pass the real `precision`. Behavior 3 is therefore a regression guard, not new behavior.

5. **Notation applies element-wise to vectors, matrices, and complex components.** This mirrors how `precision` already threads element-wise and is free once `mode` is passed down. Existing tests (default `Auto`) are unaffected.

6. **Threading precision into the text path (`Session.Evaluate` / `Interpreter.Run`) also fixes a latent bug:** text mode currently ignores `--precision` entirely (verified: `RunSessionText` calls `session.Evaluate(source)` with no precision; `Session.Evaluate(string source)` takes none). The JSON path already threads precision. This fix is required to make the observable work in text mode and will be called out explicitly in the commit/PR body.

7. **`--notation` validation mirrors `--format`:** an explicit `if/else` returning `unknown --notation value '<x>'; valid values: auto, scientific, engineering` on the bad arm, and `missing argument for --notation; try --help` when the value is absent. Exit code 2 (usage error), consistent with existing flag errors.

## Implementation Steps

### Step 1: Add the `NotationMode` enum (Calc.Core)
**Rationale:** A brand-new public enum that nothing references yet — zero blast radius; everything else builds on it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/NotationMode.cs` | create | Public enum `{ Auto, Scientific, Engineering }` with XML docs |

#### New Code
```csharp
namespace Calc.Core.Evaluation;

/// <summary>Number-formatting notation mode (spec §10). Default is <see cref="Auto"/>.</summary>
public enum NotationMode
{
    /// <summary>Fixed for readable values; scientific when magnitude &gt; precision (spec §10 auto).</summary>
    Auto,

    /// <summary>Always one digit before the decimal point (e.g. <c>1.23456e4</c>).</summary>
    Scientific,

    /// <summary>Exponents in multiples of 3, matching SI prefixes (e.g. <c>12.3456e3</c>).</summary>
    Engineering,
}
```

#### Tests to Write FIRST (RED phase)
None of its own — the enum is exercised by Step 2/3 tests. (It cannot have a failing test in isolation; the first failing test that *requires* it is in Step 2.)

#### Impact on Existing Tests
- None.

---

### Step 2: Refactor `FormatScientific`, add `FormatEngineering`, share an exponential renderer (Calc.Core, internal)
**Rationale:** The new rendering logic is pure and unit-testable in isolation before any wiring; it reuses one shared scientific path per the scope ("reuse/refactor the existing private FormatScientific rather than writing a second one").

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | Replace `FormatScientific(decimal, int magnitude)` with `FormatScientific(decimal, int precision)`; add `FormatEngineering`; extract shared `FormatExponential(value, precision, exponentStep)`; replace `Pow10` with negative-safe `Pow10Signed` |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | Add `[Theory]` cases for scientific + engineering rendering |

#### Current Code (`ValueFormatter.cs` lines 231-264)
```csharp
private static string FormatScientific(decimal value, int magnitude)
{
    var mantissa = value / Pow10(magnitude);
    var rounded = Math.Round(mantissa, ScientificSignificantDigits - 1, MidpointRounding.ToEven);
    var text = rounded.ToString(
        "F" + (ScientificSignificantDigits - 1).ToString(CultureInfo.InvariantCulture),
        CultureInfo.InvariantCulture);
    if (text.Contains('.'))
    {
        text = text.TrimEnd('0').TrimEnd('.');
    }
    return $"{text}e{magnitude.ToString(CultureInfo.InvariantCulture)}";
}

private static decimal Pow10(int n)
{
    var result = 1m;
    for (var i = 0; i < n; i++)
    {
        result *= 10m;
    }
    return result;
}
```

#### New Code
```csharp
// Render `value` in scientific form: one digit before the point, `precision` significant
// figures, trailing zeros trimmed. Used by the explicit --notation scientific path.
private static string FormatScientific(decimal value, int precision)
    => FormatExponential(value, precision, exponentStep: 1);

// Render `value` in engineering form: exponent a multiple of 3, 1-3 digits before the
// point, `precision` significant figures (spec §10 engineering, SI-prefix aligned).
private static string FormatEngineering(decimal value, int precision)
    => FormatExponential(value, precision, exponentStep: 3);

// Shared exponential renderer. exponentStep=1 => scientific, 3 => engineering.
// `precision` is the number of significant figures in the mantissa (spec §10).
private static string FormatExponential(decimal value, int precision, int exponentStep)
{
    if (value == 0m)
    {
        return "0";
    }

    var negative = value < 0m;
    var abs = Math.Abs(value);
    var magnitude = (int)Math.Floor(Math.Log10((double)abs));

    // Snap the exponent DOWN to the nearest multiple of exponentStep. Math.Floor handles
    // negative magnitudes correctly: -5 -> -6 for step 3 (C# integer -5/3*3 would give -3).
    var exponent = (int)Math.Floor(magnitude / (double)exponentStep) * exponentStep;

    var mantissa = abs / Pow10Signed(exponent);          // in [1, 10^exponentStep)
    var leadDigits = (int)Math.Floor(Math.Log10((double)mantissa)) + 1; // 1..exponentStep
    var places = Math.Max(0, precision - leadDigits);
    var rounded = Math.Round(mantissa, places, MidpointRounding.ToEven);

    // Rounding may carry into a new order of magnitude (9.999 -> 10, or 999.9 -> 1000):
    // bump the exponent one full step and re-divide so the mantissa is back in range.
    if (rounded >= Pow10Signed(exponentStep))
    {
        exponent += exponentStep;
        mantissa = abs / Pow10Signed(exponent);
        leadDigits = (int)Math.Floor(Math.Log10((double)mantissa)) + 1;
        places = Math.Max(0, precision - leadDigits);
        rounded = Math.Round(mantissa, places, MidpointRounding.ToEven);
    }

    var text = rounded.ToString(
        "F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    if (text.Contains('.'))
    {
        text = text.TrimEnd('0').TrimEnd('.');
    }

    if (negative)
    {
        text = "-" + text;
    }

    return $"{text}e{exponent.ToString(CultureInfo.InvariantCulture)}";
}

// 10^n for any integer n (positive or negative), exact within decimal's range.
private static decimal Pow10Signed(int n)
{
    var p = 1m;
    for (var i = 0; i < Math.Abs(n); i++)
    {
        p *= 10m;
    }
    return n < 0 ? 1m / p : p;
}
```

**Auto preservation:** the auto path (`FormatFloat` line 171, `FormatIntegerOriginScalar` line 212) currently calls `FormatScientific(value, magnitude)`. After the refactor, `FormatScientific` takes `precision`, not `magnitude`. Change those two auto call sites to `FormatScientific(value, ScientificSignificantDigits)` (keep the `= 6` constant, used only here). This makes auto output byte-identical to today. The new `FormatExponential` re-derives the exponent internally, so the `magnitude` the auto path already computed is no longer passed — that is fine.

#### Tests to Write FIRST (RED phase) — `ValueFormatterTests.cs`
```csharp
[Theory]
// spec §10 scientific column, rendered at precision 6 (config-file example precision)
[InlineData("0.00123", 6, "1.23e-3")]
[InlineData("12345.6", 6, "1.23456e4")]
[InlineData("1234567890", 6, "1.23457e9")]
// observable + precision independence (value carries <=6 sig figs)
[InlineData("0.00123", 12, "1.23e-3")]
[InlineData("12345.6", 12, "1.23456e4")]
// precision honoured for the mantissa (behavior 4)
[InlineData("1234567890", 12, "1.23456789e9")]
[InlineData("1234567890", 3, "1.23e9")]
// edge cases
[InlineData("0", 6, "0")]                  // zero
[InlineData("-12345.6", 6, "-1.23456e4")]  // sign
[InlineData("999.9", 3, "1e3")]            // mantissa 9.999 rounds to 10 -> renormalize
[InlineData("1", 6, "1e0")]                // exact power, magnitude 0
public void FormatMagnitude_Scientific_ReturnsExpected(string input, int precision, string expected)
{
    var v = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);
    Assert.Equal(expected, ValueFormatter.Format(v, precision, NotationMode.Scientific));
}

[Theory]
// spec §10 engineering column at precision 6
[InlineData("0.00123", 6, "1.23e-3")]       // exponent -3 (multiple of 3)
[InlineData("12345.6", 6, "12.3456e3")]     // exponent 3, two leading digits
[InlineData("1234567890", 6, "1.23457e9")]  // exponent 9 (already multiple of 3)
// negative-magnitude exponent snapped to a multiple of 3 (floor-div trap)
[InlineData("0.0000994", 6, "99.4e-6")]     // magnitude -5 -> exponent -6
[InlineData("0.999", 6, "999e-3")]          // magnitude -1 -> exponent -3
// edge cases
[InlineData("0", 6, "0")]
[InlineData("-12345.6", 6, "-12.3456e3")]
[InlineData("999.9", 3, "1e3")]             // 999.9 rounds to 1000 -> renormalize to 1e3
public void FormatMagnitude_Engineering_ReturnsExpected(string input, int precision, string expected)
{
    var v = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);
    Assert.Equal(expected, ValueFormatter.Format(v, precision, NotationMode.Engineering));
}

[Theory] // behavior 2 corollary: a bare integer renders in notation modes too
[InlineData("1234567890", "1.23457e9")]
public void FormatMagnitude_IntegerValue_Scientific_ReturnsExpected(string input, string expected)
    => Assert.Equal(expected, ValueFormatter.Format(
        new IntegerValue(long.Parse(input, CultureInfo.InvariantCulture)), 6, NotationMode.Scientific));

[Fact] // behavior 5: unit suffix appended after the formatted magnitude
public void Format_Scientific_WithUnit_AppendsSuffix()
{
    // Construct a unit-bearing scalar the same way existing unit tests do (mirror an
    // existing km/h or similar fixture from ValueFormatterTests / EvaluatorTests).
    var v = EvaluateLast("1234567890 km/h"); // or direct ScalarValue with Unit set
    Assert.Equal("1.23457e9 km/h", ValueFormatter.Format(v, 6, NotationMode.Scientific));
}

[Fact] // NaN ignores notation
public void Format_NaN_IgnoresNotation()
    => Assert.Equal("NaN", ValueFormatter.Format(new NaNValue(), 6, NotationMode.Engineering));
```
> Note for executor: confirm the exact unit-construction idiom against existing tests in `ValueFormatterTests.cs`/`EvaluatorTests.cs` (there is an `EvaluateLast`-style helper). Use whichever the file already uses.

#### Impact on Existing Tests
- **`ValueFormatterTests.cs`** auto-mode scientific cases (`9.22337e18`, `1e13`, `1.23457e16`) — must stay green; they exercise auto, which keeps 6 sig figs. Re-run after refactor to confirm. No edits expected.
- No other existing tests touch the private methods.

---

### Step 3: Thread `NotationMode` through `Format` / `FormatMagnitude` and dispatch (Calc.Core)
**Rationale:** Minimal public-surface change; the optional `Auto` default keeps every existing single-arg caller green while wiring the new modes to the renderers.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | Add `mode` param to `Format`, `FormatMagnitude`, `FormatVector`, `FormatMatrix`, `FormatComplex`; add a `FormatNumber(value, precision, mode, isFloat)` dispatcher |

#### Current Code
```csharp
public static string Format(CalcValue value, int precision = DefaultPrecision) { ... }

internal static string FormatMagnitude(CalcValue value, int precision) => value switch
{
    IntegerValue i => i.Value.ToString(CultureInfo.InvariantCulture),
    ScalarValue { IsFloat: true } s => FormatFloat(s.Value, precision),
    ScalarValue { IsFloat: false } s => FormatIntegerOriginScalar(s.Value, precision),
    ...
    Types.ComplexValue c => FormatComplex(c, precision),
    VectorValue v => FormatVector(v, precision),
    MatrixValue m => FormatMatrix(m, precision),
    ...
};
```

#### New Code
```csharp
public static string Format(CalcValue value, int precision = DefaultPrecision,
    NotationMode mode = NotationMode.Auto)
{
    var text = FormatMagnitude(value, precision, mode);
    // ... unit-suffix logic unchanged ...
}

internal static string FormatMagnitude(CalcValue value, int precision,
    NotationMode mode = NotationMode.Auto) => value switch
{
    // Integers stay bare in auto (42, not 4.2e1); route through notation only when explicit.
    IntegerValue i => mode == NotationMode.Auto
        ? i.Value.ToString(CultureInfo.InvariantCulture)
        : FormatNumber(i.Value, precision, mode, isFloat: false),
    ScalarValue { IsFloat: true } s => FormatNumber(s.Value, precision, mode, isFloat: true),
    ScalarValue { IsFloat: false } s => FormatNumber(s.Value, precision, mode, isFloat: false),
    BooleanValue b => b.Value ? "true" : "false",
    NaNValue => "NaN",
    StringValue s => s.Value,
    Types.ComplexValue c => FormatComplex(c, precision, mode),
    VectorValue v => FormatVector(v, precision, mode),
    MatrixValue m => FormatMatrix(m, precision, mode),
    Types.FunctionValue => throw new InvalidOperationException(/* unchanged */),
    _ => throw new InvalidOperationException($"unhandled value {value.GetType().Name}"),
};

// Dispatch a scalar magnitude to the right renderer for the notation mode.
private static string FormatNumber(decimal value, int precision, NotationMode mode, bool isFloat)
    => mode switch
    {
        NotationMode.Scientific => FormatScientific(value, precision),
        NotationMode.Engineering => FormatEngineering(value, precision),
        _ => isFloat ? FormatFloat(value, precision) : FormatIntegerOriginScalar(value, precision),
    };
```
`FormatVector`/`FormatMatrix`/`FormatComplex` each gain a trailing `NotationMode mode = NotationMode.Auto` and forward it to their per-element `Format`/`FormatMagnitude`/`FormatRealComponent` calls. `FormatRealComponent` gains the same param.

#### Tests to Write FIRST (RED phase)
Covered transitively by Step 2's tests (they call `ValueFormatter.Format(v, precision, mode)`), which only compile once `Format`/`FormatMagnitude` accept `mode`. Add one element-wise guard:
```csharp
[Fact]
public void Format_Vector_Scientific_AppliesElementWise()
    => Assert.Equal("[1.23457e9, 1e0]", ValueFormatter.Format(
        EvaluateLast("[1234567890, 1]"), 6, NotationMode.Scientific));
```
> Executor: verify vector element float-vs-integer rendering against the actual `VectorValue` element types; adjust the expected string if elements are integer-origin (then `1` stays `1`). Keep this test only if it matches real element typing — otherwise drop it; it is not required by the DoD.

#### Impact on Existing Tests
- All ~115 single-arg `Format`/`FormatMagnitude` call sites (EvaluatorTests, ValueFormatterTests, JsonValueFormatterTests, Interpreter, Session, ImportedBinding) keep compiling and passing (default `Auto`, output unchanged).

---

### Step 4: Thread mode through the JSON path (Calc.Core)
**Rationale:** Behavior 6 — JSON inherits the new modes by reusing `ValueFormatter`. All additions are append-only with defaults.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/JsonValueFormatter.cs` | modify | Add `mode` to `FormatValue` and `MachineValue`; forward to recursive calls and `FormatMagnitude` |
| `src/Calc.Core/Interpreter.cs` | modify | Append `NotationMode Notation = NotationMode.Auto` to `JsonRunResult`; add `notation` param to `TryRunJson` |
| `src/Calc.Core/Evaluation/JsonOutputFormatter.cs` | modify | Pass `result.Notation` into `FormatValue`/`MachineValue` |
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add `notation` param to `EvaluateJson` / `EvaluateJsonContinue`; store into `JsonRunResult` |
| `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | modify | Add `[Theory]` for notation through JSON formatting |

#### New Code (signatures)
```csharp
// JsonValueFormatter
public static string FormatValue(CalcValue value, int precision = ValueFormatter.DefaultPrecision,
    NotationMode mode = NotationMode.Auto);
public static string MachineValue(CalcValue value, int precision, NotationMode mode = NotationMode.Auto);
// (and the repr overload, if present, gains the same trailing param)

// Interpreter.JsonRunResult (append field, default-preserving)
public readonly record struct JsonRunResult(
    ImmutableArray<JsonResultItem> Results, CalcError? Error, int Precision, string Angle,
    ImmutableArray<CalcWarning> Warnings = default, ImmutableArray<CalcError> Errors = default,
    NotationMode Notation = NotationMode.Auto);
```

#### Tests to Write FIRST (RED phase) — `JsonValueFormatterTests.cs`
```csharp
[Theory]
[InlineData("1234567890", "1.23457e9")]
[InlineData("12345.6", "12.3456e3")]
public void FormatValue_Engineering_UsesNotation(string expr, string expected)
    => Assert.Equal(expected, JsonValueFormatter.FormatValue(EvaluateLast(expr), 6, NotationMode.Engineering));
```

#### Impact on Existing Tests
- `JsonValueFormatterTests.cs` (~15 single/two-arg calls) and `JsonOutputFormatter` call sites unaffected (default `Auto`).
- `JsonRunResult` constructor call sites (Interpreter.cs ~64/95/99; Session.cs ~334/412/449/453) keep compiling — the new field has a default.

---

### Step 5: Thread precision + notation through the text path (Calc.Core)
**Rationale:** The observable runs in text mode, which today drops precision entirely. This is the load-bearing wiring fix and a latent-bug fix (Decision 6).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add `precision`/`notation` params to `Evaluate` (line 119) and `EvaluateContinue` (line 282); pass into `ValueFormatter.Format` (line 143 and the continue path) |
| `src/Calc.Core/Interpreter.cs` | modify | Add `precision`/`notation` params to `Run` (line 26) and `TryRun` (line 167); pass into `ValueFormatter.Format` (lines 41, 181) |
| `tests/Calc.Core.Tests/` | modify | Add a `Session.Evaluate` notation+precision test |

#### Current Code (`Session.cs` line 119, 143)
```csharp
public SessionResult Evaluate(string source)
{
    ...
    string.Join('\n', values.Select(v => ValueFormatter.Format(v))),
    ...
}
```

#### New Code
```csharp
public SessionResult Evaluate(string source,
    int precision = ValueFormatter.DefaultPrecision,
    NotationMode notation = NotationMode.Auto)
{
    ...
    string.Join('\n', values.Select(v => ValueFormatter.Format(v, precision, notation))),
    ...
}
```
`EvaluateContinue`, `Interpreter.Run`, `Interpreter.TryRun` gain the same trailing optional params and forward them to their `ValueFormatter.Format(v, precision, notation)` calls.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Evaluate_TextNotation_Engineering()
    => Assert.Equal("12.3456e3",
        new Session().Evaluate("12345.6", precision: 12, notation: NotationMode.Engineering).Output);

[Fact]
public void Evaluate_TextPrecision_NowHonored() // regression: text mode used to ignore --precision
    => Assert.Equal("1.414", new Session().Evaluate("sqrt 2", precision: 4).Output);
```
> Executor: confirm `SessionResult`'s output property name (`Output` vs other) and the exact `sqrt 2 @ precision 4` expected string against the existing auto formatter before locking the second assertion. The first test (engineering) is the load-bearing one.

#### Impact on Existing Tests
- All existing `Session.Evaluate(source)` / `Interpreter.Run(source)` single-arg calls (including the golden corpus runner `Interpreter.Run(input)`) keep working at default precision/auto — output unchanged.
- The golden corpus runs at default precision via `Interpreter.Run(input)` with no `--precision`, so it is unaffected by the text-precision fix.

---

### Step 6: Add the `--notation` CLI flag (Calc.Cli)
**Rationale:** Exposes the feature end-to-end (completeness contract: input → output, help updated, error path shipped).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add `--notation` to `ParseArgs`; append `Notation` to `CliRequest`; thread `req.Notation`/`req.Precision` through `RunSessionText[Continue]` and the JSON dispatch; document in `HelpText()` |

#### Current Code (`Program.cs`)
- `ParseArgs` locals (line 76-78): `precision`, `showExpr`, `cont`.
- `CliRequest` (line 580): `(Expr, Files, Format, Precision, ShowExpr, Continue)`.
- `RunSessionText(Session session, string source)` (line 287) → `session.Evaluate(source)` (line 289), no precision.
- Help Options block (lines 426-436).

#### New Code
`ParseArgs`: add `var notation = NotationMode.Auto;` and a case (mirroring `--format`):
```csharp
case "--notation":
    if (args.Length <= i + 1)
    {
        return (default, "missing argument for --notation; try --help");
    }

    var notArg = args[++i];
    if (notArg == "auto") { notation = NotationMode.Auto; }
    else if (notArg == "scientific") { notation = NotationMode.Scientific; }
    else if (notArg == "engineering") { notation = NotationMode.Engineering; }
    else
    {
        return (default,
            $"unknown --notation value '{notArg}'; valid values: auto, scientific, engineering");
    }

    break;
```
Construct `CliRequest` with `notation`. Append `NotationMode Notation` to the `CliRequest` record.

Thread it into dispatch:
```csharp
// RunBatch dispatch (lines 213-214, 280-281): pass precision + notation into the text helpers
? RunSessionTextContinue(session, text, req.Precision, req.Notation)
: RunSessionText(session, text, req.Precision, req.Notation);
// JSON dispatch (lines 273-274): add req.Notation
? RunSessionJsonContinue(session, jsonProgram, req.Precision, req.ShowExpr, req.Notation)
: RunSessionJson(session, jsonProgram, req.Precision, req.ShowExpr, req.Notation);

static int RunSessionText(Session session, string source, int precision, NotationMode notation)
{
    var r = session.Evaluate(source, precision, notation);
    ...
}
// RunSessionTextContinue similarly; RunSessionJson[Continue] gain a notation param forwarded
// into session.EvaluateJson[Continue](source, precision, showExpr, notation).
```

Help text (after the `--precision` line, ~432):
```
  --notation MODE         Number notation: 'auto' (default), 'scientific', or
                          'engineering' (exponents in multiples of 3) (spec §10)
```

#### Tests to Write FIRST (RED phase)
The integration tests in Step 7 are the RED for CLI wiring.

#### Impact on Existing Tests
- `CliRequest` construction sites within `Program.cs` updated to pass `notation`. No external test constructs `CliRequest`. Existing CLI integration tests (no `--notation`) default to `Auto` — output unchanged.

---

### Step 7: Golden + integration tests
**Rationale:** DoD requires a golden test for the spec §10 table and a real-binary integration test for `--notation` on the table values.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/NotationGoldenTests.cs` | create | Hand-written golden for the §10 scientific + engineering columns (precision 6), mirroring `JsonOutputGoldenTests.cs` |
| `tests/Calc.Golden.Tests/` (`CalcRunner`) | modify | Add a `EvaluateText(input, precision, mode)` seam if none exists |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add `--notation` integration tests + help + bad-value |

#### New Code — `NotationGoldenTests.cs`
```csharp
// The spec §10 notation table is a Markdown table (not a ```calc fence) and the values
// are precision-6 outputs, so they cannot be auto-extracted by gen-golden.py. This
// hand-written golden locks the table values directly (cf. JsonOutputGoldenTests.cs).
public class NotationGoldenTests
{
    [Theory] // spec §10, scientific column, precision 6
    [InlineData("0.00123", "1.23e-3")]
    [InlineData("12345.6", "1.23456e4")]
    [InlineData("1234567890", "1.23457e9")]
    public void Scientific_MatchesSpecTable(string input, string expected)
        => Assert.Equal(expected, CalcRunner.EvaluateText(input, 6, NotationMode.Scientific));

    [Theory] // spec §10, engineering column, precision 6
    [InlineData("0.00123", "1.23e-3")]
    [InlineData("12345.6", "12.3456e3")]
    [InlineData("1234567890", "1.23457e9")]
    public void Engineering_MatchesSpecTable(string input, string expected)
        => Assert.Equal(expected, CalcRunner.EvaluateText(input, 6, NotationMode.Engineering));
}
```
`CalcRunner.EvaluateText`:
```csharp
public static string EvaluateText(string input, int precision, NotationMode mode)
    => new Session().Evaluate(input, precision, mode).Output;
```
> Executor: check whether `CalcRunner` already has a suitable seam; if it only exposes `Evaluate(input) => Interpreter.Run(input)`, add the overload above. Confirm `SessionResult.Output` name.

#### New Code — `CliTests.cs`
```csharp
[Theory]
[InlineData("0.00123", "scientific", "1.23e-3")]
[InlineData("12345.6", "scientific", "1.23456e4")]
[InlineData("0.00123", "engineering", "1.23e-3")]
[InlineData("12345.6", "engineering", "12.3456e3")]   // the observable
public void Cli_Notation_PrintsFormatted(string expr, string mode, string expected)
{
    var r = RunCli("-e", expr, "--notation", mode);
    Assert.Equal(0, r.ExitCode);
    Assert.Equal(expected, r.Stdout.Trim());
    Assert.Equal(string.Empty, r.Stderr.Trim());
}

[Theory] // full §10 table incl. the precision-6-only 1234567890 row
[InlineData("1234567890", "scientific", "1.23457e9")]
[InlineData("1234567890", "engineering", "1.23457e9")]
public void Cli_Notation_AtPrecision6_MatchesSpecTable(string expr, string mode, string expected)
{
    var r = RunCli("-e", expr, "--notation", mode, "--precision", "6");
    Assert.Equal(0, r.ExitCode);
    Assert.Equal(expected, r.Stdout.Trim());
}

[Fact]
public void Cli_Notation_BadValue_Exit2()
{
    var r = RunCli("-e", "1", "--notation", "bogus");
    Assert.Equal(2, r.ExitCode);
    Assert.Contains("unknown --notation value", r.Stderr);
}

[Fact]
public void Cli_Help_DocumentsNotation()
    => Assert.Contains("--notation", RunCli("--help").Stdout);
```
> Executor: confirm the usage-error exit code for `ParseArgs` failures is `2` by checking how an existing bad-`--format` test asserts; mirror it.

#### Impact on Existing Tests
- None — all additions are new test methods/files. The golden corpus generator (`gen-golden.py --check`) stays green because no new ```calc fences are added.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | auto-mode scientific (`9.22337e18`, `1e13`, `1.23457e16`) | none (auto held identical) | re-run to confirm |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | new `FormatMagnitude_Scientific/_Engineering` | add | write FIRST (RED) |
| `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | existing | none | — |
| `tests/Calc.Core.Tests/JsonValueFormatterTests.cs` | new `FormatValue_Engineering_UsesNotation` | add | write FIRST (RED) |
| `tests/Calc.Core.Tests/` (Session/Evaluator) | new `Evaluate_TextNotation_*` | add | write FIRST (RED) |
| `tests/Calc.Golden.Tests/NotationGoldenTests.cs` | new | add | new file |
| `tests/Calc.Integration.Tests/CliTests.cs` | new `Cli_Notation_*` | add | write FIRST (RED) |
| `tests/Calc.Integration.Tests/CliTests.cs` | existing CLI tests | none | — |

## Risks and Edge Cases
- **Risk: auto-mode regression (highest).** Retargeting auto's scientific to `precision` sig figs would break locked goldens (`9.22337e18`, `1e26`). → **Mitigation:** keep `ScientificSignificantDigits = 6` and route only the auto path through it; explicit modes pass `precision`. Re-run the auto-scientific tests after the refactor.
- **Edge case: engineering exponent for negative magnitudes (C# floor-div trap).** `magnitude/3*3` truncates toward zero (`-5 → -3`, wrong). → **Handling:** `(int)Math.Floor(magnitude / 3.0) * 3`. Verified: `0.0000994 → 99.4e-6`, `0.999 → 999e-3`, `0.00123 → 1.23e-3`. Locked by tests.
- **Edge case: mantissa rounding carries into a new exponent.** `999.9` @3 sig figs → mantissa `9.999`/`999.9` rounds to `10`/`1000` → must renormalize to `1e3`. → **Handling:** post-round `if (rounded >= Pow10Signed(exponentStep))` re-normalization block; tested for both modes.
- **Edge case: zero / NaN / integers / booleans / strings.** `0 → "0"` (early return); `NaN → "NaN"`, booleans/strings ignore notation (switch arms unchanged); integers stay bare in auto, route through notation only when explicit. → Tested (`Format_NaN_IgnoresNotation`, `[InlineData("0", 6, "0")]`, integer-scientific).
- **Risk: decimal range for extreme magnitudes.** `Pow10Signed` with `1m/p` is exact only within decimal's ~28-digit range; pathological inputs (e.g. `1e-28`) degrade. → **Mitigation:** acceptable for this slice (decimal-bounded inputs; spec table values well within range); auto already guards extremes and the explicit modes are opt-in.
- **Risk: text mode never honored `--precision` (latent bug).** Threading precision into `Session.Evaluate`/`Interpreter.Run` changes text output when `--precision` is passed. → **Mitigation:** this is the spec-mandated correctness fix; the golden corpus runs at default precision with no `--precision`, so it is unaffected. Call the fix out in the commit/PR body.
- **Risk: precision/spec-table mismatch.** The §10 table is precision-6 output; CLI default is 12. → **Mitigation:** golden + the "full table" integration tests pin `--precision 6`; the observable tests use default precision (those rows are precision-independent).

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "12345.6" --notation engineering   # => 12.3456e3
dotnet run --project src/Calc.Cli -- -e "0.00123" --notation scientific    # => 1.23e-3
```
