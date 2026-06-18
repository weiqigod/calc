# Implementation Plan: P4-004

## Overview
Implement JSON Shape 1 — the `{"vars": {...}}` seed format — in `Calc.IO/JsonPipeline`, attaching each entry's declared unit (e.g. `g` = `9.80665 m/s^2`) by reusing the Core unit-parsing/`withUnit` semantics, rendering units in the `:load` binding summary, and mapping malformed-JSON failures to a new `Error[json-parse] at line N: ...` `CalcError`.

## Task Details
- **ID:** P4-004
- **Title:** JSON import: vars-seed shape with unit attachment and json-parse errors
- **Phase:** P4: I/O, Batch, and Data Import
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P4-001 | CSV import / `:load` | done |
| P4-003 | JSON import (Shapes 2/3/4) | done |

## Key Architectural Decisions

1. **Unit attachment reuses the exact `withUnit` semantics via a new Core helper.**
   `Calc.Core` owns all unit parsing; `Calc.IO` must stay thin and must not duplicate unit logic. A new `public static class UnitValueOps` in `Calc.Core.Evaluation` exposes `AttachUnit(CalcValue value, string unitText, UnitRegistry units)` which lexes the unit string, parses it through the existing `Parser.ParseUnitExpression()` path (same `ParseUnitExpr`/`ParseUnitAtom` that backs `withUnit`, including `UnknownUnit` did-you-mean), folds it with the same logic as `Evaluator.BuildUnitDimension`, applies `NormalizeDisplayName`, and stamps the dimension onto the value via `value with { Unit = ... }`. This is the literal `withUnit` path, so behaviour matches `withUnit g 1` exactly.
   - **Why a helper, not Option B (synthesize-and-evaluate `withUnit` source text):** Option B requires string-building a calc program and routing arrays through it, which is fragile for vectors. The helper is a direct, testable Core API.
   - **Reuse without a 4th fold copy:** add `public UnitExpr ParseUnitExpression()` to `Parser` (parses one `UnitExpr`, expects EOF) and a shared fold. The evaluator's `BuildUnitDimension` and parser's `ComputeUnitDefinitionDimension` already duplicate the fold; this plan does NOT refactor those (out of scope, higher blast radius). Instead `UnitValueOps.AttachUnit` calls `ParseUnitExpression()` then folds via a small shared static `UnitFold.Build(UnitExpr, UnitRegistry)`, and (optionally, only if low-risk) points the existing two copies at it. Decision: keep the existing two copies untouched to minimise blast radius; `UnitFold.Build` is new and used only by the helper.

2. **`UnitRegistry` source for vars-seed: a fresh built-in registry.** Spec §11 declares only standard units in data files; user-defined units cannot appear in a JSON file. `JsonPipeline.Process` gains an optional `UnitRegistry? units = null` parameter defaulting to `new UnitRegistry()`. This keeps `DataImporter`/`ScriptLoader` changes to zero (they call the default overload). No need to thread the session's registry.

3. **`json-parse` error is thrown as a `CalcError` from inside `JsonPipeline.Process`.** `ScriptCommands.Load` already wraps the load in `catch (CalcError)` and renders via `ErrorFormatter.Format` to the stderr channel; a raw `System.Text.Json.JsonException` would escape uncaught. So `Process` wraps `JsonDocument.Parse` and translates `JsonException` → `CalcError(ErrorKind.JsonParse, SourceSpan.None, "at line N: <detail>", hint)`. With `SourceSpan.None` (Line 0) `ErrorFormatter` emits no location prefix, so the message string itself carries `at line N: ...` — exactly the spec wording. No REPL change needed.

4. **Unit rendering lives in `ImportedBinding.Descriptor`.** The `:load` summary renderer (`ScriptCommands.FormatLoadResult`) builds `"{Name} ({Descriptor})"` per binding — no signature change. `Descriptor` is extended so a value that *carries a unit* renders its formatted value+unit (`9.80665 m/s^2`) via the public `ValueFormatter.Format`; dimensionless scalars stay `"scalar"`, vectors stay `"vector, N values"`. This keeps Shape 2/3/4 output unchanged (regression-safe) and makes vars-seed scalars show units.

5. **Unknown unit in a vars entry rethrows `UnknownUnit`** (aborts the load), matching `withUnit zorp`. Malformed-but-present entries (missing `value`, nested object, etc.) are skipped with a warning. Empty `vars` → 0 bindings, 0 warnings.

## Implementation Steps

### Step 1: Add `ErrorKind.JsonParse`
**Rationale:** Leaf enum value with zero existing callers; unblocks the error-mapping and the kebab-token test. Smallest possible blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add `JsonParse` member after `CsvParse` |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Add a `KindToken(JsonParse) == "json-parse"` assertion (find existing kebab-token test) |

#### Current Code
```csharp
    CsvParse,
}
```

#### New Code
```csharp
    CsvParse,

    /// <summary>A JSON data file that is not syntactically valid JSON during
    /// <c>load</c>. Renders as <c>json-parse</c> (spec §11). Carries the offending
    /// 1-based line number and a trailing-comma hint in its message.</summary>
    JsonParse,
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void KindToken_JsonParse_RendersKebab()
{
    Assert.Equal("json-parse", ErrorFormatter.KindToken(ErrorKind.JsonParse));
}
```
(If an existing `[Theory]` enumerates kinds → tokens, add the `JsonParse → "json-parse"` row instead.)

#### Impact on Existing Tests
- No existing tests break (additive enum value; the kebab converter is generic).

---

### Step 2: Add the unit-parsing Core API (`UnitValueOps.AttachUnit`)
**Rationale:** Pure `Calc.Core` addition with no existing caller; must exist before `JsonPipeline` can attach units. Keeps `Calc.IO` free of unit logic (boundary).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Add `public UnitExpr ParseUnitExpression()` wrapping the existing private `ParseUnitExpr()` and asserting EOF |
| `src/Calc.Core/Units/UnitFold.cs` | create | `public static class UnitFold { public static UnitDimension Build(UnitExpr, UnitRegistry); }` — same fold logic as `Evaluator.BuildUnitDimension` |
| `src/Calc.Core/Evaluation/UnitValueOps.cs` | create | `public static class UnitValueOps { public static CalcValue AttachUnit(CalcValue value, string unitText, UnitRegistry units); }` |
| `tests/Calc.Core.Tests/UnitValueOpsTests.cs` | create | Unit-attachment + error tests |

#### New Code (signatures + bodies)
```csharp
// src/Calc.Core/Parsing/Parser.cs (new public method)
/// <summary>
/// Parses a single standalone unit expression (e.g. "m/s^2") from the token stream
/// and requires EOF afterwards. Used by callers (data import) that need the same
/// unit-resolution path that backs `withUnit` without a surrounding expression.
/// </summary>
/// <exception cref="CalcError">UnknownUnit (unregistered atom) or Parse (malformed).</exception>
public UnitExpr ParseUnitExpression()
{
    var expr = ParseUnitExpr();
    if (Current.Kind != TokenKind.Eof)
    {
        throw new CalcError(ErrorKind.Parse, Current.Span, "unexpected trailing input after unit");
    }
    return expr;
}
```

```csharp
// src/Calc.Core/Units/UnitFold.cs (new)
namespace Calc.Core.Units;

using Calc.Core.Ast; // UnitExpr/UnitFactor

/// <summary>
/// Folds a parsed <see cref="UnitExpr"/> factor list into a single
/// <see cref="UnitDimension"/>, mirroring the evaluator's `withUnit` fold
/// (engineering §5.5). DisplayName is taken verbatim from the UnitExpr.
/// </summary>
public static class UnitFold
{
    public static UnitDimension Build(UnitExpr unitExpr, UnitRegistry units)
    {
        // Single atomic +1 factor: preserve any offset (degC/degF/K). Same special
        // case as Evaluator.BuildUnitDimension.
        if (unitExpr.Factors is [{ Exponent: 1 } only])
        {
            var resolved = units.Resolve(only.Name)!.Value;
            return resolved with { DisplayName = unitExpr.DisplayName };
        }

        UnitDimension? acc = null;
        foreach (var factor in unitExpr.Factors)
        {
            var base_ = units.Resolve(factor.Name)!.Value;
            var raised = base_.Pow(System.Math.Abs(factor.Exponent));
            var sign = factor.Exponent < 0 ? -1 : 1;
            acc = acc is null
                ? (sign > 0
                    ? raised
                    : new UnitDimension(0, 0, 0, 0, 0, 0, 0, 0, 0, 1m, 0m, null).Combine(raised, -1))
                : acc.Value.Combine(raised, sign);
        }

        return acc!.Value with { DisplayName = unitExpr.DisplayName };
    }
}
```

```csharp
// src/Calc.Core/Evaluation/UnitValueOps.cs (new)
namespace Calc.Core.Evaluation;

using Calc.Core.Errors;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

/// <summary>
/// Stamps a declared unit (parsed from text) onto a dimensionless value, reusing
/// the same lexer→unit-parser→fold→normalize path that backs `withUnit`. Used by
/// data import (spec §11 vars-seed). Scalars, integers, and vectors are supported;
/// the unit applies to the whole value.
/// </summary>
public static class UnitValueOps
{
    /// <summary>
    /// Returns <paramref name="value"/> with the dimension parsed from
    /// <paramref name="unitText"/> attached (DisplayName normalized to a canonical
    /// derived unit when one matches, else the verbatim spelling).
    /// </summary>
    /// <exception cref="CalcError">UnknownUnit or Parse for a bad unit string.</exception>
    public static CalcValue AttachUnit(CalcValue value, string unitText, UnitRegistry units)
    {
        var tokens = new Lexer(unitText).Tokenize();
        var expr = new Parser(tokens, units).ParseUnitExpression();
        var dimension = UnitFold.Build(expr, units);
        var displayName = units.NormalizeDisplayName(dimension) ?? dimension.DisplayName;
        return value with { Unit = dimension with { DisplayName = displayName } };
    }
}
```
(Confirm `Lexer` ctor + `Tokenize()` names during RED; mirror how `Session.Evaluate` builds tokens at `Session.cs:129` — `new Parser(tokens, _units)`.)

#### Tests to Write FIRST (RED phase)
```csharp
public class UnitValueOpsTests
{
    private static readonly UnitRegistry Reg = new();

    [Fact]
    public void AttachUnit_SimpleUnit_StampsDimensionAndDisplay()
    {
        var v = UnitValueOps.AttachUnit(new ScalarValue(2.5m, IsFloat: true), "s", Reg);
        Assert.Equal("s", Assert.IsType<ScalarValue>(v).Unit!.Value.DisplayName);
    }

    [Fact]
    public void AttachUnit_CompoundUnit_StampsCompoundDisplay()
    {
        var v = UnitValueOps.AttachUnit(new ScalarValue(9.80665m, IsFloat: true), "m/s^2", Reg);
        Assert.Equal("m/s^2", v.Unit!.Value.DisplayName);
    }

    [Fact]
    public void AttachUnit_DerivedUnit_NormalizesDisplayName()
    {
        // kg*m/s^2 → N (NormalizeDisplayName), matching withUnit.
        var v = UnitValueOps.AttachUnit(new ScalarValue(1m, IsFloat: true), "kg*m/s^2", Reg);
        Assert.Equal("N", v.Unit!.Value.DisplayName);
    }

    [Fact]
    public void AttachUnit_Vector_StampsSharedUnit()
    {
        var vec = new VectorValue(ImmutableArray.Create<CalcValue>(
            new ScalarValue(1.2m, IsFloat: true), new ScalarValue(3.4m, IsFloat: true)));
        var v = UnitValueOps.AttachUnit(vec, "s", Reg);
        Assert.Equal("s", v.Unit!.Value.DisplayName);
    }

    [Fact]
    public void AttachUnit_UnknownUnit_ThrowsUnknownUnit()
    {
        var ex = Assert.Throws<CalcError>(() =>
            UnitValueOps.AttachUnit(new ScalarValue(1m, IsFloat: true), "zorp", Reg));
        Assert.Equal(ErrorKind.UnknownUnit, ex.Kind);
    }

    [Fact]
    public void AttachUnit_MalformedUnit_ThrowsParse()
    {
        var ex = Assert.Throws<CalcError>(() =>
            UnitValueOps.AttachUnit(new ScalarValue(1m, IsFloat: true), "m/", Reg));
        Assert.Equal(ErrorKind.Parse, ex.Kind);
    }
}
```

#### Impact on Existing Tests
- None. New types, no existing caller. `ParseUnitExpression` is additive on `Parser`.

---

### Step 3: Make `ImportedBinding.Descriptor` unit-aware
**Rationale:** Localized to one IO type; reuses existing public `ValueFormatter.Format`; only affects values that carry a unit, so all existing Shape 2/3/4 descriptors are unchanged.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/ImportedBinding.cs` | modify | Add unit-bearing scalar/integer arms before the dimensionless arms |
| `tests/Calc.IO.Tests/ImportedBindingTests.cs` | modify | Add unit-bearing descriptor cases + dimensionless regression guards |

#### Current Code
```csharp
    public string Descriptor => Value switch
    {
        VectorValue v => $"vector, {v.Elements.Length} values",
        MatrixValue m => $"matrix, {m.Rows}×{m.Cols}",
        ComplexValue => "complex",
        BooleanValue => "boolean",
        ScalarValue => "scalar",
        IntegerValue => "scalar",
        _ => "value",
    };
```

#### New Code
```csharp
    public string Descriptor => Value switch
    {
        VectorValue v => $"vector, {v.Elements.Length} values",
        MatrixValue m => $"matrix, {m.Rows}×{m.Cols}",
        ComplexValue => "complex",
        BooleanValue => "boolean",
        // A scalar/integer that carries a unit renders its full value+unit
        // (spec §11 vars-seed summary: "g (9.80665 m/s^2)").
        ScalarValue { Unit: not null } => Calc.Core.Evaluation.ValueFormatter.Format(Value),
        IntegerValue { Unit: not null } => Calc.Core.Evaluation.ValueFormatter.Format(Value),
        ScalarValue => "scalar",
        IntegerValue => "scalar",
        _ => "value",
    };
```
Note: vectors keep `"vector, N values"` even when unit-bearing (matches the spec example where `samples` happens to be unitless; a unit-bearing vector still summarises by shape, not value).

#### Tests to Write FIRST (RED phase)
```csharp
// Use UnitValueOps to build unit-bearing values so the test exercises the real path.
[Fact]
public void Descriptor_ScalarWithUnit_RendersValueAndUnit()
{
    var v = UnitValueOps.AttachUnit(new ScalarValue(9.80665m, IsFloat: true), "m/s^2", new UnitRegistry());
    Assert.Equal("9.80665 m/s^2", new ImportedBinding("g", v).Descriptor);
}

[Fact]
public void Descriptor_ScalarWithSimpleUnit_RendersValueAndUnit()
{
    var v = UnitValueOps.AttachUnit(new ScalarValue(2.5m, IsFloat: true), "s", new UnitRegistry());
    Assert.Equal("2.5 s", new ImportedBinding("t", v).Descriptor);
}

[Fact]
public void Descriptor_DimensionlessScalar_StillScalar()
{
    Assert.Equal("scalar", new ImportedBinding("x", new ScalarValue(1m, IsFloat: true)).Descriptor);
}

[Fact]
public void Descriptor_UnitBearingVector_StillVectorShape()
{
    var vec = UnitValueOps.AttachUnit(
        new VectorValue(ImmutableArray.Create<CalcValue>(
            new ScalarValue(1m, IsFloat: true), new ScalarValue(2m, IsFloat: true), new ScalarValue(3m, IsFloat: true))),
        "s", new UnitRegistry());
    Assert.Equal("vector, 3 values", new ImportedBinding("xs", vec).Descriptor);
}
```

#### Impact on Existing Tests
- `tests/Calc.Golden.Tests/JsonLoadGoldenTests.cs::Golden_ConfigJson_FourBindings` — `gravity` is a dimensionless scalar → still `"scalar"`. No change (now a regression guard).
- Existing `ImportedBindingTests` dimensionless cases — unchanged.

---

### Step 4: Implement vars-seed Shape 1 + JsonException mapping in `JsonPipeline`
**Rationale:** The core feature; depends on Steps 1–3. Replaces the deferred `vars` seam and adds the parse-error wrap.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.IO/JsonPipeline.cs` | modify | Wrap `JsonDocument.Parse` → `CalcError(JsonParse)`; add `units` param; replace `vars` seam with `ProcessVarsFormat` |
| `tests/Calc.IO.Tests/JsonPipelineTests.cs` | modify | Replace the deferred-seam test with vars-seed + json-parse tests (see Step 6 for the deletion) |

#### Current Code
```csharp
public static JsonParseResult Process(string text, string fileStem = "file")
{
    using var doc = JsonDocument.Parse(text);
    var root = doc.RootElement;
    ...
}

private static JsonParseResult ProcessObject(JsonElement root)
{
    // Shape 1 seam: {"vars":{...}} — deferred to P4-004.
    if (root.TryGetProperty("vars", out _))
    {
        return WholeFileSkip("skipped vars-seed JSON (not yet supported)");
    }
    return ProcessPlainObject(root);
}
```

#### New Code
```csharp
public static JsonParseResult Process(string text, string fileStem = "file", UnitRegistry? units = null)
{
    JsonDocument doc;
    try
    {
        doc = JsonDocument.Parse(text);
    }
    catch (JsonException ex)
    {
        // JsonException.LineNumber is 0-based and null when the position is unknown.
        var line = (ex.LineNumber ?? 0) + 1;
        throw new CalcError(
            Calc.Core.Errors.ErrorKind.JsonParse,
            Calc.Core.Ast.SourceSpan.None,
            $"at line {line}: invalid JSON",
            hint: "check for trailing commas or missing values");
    }

    using (doc)
    {
        var root = doc.RootElement;
        return root.ValueKind switch
        {
            JsonValueKind.Object => ProcessObject(root, units ?? new UnitRegistry()),
            JsonValueKind.Array => ProcessArray(root, fileStem),
            _ => WholeFileSkip("skipped JSON: top-level value is not an object or array"),
        };
    }
}

private static JsonParseResult ProcessObject(JsonElement root, UnitRegistry units)
{
    // Shape 1: {"vars":{...}} seed format (spec §11) — the only shape that attaches units.
    if (root.TryGetProperty("vars", out var vars) && vars.ValueKind == JsonValueKind.Object)
    {
        return ProcessVarsFormat(vars, units);
    }
    // Shape 2: plain object.
    return ProcessPlainObject(root);
}

// Shape 1: each entry is {value, optional unit}. Values map via the existing
// TryMapValue path; a declared "unit" string is attached via UnitValueOps (the
// withUnit path). Entries without a usable "value", or with a bad shape, are
// skipped with a warning. An unknown/malformed unit aborts the load (UnknownUnit/
// Parse propagate) — matching `withUnit`.
private static JsonParseResult ProcessVarsFormat(JsonElement vars, UnitRegistry units)
{
    var bindings = ImmutableArray.CreateBuilder<ImportedBinding>();
    var warnings = ImmutableArray.CreateBuilder<string>();

    foreach (var prop in vars.EnumerateObject())
    {
        if (prop.Value.ValueKind != JsonValueKind.Object
            || !prop.Value.TryGetProperty("value", out var valueEl))
        {
            warnings.Add($"skipped var '{prop.Name}': expected an object with a 'value' key");
            continue;
        }

        if (!TryMapValue(valueEl, out var mapped, out var skipReason))
        {
            warnings.Add($"skipped var '{prop.Name}': {skipReason}");
            continue;
        }

        var value = mapped!;
        if (prop.Value.TryGetProperty("unit", out var unitEl)
            && unitEl.ValueKind == JsonValueKind.String)
        {
            // Propagates UnknownUnit / Parse (aborts the load), matching withUnit.
            value = Calc.Core.Evaluation.UnitValueOps.AttachUnit(value, unitEl.GetString()!, units);
        }

        bindings.Add(new ImportedBinding(prop.Name, value));
    }

    return new JsonParseResult(bindings.ToImmutable(), warnings.ToImmutable());
}
```
Add `using Calc.Core.Units;` (and `Calc.Core.Errors`/`Calc.Core.Ast` qualifiers as needed) at the top of `JsonPipeline.cs`. The `JsonException` `using System.Text.Json;` is already present.

> Note on the parse-error detail string: `JsonException.Message` is verbose and culture-variant (e.g. "']' is an invalid start of a value..."). The spec example reads `unexpected token ']'`, but reproducing STJ's exact token text is brittle. Decision: use a stable generic detail (`invalid JSON`) plus the line number and the trailing-comma hint; tests assert on `Error[json-parse]`, `at line `, and the hint — not the STJ sentence. If the spec golden requires the literal `unexpected token ']'`, it is documented prose, not an auto-extracted `#=>` golden (see "Golden corpus" below), so this does not break the corpus check.

#### Tests to Write FIRST (RED phase)
```csharp
private static readonly UnitRegistry Reg = new();

[Fact]
public void Process_VarsSeed_ScalarWithUnit_AttachesUnit()
{
    var r = JsonPipeline.Process("{\"vars\":{\"g\":{\"value\":9.80665,\"unit\":\"m/s^2\"}}}", units: Reg);
    Assert.Single(r.Bindings);
    Assert.Equal("g", r.Bindings[0].Name);
    Assert.Equal("m/s^2", r.Bindings[0].Value.Unit!.Value.DisplayName);
}

[Fact]
public void Process_VarsSeed_NoUnit_IsDimensionless()
{
    var r = JsonPipeline.Process("{\"vars\":{\"n\":{\"value\":5}}}", units: Reg);
    Assert.Single(r.Bindings);
    Assert.Null(r.Bindings[0].Value.Unit);
}

[Fact]
public void Process_VarsSeed_ArrayValue_IsVector()
{
    var r = JsonPipeline.Process("{\"vars\":{\"samples\":{\"value\":[1.2,3.4,5.6]}}}", units: Reg);
    var vec = Assert.IsType<VectorValue>(r.Bindings[0].Value);
    Assert.Equal(3, vec.Elements.Length);
    Assert.Null(vec.Unit);
}

[Fact]
public void Process_VarsSeed_ArrayValueWithUnit_IsUnitBearingVector()
{
    var r = JsonPipeline.Process("{\"vars\":{\"xs\":{\"value\":[1,2],\"unit\":\"s\"}}}", units: Reg);
    Assert.Equal("s", Assert.IsType<VectorValue>(r.Bindings[0].Value).Unit!.Value.DisplayName);
}

[Fact]
public void Process_VarsSeed_IntegerWithUnit_AttachesUnit()
{
    var r = JsonPipeline.Process("{\"vars\":{\"d\":{\"value\":3,\"unit\":\"m\"}}}", units: Reg);
    Assert.Equal("m", r.Bindings[0].Value.Unit!.Value.DisplayName);
}

[Fact]
public void Process_VarsSeed_FullExample_ThreeBindings()
{
    var r = JsonPipeline.Process(
        "{\"vars\":{\"g\":{\"value\":9.80665,\"unit\":\"m/s^2\"}," +
        "\"t\":{\"value\":2.5,\"unit\":\"s\"}," +
        "\"samples\":{\"value\":[1.2,3.4,5.6]}}}", units: Reg);
    Assert.Equal(3, r.Bindings.Length);
    Assert.Equal(new[] { "g", "t", "samples" }, r.Bindings.Select(b => b.Name).ToArray());
    Assert.Equal("9.80665 m/s^2", r.Bindings[0].Descriptor);
    Assert.Equal("2.5 s", r.Bindings[1].Descriptor);
    Assert.Equal("vector, 3 values", r.Bindings[2].Descriptor);
}

[Fact]
public void Process_VarsSeed_Empty_NoBindingsNoWarnings()
{
    var r = JsonPipeline.Process("{\"vars\":{}}", units: Reg);
    Assert.Empty(r.Bindings);
    Assert.Empty(r.Warnings);
}

[Fact]
public void Process_VarsSeed_EntryWithoutValueKey_SkippedWithWarning()
{
    var r = JsonPipeline.Process("{\"vars\":{\"bad\":{\"unit\":\"m\"}}}", units: Reg);
    Assert.Empty(r.Bindings);
    Assert.Single(r.Warnings);
}

[Fact]
public void Process_VarsSeed_UnknownUnit_Throws()
{
    var ex = Assert.Throws<CalcError>(() =>
        JsonPipeline.Process("{\"vars\":{\"g\":{\"value\":1,\"unit\":\"zorp\"}}}", units: Reg));
    Assert.Equal(ErrorKind.UnknownUnit, ex.Kind);
}

[Fact]
public void Process_PlainObject_DoesNotAttachUnits()
{
    // Behavior 5: same data as a plain object → no units.
    var r = JsonPipeline.Process("{\"g\":9.80665}");
    Assert.Null(r.Bindings[0].Value.Unit);
}

[Fact]
public void Process_MalformedJson_ThrowsJsonParse()
{
    var ex = Assert.Throws<CalcError>(() => JsonPipeline.Process("{\n  \"a\": 1,\n]"));
    Assert.Equal(ErrorKind.JsonParse, ex.Kind);
    Assert.StartsWith("at line ", ex.Message);
    Assert.Contains("trailing commas", ex.Hint);
}
```
(`CalcError`/`ErrorKind` require `using Calc.Core.Errors;` in the test file.)

#### Impact on Existing Tests
- `Process_VarsKey_SkippedDeferred` (`JsonPipelineTests.cs:351-359`) — **breaks**: `{"vars":...}` now produces a binding, not a "not yet supported" warning. Removed/replaced in Step 6.
- All other `JsonPipeline.Process(...)` call sites use the 2-arg overload and are source-compatible (the new param is optional).

---

### Step 5: Fixtures, golden test, integration test
**Rationale:** Verification layer; almost entirely additive. Proves the observable end-to-end through the real binary.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `testdata/params.json` | create | Spec §11 vars-seed fixture |
| `testdata/bad.json` | create | Malformed JSON fixture for the json-parse integration case |
| `tests/Calc.Golden.Tests/JsonLoadGoldenTests.cs` | modify | Add params.json summary golden + `g` value golden |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add vars-seed `:load` REPL test + bad.json json-parse test |

#### New fixtures
`testdata/params.json` (matches the spec §11 example exactly):
```json
{
  "vars": {
    "g": { "value": 9.80665, "unit": "m/s^2" },
    "t": { "value": 2.5, "unit": "s" },
    "samples": { "value": [1.2, 3.4, 5.6] }
  }
}
```

`testdata/bad.json` (a `]` where a `}` is expected, with a trailing comma — lands the parse error a few lines in):
```json
{
  "vars": {
    "g": { "value": 9.80665, "unit": "m/s^2" },
  ]
}
```

#### Golden tests (hand-written; gen-golden.py cannot produce file-fixture JSON)
```csharp
// In JsonLoadGoldenTests.cs
[Fact]
public void Golden_ParamsJson_VarsSeed_SummaryWithUnits()
{
    var (loader, session) = BuildSession();
    var result = loader.Load(FixturePath("params.json"), session);

    Assert.True(result.Succeeded);
    Assert.True(result.IsBindingLoad);
    Assert.Equal(3, result.SafeBindings.Length);

    Assert.Equal("g", result.SafeBindings[0].Name);
    Assert.Equal("9.80665 m/s^2", result.SafeBindings[0].Descriptor);
    Assert.Equal("t", result.SafeBindings[1].Name);
    Assert.Equal("2.5 s", result.SafeBindings[1].Descriptor);
    Assert.Equal("samples", result.SafeBindings[2].Name);
    Assert.Equal("vector, 3 values", result.SafeBindings[2].Descriptor);
}

[Fact]
public void Golden_ParamsJson_G_RendersWithUnit()
{
    var (loader, session) = BuildSession();
    loader.Load(FixturePath("params.json"), session);

    var r = session.Evaluate("g");
    Assert.Null(r.Error);
    Assert.Equal("9.80665 m/s^2", r.Output);
}
```

#### Integration tests (real binary; mirror the P4-003 block at CliTests.cs:2608-2639)
```csharp
[Fact]
public void Cli_Repl_LoadJson_VarsSeed_SummaryWithUnits_And_G_Exit0()
{
    var fixture = FixturePath("params.json");
    var result = RunCliWithStdin($":load {fixture}\ng\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains(
        "loaded 3 bindings: g (9.80665 m/s^2), t (2.5 s), samples (vector, 3 values)",
        result.Stdout);
    Assert.Contains("9.80665 m/s^2", result.Stdout);
}

[Fact]
public void Cli_Repl_LoadBadJson_PrintsJsonParseError_And_SessionSurvives_Exit0()
{
    var fixture = FixturePath("bad.json");
    var result = RunCliWithStdin($":load {fixture}\n2 + 2\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);                 // REPL continues after a load error
    Assert.Contains("Error[json-parse] at line", result.Stderr);
    Assert.Contains("hint: check for trailing commas", result.Stderr);
    Assert.Contains("4", result.Stdout);              // session survived
}
```

#### Impact on Existing Tests
- None broken; all additive. Verify `FixturePath` already exists in `CliTests.cs` (line 1575) and `JsonLoadGoldenTests` (line 30) — it does.

---

### Step 6: Replace the breaking test + CHANGELOG
**Rationale:** Cleanup after behaviour is green; lowest urgency.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.IO.Tests/JsonPipelineTests.cs` | modify | Delete `Process_VarsKey_SkippedDeferred` (replaced by Step 4 vars-seed tests) |
| `CHANGELOG.md` | modify | Add a P4-004 entry mirroring the P4-003 style |

#### Current Code (to delete)
```csharp
[Fact]
public void Process_VarsKey_SkippedDeferred()
{
    // {"vars":{...}} → 0 bindings + "not yet supported" warning (P4-004 seam)
    var result = JsonPipeline.Process("{\"vars\":{\"x\":1}}");
    Assert.Empty(result.Bindings);
    Assert.Single(result.Warnings);
    Assert.Contains("not yet supported", result.Warnings[0]);
}
```

#### Impact on Existing Tests
- This is the deletion itself; the Step 4 tests cover the replaced behaviour.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.IO.Tests/JsonPipelineTests.cs` | `Process_VarsKey_SkippedDeferred` | breaks (vars now produces bindings) | delete; replaced by vars-seed tests (Step 4/6) |
| `tests/Calc.IO.Tests/JsonPipelineTests.cs` | (all other `Process(...)` calls) | none | 2-arg overload still valid (optional param) |
| `src/Calc.IO/DataImporter.cs::ProcessJson` | — | none | calls default overload; unchanged |
| `src/Calc.IO/ScriptLoader.cs` (lines 156, 224) | — | none | calls `DataImporter.ProcessJson`; unchanged |
| `tests/Calc.Golden.Tests/JsonLoadGoldenTests.cs` | `Golden_ConfigJson_FourBindings` | none (now a regression guard) | dimensionless scalar stays `"scalar"` |
| `tests/Calc.IO.Tests/ImportedBindingTests.cs` | dimensionless cases | none | extended with unit cases (Step 3) |
| `src/Calc.Repl/ScriptCommands.cs::FormatLoadResult` | — | none | renders `{Name} ({Descriptor})`; no signature change |

## Risks and Edge Cases
- **Risk: `UnitRegistry` provenance on the `:load` path.** `ScriptLoader.ExecuteJson` is static with no registry. → **Mitigation:** vars-seed only needs built-in units (user units cannot appear in data files), so `Process` defaults to `new UnitRegistry()`. Zero change to `DataImporter`/`ScriptLoader`.
- **Risk: `JsonException.Message` is verbose/culture-variant; the spec shows `unexpected token ']'`.** → **Mitigation:** emit a stable `at line N: invalid JSON` + the trailing-comma hint; tests assert kind + `at line ` + hint, not the STJ sentence. The spec's literal text is documentation prose, not an auto-extracted golden.
- **Risk: a 4th copy of the unit fold drifting from the evaluator's.** → **Mitigation:** add `UnitFold.Build` as the single new copy; leave the two existing copies untouched (out of scope) to bound blast radius. A follow-up refactor to consolidate all three is flagged but not done here.
- **Edge case: `JsonException.LineNumber` is 0-based and nullable.** → **Handling:** `(ex.LineNumber ?? 0) + 1`; integration asserts on the `at line` prefix, not an exact number.
- **Edge case: integer value + unit** (`{"value":3,"unit":"m"}`). → **Handling:** `IntegerValue { Unit: not null }` arm in `Descriptor`; `AttachUnit` stamps via `with { Unit = ... }`. Tested.
- **Edge case: vars entry whose value is a nested non-`value` object, or missing `value`.** → **Handling:** skip with a warning; tested.
- **Edge case: empty `vars` object.** → **Handling:** 0 bindings, 0 warnings; tested.
- **Edge case: unknown/malformed unit in a vars entry.** → **Handling:** `UnknownUnit`/`Parse` propagate and abort the load (matches `withUnit`); tested.
- **Edge case: plain object (Shape 2) must remain unit-less (behavior 5).** → **Handling:** `ProcessPlainObject` is untouched; only `ProcessVarsFormat` attaches units; tested.
- **Risk: analyzer warnings (TreatWarningsAsErrors).** The `try`/`using(doc)` split must not leave `doc` undisposed on the happy path. → **Mitigation:** assign in `try`, then `using (doc) { ... }`. Verify `dotnet format --verify-no-changes` and no CS warnings.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (from the task YAML):
```bash
printf '{"vars":{"g":{"value":9.80665,"unit":"m/s^2"},"t":{"value":2.5,"unit":"s"},"samples":{"value":[1.2,3.4,5.6]}}}' > /tmp/params.json
printf ':load /tmp/params.json\ng\n' | dotnet run --project src/Calc.Cli -- --repl
# expect:
#   loaded 3 bindings: g (9.80665 m/s^2), t (2.5 s), samples (vector, 3 values)
#   9.80665 m/s^2
```

Golden corpus note: the spec §11 params.json example is a fenced ```json block + a fenced output block, NOT a single-line `input #=> expected`, so `scripts/gen-golden.py` does not extract it and `golden-examples.tsv` needs no edit. The golden requirement is met by the hand-written `Golden_ParamsJson_*` tests + the `testdata/params.json` fixture (same precedent as `Golden_ConfigJson_FourBindings`). Run `./scripts/gen-golden.py --check` to confirm the corpus is unaffected.
