# Implementation Plan: P5-007

## Overview
Thread the existing `CalcSettings.Complex` (on/off) and `CalcSettings.Strict` booleans into the evaluation path so that complex promotion is gated, strict mode enforces dimensionless/angle trig input and incompatible-unit comparison errors, and underflow-to-zero emits a non-fatal `Warning[underflow]`. No separate evaluator — flags are checked in place at each decision point (engineering §12, P5 note 3).

## Task Details
- **ID:** P5-007
- **Title:** --complex on|off and --strict mode: domain errors, dimensionless trig, comparison strictness, underflow warning
- **Phase:** P5: Polish and Configuration
- **Priority:** 3
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P5-006 | CLI settings flags (--angle/--base/--complex/--precision/--notation) | done |

## Key Architectural Findings (verified against code)

1. **The CLI `-e` path goes through `Session`, not raw `Interpreter`.** `Program.Execute` always routes `-e`/`-f` through `RunBatch → RunBatchTo`, which calls `session.ApplySettings(req.Settings)` (Program.cs:416) then `session.Evaluate(...)` (Program.cs:515-530, RunSessionText at 536-557). `CalcSettings.Complex`/`.Strict` therefore already reach the `Session`. The raw `Interpreter.Run`/`TryRun`/`TryRunJson` (used by golden tests and accepting no settings) is a separate seam; it keeps the default (complex on, strict off) and does NOT need to change for P5-007's observables.

2. **Threading pattern is established by `_angleMode`.** `Evaluator` holds settings as immutable readonly fields with `With*` copy-constructors (`WithAngleMode`, `WithCancellation`). `Session.Evaluate` (Session.cs:183-185) and `Session.EvaluateJson` (Session.cs:527) build a per-call evaluator copy: `_evaluator.WithCancellation(cancellation).WithAngleMode(Settings.AngleMode)`. We mirror this exactly by adding `_complex`/`_strict` fields plus a `WithComplexStrict(bool, bool)` method and appending `.WithComplexStrict(Settings.Complex, Settings.Strict)` to both chains.

3. **Builtin functions do NOT receive settings today.** `BuiltinFunctions.Apply(name, args, calleeSpan, AngleMode angle = AngleMode.Radians)` is the only entry point; it is called from one production site, `Evaluator.cs:819`. Minimal blast radius: append two **defaulted** booleans `bool complex = true, bool strict = false` to `Apply` so all existing test callers keep compiling unchanged, and pass `_complex`/`_strict` from the single Evaluator call site.

4. **`CalcSettings.Complex` (default true) and `.Strict` (default false) already exist** (CalcSettings.cs:27,30). `Session.SetComplex` exists (Session.cs:55); **`SetStrict` does not** and must be added. `--complex on|off` is already parsed in the CLI (Program.cs:261-281); **`--strict` is NOT parsed** and must be added as a boolean flag.

5. **Comparison of incompatible units already errors in non-strict mode.** `ReconcileForComparison` (Evaluator.cs:2512-2552) raises `ErrorKind.UnitMismatch` for `5 m < 3 s` today. Behavior 5 is therefore already satisfied for the incompatible-unit case; the plan adds a regression test and a strict-mode test confirming the error persists. No behavioral change is strictly required here, but a code comment will mark it as the strict comparison branch point per scope.

6. **The underflow trigger is decimal-only.** There is no float64 engine in the codebase (the `--float64` path is unbuilt). `decimal` has no denormals, so "underflow" is operationally defined (spec §1534, §1562) as: a multiplicative/power result that rounds to exactly `0` from two non-zero operands. Emitted only in strict mode.

7. **Warnings channel.** `Evaluator._warnings` (Evaluator.cs:26) is an `ImmutableArray<CalcWarning>.Builder`; `_warnings.Add(new CalcWarning(kind, message))` is the in-Core emission (existing example: Evaluator.cs:1269 for `shadow`). Warnings flow out via `EvaluateProgramWithWarnings` → `SessionResult.Warnings` → Program.cs:546-549 `Console.Error.WriteLine(w.ToString())`. `CalcWarning.ToString()` renders `Warning[underflow] ...`. Warnings never affect the exit code (Program.cs ExitCodeFor only maps errors). This keeps Calc.Core I/O-free.

8. **Angle units are catalogued.** `rad`/`deg`/`grad` exist in `units.tsv` (lines 108-110) with the `Angle` dimension exponent (column A) = 1 and all other dimension exponents 0. A value bearing an angle unit has `Unit.Angle == 1` with every other exponent 0. This grounds the strict-trig predicate.

## Resolved Open Questions

- **Does `--complex off` AND `--strict` each independently gate complex promotion?** YES. Per spec §1559 ("No implicit promotion to complex; `sqrt(-1)` errors") and §1500 (`(-1) ^ 0.5 # Error[domain] (strict mode or --complex off)`), both gate it. **Predicate:** *promote a negative real root to complex iff `complex == true AND strict == false`.* Equivalently, raise `Error[domain]` iff `!complex || strict`.
- **ErrorKind/message/hint for the complex-off domain error.** `ErrorKind.Domain`. Message: `sqrt of a negative number requires complex mode` (matches observable verbatim). Hint: `enable complex mode (--complex on) or omit --strict`. `ErrorFormatter` renders `Error[domain]<location><sep>{message}` then a `  hint: ...` line. Note: for `-e "sqrt(-1)"` the callee span is non-None, so the rendered first line is `Error[domain] at col 1: sqrt of a negative number requires complex mode`. The integration/golden tests assert via `Assert.Contains` on the message substring (matching existing CliTests style), so the location prefix does not break the contract. The observable's shorthand omits the location for readability.
- **Strict trig predicate.** For `sin`/`cos`/`tan`/`asin`/`acos`/`atan`/`atan2`: accept the argument iff its `Unit` is `null` (dimensionless) **or** a pure-angle unit (`Unit.Angle == 1` and Length/Mass/Time/Current/Temperature/Amount/Luminosity/Data exponents all 0). Reject anything else (e.g. `5 m`) with `ErrorKind.UnitMismatch`. A bare dimensionless number is always allowed; `deg`/`rad`/`grad` are allowed. For `exp`/`ln`/`log`/`log10`: accept iff `Unit` is `null` (dimensionless only — no angle exception per spec §1560). These checks run ONLY when `strict == true`; non-strict behavior is unchanged (units silently stripped via `ToDecimal`, the pre-existing baseline).
- **Underflow detection.** Decimal-only. In strict mode, after computing a `Mul`, `Div`, or `Pow` result, if the result magnitude is exactly `0m` while both operands' magnitudes are non-zero, emit `CalcWarning("underflow", "result underflowed to zero")` through `_warnings` and still return the (zero) result. Detection lives inline in `EvaluateBinary` at the Mul/Div/Pow branch points, guarded by `_strict`. Exit code stays 0.

## Implementation Steps

Steps are ordered smallest-blast-radius first: pure plumbing that changes no behavior (1–2), then the in-place behavior branches keyed off the new fields (3–6), then surface wiring (7), then docs/tests (8–9).

---

### Step 1: Thread Complex/Strict into the Evaluator
**Rationale:** Pure plumbing with zero behavioral change; everything downstream depends on the evaluator carrying the two booleans. Done first so later steps can read `_complex`/`_strict`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `_complex`/`_strict` readonly fields, ctor params (defaulted), thread through all `With*` copy-constructors, add `WithComplexStrict`. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add a test asserting `WithComplexStrict` preserves other fields and that default is complex-on/strict-off (behavior unchanged). |

#### Current Code (Evaluator.cs:91-103, ctor)
```csharp
public Evaluator(
    UnitRegistry units,
    Func<string, ImportResult>? importResolver,
    Func<Environment, string, ImmutableArray<(string Name, CalcValue Value)>, Environment>? mergeAction,
    CancellationToken cancellation = default,
    AngleMode angleMode = AngleMode.Radians)
{
    _units = units;
    _importResolver = importResolver;
    _mergeAction = mergeAction;
    _cancellation = cancellation;
    _angleMode = angleMode;
}
```

#### New Code
```csharp
// Complex-number promotion toggle (spec §12). Default true (baseline behavior).
private readonly bool _complex = true;

// Strict-mode toggle (spec §12 §1556): no implicit complex promotion, dimensionless/angle
// trig input, incompatible-unit comparison errors, underflow warnings. Default false.
private readonly bool _strict;

public Evaluator(
    UnitRegistry units,
    Func<string, ImportResult>? importResolver,
    Func<Environment, string, ImmutableArray<(string Name, CalcValue Value)>, Environment>? mergeAction,
    CancellationToken cancellation = default,
    AngleMode angleMode = AngleMode.Radians,
    bool complex = true,
    bool strict = false)
{
    _units = units;
    _importResolver = importResolver;
    _mergeAction = mergeAction;
    _cancellation = cancellation;
    _angleMode = angleMode;
    _complex = complex;
    _strict = strict;
}

/// <summary>
/// Returns a copy of this evaluator with the given complex-promotion and strict-mode
/// toggles, preserving all other fields. Used by <see cref="Session"/> to thread
/// `--complex`/`--strict` (and the `:complex`/`:strict` REPL settings) into evaluation.
/// </summary>
internal Evaluator WithComplexStrict(bool complex, bool strict) =>
    new(_units, _importResolver, _mergeAction, _cancellation, _angleMode, complex, strict);
```
Also update the three existing `With*` constructors (`WithImportResolver` at 114-117, `WithCancellation` at 125-126, `WithAngleMode` at 134-135) to forward `_complex, _strict` so they don't reset the toggles.

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void WithComplexStrict_PreservesAngleMode()
{
    var e = new Evaluator(new UnitRegistry()).WithAngleMode(AngleMode.Degrees)
                                             .WithComplexStrict(false, true);
    // sin(90) in degrees must still be 1 even with strict on (dimensionless arg allowed)
    var (vals, _, _) = e.EvaluateProgramWithWarnings(Parse("sin(90)"), Environment.Empty);
    Assert.Equal("1", ValueFormatter.Format(vals[0], 12, NotationMode.Auto));
}
```

#### Impact on Existing Tests
- None. New ctor params are defaulted; all existing `new Evaluator(...)` calls keep compiling and keep complex-on/strict-off behavior.

---

### Step 2: Pass Complex/Strict to BuiltinFunctions.Apply
**Rationale:** Plumbing that still changes no behavior (Apply ignores the booleans until Step 3). Needed before the in-function branch checks (sqrt promotion, trig units). Defaulted params keep all test callers green.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Append `bool complex = true, bool strict = false` to `Apply`; thread to the sqrt/trig/log dispatch (Steps 3-4 consume them). |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | At the single call site (Evaluator.cs:819) pass `_complex, _strict`. |

#### Current Code (BuiltinFunctions.cs:370-371, and Evaluator.cs:819)
```csharp
public static CalcValue Apply(string name, ImmutableArray<CalcValue> args,
    SourceSpan calleeSpan, AngleMode angle = AngleMode.Radians)
```
```csharp
return BuiltinFunctions.Apply(callee.Name, builder.MoveToImmutable(), app.CalleeSpan, _angleMode);
```

#### New Code
```csharp
public static CalcValue Apply(string name, ImmutableArray<CalcValue> args,
    SourceSpan calleeSpan, AngleMode angle = AngleMode.Radians,
    bool complex = true, bool strict = false)
```
```csharp
return BuiltinFunctions.Apply(
    callee.Name, builder.MoveToImmutable(), app.CalleeSpan, _angleMode, _complex, _strict);
```
Note: the existing `if (angle != AngleMode.Radians)` fast-path dispatch (Apply:375) must also be reachable when `strict` is set even in radians mode, because strict trig must validate units. Restructure the trig dispatch so the angle-aware path is taken when `angle != Radians OR strict` (strict needs to run the unit check inside the trig functions). The non-trig table dispatch is unaffected.

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void Apply_DefaultParams_UnchangedSqrtPromotion()
{
    var result = BuiltinFunctions.Apply("sqrt", ImmutableArray.Create<CalcValue>(new IntegerValue(-1)), Span());
    var c = Assert.IsType<ComplexValue>(result);
    Assert.Equal(0m, c.Real);
    Assert.Equal(1m, c.Imaginary);
}
```

#### Impact on Existing Tests
- None. All existing `Apply`/`Apply1` calls use the defaults; sqrt/trig behavior is unchanged until Steps 3-4.

---

### Step 3: Gate complex promotion in sqrt (and negative roots) — domain error in complex-off/strict
**Rationale:** Delivers behaviors 1, 2, 3 and the headline observable. First behavior change, smallest scope (one function).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | `Sqrt` takes `complex`/`strict`; when `arg < 0` and `(!complex || strict)`, raise `ErrorKind.Domain` instead of `ComplexSqrt`. |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add complex-off and strict sqrt(-1) → Domain error tests; keep the default-promotion test. |

#### Current Code (BuiltinFunctions.cs:454-471)
```csharp
private static CalcValue Sqrt(CalcValue arg, SourceSpan span)
{
    if (arg is Types.ComplexValue cx)
    {
        return ComplexSqrt(cx);
    }

    var x = ToDecimal(arg, span);
    if (x < 0m)
    {
        // Default mode: promote to complex (spec §12: sqrt -1 → 0+1i).
        // The --complex off / strict domain-error path is a P5 concern.
        return ComplexSqrt(new Types.ComplexValue(x, 0m));
    }

    return FromRoot(Math.Sqrt((double)x));
}
```

#### New Code
```csharp
private static CalcValue Sqrt(CalcValue arg, SourceSpan span, bool complex, bool strict)
{
    if (arg is Types.ComplexValue cx)
    {
        return ComplexSqrt(cx);
    }

    var x = ToDecimal(arg, span);
    if (x < 0m)
    {
        // P5-007: complex promotion is gated. Promote iff complex on AND not strict
        // (spec §12 §1559: strict implies no implicit complex promotion; --complex off
        // disables it outright). Otherwise this is a domain error.
        if (!complex || strict)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "sqrt of a negative number requires complex mode",
                hint: "enable complex mode (--complex on) or omit --strict");
        }

        return ComplexSqrt(new Types.ComplexValue(x, 0m));
    }

    return FromRoot(Math.Sqrt((double)x));
}
```
`Sqrt` is registered in `Table` via `Unary("sqrt", Sqrt)` (BuiltinFunctions.cs:25). Because `Table` entries have the signature `(args, span)`, route `sqrt` through the same explicit-dispatch block as trig in `Apply` (so it receives `complex`/`strict`) rather than the table. Add a `case "sqrt"` to the dispatch that calls a `UnarySafe`-style helper threading both booleans. (The table entry can remain as the default for any caller that bypasses `Apply`'s dispatch, but production always goes through `Apply`.)

> Decision: add a dedicated dispatch arm in `Apply` for `sqrt` guarded by `if (strict || !complex)` so the default fast path (`complex && !strict`) still hits the table entry unchanged — keeps the common path allocation-free and the table behavior identical for the 99% case.

#### Tests to Write FIRST (RED)
```csharp
[Theory]
[InlineData(true,  false)]  // default: promote — asserted separately as ComplexValue
public void Apply_Sqrt_DefaultPromotes(bool complex, bool strict) { /* 0+1i */ }

[Theory]
[InlineData(false, false)]  // --complex off
[InlineData(true,  true)]   // --strict
[InlineData(false, true)]   // both
public void Apply_SqrtNegative_ComplexOffOrStrict_RaisesDomain(bool complex, bool strict)
{
    var ex = Assert.Throws<CalcError>(() => BuiltinFunctions.Apply(
        "sqrt", ImmutableArray.Create<CalcValue>(new IntegerValue(-1)), Span(),
        AngleMode.Radians, complex, strict));
    Assert.Equal(ErrorKind.Domain, ex.Kind);
    Assert.Contains("requires complex mode", ex.Message);
}
```

#### Impact on Existing Tests
- `Apply_SqrtNegative_ReturnsImaginaryUnit` (BuiltinFunctionsTests.cs:47-54) — unaffected (uses defaults → promotes). Keep as the baseline regression.

---

### Step 4: Strict dimensionless/angle input check for trig, exp, log
**Rationale:** Delivers behavior 4. Localized to the trig/log functions; depends on Step 2's threading. Independent of Step 3.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add a `RequireAngleOrDimensionless(arg, name, span)` and `RequireDimensionless(arg, name, span)` guard; call from trig/exp/log paths when `strict`. Thread `strict` into the trig dispatch. |
| `src/Calc.Core/Units/UnitNaming.cs` (or a local helper) | reference | Reuse the existing "is dimensionless" predicate; add a pure-angle check (`Angle == 1` and other exponents 0). |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add strict `sin(5 m)` → UnitMismatch; strict `sin(5)` and `sin(5 rad)` and `sin(90 deg)` allowed; strict `ln(5 m)` → UnitMismatch. |

#### Current Code (BuiltinFunctions.cs:584-585, Sin; ToDecimal silently strips unit)
```csharp
private static CalcValue Sin(CalcValue arg, SourceSpan span, AngleMode m = AngleMode.Radians) =>
    FromDouble(Math.Sin(ToRadians((double)ToDecimal(arg, span), m)));
```

#### New Code (sketch)
```csharp
// P5-007 strict trig: argument must be dimensionless or a pure angle unit (rad/deg/grad).
private static void RequireAngleOrDimensionless(CalcValue arg, string name, SourceSpan span)
{
    var u = arg.Unit;
    if (u is null) return;                       // dimensionless: OK
    if (IsPureAngle(u.Value)) return;            // rad/deg/grad: OK
    throw new CalcError(ErrorKind.UnitMismatch, span,
        $"strict mode requires a dimensionless or angle argument to {name}",
        hint: "pass a plain number or an angle (rad/deg/grad)");
}

private static void RequireDimensionless(CalcValue arg, string name, SourceSpan span)
{
    if (arg.Unit is not null)
        throw new CalcError(ErrorKind.UnitMismatch, span,
            $"strict mode requires a dimensionless argument to {name}",
            hint: "pass a plain number");
}

// Pure-angle: Angle exponent 1, every other dimension exponent 0.
private static bool IsPureAngle(UnitDimension d) =>
    d.Angle == 1 && d.Length == 0 && d.Mass == 0 && d.Time == 0 && d.Current == 0 &&
    d.Temperature == 0 && d.Amount == 0 && d.Luminosity == 0 && d.Data == 0;
```
Call `RequireAngleOrDimensionless` at the head of `Sin/Cos/Tan/Asin/Acos/Atan/Atan2` and `RequireDimensionless` at the head of `Exp/Ln/Log10` — but only when `strict`. Thread `strict` through these implementations (mirror the existing `AngleMode m` parameter). To do this cleanly: extend the trig dispatch block in `Apply` so it runs when `angle != Radians OR strict`, and pass `strict` to a small wrapper that performs the guard then delegates to the existing `Sin(...)` etc. The non-strict, radians path stays exactly as today.

> Decision on the angle-unit conversion subtlety: when a strict trig arg carries an explicit angle unit (e.g. `90 deg`), the **existing** code path strips the unit and applies the session `AngleMode` to the raw magnitude — meaning `sin(90 deg)` in radians mode currently treats `90` as radians, ignoring the `deg` unit. This is a pre-existing bug (explicit angle units are not honored). P5-007 scope is to *not reject* an explicit angle unit in strict mode (spec §1560), not to fix the conversion. The plan therefore only adds the accept/reject gate; honoring explicit angle units is OUT OF SCOPE and flagged as a separate follow-up. Strict tests will use `sin(5)` / `sin(5 m)` (clear accept/reject) and assert `sin(5 rad)` is *accepted* (no error), without asserting the numeric value of `90 deg`.

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void Apply_StrictSin_UnitBearingNonAngle_RaisesUnitMismatch()
{
    var arg = new ScalarValue(5m, IsFloat: false) with { Unit = MetreUnit() };
    var ex = Assert.Throws<CalcError>(() => BuiltinFunctions.Apply(
        "sin", ImmutableArray.Create<CalcValue>(arg), Span(),
        AngleMode.Radians, complex: true, strict: true));
    Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
}

[Fact]
public void Apply_StrictSin_Dimensionless_Allowed()  // sin(5) strict → no throw
[Fact]
public void Apply_StrictSin_AngleUnit_Allowed()       // sin(5 rad) strict → no throw
[Fact]
public void Apply_StrictLn_UnitBearing_RaisesUnitMismatch()  // ln(5 m) strict
[Fact]
public void Apply_NonStrictSin_UnitBearing_Unchanged()       // sin(5 m) non-strict → still strips, no throw
```

#### Impact on Existing Tests
- Existing trig tests run non-strict → unchanged. The `angle != Radians` dispatch restructure must preserve current deg/grad outputs (covered by `AngleBaseGoldenTests`).

---

### Step 5: Strict comparison of incompatible units (confirm + mark branch point)
**Rationale:** Behavior 5 is already satisfied by `ReconcileForComparison` (raises `UnitMismatch` for `5 m < 3 s`) in non-strict mode. This step adds tests and a comment marking the strict comparison branch point per scope; no behavioral change required.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add a `// P5-007: strict comparison branch point` comment at `ReconcileForComparison` documenting that incompatible-unit comparison errors hold in all modes (strict required, lenient already errors). |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add `5 m < 3 s` → UnitMismatch test (both default and strict via Session). |

#### Current Code (Evaluator.cs:2540-2547)
```csharp
if (!_units.AreDimensionsCompatible(l, r))
{
    throw new CalcError(
        ErrorKind.UnitMismatch,
        operatorSpan,
        $"cannot compare {UnitNaming.CategoryName(l)} and {UnitNaming.CategoryName(r)}",
        hint: "compare values of the same dimension");
}
```
(No code change beyond a clarifying comment; the error already fires.)

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void Compare_IncompatibleUnits_RaisesUnitMismatch_DefaultAndStrict()
{
    foreach (var strict in new[] { false, true })
    {
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Strict = strict });
        var r = s.Evaluate("5 m < 3 s");
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.UnitMismatch, r.Error!.Kind);
    }
}
```

#### Impact on Existing Tests
- None.

---

### Step 6: Underflow warning in strict mode (multiplicative/power → zero)
**Rationale:** Behavior 6. Localized inline checks at the Mul/Div/Pow branch points in `EvaluateBinary`, guarded by `_strict`, using the existing `_warnings` channel. Last evaluator-side behavior change.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | After computing Mul/Div/Pow results, if `_strict` and result magnitude is `0m` from two non-zero operands, `_warnings.Add(new CalcWarning("underflow", ...))`. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Strict `1e-28 * 1e-28` (or similar) → result still printed AND a `underflow` warning present; non-strict → no warning. |

#### Current Code (Evaluator.cs Mul branch, 1672-1688; Div 1591-1610; Pow 1624-1636)
The Mul path returns `mulScaled with { Unit = mulUnit }`. We add an inline helper called from the Mul/Div/Pow arms.

#### New Code (helper + call)
```csharp
// P5-007: strict-mode float-underflow advisory (spec §1534, §1562). decimal has no
// denormals, so "underflow" = a **/^ result that rounded to exactly zero from two
// non-zero operands. Non-fatal: the zero result is still returned; exit code stays 0.
private CalcValue WarnIfUnderflow(CalcValue result, CalcValue left, CalcValue right, BinaryOperator op)
{
    if (!_strict) return result;
    if (op is not (BinaryOperator.Mul or BinaryOperator.Div or BinaryOperator.Pow)) return result;
    if (IsZeroMagnitude(result) && !IsZeroMagnitude(left) && !IsZeroMagnitude(right))
    {
        _warnings.Add(new CalcWarning("underflow", "result underflowed to zero"));
    }
    return result;
}

private static bool IsZeroMagnitude(CalcValue v) => v switch
{
    IntegerValue i => i.Value == 0,
    ScalarValue s => s.Value == 0m,
    _ => false,   // complex/vector/matrix/etc. never trigger the scalar underflow rule
};
```
Wrap the Mul/Div/Pow return values: e.g. Mul returns `WarnIfUnderflow(mulScaled with { Unit = mulUnit }, left, right, node.Op)`. Div and Pow similarly.

> Edge note: `0 * 5` (one operand zero) is a legitimate zero, NOT underflow — the `!IsZeroMagnitude(left) && !IsZeroMagnitude(right)` guard excludes it. `5 - 5 = 0` is additive, excluded by the operator guard.

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void Multiply_StrictUnderflowToZero_EmitsWarning_AndPrintsZero()
{
    var s = new Session();
    s.ApplySettings(CalcSettings.Default with { Strict = true });
    var r = s.Evaluate("1e-28 * 1e-28");      // rounds to 0 in decimal
    Assert.Null(r.Error);
    Assert.Equal("0", r.Output);
    Assert.Contains(r.SafeWarnings, w => w.Kind == "underflow");
}

[Fact]
public void Multiply_NonStrictUnderflow_NoWarning()
{
    var r = new Session().Evaluate("1e-28 * 1e-28");
    Assert.Empty(r.SafeWarnings.Where(w => w.Kind == "underflow"));
}

[Fact]
public void Multiply_StrictByZeroOperand_NoUnderflowWarning()  // 0 * 5 strict → no warning
```

#### Impact on Existing Tests
- None (warning only fires in strict mode, which no existing test enables). Confirm the chosen literal `1e-28 * 1e-28` actually rounds to `0m` in decimal during RED (verified empirically: `1e-28 * 1e-28 → 0` today, exit 0).

---

### Step 7: Surface wiring — Session.SetStrict, Session evaluator chains, CLI --strict flag, REPL :complex/:strict
**Rationale:** Connects the new evaluator capability to the CLI flag, the REPL settings, and the per-call evaluator. Delivers behavior 7 (flag and REPL share one code path) and makes the observables runnable end-to-end.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add `SetStrict(bool)`; append `.WithComplexStrict(Settings.Complex, Settings.Strict)` to the per-call evaluator chains at lines 183-185 and 527. |
| `src/Calc.Cli/Program.cs` | modify | Parse `--strict` (boolean, no arg) into a `strict` local; set `Strict = strict` in the composed `CalcSettings` (Program.cs:324-332). |
| `src/Calc.Repl/ReplCommands.cs` | modify | Add `:complex on|off` and `:strict on|off` colon-commands wired to `session.SetComplex`/`session.SetStrict`; register in `CommandNames`; update REPL `:help`. |
| `tests/Calc.Repl.Tests/*` | modify | Add `:strict on` then `sqrt(-1)` → Domain error; `:complex off` then `sqrt(-1)` → Domain error. |

#### Current Code (Session.cs:183-185)
```csharp
var evaluator = _evaluator
    .WithCancellation(cancellation)
    .WithAngleMode(Settings.AngleMode);
```
#### New Code
```csharp
var evaluator = _evaluator
    .WithCancellation(cancellation)
    .WithAngleMode(Settings.AngleMode)
    .WithComplexStrict(Settings.Complex, Settings.Strict);
```
(Same one-line addition at Session.cs:527 for the JSON path.)

#### Current Code (Program.cs:104, the locals; and 313-314 default arm)
```csharp
var complex = true;
...
default:
    return (default, $"unknown option '{args[i]}'; try --help", Array.Empty<CalcWarning>());
```
#### New Code
```csharp
var complex = true;
var strict = false;
...
case "--strict":
    strict = true;
    break;
```
And in the composed settings (Program.cs:324-332) add `Strict = strict,`.

#### Session.SetStrict (new, mirrors SetComplex at Session.cs:55)
```csharp
/// <summary>Toggles strict mode (spec §12): no implicit complex promotion, dimensionless/angle
/// trig input, incompatible-unit comparison errors, and underflow warnings.</summary>
public void SetStrict(bool enabled) => Settings = Settings with { Strict = enabled };
```

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void Repl_StrictThenSqrtNegative_RaisesDomain()
{
    var session = new Session();
    // :strict on path (via ReplCommands.Dispatch) then evaluate
    ReplCommands.Dispatch(":strict on", session);
    var r = session.Evaluate("sqrt(-1)");
    Assert.NotNull(r.Error);
    Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
}
```

#### Impact on Existing Tests
- Existing CLI parse tests: `--strict` was previously "unknown option" (exit 2). If any test asserts that, it must be updated (none expected — verified `--strict` is not referenced in tests today). REPL `CommandNames` count assertions, if any, must be updated for the two new commands.

---

### Step 8: --help text + REPL :help update
**Rationale:** Completeness contract: help must claim only what the binary does, and now must describe `--strict` and the behavioral effects of `--complex`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | In `PrintHelp` Options block (~line 720), clarify `--complex on\|off` (off → sqrt(-1) is a domain error) and add `--strict` describing its four effects. |
| `src/Calc.Repl/ReplCommands.cs` | modify | Add `:complex`/`:strict` to the `:help` text. |

#### New Code (help excerpt)
```
  --complex on|off        Complex-number support (default: on). With 'off', operations
                          that would promote to complex (e.g. sqrt(-1)) raise Error[domain].
  --strict                Stricter domain/unit rules: no implicit complex promotion;
                          exp/log/trig require dimensionless input (trig also accepts an
                          angle unit); incompatible-unit comparisons error; float underflow
                          to zero emits Warning[underflow] (result still printed).
```

#### Impact on Existing Tests
- If a help-text golden/integration test asserts the exact help string, update it.

---

### Step 9: Golden + integration tests (DoD)
**Rationale:** DoD requires a golden test for the sqrt(-1) modes and an integration test exercising the real binary for the strict comparison error and the underflow warning to stderr.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/CalcRunner.cs` | modify | Add `EvaluateResultWithSettings(input, settings)` returning the full `SessionResult` (so golden tests can assert the Domain error, not just `.Output`). |
| `tests/Calc.Golden.Tests/StrictComplexGoldenTests.cs` | create | Golden cases: default `sqrt(-1)` → `0+1i`; `--complex off` `sqrt(-1)` → Domain error; `--strict` `sqrt(-1)` → Domain error. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Real-binary tests: `--complex off -e "sqrt(-1)"` exit 3 + stderr contains message; `--strict -e "sqrt(-1)"` exit 3; default `-e "sqrt(-1)"` → `0+1i` exit 0; `--strict -e "5 m < 3 s"` exit 3 (unit-mismatch); `--strict -e "1e-28 * 1e-28"` → stdout `0`, stderr contains `Warning[underflow]`, exit 0. |

#### New Code (golden)
```csharp
public class StrictComplexGoldenTests
{
    [Fact]
    public void Sqrt_DefaultMode_PromotesToComplex() =>
        Assert.Equal("0+1i", CalcRunner.EvaluateWithSettings("sqrt(-1)", CalcSettings.Default));

    [Fact]
    public void Sqrt_ComplexOff_RaisesDomain()
    {
        var r = CalcRunner.EvaluateResultWithSettings(
            "sqrt(-1)", CalcSettings.Default with { Complex = false });
        Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
        Assert.Contains("requires complex mode", r.Error!.Message);
    }

    [Fact]
    public void Sqrt_Strict_RaisesDomain()
    {
        var r = CalcRunner.EvaluateResultWithSettings(
            "sqrt(-1)", CalcSettings.Default with { Strict = true });
        Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
    }
}
```

#### New Code (integration)
```csharp
[Fact]
public void Cli_ComplexOff_SqrtNegative_DomainErrorExit3()
{
    var result = RunCli("--complex", "off", "-e", "sqrt(-1)");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[domain]", result.Stderr);
    Assert.Contains("requires complex mode", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_Strict_SqrtNegative_DomainErrorExit3()
{
    var result = RunCli("--strict", "-e", "sqrt(-1)");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[domain]", result.Stderr);
}

[Fact]
public void Cli_DefaultMode_SqrtNegative_PromotesExit0()
{
    var result = RunCli("-e", "sqrt(-1)");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("0+1i", result.Stdout.Trim());
}

[Fact]
public void Cli_Strict_IncompatibleUnitComparison_Exit3()
{
    var result = RunCli("--strict", "-e", "5 m < 3 s");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unit-mismatch]", result.Stderr);
}

[Fact]
public void Cli_Strict_Underflow_WarnsToStderr_Exit0()
{
    var result = RunCli("--strict", "-e", "1e-28 * 1e-28");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("0", result.Stdout.Trim());
    Assert.Contains("Warning[underflow]", result.Stderr);
}
```

#### Impact on Existing Tests
- None new beyond the additions above.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Apply_SqrtNegative_ReturnsImaginaryUnit` | none | keep as baseline (uses defaults) |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | new sqrt domain + strict-trig tests | add | write RED first |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new compare + underflow tests | add | write RED first |
| `tests/Calc.Repl.Tests/*` | `CommandNames` count assertion (if any) | maybe breaks | +2 for `:complex`/`:strict` |
| `tests/Calc.Cli` parse tests | `--strict` unknown-option (if any) | unlikely | none expected |
| help-text golden/integration (if any) | exact help string | maybe breaks | update to new text |
| `tests/Calc.Golden.Tests/AngleBaseGoldenTests.cs` | deg/grad trig | none | regression guard for Step 4 restructure |
| `tests/Calc.Golden.Tests/StrictComplexGoldenTests.cs` | new | create | — |
| `tests/Calc.Integration.Tests/CliTests.cs` | new strict/complex CLI tests | add | — |

## Risks and Edge Cases
- **Trig dispatch restructure regresses deg/grad.** → **Mitigation:** the `angle != Radians` path must still run for non-strict deg/grad; `AngleBaseGoldenTests` is the guard. Run it after every change to `Apply`.
- **Observable message vs rendered location prefix.** The observable shows `Error[domain] sqrt of a negative number requires complex mode` with no `at col`. The real stderr line includes ` at col 1:` for a non-None span. → **Mitigation:** tests assert via `Assert.Contains` on the message substring (existing CliTests convention), so the contract holds; documented above.
- **Explicit angle-unit conversion in strict trig is a pre-existing bug** (`sin(90 deg)` treats 90 as the session angle unit, ignoring `deg`). → **Mitigation:** P5-007 only adds the accept/reject gate; honoring explicit angle units is OUT OF SCOPE. Strict tests avoid asserting the numeric value of an angle-unit argument; flag a follow-up task.
- **Underflow false positives.** `0 * 5`, `5 - 5`, integer-only zero results. → **Mitigation:** operator guard (Mul/Div/Pow only) + both-operands-nonzero guard; verified `1e-28 * 1e-28` is the intended trigger.
- **Complex argument already complex + strict** (`sqrt(3+4i)` strict). → **Decision:** an explicitly complex *input* is not an *implicit promotion*; strict only forbids implicit promotion of a real negative. `ComplexSqrt(cx)` for an already-complex arg is unchanged in all modes. Add a confirming test if time permits (low priority).
- **NaN propagation.** `sqrt(NaN)` → `ToDecimal` raises Type/Domain before the negativity branch; unaffected by the new gate. No new NaN paths.
- **Calc.Core I/O boundary.** Underflow warning is emitted through the in-Core `_warnings` builder; stderr writing stays in Program.cs/ReplEngine. No new I/O in Core. ✔
- **Immutability.** New evaluator fields are `readonly`; `WithComplexStrict` returns a new instance. `CalcSettings` is a `record` updated via `with`. ✔

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- --complex off -e "sqrt(-1)"   # Error[domain] ... requires complex mode (stderr), exit 3
dotnet run --project src/Calc.Cli -- --strict -e "sqrt(-1)"        # Error[domain] ... (stderr), exit 3
dotnet run --project src/Calc.Cli -- -e "sqrt(-1)"                 # 0+1i, exit 0
dotnet run --project src/Calc.Cli -- --strict -e "5 m < 3 s"       # Error[unit-mismatch] ..., exit 3
dotnet run --project src/Calc.Cli -- --strict -e "1e-28 * 1e-28"   # stdout: 0 ; stderr: Warning[underflow] ; exit 0
```
