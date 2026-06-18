# Implementation Plan: P3-017

## Overview

Make a `VectorValue` whose elements all carry the same or compatible units display the
shared unit once after the closing bracket (`[60, 85, 120] km/h`), normalising
compatible-but-different element units to the first element's unit at construction time
(`[5 m, 300 cm]` → `[5, 3] m`), and raise `ErrorKind.UnitMismatch` for incompatible
element units (`[5 m, 3 kg]`).

## Task Details
- **ID:** P3-017
- **Title:** Vector display with shared and normalised units
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-001 | Vector literals and indexing | done |

## Key Architectural Decision: Construction-time normalisation

Normalisation happens at vector **construction** (in `EvalVector`), not at display time.
The resulting `VectorValue` stores **dimensionless/normalised-magnitude elements plus a
shared `Unit` on the `VectorValue` itself**. `ValueFormatter.FormatVector` then only needs
to suppress per-element unit suffixes; `EvalIndexing` re-attaches the shared unit to the
returned element.

Rationale:
1. **Indexing stays correct and falls out for free.** Behavior 4 needs `[10 m/s, 20 m/s][1]`
   → `20 m/s`. With the shared unit on the `VectorValue` and dimensionless elements,
   `EvalIndexing` re-attaches the unit (one line). This also *fixes* a latent bug where the
   whole-vector form `let v = [10, 20] m/s; v[1]` currently returns a bare `20`.
2. **It unifies the two literal forms.** Today `[60, 85, 120] km/h` (unit stamped on the
   `VectorValue` by `EvaluateUnitAttachment`) and `[5 m, 10 m]` (units on elements) are
   represented differently. After construction normalisation both converge to "unit on
   `VectorValue`, dimensionless elements" — one representation, one display path, one
   indexing path.
3. **Scope says "display + construction normalisation"** and engineering §14.1 wants the same
   first-element normalisation reused by the deferred `sort`/stats slices (P3-018/019). A
   normalised `VectorValue` is the natural input for those.
4. **Error timing is correct.** `[5 m, 3 kg]` is a *construction* failure anchored at the
   literal span; `let v = [5 m, 3 kg]` must fail immediately, not only when printed.
5. **Precision is exact.** `300 cm → 3 m` = `300 * (0.01 / 1) = 3` (exact decimal).
   Construction-time control lets us pick the element value-type so the magnitude renders
   bare (`3`, not `3.0`).

Display-time-only was rejected: it would push unit-compatibility/conversion logic into the
formatter, re-run conversion every render, leave the stored vector with mixed-unit elements
(breaking indexing and future arithmetic), and could not surface a construction error.

## Implementation Steps

### Step 1: Suppress per-element unit suffixes in `FormatVector`

**Rationale:** Smallest, purely additive display change; the existing whole-vector form
`[60, 85, 120] km/h` already routes through this path, so it locks in the display contract
(behaviors 1 and 6) before any evaluator change.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | `FormatVector`: render elements bare when the vector carries a shared `Unit`. |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | Add `[Theory]` for shared-unit, normalised, dimensionless, and empty-with-unit vectors. |

#### Current Code
`src/Calc.Core/Evaluation/ValueFormatter.cs:84-85`
```csharp
private static string FormatVector(VectorValue value, int precision) =>
    "[" + string.Join(", ", value.Elements.Select(element => Format(element, precision))) + "]";
```

`Format` (lines 41-56) already appends `value.Unit.DisplayName` once after `FormatMagnitude`
returns, so a `VectorValue` with `Unit` set will get its suffix appended exactly once at the
top level — we only need the *elements* to render without their own suffix.

#### New Code
```csharp
private static string FormatVector(VectorValue value, int precision)
{
    // A homogeneous-unit vector carries its shared unit on the VectorValue itself
    // (set at construction in EvalVector); render each element bare so Format appends
    // the unit exactly once after the closing bracket (spec §"Vector Display"). A
    // dimensionless vector keeps the existing per-element rendering.
    var renderElement = value.Unit is null
        ? (Func<CalcValue, string>)(element => Format(element, precision))
        : element => FormatMagnitude(element, precision);
    return "[" + string.Join(", ", value.Elements.Select(renderElement)) + "]";
}
```
`FormatMagnitude` is already private in this class (line 60). After Step 2 the elements stored
in a unit-bearing vector are dimensionless (so calling `Format` on them would emit no suffix
anyway), but routing through `FormatMagnitude` is explicit and defensive.

#### Tests to Write FIRST (RED phase)
Add to `ValueFormatterTests.cs` (file already imports `Calc.Core.Units`; construct
`UnitDimension` values directly as existing scalar-unit tests do):

```csharp
[Fact]
public void Format_VectorWithSharedUnit_AppendsUnitOnce()
{
    var kmh = /* km/h dimension, DisplayName "km/h" */;
    var v = new VectorValue([new IntegerValue(60), new IntegerValue(85), new IntegerValue(120)]) { Unit = kmh };
    Assert.Equal("[60, 85, 120] km/h", ValueFormatter.Format(v));
}

[Fact]
public void Format_NormalisedUnitVector_RendersElementsBare()
{
    var metre = /* m dimension, DisplayName "m" */;
    var v = new VectorValue([new IntegerValue(5), new IntegerValue(3)]) { Unit = metre };
    Assert.Equal("[5, 3] m", ValueFormatter.Format(v));
}

[Fact]
public void Format_DimensionlessVector_HasNoUnitSuffix()
{
    var v = new VectorValue([new IntegerValue(1), new IntegerValue(2), new IntegerValue(3)]);
    Assert.Equal("[1, 2, 3]", ValueFormatter.Format(v));
}

[Fact]
public void Format_EmptyVectorWithUnit_StillShowsUnit()
{
    var metre = /* m dimension */;
    var v = new VectorValue([]) { Unit = metre };
    Assert.Equal("[] m", ValueFormatter.Format(v));
}
```

(For the exact way to obtain a `UnitDimension` with a `DisplayName` in tests, copy the idiom
used by the existing scalar-unit tests in `ValueFormatterTests.cs` — e.g. construct the
`UnitDimension` record directly with the relevant exponents/scale/`DisplayName`.)

#### Impact on Existing Tests
- `ValueFormatterTests.cs` dimensionless-vector assertions — unaffected (`Unit is null` path
  is byte-for-byte the old behaviour).
- No existing test asserts a per-element-unit vector display (grep confirms existing unit
  goldens/tests are all scalar). No break.

### Step 2: Construction-time unit normalisation in `EvalVector`

**Rationale:** The core behavior change (behaviors 2, 3, 6). Larger blast radius (touches
evaluation), so it follows the pinned display contract from Step 1.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `EvalVector` calls new `NormalizeVectorUnits`; add `NormalizeVectorUnits` and `MakeDimensionlessElement`. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add normalisation, homogeneous, dimensionless, mixed, and `UnitMismatch` tests. |

#### Current Code
`src/Calc.Core/Evaluation/Evaluator.cs:2201-2209`
```csharp
// Build a VectorValue by evaluating each element of a VectorLiteral.
private CalcValue EvalVector(VectorLiteral node, Environment env)
{
    var builder = ImmutableArray.CreateBuilder<CalcValue>(node.Elements.Length);
    foreach (var element in node.Elements)
    {
        builder.Add(Evaluate(element, env));
    }
    return new VectorValue(builder.MoveToImmutable());
}
```

Confirmed helpers available in `Evaluator`: `ToDecimal(CalcValue)` (static, line 2010),
`_units.AreDimensionsCompatible(a, b)` (used at line 339), `UnitNaming.CategoryName(dim)`
(used at lines 321, 344), the absolute-temperature `Offset != 0` block idiom
(`EvaluateUnitConversion`, lines ~329-337), and `node.Span` (via `Expr` base property).

#### New Code
```csharp
// Build a VectorValue by evaluating each element of a VectorLiteral, then normalise
// element units to the first element's unit (spec §"Vector Display").
private CalcValue EvalVector(VectorLiteral node, Environment env)
{
    var builder = ImmutableArray.CreateBuilder<CalcValue>(node.Elements.Length);
    foreach (var element in node.Elements)
    {
        builder.Add(Evaluate(element, env));
    }
    return NormalizeVectorUnits(builder.MoveToImmutable(), node.Span);
}

// Spec §"Vector Display"; engineering §14.1. When the FIRST element carries a unit,
// every element must carry a dimensionally-compatible unit; each is converted to the
// first element's unit, its magnitude stripped to dimensionless, and the shared unit
// moved onto the VectorValue. Incompatible units, mixed dimensionless/unit elements,
// or absolute-temperature units raise ErrorKind.UnitMismatch anchored at the literal.
// An empty or fully dimensionless vector is returned unchanged.
private VectorValue NormalizeVectorUnits(ImmutableArray<CalcValue> elements, SourceSpan span)
{
    if (elements.IsEmpty || elements[0].Unit is not { } shared)
    {
        // No leading unit: require ALL elements dimensionless (mixed [1, 2 m] → mismatch).
        foreach (var element in elements)
        {
            if (element.Unit is not null)
            {
                throw new CalcError(
                    ErrorKind.UnitMismatch,
                    span,
                    "vector mixes dimensionless and unit-bearing elements",
                    hint: "give every element a compatible unit, or none");
            }
        }

        return new VectorValue(elements);
    }

    // '=>'-style normalisation is purely multiplicative; an absolute-temperature scale
    // (degC/degF, Offset != 0) cannot be normalised this way (mirrors EvaluateUnitConversion).
    if (shared.Offset != 0m)
    {
        throw new CalcError(
            ErrorKind.UnitMismatch,
            span,
            $"cannot normalise a vector of absolute temperatures ({shared.DisplayName})",
            hint: "use toK, toCelsius, or toFahrenheit before building the vector");
    }

    var normalized = ImmutableArray.CreateBuilder<CalcValue>(elements.Length);
    foreach (var element in elements)
    {
        if (element.Unit is not { } eu)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                "vector mixes dimensionless and unit-bearing elements",
                hint: "give every element a compatible unit, or none");
        }

        if (eu.Offset != 0m)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"cannot normalise a vector of absolute temperatures ({eu.DisplayName})",
                hint: "use toK, toCelsius, or toFahrenheit before building the vector");
        }

        if (!_units.AreDimensionsCompatible(shared, eu))
        {
            throw new CalcError(
                ErrorKind.UnitMismatch,
                span,
                $"cannot combine {UnitNaming.CategoryName(shared)} and {UnitNaming.CategoryName(eu)} in a vector",
                hint: "all vector elements must share a compatible unit");
        }

        var magnitude = ToDecimal(element) * (eu.Scale / shared.Scale);
        normalized.Add(MakeDimensionlessElement(magnitude));
    }

    return new VectorValue(normalized.MoveToImmutable()) { Unit = shared };
}

// Produce a unit-free numeric element whose display matches an unconverted literal:
// an integral magnitude renders bare (300 cm -> 3 m displays "3", not "3.0").
private static CalcValue MakeDimensionlessElement(decimal magnitude) =>
    magnitude == Math.Truncate(magnitude) && magnitude >= long.MinValue && magnitude <= long.MaxValue
        ? new IntegerValue((long)magnitude)
        : new ScalarValue(magnitude, IsFloat: false);
```

Conversion arithmetic mirrors `EvaluateUnitConversion` exactly: `magnitude * (eu.Scale /
shared.Scale)`. The first element converts with factor 1. `cm` resolves to `Scale 0.01`
(SI prefix `c` on `m`), so `300 cm → 3 m`. Empirically confirmed by `[5 m, 300 cm][1] => m`
yielding `3.0 m` in the current build.

#### Tests to Write FIRST (RED phase)
Add to `EvaluatorTests.cs` (use the existing `Evaluate(string)` helper and
`ValueFormatter.Format(...)` assertion idiom; for errors use `Assert.Throws<CalcError>` and
assert `error.Kind`):

```csharp
[Theory]
[InlineData("[5 m, 300 cm]", "[5, 3] m")]        // normalise to first element's unit
[InlineData("[5 m, 10 m]", "[5, 10] m")]          // homogeneous, unit once
[InlineData("[60 km/h, 85 km/h]", "[60, 85] km/h")]
[InlineData("[1 m, 50 cm]", "[1, 0.5] m")]        // non-integral conversion stays "0.5"
[InlineData("[1, 2, 3]", "[1, 2, 3]")]            // dimensionless unchanged
[InlineData("[]", "[]")]                          // empty unchanged
[InlineData("[5 m]", "[5] m")]                    // single-element
public void Evaluate_VectorUnitNormalisation_DisplaysSharedUnit(string input, string expected)
{
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
}

[Theory]
[InlineData("[5 m, 3 kg]")]      // incompatible dimensions
[InlineData("[1, 2 m]")]         // mixed dimensionless + unit
[InlineData("[2 m, 3]")]         // unit then dimensionless
[InlineData("[20 degC, 50 degF]")] // absolute temperature
public void Evaluate_IncompatibleVectorUnits_RaisesUnitMismatch(string input)
{
    var error = Assert.Throws<CalcError>(() => Evaluate(input));
    Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
}

[Fact]
public void Evaluate_NormalisedVector_StoresSharedUnitAndDimensionlessElements()
{
    var v = Assert.IsType<VectorValue>(Evaluate("[5 m, 300 cm]"));
    Assert.Equal("m", v.Unit!.Value.DisplayName);
    Assert.All(v.Elements, e => Assert.Null(e.Unit));
}
```

#### Impact on Existing Tests
- `EvaluatorTests.cs:2150` asserts a dimensionless vector `[29.99, 12.5]` — unaffected
  (`Unit is null` path).
- `[60, 85, 120] km/h` whole-vector form still prints `[60, 85, 120] km/h` (the
  `EvaluateUnitAttachment` path is unchanged; `FormatVector` change from Step 1 keeps it
  identical) — unaffected.
- Comprehensions/ranges/`map` build `VectorValue`s directly (not via `EvalVector`), so they
  are NOT routed through `NormalizeVectorUnits` — their tests are untouched. (If those paths
  can emit per-element units, that is out of scope for P3-017; the full suite run will
  confirm no regression.)

### Step 3: Re-attach the shared unit on indexing

**Rationale:** One line; keeps behavior 4 correct under the new representation and fixes the
latent whole-vector-form indexing bug (bare `20` → `20 m/s`).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `EvalIndexing`: re-attach `vector.Unit` to the returned element. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add indexing-with-unit tests. |

#### Current Code
`src/Calc.Core/Evaluation/Evaluator.cs:2467`
```csharp
        return vector.Elements[(int)i];
```

#### New Code
```csharp
        var element = vector.Elements[(int)i];

        // A homogeneous-unit vector carries its shared unit on the VectorValue
        // (set in EvalVector); re-attach it so indexing yields a unit-bearing value
        // (spec §"Vector Display", behavior 4).
        return vector.Unit is { } shared ? element with { Unit = shared } : element;
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("[10 m/s, 20 m/s][1]", "20 m/s")]    // per-element form (behavior 4)
[InlineData("[5 m, 300 cm][1]", "3 m")]           // normalised element re-attaches unit
[InlineData("[1, 2, 3][0]", "1")]                 // dimensionless unchanged
public void Evaluate_IndexingUnitVector_ReturnsUnitBearingElement(string input, string expected)
{
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
}

[Fact]
public void Evaluate_IndexingWholeVectorUnitForm_ReattachesUnit()
{
    // Whole-vector form via let to avoid the m/s[1] precedence ambiguity.
    Assert.Equal("20 m/s", ValueFormatter.Format(Evaluate("let v = [10, 20] m/s; v[1]")));
}
```

#### Impact on Existing Tests
- Existing indexing tests on dimensionless vectors — unaffected (`Unit is null` path).
- The whole-vector-form indexing case had no prior test asserting the bare-`20` behaviour
  (grep confirms), so the fix introduces no break.

### Step 4: Golden and integration tests

**Rationale:** Locks the spec §"Vector Display" examples and the real-binary behaviour
(completeness contract); comes last because it depends on Steps 1-3.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a ` ```calc ` section with the spec §"Vector Display" examples. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` (generated artifact, not hand-edited). |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add real-binary tests for homogeneous, normalised, and mismatch cases. |

#### New Code — golden section (append to `docs/golden/examples.md`)
```
## Vector display with shared and normalised units (spec §"Vector Display") — P3-017

```calc
[60, 85, 120] km/h    #=> [60, 85, 120] km/h
[5 m, 300 cm]         #=> [5, 3] m
[5 m, 10 m]           #=> [5, 10] m
[10 m/s, 20 m/s][1]   #=> 20 m/s
[1, 2, 3]             #=> [1, 2, 3]
```
```
(Do NOT touch `calc-unified-spec.md` — it is read-only and its Vector Display examples use
plain fences; `docs/golden/examples.md` is the curated golden seed per its own §Convention.)
Then regenerate: `python3 scripts/gen-golden.py` and confirm `scripts/gen-golden.py --check`
passes.

#### New Code — integration tests (append to `CliTests.cs`)
```csharp
[Fact]
public void Cli_HomogeneousUnitVector_PrintsSharedUnitOnceExit0()
{
    var result = RunCli("-e", "[5 m, 10 m]");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("[5, 10] m", result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_NormalisedUnitVector_ConvertsToFirstUnitExit0()
{
    var result = RunCli("-e", "[5 m, 300 cm]");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("[5, 3] m", result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_IncompatibleUnitVector_WritesStderrExit3()
{
    var result = RunCli("-e", "[5 m, 3 kg]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unit-mismatch]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- None. New golden rows and new CLI tests are additive.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | dimensionless-vector tests | none | — |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `...[29.99, 12.5]` (line 2150) | none | — |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | existing indexing tests | none | — |
| `tests/Calc.Golden.Tests/SpecGoldenTests.cs` | generated `[MemberData]` | grows | regenerate TSV |
| (all) | comprehension/range/map vector tests | none | — |

No existing test is expected to break. All changes are additive plus three small
production-code edits (`FormatVector` body, `EvalVector` body + 2 new helpers, one line in
`EvalIndexing`).

## Risks and Edge Cases
- **Edge: `[1, 2 m]` / `[2 m, 3]` (mixed dimensionless + unit).** Spec is silent; engineering
  §14.1 says "if any element is incompatible, error." → **Handling:** raise `UnitMismatch`
  (both directions handled in `NormalizeVectorUnits`). Silently treating `1` as `1 m` would
  be a wrong-answer hazard; the philosophy demands clear failure over guessing. Locked by test.
- **Risk: `.0` on conversion (`300 cm → 3 m`).** → **Mitigation:** `MakeDimensionlessElement`
  returns `IntegerValue` for integral magnitudes → renders `3`, not `3.0`. Non-integral
  (`50 cm → 0.5 m`) → `ScalarValue(0.5, IsFloat: false)` → renders `0.5`. Both locked by tests.
- **Risk: absolute-temperature elements (`[20 degC, 50 degF]`).** Multiplicative `Scale`-ratio
  normalisation ignores `Offset` and would mis-convert. → **Mitigation:** reject any element
  with `Offset != 0` with `UnitMismatch` (mirrors `EvaluateUnitConversion` line ~329). Locked
  by test. (`deltaC`/`deltaF` have `Offset 0` and normalise fine.)
- **Risk: latent whole-vector indexing bug (`let v = [10, 20] m/s; v[1]` → bare `20`).** →
  **Mitigation:** Step 3 re-attaches the unit; this is an improvement consistent with behavior
  4. Locked by test using the `let` form to avoid `m/s[1]` precedence ambiguity.
- **Edge: empty vector `[]`.** → **Handling:** `NormalizeVectorUnits` returns it unchanged.
  The whole-vector form `[] m` still flows through `EvaluateUnitAttachment` (stamps unit on
  empty vector) and `FormatVector` renders `[] m`; Step 1's defensive bare-element path keeps
  this safe. Locked by test.
- **Risk: golden corpus freshness gate.** `scripts/gen-golden.py --check` runs in CI/pre-push.
  → **Mitigation:** Step 4 regenerates the TSV after editing `examples.md`.
- **Boundary: `Calc.Core` stays I/O-free.** All changes are in `Calc.Core` (Evaluator,
  ValueFormatter) reusing the existing `_units` registry and `UnitDimension`. No new I/O
  dependency, no new `using`.
- **Out of scope (do NOT implement):** unit-aware sort/stats arithmetic (P3-018/019); JSON
  single-`unit`-key vector output (not yet in `src/`); comprehension/range/map per-element
  units. The construction-time representation positions these for later without doing them now.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "[60, 85, 120] km/h"   # => [60, 85, 120] km/h
dotnet run --project src/Calc.Cli -- -e "[5 m, 300 cm]"        # => [5, 3] m
dotnet run --project src/Calc.Cli -- -e "[10 m/s, 20 m/s][0]"  # => 10 m/s
```

## Deviations from Plan

### Medium Correction: `first`, `last`, `min`, `max` element-extraction functions also need unit re-attachment

During Step 2 implementation, a pre-existing test `First_PreservesElementUnit` failed because
the `first [180 cm, 175 cm]` pattern now produces a normalised vector (dimensionless elements,
shared unit on VectorValue). The plan only addressed indexing (`EvalIndexing`) in Step 3, but
`first`, `last`, `min`, and `max` also extract single elements from vectors and need the same
re-attachment logic.

**Resolution:** Added `ReattachVectorUnit(VectorValue, CalcValue)` helper to `BuiltinFunctions.cs`
and applied it in `First`, `Last`, and the `min`/`max` single-vector path. This is consistent
with Step 3's approach in `EvalIndexing`. The fix was made as part of Step 2's GREEN phase.
