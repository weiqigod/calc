# Implementation Plan: P3-019

## Overview

Make collection iteration unit-aware: comprehensions, `filter`, `sortBy`, and `map` must re-attach a homogeneous-unit vector's shared unit to each element before binding it to a loop variable / lambda parameter, so unit-bearing predicates, keys, and bodies (spec §8a "Lambdas with Units") evaluate correctly. `sort` is already unit-aware via P3-017 construction-time normalisation (verified) and needs only regression tests plus a refreshed self-description. This is the capstone `unit_aware_collections` slice.

## Task Details
- **ID:** P3-019
- **Title:** Unit-aware sort and filtered comprehensions with unit predicates
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-009 | Filtered comprehensions | done |
| P3-013 | sort / unique / collection ops | done |
| P3-017 | Unit-bearing vectors (construction-time normalisation) | done |

(Related, also `done`: P3-010 filter, P3-011 sortBy.)

## Key Findings from Exploration (verified against the running binary)

`sort` is **already unit-aware** for every in-spec case — verified by running the CLI:
- `sort [5 m, 300 cm, 1 km]` → `[3, 5, 1000] m` (exit 0)
- `sort [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]` → `[60, 85, 120, 150, 200] km/h` (exit 0)
- `sort [5 m, 3 kg]` → `Error[unit-mismatch]` (exit 3)

This works because P3-017's `NormalizeVectorUnits` (Evaluator.cs:2252) runs on every vector literal: it converts every element to the first element's unit, strips magnitudes to dimensionless, and moves the shared unit onto `VectorValue.Unit`. `Sort` then orders the bare magnitudes and `v with { Elements = sorted }` preserves the unit. **No `sort` code change is needed** — engineering §14.1's "convert to the first element's unit before comparison" is satisfied structurally at construction.

By contrast, comprehensions / `filter` / `sortBy` / `map` over unit vectors **fail today** — verified:
- `let r = [280 K, 350 K, 300 K]; [x for x in r if x > 320 K]` → `Error[unit-mismatch] cannot compare temperature and dimensionless [1]`
- `filter (_ < 130 km/h) speeds` → `Error[unit-mismatch] cannot compare [L/T] and dimensionless [1]`
- `sortBy (x -> abs (x - 100 km/h)) speeds` → `Error[unit-mismatch] cannot subtract [L/T] and dimensionless [1]`
- `[x for x in r]` (no filter) → `[280, 350, 300]` (unit lost)
- `map (x -> x * 2) [10 m, 20 m]` → `[20, 40]` (unit lost)

**Single shared root cause:** after P3-017 normalisation the vector's elements are stored *dimensionless* (the unit lives on `VectorValue.Unit`). The iteration constructs bind the bare element (e.g. `120`) to the lambda/loop variable, so unit-aware comparison/arithmetic against `130 km/h` raises `UnitMismatch`. Extraction paths (`first`/`last`/`min`/`max`/indexing) already solve this via `BuiltinFunctions.ReattachVectorUnit` (BuiltinFunctions.cs:1182); the iteration paths simply never call an equivalent.

### Decision on observable #2 (`let s = [...]; sort s`)

`let s = [...]; sort s` fails as literally written — **not** because of unit logic, but because `s` is the SI symbol for seconds, and the parser's `CanStartArgument` stops function application at an identifier that resolves to a unit (a pre-existing limitation the spec itself documents at §8a: "Avoid naming variables after units"). `let speeds = [...]; sort speeds` works correctly. **Decision (pipeline judgment):** treat the `s` in observable #2 as a transcription slip and verify with `speeds` (the variable name the spec's own §16 example uses). Fixing the unit-named-identifier-as-argument parse is explicitly out of scope — it touches core precedence and risks P2/P3 regressions. This is documented here and re-noted at verification time.

## Implementation Steps

Ordered smallest blast radius first.

---

### Step 1: Refresh `sort`'s stale self-description (doc/metadata only)

**Rationale:** Zero behaviour change, lowest risk; makes `sort`'s self-description honest now that unit-aware sort ships (completeness contract — features must do what their help text claims).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Update `BuiltinInfo` string (line 160) and the `Sort` XML doc + inline comment (lines 1284-1313). No method body change. |

#### Current Code
```csharp
// line 160
["sort"] = new("1", "A vector sorted ascending (dimensionless; unit-aware sort lands later)."),
```
```csharp
// lines 1284-1289 (XML doc)
/// <summary>sort v — a vector sorted ascending by numeric value (spec §7).
/// Dimensionless / homogeneous-unit only in this slice; P3-019 extends this to
/// normalize compatible units to the first element's unit and raise
/// <see cref="ErrorKind.UnitMismatch"/> on incompatible dimensions (engineering
/// §14.1). sort [] → []. A NaN element raises <see cref="ErrorKind.Domain"/>
/// (no defined order), matching sortBy.</summary>
```
```csharp
// lines 1310-1313 (inline comment before OrderBy)
// P3-019 will extend: normalize each element to the first element's unit
// before taking the comparison key (engineering §14.1). For now the keys
// are bare magnitudes. OrderBy is a stable sort.
```

#### New Code
```csharp
// line 160
["sort"] = new("1", "A vector sorted ascending; unit-bearing vectors normalise to a common unit before comparison."),
```
```csharp
// XML doc
/// <summary>sort v — a vector sorted ascending by numeric value (spec §7, engineering §14.1).
/// Unit-bearing vectors are normalised to the first element's unit at construction
/// (P3-017 NormalizeVectorUnits), so the elements reaching sort are bare magnitudes and
/// the shared unit rides on the VectorValue; incompatible dimensions are rejected as
/// <see cref="ErrorKind.UnitMismatch"/> before sort ever runs. sort [] → []. A NaN element
/// raises <see cref="ErrorKind.Domain"/> (no defined order), matching sortBy.</summary>
```
```csharp
// inline comment
// Elements are already dimensionless after construction-time unit normalisation
// (engineering §14.1/§16.4); we order the bare magnitudes and v with { Elements }
// preserves the shared unit. OrderBy is a stable sort.
```

#### Tests to Write FIRST (RED phase)
None new (doc-only). Behaviour is locked by Step 2.

#### Impact on Existing Tests
- None.

---

### Step 2: Lock the already-working `sort` unit behaviour (tests only)

**Rationale:** No production change, so it can ship before the risky edits; guards against silent regression of the construction-time normalisation that `sort` relies on, and satisfies DoD (golden + behaviour coverage for unit sort).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add unit-sort `[Theory]` + unit-mismatch `[Fact]` after the existing `Sort_*` tests (~line 1242). |

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("sort [5 m, 300 cm, 1 km]", "[3, 5, 1000] m")]                                  // observable B1, engineering §14.1
[InlineData("sort [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]", "[60, 85, 120, 150, 200] km/h")] // homogeneous
[InlineData("sort [5 m]", "[5] m")]                                                          // single unit element
[InlineData("sort [2 m, 1 m]", "[1, 2] m")]                                                  // already homogeneous
public void Sort_UnitVector_NormalisesAndSortsAscending(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Fact]
public void Sort_IncompatibleUnits_RaisesUnitMismatch() =>
    Assert.Equal(ErrorKind.UnitMismatch, Interpreter.TryRun("sort [5 m, 3 kg]").Error!.Kind);
```
(These pass immediately — they are GREEN at write time because `sort` already works. They are regression locks, consistent with the completeness contract.)

#### Impact on Existing Tests
- None.

---

### Step 3: Add the element-unit re-attach helper + fix comprehension binding

**Rationale:** Introduces the one shared helper and applies it to the simplest consumer (comprehension loop binding), making observable B4 pass with the smallest possible surface.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `ReattachElementUnit`; use it in `ExpandClause` bind (line 2483); route `EvalComprehension` result through `NormalizeVectorUnits` (line 2468). |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add comprehension unit-predicate + unit-preserve tests. |

#### Current Code
```csharp
// EvalComprehension, line 2468
return new VectorValue(results.ToImmutable());
```
```csharp
// ExpandClause, line 2483
var scope = env.Bind(clause.Variable, element);
```

#### New Code
```csharp
// New private helper (place near RequireComprehensionSource).
// Re-attach a homogeneous-unit vector's shared unit to one element before it is bound
// to a comprehension loop variable or lambda parameter. After P3-017 construction-time
// normalisation the elements of a unit-bearing vector are stored dimensionless (the unit
// rides on VectorValue.Unit); iteration constructs must restore it so unit-aware
// predicates, keys, and bodies (spec §8a) see "120 km/h", not bare "120". Mirrors
// BuiltinFunctions.ReattachVectorUnit and the indexing path. NaN carries no unit.
private static CalcValue ReattachElementUnit(VectorValue source, CalcValue element) =>
    source.Unit is { } shared && element is not NaNValue
        ? element with { Unit = shared }
        : element;
```
```csharp
// ExpandClause, line 2483
var scope = env.Bind(clause.Variable, ReattachElementUnit(source, element));
```
```csharp
// EvalComprehension, line 2468 — re-collapse unit-bearing body results to shared-unit form.
// NormalizeVectorUnits is idempotent for dimensionless results (returns unchanged) and
// re-normalises unit-bearing results (e.g. body yields 280 K, 350 K, 300 K -> [..] K).
return NormalizeVectorUnits(results.ToImmutable(), node.Span);
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] // observable B4
public void Eval_Comprehension_UnitPredicate_KeepsMatching() =>
    Assert.Equal("[350] K",
        ValueFormatter.Format(EvaluateLast("let r = [280 K, 350 K, 300 K]; [x for x in r if x > 320 K]")));

[Fact] // unfiltered body re-attaches unit; result re-normalises
public void Eval_Comprehension_UnitVectorNoFilter_PreservesUnit() =>
    Assert.Equal("[280, 350, 300] K",
        ValueFormatter.Format(EvaluateLast("let r = [280 K, 350 K, 300 K]; [x for x in r]")));
```

#### Impact on Existing Tests
- `EvaluatorTests.Evaluate_Comprehension_*` (e.g. line ~2146 `[29.99, 12.5]`) — all use dimensionless sources; `ReattachElementUnit` returns the element unchanged when `Unit` is null, and `NormalizeVectorUnits` returns dimensionless results unchanged → **no change**.
- Existing comprehension goldens (examples.md ~493-498) produce dimensionless results → unchanged.

---

### Step 4: Re-attach element units for `map` / `filter` / `sortBy` lambda evaluation

**Rationale:** Same helper, now at the lambda-argument call sites that own the `VectorValue`. Keeps `ApplyCallable`'s signature unchanged (it receives only a `CalcValue`); the owning method re-attaches once per element. Makes predicates/keys/bodies see unit-bearing elements.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Re-attach at the `ApplyCallable` call in `EvalMap` (line 657), `EvalFilter` (line 698), `EvalSortBy` (line 791). |

#### Current Code
```csharp
// EvalMap, line 657
builder.Add(ApplyCallable(fnArg, element, span, env));
```
```csharp
// EvalFilter, line 698
var verdict = ApplyCallable(fnArg, element, span, env);
```
```csharp
// EvalSortBy, line 791
keyed[i] = (v.Elements[i], ApplyCallable(fnArg, v.Elements[i], span, env));
```

#### New Code
```csharp
// EvalMap, line 657
builder.Add(ApplyCallable(fnArg, ReattachElementUnit(v, element), span, env));
```
```csharp
// EvalFilter, line 698 — predicate sees the unit-bearing element; the element ADDED to
// the result stays bare (see Step 5).
var verdict = ApplyCallable(fnArg, ReattachElementUnit(v, element), span, env);
```
```csharp
// EvalSortBy, line 791 — key computed from the unit-bearing element; result element stays bare.
keyed[i] = (v.Elements[i], ApplyCallable(fnArg, ReattachElementUnit(v, v.Elements[i]), span, env));
```

#### Tests to Write FIRST (RED phase)
Combined with Step 5 tests (the result-unit must also be set before they pass). See Step 5.

#### Impact on Existing Tests
- All existing `map`/`filter`/`sortBy` tests use dimensionless vectors → `ReattachElementUnit` is a no-op → **no change**.

---

### Step 5: Carry the shared unit onto `filter` / `sortBy` results

**Rationale:** With predicates/keys fixed (Step 4), the *result* vector must still display the unit. `filter`/`sortBy` keep the original bare magnitudes (re-attachment in Step 4 was only for predicate/key evaluation), so reuse the established `v with { Elements = ... }` pattern (same as `Sort`) which preserves `VectorValue.Unit` automatically. `map` is intentionally left per-element-unit (no result normalisation) to match spec §8a's per-element display.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `EvalFilter` result (line 713) and `EvalSortBy` result (line 799) preserve `v.Unit` via `v with { Elements = ... }`. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add filter/sortBy/map unit tests + empty-result edge. |

#### Current Code
```csharp
// EvalFilter, line 713
return new VectorValue(builder.ToImmutable());
```
```csharp
// EvalSortBy, line 799
return new VectorValue(sorted);
```

#### New Code
```csharp
// EvalFilter, line 713 — kept elements are the original bare magnitudes; preserve the
// shared unit so the result displays once-suffixed (e.g. [120, 85, 60] km/h).
return v with { Elements = builder.ToImmutable() };
```
```csharp
// EvalSortBy, line 799 — reordered bare magnitudes; preserve the shared unit.
return v with { Elements = sorted };
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory] // observable B5 / spec §16 line ~1984, spec §8a
[InlineData("let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]; filter (_ < 130 km/h) speeds", "[120, 85, 60] km/h")]
[InlineData("let s = [10 m/s, 20 m/s, 30 m/s]; filter (_ > 15 m/s) s", "[20, 30] m/s")]
public void Evaluate_FilterUnitPredicate_KeepsUnitBearing(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(EvaluateLast(input)));

[Fact] // observable B6 / spec §16 line ~1987
public void Evaluate_SortByUnitKey_OrdersByUnitBearingKey() =>
    Assert.Equal("[85, 120, 60, 150, 200] km/h",
        ValueFormatter.Format(EvaluateLast(
            "let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]; sortBy (x -> abs (x - 100 km/h)) speeds")));

[Fact] // map body sees the unit (spec §8a), per-element display
public void Evaluate_MapUnitVector_BodySeesUnit() =>
    Assert.Equal("[20 m, 40 m]",
        ValueFormatter.Format(EvaluateLast("let v = [10 m, 20 m]; map (x -> x * 2) v")));

[Fact] // empty filter result stays empty
public void Evaluate_FilterEmptyResultUnitVector_ReturnsEmpty() =>
    Assert.Equal("[]",
        ValueFormatter.Format(EvaluateLast("let v = [10 m, 20 m]; filter (_ > 99 m) v")));
```
> Note: the `let s = [10 m/s, ...]` test uses `s` as a variable but here `s` is followed by `=`, so it parses as a binding name without colliding with function application; it does not hit the seconds-unit parser limitation. The map output format (`[20 m, 40 m]` vs `[20, 40] m`) will be confirmed against `ValueFormatter` during RED; if the formatter renders per-element units differently, the expected string is adjusted to the formatter's actual per-element form (the assertion, not the behaviour, is what gets tuned).

#### Impact on Existing Tests
- Existing `filter`/`sortBy` tests use dimensionless vectors. `v with { Elements = ... }` on a unit-less vector preserves `Unit == null` → identical to `new VectorValue(...)` → **no change**.

---

### Step 6: Golden + integration coverage (DoD)

**Rationale:** Locks the spec examples as the unfakeable oracle (golden) and proves the real binary behaves (integration), per the completeness contract and DoD.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `unit_aware_collections` `​```calc` block; regenerate the TSV. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a P3-019 region: unit sort, unit filter, unit comprehension (exit 0) + unit-mismatch (exit 3). |

#### Golden additions (`docs/golden/examples.md`)
```calc
sort [5 m, 300 cm, 1 km]                                                #=> [3, 5, 1000] m
sort [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]                   #=> [60, 85, 120, 150, 200] km/h
let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]; filter (_ < 130 km/h) speeds   #=> [120, 85, 60] km/h
let r = [280 K, 350 K, 300 K]; [x for x in r if x > 320 K]             #=> [350] K
let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]; sortBy (x -> abs (x - 100 km/h)) speeds   #=> [85, 120, 60, 150, 200] km/h
```
Then run `python3 scripts/gen-golden.py` to regenerate `tests/Calc.Golden.Tests/golden-examples.tsv` (CI runs `--check` for freshness). Avoid `s` as a variable name in golden lines (seconds collision).

#### Integration tests (`tests/Calc.Integration.Tests/CliTests.cs`)
```csharp
[Theory]
[InlineData("sort [5 m, 300 cm, 1 km]", "[3, 5, 1000] m")]
[InlineData("sort [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]", "[60, 85, 120, 150, 200] km/h")]
[InlineData("let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]; filter (_ < 130 km/h) speeds", "[120, 85, 60] km/h")]
[InlineData("let r = [280 K, 350 K, 300 K]; [x for x in r if x > 320 K]", "[350] K")]
public void Cli_UnitAwareCollections_Succeeds(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_SortIncompatibleUnits_Exit3()
{
    var result = RunCli("-e", "sort [5 m, 3 kg]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unit-mismatch]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- None (additive). Golden TSV regen is mechanical; CI `--check` will confirm freshness.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Sort_UnitVector_*`, `Sort_IncompatibleUnits_*` | new | add (Step 2) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_Comprehension_UnitPredicate_*`, `Eval_Comprehension_UnitVectorNoFilter_*` | new | add (Step 3) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_FilterUnitPredicate_*`, `Evaluate_SortByUnitKey_*`, `Evaluate_MapUnitVector_*`, `Evaluate_FilterEmptyResultUnitVector_*` | new | add (Step 5) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | existing dimensionless comprehension/filter/sortBy/map tests | none | verify still green (no-op helper) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_UnitAwareCollections_*`, `Cli_SortIncompatibleUnits_*` | new | add (Step 6) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated) | regenerated | run `gen-golden.py` (Step 6) |

## Risks and Edge Cases

- **Risk: observable #2 (`let s = [...]; sort s`) fails as written.** → **Mitigation:** `s` collides with the seconds unit (documented spec §8a limitation, not a unit-logic bug). Verify with `speeds` (the spec's own §16 name). Out of scope to fix the parser; flagged here and at verify.
- **Edge: empty unit vector** (`filter (_ > 99 m) [10 m, 20 m]` → `[]`; `sort []` → `[]`). → **Handling:** `v with { Elements = empty }` preserves the (then-irrelevant) unit on an empty vector; the formatter renders `[]`. `NormalizeVectorUnits` returns `[]` unchanged for empty.
- **Edge: single-element unit vector** (`sort [5 m]` → `[5] m`). → **Handling:** `sort`'s `length <= 1` early return already preserves `v.Unit`; covered by Step 2 test.
- **Edge: NaN element in a unit vector** bound during iteration. → **Handling:** `ReattachElementUnit` skips NaN (`element is not NaNValue`), keeping NaN unitless (consistent with P3-017 NaN handling); `sort` still rejects NaN vectors via `ContainsNaN` → `Domain`.
- **Edge: first element dimensionless, rest unit-bearing** (`[5, 3 m]`). → **Handling:** rejected at construction by `NormalizeVectorUnits` (`UnitMismatch`) before any iteration; existing P3-017 tests cover it.
- **Edge: comprehension body producing mixed/incompatible units.** → **Handling:** routing the result through `NormalizeVectorUnits` raises `UnitMismatch` on incompatible body outputs — desirable and consistent with vector literals (engineering §16.4).
- **Edge: `map` result display format.** → **Handling:** `map` is left un-normalised (per-element units, spec §8a). The expected string in `Evaluate_MapUnitVector_BodySeesUnit` is confirmed against `ValueFormatter` during RED and tuned to the formatter's actual per-element rendering if needed.
- **Risk: double-scaling in filter/sortBy.** → **Mitigation:** re-attachment (Step 4) is used *only* for predicate/key evaluation; the elements placed in the result are the original bare magnitudes from `v.Elements`, with the unit restored once via `v with { Elements = ... }`. No double conversion.
- **Out-of-scope follow-up (flagged):** `reduce`/`zipWith` over unit vectors still bind bare elements via `ApplyCallable2` and lose units — same root cause, different binding site, not in P3-019's IN list. Candidate for a separate slice.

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
dotnet run --project src/Calc.Cli -- -e "sort [5 m, 300 cm, 1 km]"            # [3, 5, 1000] m
dotnet run --project src/Calc.Cli -- -e "let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]; sort speeds"  # [60, 85, 120, 150, 200] km/h  (observable #2 with spec's `speeds`; see decision note)
dotnet run --project src/Calc.Cli -- -e "sort [5 m, 3 kg]"; echo $?           # Error[unit-mismatch], exit 3
dotnet run --project src/Calc.Cli -- -e "let r = [280 K, 350 K, 300 K]; [x for x in r if x > 320 K]"  # [350] K
```
