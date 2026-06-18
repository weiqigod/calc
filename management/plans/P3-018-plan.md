# Implementation Plan: P3-018

## Overview
Make sum/mean carry the vector's unit through to the result, and make elementwise vector⊕vector add/sub unit-checked (with scalar broadcast preserving the vector's unit). Incompatible element/operand units raise `ErrorKind.UnitMismatch` (exit 3).

## Task Details
- **ID:** P3-018
- **Title:** Unit-aware statistics and elementwise vector ops
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-002 | Elementwise vector arithmetic | done |
| P3-014 | Statistics (sum/mean/count/min/max) | done |
| P3-017 | Vector display with shared/normalised units | done |
| P3-015 | Statistics (median/variance/stdev) — referenced in scope | done |

## Key Architectural Findings (from code exploration)

1. **Unit storage model:** A homogeneous-unit vector is stored as `VectorValue(elements)` with **dimensionless elements** plus a single shared unit on `VectorValue.Unit` (inherited from `CalcValue.Unit`). Construction-time normalisation (`Evaluator.NormalizeVectorUnits`, `Evaluator.cs:2219-2295`) converts every element to the **first element's unit** and already raises `ErrorKind.UnitMismatch` for incompatible element dimensions, dimensionless/unit mixing, and absolute-temperature scales. So `[5 m, 300 cm]` is stored as `VectorValue([5, 3]) { Unit = m }`.

2. **Formatter needs NO change.** `ValueFormatter.Format` (`ValueFormatter.cs:41-56`) appends `value.Unit.DisplayName` once after the magnitude, and `FormatVector` (88-97) renders elements bare when `value.Unit` is set. A result `VectorValue([15,25]) { Unit = m/s }` already prints `[15, 25] m/s`; a `ScalarValue/IntegerValue { Unit = cm }` already prints `179 cm`. The factored display is automatic once the result carries the unit.

3. **Reusable unit-compat helper:** `UnitArithmetic.CombineAdditive(UnitDimension? left, UnitDimension? right, bool isAdd, SourceSpan operatorSpan)` (`UnitArithmetic.cs:27-68`) returns `(Unit: left, RightScaleFactor: right.Scale/left.Scale)` and throws `CalcError(ErrorKind.UnitMismatch, …)` for incompatible operands. Scalar `+`/`-` uses it. The result adopts the **LEFT** unit. Elementwise vector⊕vector must reuse this same helper (DRY).

4. **sum/mean today drop the unit.** `Sum` (`BuiltinFunctions.cs:1762-1788`) and `Mean` (1792-1813) iterate `v.Elements` via `ToDecimal` and never read `v.Unit`. Because elements are pre-normalised to a common scale, the magnitude math is already correct — only re-attachment is missing. The existing extraction helper `ReattachVectorUnit` (1182-1183) stamps `vector.Unit` onto a single element (used by first/last/min/max/indexing).

5. **Exit-code mapping:** `Program.cs:77` maps `ErrorKind.Parse → 2`, everything else → 3. So `UnitMismatch → exit 3` automatically.

6. **`Calc.Core` zero-I/O preserved:** all changes stay within Evaluation/Functions/Units/Types; no I/O introduced.

### Resolved design decisions
- **`179 cm` vs `179.0 cm`:** The observable and spec §7 require `179 cm` (bare). `mean` is normally float-promoted (`mean [1,2,3,4,5] → 3.0`, golden-locked). Decision: when re-attaching a unit to a sum/mean result whose magnitude is an exact integer, re-tighten to bare `IntegerValue` + unit (matching the `[5 m, 300 cm][1] → 3 m` indexing convention). A dimensionless mean keeps `3.0` (no unit ⇒ stays float). A non-integral unit'd mean (e.g. `mean [180 cm, 175 cm]` = 177.5) stays float → `177.5 cm`.
- **Common unit on aggregate:** the first element's unit wins (consistent with `NormalizeVectorUnits` and `CombineAdditive` adopting the left unit). `mean [5 m, 300 cm]`: vector pre-normalised to `[5, 3] {Unit=m}`, mean = 4 → `4 m`.
- **Unit-bearing scalar broadcast under `*`/`/`** (e.g. `[10 m] * 2 s`): dimensionally ambiguous and out of scope. `*`/`/` broadcast preserves only the vector's unit (bare-scalar broadcast per the task scope wording "scalar broadcasting preserves the vector's unit"). For `+`/`-` broadcast, run `CombineAdditive(vector.Unit, scalar.Unit)` so `[10 m] + 5` errors exactly like `10 m + 5`. Unit'd-scalar `*`/`/` is a documented limitation deferred with sort (P3-019).
- **NaN element pre-scaling:** `ScaleValue(NaNValue)` would call `ToDecimal(NaN)` → programmer-bug throw. Guard: skip scaling for `NaNValue` elements (NaN dominates in `ApplyScalarBinary` anyway).

## Implementation Steps

### Step 1: Unit-aware elementwise vector⊕vector
**Rationale:** Smallest, most isolated change — one method, reusing `CombineAdditive`. Fixes the highest-severity gap: today `[10 m, 20 m] + [5 s, 5 s]` silently returns `[15, 25]` (exit 0) instead of a unit-mismatch error.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `EvaluateVectorBinary` vector⊕vector branch: unit-check via `CombineAdditive`, pre-scale right elements, carry result unit |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | RED `[Theory]` for unit-checked elementwise add/sub + mismatch |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | RED integration cases (P3-018 region) |

#### Current Code
```csharp
// Evaluator.cs:1474-1480 (inside the vector⊕vector branch)
var builder = ImmutableArray.CreateBuilder<CalcValue>(lv.Elements.Length);
for (var i = 0; i < lv.Elements.Length; i++)
{
    builder.Add(ApplyScalarBinary(lv.Elements[i], rv.Elements[i], op, operatorSpan));
}

return new VectorValue(builder.MoveToImmutable());
```

#### New Code
```csharp
// Unit compatibility per the scalar +/- rule (spec §6, §7). Reuses CombineAdditive
// so vector⊕vector and scalar⊕scalar share ONE unit-mismatch path. Result adopts
// the left vector's unit; the right vector is pre-scaled to the left's scale.
var (resultUnit, rightFactor) = Units.UnitArithmetic.CombineAdditive(
    lv.Unit, rv.Unit, isAdd: op == BinaryOperator.Add, operatorSpan);

var builder = ImmutableArray.CreateBuilder<CalcValue>(lv.Elements.Length);
for (var i = 0; i < lv.Elements.Length; i++)
{
    // NaN dominates regardless; skip scaling it (ToDecimal(NaN) would throw).
    var rightElem = rightFactor == 1m || rv.Elements[i] is NaNValue
        ? rv.Elements[i]
        : ScaleValue(rv.Elements[i], rightFactor);
    builder.Add(ApplyScalarBinary(lv.Elements[i], rightElem, op, operatorSpan));
}

return resultUnit is { } u
    ? new VectorValue(builder.MoveToImmutable()) { Unit = u }
    : new VectorValue(builder.MoveToImmutable());
```

#### Tests to Write FIRST (RED phase)
```csharp
// EvaluatorTests.cs — Interpreter-level
[Theory]
[InlineData("[10 m/s, 20 m/s] + [5 m/s, 5 m/s]", "[15, 25] m/s")]
[InlineData("[10 m, 20 m] - [3 m, 3 m]", "[7, 17] m")]
[InlineData("[1 km, 2 km] + [500 m, 500 m]", "[1.5, 2.5] km")]  // right pre-scaled to left
public void Evaluate_UnitElementwise_CarriesUnit(string input, string expected) { /* assert output */ }

[Theory]
[InlineData("[10 m, 20 m] + [5 s, 5 s]")]   // incompatible dimensions
[InlineData("[10 m, 20 m] + [5, 5]")]       // unit vs dimensionless
public void Evaluate_UnitElementwiseMismatch_RaisesUnitMismatch(string input)
{
    var error = /* run and capture */;
    Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
}
```

#### Impact on Existing Tests
- No existing assertion breaks: P3-002 vector tests use only dimensionless literals (`[1,2,3]+[4,5,6]` etc.) → `Unit == null` → `CombineAdditive(null,null)` returns `(null, 1m)` → result has no unit, identical to today.
- `[10 m, 20 m] + [5 s, 5 s]` flips from silent `[15, 25]` to `unit-mismatch` exit 3. This is a bug fix; no test asserts the old wrong answer.

---

### Step 2: Unit-preserving scalar broadcast
**Rationale:** Adjacent code in the same method, no new dependencies. Delivers `[10 m, 20 m] * 2 → [20, 40] m`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `EvaluateVectorBinary` broadcast branch: unit-check `+`/`-`, carry vector unit on result |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | RED `[Theory]` for unit-preserving broadcast |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | RED integration case `[20, 40] m` |

#### Current Code
```csharp
// Evaluator.cs:1491-1500
var outBuilder = ImmutableArray.CreateBuilder<CalcValue>(vector.Elements.Length);
foreach (var element in vector.Elements)
{
    var (l, r) = vectorOnLeft ? (element, scalar) : (scalar, element);
    outBuilder.Add(ApplyScalarBinary(l, r, op, operatorSpan));
}

return new VectorValue(outBuilder.MoveToImmutable());
```

#### New Code
```csharp
// For + and -, a broadcast scalar must be unit-compatible with the vector (spec §6):
// [10 m] + 5 → unit-mismatch, exactly like 10 m + 5. * and / scale the magnitude and
// keep the vector's unit (bare-scalar broadcast; a unit-bearing scalar under * / is a
// known limitation deferred with sort, P3-019).
if (op is BinaryOperator.Add or BinaryOperator.Sub)
{
    var (lu, ru) = vectorOnLeft ? (vector.Unit, scalar.Unit) : (scalar.Unit, vector.Unit);
    Units.UnitArithmetic.CombineAdditive(lu, ru, isAdd: op == BinaryOperator.Add, operatorSpan);
}

var outBuilder = ImmutableArray.CreateBuilder<CalcValue>(vector.Elements.Length);
foreach (var element in vector.Elements)
{
    var (l, r) = vectorOnLeft ? (element, scalar) : (scalar, element);
    outBuilder.Add(ApplyScalarBinary(l, r, op, operatorSpan));
}

return vector.Unit is { } vu
    ? new VectorValue(outBuilder.MoveToImmutable()) { Unit = vu }
    : new VectorValue(outBuilder.MoveToImmutable());
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("[10 m, 20 m] * 2", "[20, 40] m")]
[InlineData("2 * [10 m, 20 m]", "[20, 40] m")]
[InlineData("[10 m, 20 m] / 2", "[5.0, 10.0] m")]
public void Evaluate_UnitBroadcast_PreservesUnit(string input, string expected) { /* assert */ }

[Fact]
public void Evaluate_UnitVectorPlusBareScalar_RaisesUnitMismatch()
{
    // "[10 m, 20 m] + 5" → ErrorKind.UnitMismatch
}
```

#### Impact on Existing Tests
- No break: dimensionless broadcast (`[1,2,3]*2 → [2,4,6]`, `[1,2,3]/2 → [0.5,1.0,1.5]`) has `vector.Unit == null`, so the `+`/`-` check is a no-op (`CombineAdditive(null,null)`) and the result wrap is skipped — identical output.

---

### Step 3: Unit-aware sum/mean
**Rationale:** Independent of the evaluator changes. Contains the trickiest correctness nuance (the `179 cm` integer re-tightening), kept in one private helper.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | new `ReattachAggregateUnit` helper; `Sum`/`Mean` re-attach `v.Unit` |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | RED `[Theory]` for unit sum/mean + regression guards |

#### Current Code
```csharp
// Sum (BuiltinFunctions.cs:1782-1787)
if (hasFloat) { return new ScalarValue(total, IsFloat: true); }
return FromDecimal(total);

// Mean (BuiltinFunctions.cs:1812)
return new ScalarValue(total / v.Elements.Length, IsFloat: true);
```

#### New Code
```csharp
// New private helper (near ReattachVectorUnit, ~line 1182):
// Re-attach a vector's shared unit to a scalar aggregate (sum/mean). An exact-integer
// magnitude re-tightens to bare-with-unit ("179 cm"), matching the indexing/normalisation
// convention (spec §7). A fractional/float result keeps its float scalar. Dimensionless
// vectors (Unit null) return `result` unchanged. NaN stays dimensionless.
private static CalcValue ReattachAggregateUnit(VectorValue v, CalcValue result) =>
    v.Unit is not { } unit
        ? result
        : result switch
        {
            IntegerValue i => i with { Unit = unit },
            ScalarValue { Value: var d } when d == Math.Truncate(d)
                && d >= long.MinValue && d <= long.MaxValue
                => new IntegerValue((long)d) { Unit = unit },
            ScalarValue s => s with { Unit = unit },
            NaNValue => result,
            _ => result with { Unit = unit },
        };

// Sum:
var raw = hasFloat ? new ScalarValue(total, IsFloat: true) : FromDecimal(total);
return ReattachAggregateUnit(v, raw);

// Mean:
var raw = new ScalarValue(total / v.Elements.Length, IsFloat: true);
return ReattachAggregateUnit(v, raw);
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("sum [10 m/s, 20 m/s, 30 m/s]", "60 m/s")]
[InlineData("sum [1 km, 2 km, 3 km]", "6 km")]
[InlineData("sum [1.5 m, 2.5 m]", "4.0 m")]              // float-preserving + unit
[InlineData("mean [180 cm, 175 cm, 183 cm, 178 cm]", "179 cm")]  // integer mean → bare + unit
[InlineData("mean [5 m, 300 cm]", "4 m")]               // cm normalised to m at construction
[InlineData("mean [180 cm, 175 cm]", "177.5 cm")]       // non-integer → float + unit
[InlineData("mean [180 cm]", "180 cm")]                 // single element
public void Evaluate_UnitStatistics_CarriesUnit(string input, string expected) { /* assert */ }

// Regression guards (must stay green):
[InlineData("sum [1, 2, 3, 4, 5]", "15")]
[InlineData("mean [1, 2, 3, 4, 5]", "3.0")]
[InlineData("sum []", "0")]
[InlineData("sum [1, NaN, 3]", "NaN")]
[InlineData("mean [1, NaN, 3]", "NaN")]
```

#### Impact on Existing Tests
- No break: all existing sum/mean tests use dimensionless vectors → `v.Unit == null` → helper returns `result` unchanged.
- `Count`, `Median`, `Variance`, `Stdev` untouched (variance/stdev have unit² semantics, explicitly deferred to P3-019; min/max already re-attach via `ReattachVectorUnit`).

---

### Step 4: Golden, integration tests, help text
**Rationale:** Completeness contract — wiring/verification after behaviour is green.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | new "P3-018" ```calc block with spec §7 unit-stats + elementwise examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` (CI `--check` enforces sync) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | P3-018 region: 4 observables + 2 unit-mismatch exit-3 facts |
| `src/Calc.Cli/Program.cs` | modify | append unit-aware note to statistics + elementwise help text |

#### Golden block (docs/golden/examples.md)
```
## Unit-aware statistics and elementwise vector ops (spec §7) — P3-018

```calc
mean [180 cm, 175 cm, 183 cm, 178 cm]  #=> 179 cm
sum [10 m/s, 20 m/s, 30 m/s]           #=> 60 m/s
mean [5 m, 300 cm]                     #=> 4 m
[10 m/s, 20 m/s] + [5 m/s, 5 m/s]      #=> [15, 25] m/s
[10 m, 20 m] * 2                       #=> [20, 40] m
```
```
(Error cases produce no stdout → unit/integration tests only, matching the established convention.)

#### Integration tests (CliTests.cs, P3-018 region)
```csharp
[Theory]
[InlineData("mean [180 cm, 175 cm, 183 cm, 178 cm]", "179 cm")]
[InlineData("sum [10 m/s, 20 m/s, 30 m/s]", "60 m/s")]
[InlineData("[10 m/s, 20 m/s] + [5 m/s, 5 m/s]", "[15, 25] m/s")]
[InlineData("[10 m, 20 m] * 2", "[20, 40] m")]
public void Cli_UnitStatsAndElementwise_Succeeds(string expr, string expected) { /* exit 0, clean stderr */ }

[Fact] public void Cli_SumIncompatibleElementUnits_Exit3() { /* "sum [5 m, 3 kg]" → exit 3, Error[unit-mismatch], empty stdout */ }
[Fact] public void Cli_VectorAddMismatchedUnits_Exit3() { /* "[10 m, 20 m] + [5 s, 5 s]" → exit 3, Error[unit-mismatch] */ }
```

#### Impact on Existing Tests
- Golden `--check` fails until `gen-golden.py` is rerun after editing `examples.md` — expected; regeneration fixes it.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | dimensionless vector arithmetic | none | unchanged (Unit null path) |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | dimensionless sum/mean | none | unchanged (Unit null path) |
| `tests/Calc.Integration.Tests/CliTests.cs` | P3-002 vector arithmetic | none | dimensionless literals only |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | golden corpus | regenerate | rerun `gen-golden.py` after editing `examples.md` |
| — | `[10 m]+[5 s]` silent `[15,25]` | intended behaviour change | now errors (bug fix; no test asserted old answer) |

## Risks and Edge Cases
- **Risk:** NaN element in a pre-scaled right vector crashes `ScaleValue` → **Mitigation:** skip scaling `NaNValue`; NaN dominates anyway.
- **Risk:** `179 cm` vs `179.0 cm` formatting → **Mitigation:** `ReattachAggregateUnit` re-tightens exact integers to bare `IntegerValue` + unit (matches `[5 m, 300 cm][1] → 3 m`); golden + integration tests lock both `179 cm` and `177.5 cm`.
- **Edge case:** unit-bearing scalar broadcast `[10 m] * 2 s` → **Handling:** `*`/`/` preserve only the vector's unit (scope wording); unit'd-scalar `*`/`/` deferred to P3-019. `+`/`-` broadcast unit-checks via `CombineAdditive`.
- **Edge case:** empty vector `sum []` → `VectorValue([]) { Unit = null }` → `0` (dimensionless); no special handling.
- **Edge case:** single-element `mean [180 cm]` → `[180] {Unit=cm}`, mean 180 → re-tighten → `180 cm`.
- **Edge case:** length mismatch on unit vectors `[1 m] + [2 m, 3 m]` → `DimensionMismatch` fires before the unit check (consistent with current behaviour).
- **Edge case:** overflow in elementwise scaling → routes through existing `Overflow` path in `ApplyScalarBinary`/`DecimalArithmeticChecked`. No new risk.
- **Boundary:** `Calc.Core` zero-I/O preserved — all changes in Evaluation/Functions/Units/Types.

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
dotnet run --project src/Calc.Cli -- -e "mean [180 cm, 175 cm, 183 cm, 178 cm]"   # 179 cm
dotnet run --project src/Calc.Cli -- -e "sum [10 m/s, 20 m/s, 30 m/s]"            # 60 m/s
dotnet run --project src/Calc.Cli -- -e "[10 m/s, 20 m/s] + [5 m/s, 5 m/s]"       # [15, 25] m/s
dotnet run --project src/Calc.Cli -- -e "sum [5 m, 3 kg]"; echo "exit=$?"         # Error[unit-mismatch], exit=3
```
