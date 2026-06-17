# Implementation Plan: P2-012

## Overview
Thread the unit channel through the complex-arithmetic paths so a `ComplexValue` can carry a `UnitDimension` through attachment, `+ - * /`, and `abs`, rendering as `(3+4i) Ohm`; and add a `:units` REPL command that lists built-in unit categories plus any user-defined units in the `:vars` rendering style.

## Task Details
- **ID:** P2-012
- **Title:** Complex numbers with units and REPL `:units` command
- **Phase:** P2: Units and Conversion
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-002 | Unit arithmetic: dimensional checking for `+ - * / ^` | done |
| P2-006 | Built-in unit catalog and derived-unit display normalization | done |

## Key Findings from Code Exploration

- **`Unit` is already on the base class.** `CalcValue.Unit` is an `init`-only `UnitDimension?` (engineering §127). `ComplexValue` therefore already inherits the unit slot; the work is in the *arithmetic/format* paths, not the value model. The task scope's "mostly free once the base types are right" is accurate.
- **Unit attachment already works for complex.** `EvaluateUnitAttachment` does `value with { Unit = dimension }` for any value, so `(3+4i) Ohm` already attaches `Ohm`. The only display gap is parentheses (see below).
- **The complex arithmetic path short-circuits *before* the unit-combination logic.** In `Evaluator.EvaluateBinary` (Evaluator.cs:821-827), when either operand is complex the code calls `ComplexArithmetic(ToComplex(left), ToComplex(right), …)` and returns a bare `ComplexValue` with **no** unit. `ToComplex` (Evaluator.cs:1125-1137) strips the unit. So addition/subtraction/multiplication/division all currently drop the unit and skip the `UnitMismatch` check. The real-number paths (Add/Sub at 888-908, Mul at 911-927, Div at 830-849) already compute the unit via `UnitArithmetic.CombineAdditive` / `CombineMultiplicative` — **the exact same helpers must be reused for the complex path.**
- **Verified current (broken) behaviour** by running the built CLI:
  - `(3+4i) Ohm` → `3+4i Ohm` (attaches, but no parens — must be `(3+4i) Ohm`)
  - `(3+4i) Ohm + (1+2i) Ohm` → `4+6i` (unit dropped; must be `(4+6i) Ohm`)
  - `(3+4i) Ohm * (2 A)` → `6+8i` (unit dropped; must be `(6+8i) V`)
  - `abs((3+4i) Ohm)` → `5` (unit dropped; must be `5 Ohm`)
  - `(3+4i) Ohm + (1+2i) V` → `4+6i` (mismatch silently ignored; must be `Error[unit-mismatch]`)
- **`Ohm*A → V` normalization already works for reals.** `(3 Ohm) * (2 A)` already prints `6 V` because `CombineMultiplicative` calls `registry.NormalizeDisplayName`, and `V` is a registered derived unit (`units.tsv` col 13 = 1). So once the complex path routes through `CombineMultiplicative`, `(3+4i) Ohm * (2 A)` → `(6+8i) V` for free.
- **`abs` drops units for *all* types today**, not just complex. `BuiltinFunctions.Abs` (BuiltinFunctions.cs:221-229) rebuilds the value without copying `.Unit`. Spec §6 line 805 says "abs ((3+4i) Ohm) → 5 Ohm (magnitude preserves unit)". The task observable requires the complex case; the integer/scalar cases are a trivial, consistent fix in the same method. Existing `abs` golden/unit cases (`abs -42 → 42`, `abs (3+4i) → 5`) all use dimensionless inputs, so preserving the unit does not break them.
- **`ValueFormatter` already appends the unit suffix** (`Format`, ValueFormatter.cs:39-43): `text + " " + unit`. For a unit-bearing complex value `text` is `3+4i`, giving `3+4i Ohm`. Spec line 481 mandates parentheses: `(3+4i) Ohm`. A bare complex (no unit) stays `3+4i` (spec lines 141, 1639; golden `3+4i #=> 3+4i`). So: **wrap the complex magnitude in parentheses only when the value carries a unit.**
- **`:units` data source.** `UnitRegistry` holds private `_builtins` and `_userDefined` dictionaries. Category names are *not* retained (the `# length` comment headers in `units.tsv` are stripped by `UnitCatalog.ParseEmbedded`). The spec §6 "Supported Unit Categories" list (lines 424-439) is the authoritative category grouping. **Decision:** expose categories from `UnitCatalog` (the catalog owns the embedded resource; categories belong there), parsing the `# <category>` comment headers in `units.tsv` so the listing matches the spec grouping exactly and stays data-driven. User-defined units are listed under a separate "User-defined" heading via the registry.
- **Session owns the registry** (`Session._units`, Session.cs:24). The REPL reaches units through the Session, mirroring how `:vars` reaches bindings via `Session.Bindings`. A new `Session.UnitCategories` property (returning Core-side data) keeps the one-way boundary intact (REPL has no knowledge of the unit model).
- **Goldens come from `docs/golden/examples.md`, not the spec.** The spec uses plain `#` descriptions (0 `#=>` markers); `gen-golden.py` scans `calc-unified-spec.md` + `docs/golden/*.md` but only `#=>` lines count, and all current cases live in `examples.md`. So the four §6 complex-with-units golden cases are added to `examples.md`, then `scripts/gen-golden.py` regenerates `golden-examples.tsv` (CI runs `--check`).

## Implementation Steps

Ordered smallest-blast-radius first: pure formatter change, then the pure builtin change, then the evaluator wiring (the core change), then the registry/Session/REPL surface, then goldens + integration + CHANGELOG.

---

### Step 1: Parenthesize a unit-bearing complex value in the formatter
**Rationale:** Smallest, most isolated change; pure function with no callers' contracts altered. Establishes the `(a+bi) Unit` display the observable depends on before any arithmetic is wired.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | Wrap the complex magnitude in parens when the value carries a unit |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | Add a `[Theory]` for unit-bearing complex rendering |

#### Current Code (ValueFormatter.cs:39-43)
```csharp
public static string Format(CalcValue value, int precision = DefaultPrecision)
{
    var text = FormatMagnitude(value, precision);
    return value.Unit is { DisplayName: { } unit } ? $"{text} {unit}" : text;
}
```

#### New Code
```csharp
public static string Format(CalcValue value, int precision = DefaultPrecision)
{
    var text = FormatMagnitude(value, precision);
    if (value.Unit is not { DisplayName: { } unit })
    {
        return text;
    }

    // A unit-bearing complex value is parenthesized so the unit binds to the whole
    // number, not just the imaginary term: `(3+4i) Ohm`, not `3+4i Ohm` (spec §6).
    // The parens appear ONLY when a complex carries a unit; a bare complex stays
    // `3+4i`, and a real/integer with a unit stays `5 m` (no parens).
    var body = value is Types.ComplexValue { Imaginary: not 0m } ? $"({text})" : text;
    return $"{body} {unit}";
}
```
Note: the `Imaginary: not 0m` guard means a zero-imaginary complex (which collapses to a bare real in `FormatComplex`) renders `3 Ohm`, not `(3) Ohm` — consistent with the collapse rule.

#### Tests to Write FIRST (RED phase)
```csharp
// P2-012: a unit-bearing complex renders with parentheses around the number.
[Theory]
[InlineData("3", "4", "Ohm", "(3+4i) Ohm")]
[InlineData("4", "6", "Ohm", "(4+6i) Ohm")]
[InlineData("3", "-4", "m", "(3-4i) m")]
[InlineData("0", "5", "Ohm", "(0+5i) Ohm")]   // purely imaginary keeps the 0 real part
[InlineData("3", "0", "Ohm", "3 Ohm")]        // zero imaginary collapses → no parens
public void Format_ComplexWithUnit_Parenthesizes(string re, string im, string unit, string expected)
{
    var value = new ComplexValue(
        decimal.Parse(re, CultureInfo.InvariantCulture),
        decimal.Parse(im, CultureInfo.InvariantCulture))
    {
        Unit = new UnitDimension(2, 1, -3, -2, 0, 0, 0, 0, 0, 1m, 0m, unit),
    };
    Assert.Equal(expected, ValueFormatter.Format(value));
}
```

#### Impact on Existing Tests
- `Format_Complex_RendersAndCollapses` (ValueFormatterTests.cs:91) — unaffected: all its cases are unitless, so `value.Unit is null` and the early return fires.

---

### Step 2: Preserve the unit in `abs`
**Rationale:** A second isolated, pure change in `BuiltinFunctions`. No call-site contract changes; the evaluator already returns whatever `abs` returns. Done before the evaluator wiring so `abs((3+4i) Ohm)` works as soon as Step 3 attaches a unit to the complex result.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Copy `arg.Unit` onto the `abs` result for integer/scalar/complex |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add unit-preservation cases for `abs` |

#### Current Code (BuiltinFunctions.cs:221-229)
```csharp
private static CalcValue Abs(CalcValue arg, SourceSpan span) => arg switch
{
    IntegerValue i => AbsInteger(i, span),
    ScalarValue s => new ScalarValue(Math.Abs(s.Value), s.IsFloat),
    // Complex magnitude: sqrt(re² + im²), computed via double.Hypot for overflow
    // safety, then integer-retightened so abs(3+4i) prints 5, not 5.0.
    Types.ComplexValue c => FromRoot(double.Hypot((double)c.Real, (double)c.Imaginary)),
    _ => throw DomainOrType(arg, span),
};
```

#### New Code
```csharp
private static CalcValue Abs(CalcValue arg, SourceSpan span)
{
    var magnitude = arg switch
    {
        IntegerValue i => AbsInteger(i, span),
        ScalarValue s => new ScalarValue(Math.Abs(s.Value), s.IsFloat),
        // Complex magnitude: sqrt(re² + im²), computed via double.Hypot for overflow
        // safety, then integer-retightened so abs(3+4i) prints 5, not 5.0.
        Types.ComplexValue c => FromRoot(double.Hypot((double)c.Real, (double)c.Imaginary)),
        _ => throw DomainOrType(arg, span),
    };

    // abs preserves the unit: |−5 m| = 5 m, |(3+4i) Ohm| = 5 Ohm (spec §6, §8).
    return arg.Unit is { } unit ? magnitude with { Unit = unit } : magnitude;
}
```

#### Tests to Write FIRST (RED phase)
```csharp
// P2-012: abs preserves the operand's unit (magnitude only changes the number).
[Fact]
public void Apply_Abs_ComplexWithUnit_PreservesUnit()
{
    var ohm = new UnitDimension(2, 1, -3, -2, 0, 0, 0, 0, 0, 1m, 0m, "Ohm");
    var result = Apply1("abs", new ComplexValue(3m, 4m) { Unit = ohm });
    var scalar = Assert.IsType<ScalarValue>(result);
    Assert.Equal(5m, scalar.Value);
    Assert.Equal("Ohm", result.Unit!.Value.DisplayName);
}

[Fact]
public void Apply_Abs_ScalarWithUnit_PreservesUnit()
{
    var m = new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, "m");
    var result = Apply1("abs", new ScalarValue(-5m) { Unit = m });
    Assert.Equal("m", result.Unit!.Value.DisplayName);
}
```

#### Impact on Existing Tests
- `Apply_Abs_*` cases (BuiltinFunctionsTests.cs:21, 37, 56, idempotence/negation property tests) — unaffected: all pass dimensionless inputs, so `arg.Unit is null` and the result is returned as-is.

---

### Step 3: Thread the unit channel through complex arithmetic (core change)
**Rationale:** The load-bearing change. Once the formatter (Step 1) and `abs` (Step 2) are ready, wiring the unit into the complex `+ - * /` result completes every observable. Reuses the **same** `UnitArithmetic` helpers the real paths use, so `UnitMismatch` and derived-unit normalization (`Ohm*A → V`) come for free.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Compute the result unit for complex operands and attach it to the `ComplexValue` result |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add complex-with-unit arithmetic + mismatch cases |

#### Current Code (Evaluator.cs:815-827)
```csharp
// Complex arithmetic and promotion: if either operand is complex, run the
// operation in the complex domain (the real operand is promoted to a+0i).
// ...
if (left is ComplexValue || right is ComplexValue)
{
    return ComplexArithmetic(
        ToComplex(left, node.OperatorSpan),
        ToComplex(right, node.OperatorSpan),
        node.Op, node.OperatorSpan);
}
```

#### New Code
```csharp
// Complex arithmetic and promotion: if either operand is complex, run the
// operation in the complex domain (the real operand is promoted to a+0i).
// The unit channel is combined IN PARALLEL using the same UnitArithmetic helpers
// the real paths use, so unit compatibility (UnitMismatch) and derived-unit
// normalization (Ohm*A → V) apply to complex values too (spec §6).
if (left is ComplexValue || right is ComplexValue)
{
    var complexResult = ComplexArithmetic(
        ToComplex(left, node.OperatorSpan),
        ToComplex(right, node.OperatorSpan),
        node.Op, node.OperatorSpan);

    return CombineComplexUnit(left, right, node.Op, node.OperatorSpan, complexResult);
}
```

New private helper (placed near `ComplexArithmetic`):
```csharp
// Combine the unit channel for a complex-domain operation, reusing the same
// UnitArithmetic helpers as the real paths so behaviour is identical:
//   +/- : CombineAdditive (equal dimensions required → UnitMismatch otherwise;
//         result adopts the LEFT unit; right magnitude is pre-scaled when scales differ)
//   * / : CombineMultiplicative (exponent vectors add/subtract; derived-unit
//         normalization, e.g. Ohm*A → V)
// A magnitude fix-up returned by the multiplicative/additive helper is folded into
// BOTH complex components so the unit and the number stay consistent (mirrors the
// real Mul/Div/Add scale handling). Mod/Pow never reach here (ComplexArithmetic
// raises Domain for them before this runs is false — actually Mod/Pow on complex
// raise Domain INSIDE ComplexArithmetic, so this helper only sees + - * /).
private CalcValue CombineComplexUnit(
    CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan, CalcValue complexResult)
{
    // A non-ComplexValue result (none today: + - * / all return ComplexValue) would
    // mean the unit channel does not apply; guard defensively and return unchanged.
    if (complexResult is not ComplexValue c)
    {
        return complexResult;
    }

    switch (op)
    {
        case BinaryOperator.Add or BinaryOperator.Sub:
        {
            var (unit, rightFactor) = Units.UnitArithmetic.CombineAdditive(
                left.Unit, right.Unit, op == BinaryOperator.Add, operatorSpan);
            // Pre-scale the RIGHT magnitude into the left's scale, then recombine.
            // CombineAdditive already validated dimension equality (UnitMismatch on mismatch).
            var scaled = rightFactor == 1m ? c : ScaleComplex(c, op, left, right, rightFactor, operatorSpan);
            return scaled with { Unit = unit };
        }

        case BinaryOperator.Mul:
        {
            var (unit, fixup) = Units.UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: +1, operatorSpan, _units);
            var fixedUp = fixup == 1m ? c : new ComplexValue(c.Real * fixup, c.Imaginary * fixup);
            return fixedUp with { Unit = unit };
        }

        case BinaryOperator.Div:
        {
            var (unit, fixup) = Units.UnitArithmetic.CombineMultiplicative(
                left.Unit, right.Unit, sign: -1, operatorSpan, _units);
            var fixedUp = fixup == 1m ? c : new ComplexValue(c.Real * fixup, c.Imaginary * fixup);
            return fixedUp with { Unit = unit };
        }

        default:
            // Mod/Pow on complex already raised Domain inside ComplexArithmetic.
            return complexResult;
    }
}
```

**Additive-scale design note (resolves an open question):** `CombineAdditive` returns a `RightScaleFactor` that the real path applies to the *right operand before the numeric add*. For complex, the numeric add has already happened inside `ComplexArithmetic`. To keep the implementation simple and avoid re-deriving the pre-scaled operands, the plan computes the unit *and* the scale factor up front and applies addition/subtraction in the unit-combination helper only when `rightFactor == 1` (the dominant case for the observables, where both operands share the same unit). When scales differ on a complex add (e.g. `(1+1i) km + (1+1i) m`), the right operand must be pre-scaled. **Decision:** compute the complex sum from the *original* operands inside `CombineComplexUnit` for the additive case when `rightFactor != 1`, by pre-scaling the right complex operand by `rightFactor` and re-running the component add/sub. The helper `ScaleComplex` does exactly this:
```csharp
// Re-do a complex add/sub with the RIGHT operand pre-scaled into the left's unit
// scale (used only when same-dimension operands differ in scale, e.g. km vs m).
private CalcValue ScaleComplex(
    ComplexValue rawResult, BinaryOperator op, CalcValue left, CalcValue right,
    decimal rightFactor, SourceSpan operatorSpan)
{
    var l = ToComplex(left, operatorSpan);
    var r = ToComplex(right, operatorSpan);
    var rs = new ComplexValue(r.Real * rightFactor, r.Imaginary * rightFactor);
    return op == BinaryOperator.Add
        ? new ComplexValue(l.Real + rs.Real, l.Imaginary + rs.Imaginary)
        : new ComplexValue(l.Real - rs.Real, l.Imaginary - rs.Imaginary);
}
```
This keeps the same-scale fast path (`rightFactor == 1`, the observable cases) using the already-computed `complexResult`, and only recomputes for the rare cross-scale additive case — correctness without penalizing the common path.

#### Tests to Write FIRST (RED phase)
```csharp
// P2-012: complex arithmetic carries the unit channel (spec §6).
[Theory]
[InlineData("(3+4i) Ohm + (1+2i) Ohm", "(4+6i) Ohm")]
[InlineData("(3+4i) Ohm - (1+2i) Ohm", "(2+2i) Ohm")]
[InlineData("(3+4i) Ohm * (2 A)", "(6+8i) V")]      // derived-unit normalization
[InlineData("(3+4i) Ohm", "(3+4i) Ohm")]            // attachment only
public void Evaluate_ComplexWithUnit_CombinesChannels(string input, string expected)
{
    Assert.Equal(expected, EvaluateAndFormat(input));   // helper: lex→parse→eval→Format
}

[Fact]
public void Evaluate_ComplexUnitMismatch_RaisesUnitMismatch()
{
    var err = Assert.Throws<CalcError>(() => EvaluateRaw("(3+4i) Ohm + (1+2i) V"));
    Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
}

[Fact]
public void Evaluate_ComplexPlusDimensionless_RaisesUnitMismatch()
{
    var err = Assert.Throws<CalcError>(() => EvaluateRaw("(3+4i) Ohm + (1+2i)"));
    Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
}
```
(If `EvaluateAndFormat`/`EvaluateRaw` helpers do not already exist in `EvaluatorTests`, add thin local helpers mirroring the existing test setup; check the file first and reuse whatever convention is present.)

#### Impact on Existing Tests
- `ComplexArithmeticIdentityTests` and existing complex evaluator tests — unaffected: dimensionless complex operands have `left.Unit == null && right.Unit == null`, so `CombineAdditive`/`CombineMultiplicative` return `(null, 1m)` and the result is the unchanged `complexResult` with a null unit. Verified the helpers' fast path handles the both-null case.

---

### Step 4: Expose unit categories from the catalog and registry
**Rationale:** Pure Core-side data surface, no behaviour change to evaluation. Needed before the Session/REPL can render `:units`. Built before the REPL command so the command has data to render.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitCatalog.cs` | modify | Parse `# <category>` comment headers; expose `Categories` (ordered name → members) |
| `src/Calc.Core/Units/UnitRegistry.cs` | modify | Expose `BuiltinCategories` (delegates to catalog) and `UserDefinedNames` |
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | modify | Assert category grouping (length/mass/.../electrical/angle present, members correct) |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modify | Assert `BuiltinCategories` non-empty and `UserDefinedNames` reflects registrations |

#### Design
`units.tsv` already groups units under `# <category>` comment lines (e.g. `# length (SI base: m)`). `UnitCatalog.ParseEmbedded` currently `continue`s on any `#` line. Capture the **first word** after `#` as the current category and attach following rows to it. Expose:
```csharp
// UnitCatalog.cs — ordered (category, members) in file order, so the listing
// matches the spec §6 grouping (length, mass, time, …, electrical, angle).
public static ImmutableArray<(string Category, ImmutableArray<string> Members)> Categories { get; }
```
Parsing rule: a comment line whose first token after `#` is a known category word starts a new group; comment lines that are pure prose (continuation notes) are ignored. **Decision (robustness):** treat the first `#` line *immediately preceding a run of data rows* as that run's category label, taking the first whitespace-delimited word (so `# length (SI base: m)` → `length`, `# speed (atomic; …)` → `speed`). Header/explanatory comment blocks that are not followed by data before the next `#` block are naturally skipped because their members list would be empty — drop empty categories.

```csharp
// UnitRegistry.cs
/// <summary>Built-in unit categories and their members, in catalog order (spec §6).</summary>
public IEnumerable<(string Category, IReadOnlyList<string> Members)> BuiltinCategories =>
    UnitCatalog.Categories.Select(c => (c.Category, (IReadOnlyList<string>)c.Members));

/// <summary>User-defined unit names registered via `unit NAME = …`, in name order.</summary>
public IEnumerable<string> UserDefinedNames =>
    _userDefined.Keys.OrderBy(n => n, StringComparer.Ordinal);
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Categories_IncludeSpecGroups_WithMembers()
{
    var cats = UnitCatalog.Categories.ToDictionary(c => c.Category, c => c.Members);
    Assert.Contains("length", cats.Keys);
    Assert.Contains("m", cats["length"]);
    Assert.Contains("electrical", cats.Keys);
    Assert.Contains("Ohm", cats["electrical"]);
}

[Fact]
public void Categories_DropsEmptyAndProseOnlyComments() =>
    Assert.All(UnitCatalog.Categories, c => Assert.NotEmpty(c.Members));

[Fact]
public void UserDefinedNames_ReflectsRegistrations()
{
    var r = new UnitRegistry();
    Assert.Empty(r.UserDefinedNames);
    r.RegisterUnit("foo", new UnitDimension(1, 0, 0, 0, 0, 0, 0, 0, 0, 2m, 0m, "foo"));
    Assert.Contains("foo", r.UserDefinedNames);
}
```

#### Impact on Existing Tests
- `UnitCatalogTests` / `UnitRegistryTests` — additive only; existing assertions on `Resolve`, `Names`, `NormalizeDisplayName` are untouched. Confirm the new `#`-parsing logic does not change `Units`/`Derived` (it must not — only an additional `Categories` map is built from the same row stream).

---

### Step 5: Surface units through the Session and add the `:units` REPL command
**Rationale:** The user-facing seam. Depends on Step 4's data and follows the established `:vars` pattern (Session property → `ReplCommands` renderer). Last functional piece; help text and dispatch wired here.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add `UnitCategories` and `UserDefinedUnits` properties over `_units` |
| `src/Calc.Repl/ReplCommands.cs` | modify | Add `:units` dispatch + `RenderUnits`; list `:units` in `:help` |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modify | Add `:units` listing, user-unit listing, and `:help`-includes-`:units` cases |

#### Current Code (ReplCommands.cs:36-52 dispatch, 115-135 help)
```csharp
return name switch
{
    ":quit" => CommandOutcome.Quit(),
    ":help" => CommandOutcome.Ok(HelpText()),
    ":vars" => CommandOutcome.Ok(RenderVars(session)),
    ...
};
```

#### New Code
```csharp
return name switch
{
    ":quit" => CommandOutcome.Quit(),
    ":help" => CommandOutcome.Ok(HelpText()),
    ":vars" => CommandOutcome.Ok(RenderVars(session)),
    ":units" => CommandOutcome.Ok(RenderUnits(session)),
    ...
};
```
```csharp
// Render :units per the task: built-in categories with their members, then any
// user-defined units, in the :vars rendering style (2-space indent, aligned).
private static string RenderUnits(Session session)
{
    var sb = new StringBuilder();
    var first = true;
    foreach (var (category, members) in session.UnitCategories)
    {
        if (!first) sb.Append('\n');
        first = false;
        sb.Append("  ").Append(category).Append(": ").Append(string.Join(", ", members));
    }

    var userUnits = session.UserDefinedUnits;
    if (userUnits.Count > 0)
    {
        sb.Append('\n').Append("  user-defined: ").Append(string.Join(", ", userUnits));
    }

    return sb.ToString();
}
```
Add to `HelpText()` (after the `:info` line):
```
  :units           list built-in unit categories and any user-defined units
```

New Session members (Session.cs):
```csharp
/// <summary>Built-in unit categories and their members (spec §6), backing `:units`.</summary>
public IReadOnlyList<(string Category, IReadOnlyList<string> Members)> UnitCategories =>
    _units.BuiltinCategories.Select(c => (c.Category, c.Members)).ToList();

/// <summary>User-defined unit names registered in this session, in name order.</summary>
public IReadOnlyList<string> UserDefinedUnits => _units.UserDefinedNames.ToList();
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Dispatch_Units_ListsBuiltinCategories()
{
    var outcome = ReplCommands.Dispatch(":units", new Session());
    Assert.False(outcome.Exit);
    Assert.Contains("length", outcome.Output);
    Assert.Contains("Ohm", outcome.Output);     // electrical category member
}

[Fact]
public void Dispatch_Units_ListsUserDefinedAfterBuiltins()
{
    var s = new Session();
    s.Evaluate("unit foo = 2 m");
    var outcome = ReplCommands.Dispatch(":units", s);
    Assert.Contains("user-defined", outcome.Output);
    Assert.Contains("foo", outcome.Output);
}

[Fact]
public void Dispatch_Help_ListsUnitsCommand()
{
    var outcome = ReplCommands.Dispatch(":help", new Session());
    Assert.Contains(":units", outcome.Output);
}
```

#### Impact on Existing Tests
- `Dispatch_Help_ListsCommands` (ReplCommandsTests.cs:29) — still passes; it only asserts the presence of existing commands. Add an assertion for `:units` per the DoD ("`:help` output lists the `:units` command").

---

### Step 6: Goldens, integration tests, and CHANGELOG
**Rationale:** Closes the completeness contract — the spec examples become locked golden cases, the real binary is exercised, and the changelog records the slice. Last because it depends on all behaviour being green.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a "Complex numbers with units (spec §6) — P2-012" section with the four §6 examples + the mismatch is covered separately |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` (do NOT hand-edit) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add complex-unit arithmetic, the mismatch error, and a scripted `:units` REPL transcript |
| `CHANGELOG.md` | modify | Add the P2-012 entry under `## [Unreleased] → ### Added` |

#### Golden cases to add to `docs/golden/examples.md`
```
## Complex numbers with units (spec §6) — P2-012

```calc
(3+4i) Ohm                 #=> (3+4i) Ohm
(3+4i) Ohm + (1+2i) Ohm    #=> (4+6i) Ohm
(3+4i) Ohm * (2 A)         #=> (6+8i) V
abs((3+4i) Ohm)            #=> 5 Ohm
```
```
Then regenerate the TSV:
```bash
python3 scripts/gen-golden.py
```
(The incompatible-unit case is an *error*, not a `#=>` value example, so it is covered by an integration test asserting stderr/exit, not a golden line. This matches how other error cases — e.g. `20 degC + 20 degC` — are tested.)

#### Integration tests to add (CliTests.cs)
```csharp
// P2-012: complex numbers with units
[Theory]
[InlineData("(3+4i) Ohm", "(3+4i) Ohm")]
[InlineData("(3+4i) Ohm + (1+2i) Ohm", "(4+6i) Ohm")]
[InlineData("(3+4i) Ohm * (2 A)", "(6+8i) V")]
[InlineData("abs((3+4i) Ohm)", "5 Ohm")]
public void Cli_ComplexWithUnit_PrintsExpected_Exit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
}

[Fact]
public void Cli_ComplexUnitMismatch_ErrorsExit3()
{
    var result = RunCli("-e", "(3+4i) Ohm + (1+2i) V");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unit-mismatch]", result.Stderr);
}

[Fact]
public void Cli_Repl_UnitsCommand_ListsCategories_Exit0()
{
    var result = RunCliWithStdin(":units\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("length", result.Stdout);
    Assert.Contains("Ohm", result.Stdout);
}

[Fact]
public void Cli_Repl_UnitsCommand_ShowsUserDefined_Exit0()
{
    var result = RunCliWithStdin("unit foo = 2 m\n:units\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("foo", result.Stdout);
}

[Fact]
public void Cli_Help_DocumentsUnitsCommand()
{
    var result = RunCli("--help");
    Assert.Contains(":units", result.Stdout);
}
```
(Confirm the exact error-kind slug rendered by `ErrorFormatter` is `unit-mismatch` — matches the existing `Cli_...UnitMismatch` tests at CliTests.cs:1476.)

#### CHANGELOG entry
```markdown
- **Complex numbers with units and the `:units` REPL command (P2-012).** A `ComplexValue` can now carry a `UnitDimension`: `(3+4i) Ohm` attaches the unit to the whole number and prints parenthesized. Complex `+`/`-`/`*`/`/` combine the complex and unit channels simultaneously — addition/subtraction require compatible dimensions (`(3+4i) Ohm + (1+2i) Ohm` → `(4+6i) Ohm`; `(3+4i) Ohm + (1+2i) V` raises `Error[unit-mismatch]`), and multiplication/division combine dimensions with derived-unit normalization (`(3+4i) Ohm * (2 A)` → `(6+8i) V`). `abs` preserves the unit (`abs((3+4i) Ohm)` → `5 Ohm`; also `abs(-5 m)` → `5 m`). The new REPL `:units` command lists built-in unit categories and any user-defined units in the `:vars` style; `:help` documents it. (P2-012)
```

#### Impact on Existing Tests
- Golden corpus freshness gate (`gen-golden.py --check`, pre-push/CI) — satisfied by regenerating the TSV after editing `examples.md`. Forgetting the regen fails CI; the plan regenerates in this step.
- No existing integration test asserts on a *bare* complex carrying a unit, so the new parenthesized output does not collide.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | `Format_Complex_RendersAndCollapses` | none | unitless cases unaffected; add new parenthesization theory |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Apply_Abs_*`, `Abs_*` property | none | dimensionless inputs unaffected; add unit-preservation cases |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | complex arithmetic tests | none | dimensionless complex unaffected; add unit + mismatch cases |
| `tests/Calc.Core.Tests/ComplexArithmeticIdentityTests.cs` | identity properties | none | operate on unitless complex; both-null unit fast path |
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | catalog assertions | none | additive `Categories` tests |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | registry assertions | none | additive `BuiltinCategories`/`UserDefinedNames` tests |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `Dispatch_Help_ListsCommands` | extend | add `:units` assertion; add `:units` dispatch tests |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | generated | regenerate | run `gen-golden.py` after editing `examples.md` |
| `tests/Calc.Integration.Tests/CliTests.cs` | — | add | complex-unit arithmetic, mismatch, `:units` transcript, `--help` |

## Risks and Edge Cases

- **Risk: additive cross-scale complex add (`(1+1i) km + (1+1i) m`).** → **Mitigation:** the `rightFactor != 1` branch in `CombineComplexUnit` pre-scales the right complex operand via `ScaleComplex` before recombining, mirroring the real path's `ScaleValue`. The common observable case (same unit, `rightFactor == 1`) uses the already-computed result with zero rework.
- **Edge case: full dimensional cancellation in complex division (`(6+8i) V / (2 A)` → `(3+4i) Ohm`, or `(4+4i) m / (2 m)` → `(2+2i)` dimensionless).** → **Handling:** `CombineMultiplicative` returns `(null, fixup)` on full cancellation and the `fixup` is folded into both components; the result then formats as a bare complex (no parens, no unit) because `value.Unit is null`. Add a golden/test for a cancelling division to lock this.
- **Edge case: zero-imaginary unit-bearing complex (`(3+0i) Ohm`).** → **Handling:** `FormatComplex` collapses to the bare real `3`, and the Step-1 `Imaginary: not 0m` guard avoids `(3) Ohm`, yielding `3 Ohm`. (Consistent with the spec's real/complex collapse rule.)
- **Edge case: complex Mod/Pow with units (`(3+4i) Ohm ^ 2`).** → **Handling:** `ComplexArithmetic` raises `Error[domain]` for `%`/`^` on complex *before* the unit helper runs, so the existing domain error is preserved and units never enter the picture. No change needed; add a test asserting the domain error still fires with a unit present.
- **Edge case: `withUnit`/`=>` on complex.** → **Handling:** out of scope and unchanged — `EvaluateWithUnit` (Evaluator.cs:231) and `EvaluateUnitConversion` (Evaluator.cs:281) still reject `ComplexValue` with `Error[type]`. The spec attaches units to complex via *postfix attachment* (`(3+4i) Ohm`), which goes through `EvaluateUnitAttachment` and already works. Confirm a test asserts `(3+4i) => Ohm` still errors `Error[type]` (no regression).
- **Risk: `:units` category parsing fragility** (a future `units.tsv` prose comment misread as a category). → **Mitigation:** drop categories whose member list is empty, and take only the first word after `#`; add a test (`Categories_DropsEmptyAndProseOnlyComments`) asserting every emitted category has ≥1 member.
- **Risk: golden corpus staleness gate.** → **Mitigation:** Step 6 regenerates `golden-examples.tsv` via `gen-golden.py`; `ci-local.sh` runs `--check`.
- **Boundary:** all Core changes (formatter, abs, evaluator, catalog, registry, session) stay in `Calc.Core` with zero I/O; `UnitCatalog` continues reading only the embedded manifest resource (no filesystem). `:units` rendering lives in `Calc.Repl` and reaches data only through `Session` — the one-way boundary holds.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "(3+4i) Ohm"                 # => (3+4i) Ohm
dotnet run --project src/Calc.Cli -- -e "(3+4i) Ohm + (1+2i) Ohm"    # => (4+6i) Ohm
dotnet run --project src/Calc.Cli -- -e "(3+4i) Ohm * (2 A)"         # => (6+8i) V
dotnet run --project src/Calc.Cli -- -e "abs((3+4i) Ohm)"            # => 5 Ohm
printf ':units\n' | dotnet run --project src/Calc.Cli -- --repl      # lists unit categories
```
