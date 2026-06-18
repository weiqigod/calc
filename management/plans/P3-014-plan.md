# Implementation Plan: P3-014

## Overview

Add the statistics built-ins `sum`, `mean`, `count`, and the dual-arity `min`/`max`
(vector-fold form and two-scalar form) to `Calc.Core/Functions/BuiltinFunctions`,
with spec §7 semantics: `sum [] = 0`, `mean []` → `ErrorKind.EmptyCollection`,
`count` counts non-NaN elements, and `sum`/`mean` propagate NaN.

## Task Details

- **ID:** P3-014
- **Title:** Statistics: sum, mean, count, min, max (vector + scalar min/max)
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-001 | Vector literals and indexing | done |

## Key Architectural Decisions

1. **`ErrorKind.EmptyCollection` must be added** — the enum does not contain it today
   (last member is `LambdaNotValue`; verified by grep — zero existing references). The
   spec (§7 line 516, §"Errors" line 1733, 1772–1773) and the engineering design list it
   as a planned kind. It is **appended at the end** of the enum so existing ordinals are
   unchanged. `ErrorFormatter.KindToken` auto-derives the kebab token `empty-collection`,
   so no formatter change is required. The spec even pins the exact message
   (`'mean' requires a non-empty vector`, §1773) — the helper reproduces it.

2. **`sum`/`mean`/`count` are single-vector functions** registered through the existing
   `Unary` adapter (arity-1 enforcement for free).

3. **`min`/`max` are dual-arity** and therefore registered as **custom variadic table
   functions** (the `round` pattern), NOT via `Unary`/`Binary`. A single `MinMax(args,
   span, isMin)` helper dispatches on `args.Length`: 1 vector → fold; 2 scalars → compare;
   anything else → `ErrorKind.Arity`.

4. **Float-promotion follows existing precedent**:
   - `mean` always float-promotes → `new ScalarValue(value, IsFloat: true)` (the `Norm`/`Det`
     pattern). `mean [1,2,3,4,5]` displays `3.0`.
   - `sum` preserves natural type → `FromDecimal(total)` (the `Dot` pattern). `sum [1,2,3,4,5]`
     = `15`; `sum []` = `0` (IntegerValue).
   - `min`/`max` return the **original selected element** unchanged, so the result type
     follows the winner (`min [1, 2.5]` → integer `1`; `min [1.5, 2]` → float `1.5`).
   - `count` → `IntegerValue`.

5. **NaN handling** (cites spec §7 line 680, §"Special Values" line 1510):
   - `sum`/`mean`: if any element is `NaNValue`, return `new NaNValue()` (propagate).
   - `count`: exclude `NaNValue` elements (`count [1, NaN, 3]` = 2, contrasting `length` = 3).
   - `min`/`max`: **propagate NaN** (return `NaNValue` if any element/operand is NaN).
     The spec does not pin min/max-on-NaN behavior; propagation is the documented decision —
     consistent with sum/mean, and it avoids the comparison-against-NaN ambiguity (spec
     §1509 says ordering comparisons against NaN are false; `SortKeyComparer` errors on NaN
     keys). The nan-skipping variants are explicitly OUT of scope (P3-016).

6. **min/max comparison uses bare magnitudes via `ToDecimal`** — the unit-aware ordering
   in `Evaluator` (`ReconcileForComparison`, `SortKeyComparer`) needs `_units`, which is
   not reachable from `Calc.Core/Functions`. Unit-aware stats are explicitly OUT of scope
   (P3-019). The original element is tracked so its type is preserved on return.

7. **`count` does not call `ToDecimal`** — it only inspects NaN-ness, so `count [true, false]`
   = 2. This matches "counts non-NaN elements" literally and is a deliberate, tested
   divergence from `sum`/`mean`/`min`/`max` (which reject non-numeric elements via `ToDecimal`).

8. **Matrices and scalars are rejected by `sum`/`mean`/`count`** (`ErrorKind.Type`); scope is
   vectors and the spec §7 stats examples are all vectors.

9. **Help/golden wiring**:
   - REPL `:info NAME` works automatically once `Info` entries are added.
   - The function-listing in scope of "`:help` lists sum/mean/count/min/max" is the **CLI
     `--help`** (`Program.cs`), which already advertises `Functions:` and `Linear algebra:`
     lines. A new `Statistics:` line is added there (the `Cli_Help_Advertises…` integration
     precedent asserts on `--help`).
   - Golden cases go in `docs/golden/examples.md` (the corpus source) and are regenerated
     into `tests/Calc.Golden.Tests/golden-examples.tsv` via `python3 scripts/gen-golden.py`.
     The spec §7 block uses a plain fence (not `#=>`), so it is not auto-collected. `mean []`
     is an error (no stdout) and therefore is NOT goldenable — it is covered by unit +
     integration tests instead.

## Implementation Steps

### Step 1: Add `ErrorKind.EmptyCollection`

**Rationale:** Smallest possible change with no behavioral surface; every later step that
raises the empty-collection error depends on it, and appending it keeps existing ordinals stable.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Append `EmptyCollection` member |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Assert `KindToken(EmptyCollection) == "empty-collection"` |

#### Current Code (tail of the enum)
```csharp
    LambdaNotValue,
}
```

#### New Code
```csharp
    LambdaNotValue,

    /// <summary>An aggregate (mean/median/…) that requires a non-empty collection was
    /// given an empty one. Renders as <c>empty-collection</c> (spec §7).</summary>
    EmptyCollection,
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData(ErrorKind.EmptyCollection, "empty-collection")]
public void KindToken_EmptyCollection_IsKebabCased(ErrorKind kind, string expected) =>
    Assert.Equal(expected, ErrorFormatter.KindToken(kind));
```
(Match the existing `DivisionByZero → division-by-zero` test shape; if the formatter test uses
`[MemberData]` or an existing theory, add the inline case there instead.)

#### Impact on Existing Tests
- None. `EmptyCollection` is appended, so no existing ordinal shifts. No existing code references it.

---

### Step 2: Implement `sum`, `mean`, `count`

**Rationale:** Pure additions to `Table` plus private helpers; no interaction with existing
entries. Depends on Step 1 only for the `mean []` error.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add 3 `Table` entries + `Sum`/`Mean`/`Count`/`ContainsNaN`/`RequireVector` helpers |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | New `// P3-014: statistics` test region |

#### New Code — `Table` entries (after the `length` entry)
```csharp
// P3-014: statistics (spec §7)
["sum"] = Unary("sum", Sum),
["mean"] = Unary("mean", Mean),
["count"] = Unary("count", Count),
```

#### New Code — helpers (private static, near `Length`)
```csharp
/// <summary>Sum of a vector's elements; <c>sum []</c> = 0; propagates NaN (spec §7).
/// Natural type: an all-integer vector sums to an integer, otherwise a float.</summary>
private static CalcValue Sum(CalcValue arg, SourceSpan span)
{
    var v = RequireVector(arg, "sum", span);
    if (ContainsNaN(v))
    {
        return new NaNValue();
    }

    decimal total = 0m;
    foreach (var e in v.Elements)
    {
        total += ToDecimal(e, span);
    }

    return FromDecimal(total);          // sum [] → 0 (IntegerValue)
}

/// <summary>Arithmetic mean; always float-promoted (mean [1,2,3] → 3.0). Empty →
/// EmptyCollection; propagates NaN (spec §7).</summary>
private static CalcValue Mean(CalcValue arg, SourceSpan span)
{
    var v = RequireVector(arg, "mean", span);
    if (v.Elements.Length == 0)
    {
        throw new CalcError(ErrorKind.EmptyCollection, span,
            "'mean' requires a non-empty vector");
    }

    if (ContainsNaN(v))
    {
        return new NaNValue();
    }

    decimal total = 0m;
    foreach (var e in v.Elements)
    {
        total += ToDecimal(e, span);
    }

    return new ScalarValue(total / v.Elements.Length, IsFloat: true);
}

/// <summary>Count of non-NaN elements; contrast <c>length</c>, which counts all (spec §7).</summary>
private static CalcValue Count(CalcValue arg, SourceSpan span)
{
    var v = RequireVector(arg, "count", span);
    return new IntegerValue(v.Elements.Count(e => e is not NaNValue));
}

private static bool ContainsNaN(VectorValue v) => v.Elements.Any(e => e is NaNValue);

private static VectorValue RequireVector(CalcValue arg, string fn, SourceSpan span) =>
    arg as VectorValue ?? throw new CalcError(
        ErrorKind.Type, span,
        $"{fn} requires a vector, not a {TypeName.Of(arg)}",
        hint: $"{fn} is defined for vectors, e.g. {fn} [1, 2, 3]");
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("sum [1, 2, 3, 4, 5]", "15")]
[InlineData("sum []", "0")]
[InlineData("sum [10, 20, 30]", "60")]
[InlineData("sum [1.5, 2.5]", "4.0")]      // float element → float sum
public void Sum_Vector_ReturnsNaturalType(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("mean [1, 2, 3, 4, 5]", "3.0")]
[InlineData("mean [2, 4]", "3.0")]
[InlineData("mean [1, 2]", "1.5")]
public void Mean_Vector_FloatPromoted(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("count [1, 2, 3, 4, 5]", "5")]
[InlineData("count [1, NaN, 3]", "2")]
[InlineData("count []", "0")]
[InlineData("count [NaN, NaN]", "0")]
[InlineData("count [true, false]", "2")]   // count inspects NaN-ness only
public void Count_Vector_CountsNonNaN(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("sum [1, NaN, 3]", "NaN")]
[InlineData("mean [1, NaN, 3]", "NaN")]
public void Stats_WithNaN_PropagatesNaN(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Fact]
public void Mean_Empty_RaisesEmptyCollection() =>
    Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun("mean []").Error!.Kind);

[Theory]
[InlineData("sum 5")]
[InlineData("mean 5")]
[InlineData("count 5")]
[InlineData("sum [1, 2; 3, 4]")]           // matrix rejected
public void Stats_NonVector_RaisesType(string input) =>
    Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("sum [true, false]")]
[InlineData("mean [true]")]
public void Stats_NonNumericElement_RaisesType(string input) =>
    Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);
```
(Confirm the exact `Interpreter.Run` / `Interpreter.TryRun(...).Error!.Kind` helper shape against
the existing collection-function tests at the bottom of `BuiltinFunctionsTests.cs`; reuse the same
helpers and `Span()` convention.)

Optional property test:
```csharp
[Property]
public Property Sum_SingleElement_EqualsElement(int n) =>
    (Interpreter.Run($"sum [{n}]") == Interpreter.Run($"{n}")).ToProperty();
```

#### Impact on Existing Tests
- None. `sum`/`mean`/`count` were previously undefined; grep found no test asserting they are
  `Error[undefined]`.

---

### Step 3: Implement dual-arity `min`/`max`

**Rationale:** More logic than steps 1–2 (length-based dispatch) but fully isolated; it reuses
`ContainsNaN`/`ToDecimal` and the `EmptyCollection` kind from earlier steps.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add `min`/`max` `Table` entries + `MinMax` helper |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | min/max test cases |

#### New Code — `Table` entries (in the P3-014 block)
```csharp
["min"] = (args, span) => MinMax(args, span, isMin: true),
["max"] = (args, span) => MinMax(args, span, isMin: false),
```

#### New Code — helper
```csharp
/// <summary>
/// <c>min v</c> / <c>max v</c> — fold over a non-empty vector, returning the selected
/// element unchanged (type preserved). <c>min a b</c> / <c>max a b</c> — compare two
/// scalars (spec §7). NaN propagates: any NaN operand yields NaN. An empty vector →
/// <see cref="ErrorKind.EmptyCollection"/>; any other arity → <see cref="ErrorKind.Arity"/>.
/// </summary>
private static CalcValue MinMax(ImmutableArray<CalcValue> args, SourceSpan span, bool isMin)
{
    var name = isMin ? "min" : "max";

    if (args.Length == 1 && args[0] is VectorValue v)
    {
        if (v.Elements.Length == 0)
        {
            throw new CalcError(ErrorKind.EmptyCollection, span,
                $"'{name}' requires a non-empty vector");
        }

        if (ContainsNaN(v))
        {
            return new NaNValue();
        }

        var best = v.Elements[0];
        var bestKey = ToDecimal(best, span);
        for (var i = 1; i < v.Elements.Length; i++)
        {
            var key = ToDecimal(v.Elements[i], span);
            if (isMin ? key < bestKey : key > bestKey)
            {
                best = v.Elements[i];
                bestKey = key;
            }
        }

        return best;                 // original element → type preserved
    }

    if (args.Length == 2)
    {
        if (args[0] is NaNValue || args[1] is NaNValue)
        {
            return new NaNValue();
        }

        var a = ToDecimal(args[0], span);
        var b = ToDecimal(args[1], span);
        return (isMin ? a <= b : a >= b) ? args[0] : args[1];
    }

    throw ArityError(name, expected: "1 vector or 2 scalars", got: args.Length, span);
}
```
Notes: `min 5` (1 scalar arg) falls through to the arity branch (`got 1`), which is correct UX.
The 2-arg tie-break (`<=` for min, `>=` for max) returns the first operand on equality, preserving
its type.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("min [3, 1, 4, 1, 5]", "1")]
[InlineData("max [3, 1, 4, 1, 5]", "5")]
[InlineData("min [42]", "42")]
[InlineData("max [-2, -5, -1]", "-1")]
public void MinMax_VectorForm(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("min 3 7", "3")]
[InlineData("max 3 7", "7")]
[InlineData("min 7 3", "3")]
[InlineData("max -1 -2", "-1")]
public void MinMax_ScalarForm(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("min [1, 2.5]", "1")]          // integer winner stays integer
[InlineData("min [1.5, 2]", "1.5")]        // float winner stays float
[InlineData("min [3, 1, 4]", "1")]
public void MinMax_PreservesElementType(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("min [1, NaN, 3]", "NaN")]
[InlineData("max [1, NaN, 3]", "NaN")]
[InlineData("min 3 NaN", "NaN")]
public void MinMax_WithNaN_PropagatesNaN(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("min []")]
[InlineData("max []")]
public void MinMax_Empty_RaisesEmptyCollection(string input) =>
    Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("min 1 2 3")]
[InlineData("min")]
[InlineData("max 1 2 3")]
[InlineData("min 5")]
public void MinMax_BadArity_RaisesArity(string input) =>
    Assert.Equal(ErrorKind.Arity, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("min [true, false]")]
[InlineData("min 3 true")]
public void MinMax_NonNumericElement_RaisesType(string input) =>
    Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);
```

#### Impact on Existing Tests
- None. `min`/`max` were undefined names; the `min` *unit* (minutes, `unit min = 60 s`,
  spec §384) is unaffected because function-call position dispatches via `IsBuiltin` while
  unit position resolves through the unit registry (the `1 min => s` golden case is untouched).

---

### Step 4: Add `Info` entries (`:info` metadata)

**Rationale:** Trivially additive; enables `:info sum` and feeds the human-facing arity strings.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add 5 `Info` entries |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Assert `TryGetInfo` returns the new metadata |

#### New Code — `Info` entries
```csharp
["sum"] = new("1", "Sum of a vector's elements (0 for an empty vector). Propagates NaN."),
["mean"] = new("1", "Arithmetic mean of a non-empty vector (float-promoted). Propagates NaN."),
["count"] = new("1", "Number of non-NaN elements (contrast length, which counts all)."),
["min"] = new("1 vector or 2 scalars", "Minimum: smallest element of a vector, or the smaller of two scalars."),
["max"] = new("1 vector or 2 scalars", "Maximum: largest element of a vector, or the larger of two scalars."),
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("sum", "1")]
[InlineData("mean", "1")]
[InlineData("count", "1")]
[InlineData("min", "1 vector or 2 scalars")]
[InlineData("max", "1 vector or 2 scalars")]
public void TryGetInfo_Statistics_ReturnsArity(string name, string arity)
{
    Assert.True(BuiltinFunctions.TryGetInfo(name, out var info));
    Assert.Equal(arity, info.Arity);
}
```

#### Impact on Existing Tests
- None.

---

### Step 5: Advertise statistics in CLI `--help`

**Rationale:** Documentation-only; satisfies the "lists sum/mean/count/min/max" DoD line and
keeps the always-runnable help honest.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add a `Statistics:` line after the `Linear algebra:` line (~line 203) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | `Cli_Help_AdvertisesStatistics` |

#### New Code — help text (inserted after the `Linear algebra:` block)
```
    Statistics: sum v, mean v (float-promoted), count v (non-NaN count) over a vector;
      min and max take a vector (min [3,1,4] is 1) or two scalars (min 3 7 is 3).
      sum [] is 0; mean [] is an empty-collection error; sum/mean propagate NaN.
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Cli_Help_AdvertisesStatistics()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    foreach (var fn in new[] { "sum", "mean", "count", "min", "max" })
    {
        Assert.Contains(fn, result.Stdout);
    }
}
```
(Model on the existing `Cli_Help_AdvertisesReduceZipSort`.)

#### Impact on Existing Tests
- None. Existing `--help` assertions check for substrings still present.

---

### Step 6: Golden corpus + integration coverage

**Rationale:** Locks the spec §7 outputs (including the count-vs-length-on-NaN contrast) as an
unfakeable oracle; runs last because the cases must already be green.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | New ` ```calc ` block with statistics `#=>` cases |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Real-binary stats + empty-collection error |

#### New Code — golden block in `docs/golden/examples.md`
```calc
sum [1, 2, 3, 4, 5]        #=> 15
sum []                     #=> 0
mean [1, 2, 3, 4, 5]       #=> 3.0
count [1, 2, 3, 4, 5]      #=> 5
length [1, NaN, 3]         #=> 3
count [1, NaN, 3]          #=> 2
min [3, 1, 4, 1, 5]        #=> 1
max [3, 1, 4, 1, 5]        #=> 5
min 3 7                    #=> 3
max 3 7                    #=> 7
sum [1, NaN, 3]            #=> NaN
mean [1, NaN, 3]           #=> NaN
```
Then run `python3 scripts/gen-golden.py` to regenerate the TSV. CI's `gen-golden.py --check`
enforces freshness; the regenerated TSV is committed. `mean []` is intentionally excluded
(it errors; golden only checks stdout equality).

#### New Code — integration tests
```csharp
[Theory]
[InlineData("sum [1, 2, 3, 4, 5]", "15")]
[InlineData("mean [1, 2, 3, 4, 5]", "3.0")]
[InlineData("min 3 7", "3")]
public void Cli_Statistics_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_MeanEmpty_WritesEmptyCollectionExit3()
{
    var result = RunCli("-e", "mean []");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[empty-collection]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```
(Confirm the `RunCli` helper signature and the runtime-error exit code, 3, against existing
`CliTests` cases before writing.)

#### Impact on Existing Tests
- The golden test count grows; CI `--check` passes once the TSV is regenerated and committed.
  No existing golden case changes.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | `KindToken_EmptyCollection_…` | new | add case |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Sum_*`, `Mean_*`, `Count_*`, `Stats_*`, `MinMax_*`, `TryGetInfo_Statistics_*` | new | add region |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Help_AdvertisesStatistics`, `Cli_Statistics_PrintsResultExit0`, `Cli_MeanEmpty_…` | new | add cases |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated) | grows | regenerate via gen-golden.py |
| any existing test | — | none | — |

## Risks and Edge Cases

- **Risk: `EmptyCollection` enum reordering.** → **Mitigation:** append the member at the end;
  no existing ordinal shifts. `ErrorFormatter.KindToken` derives the kebab token automatically.
- **Risk: golden source confusion** (spec §7 fences are plain `#`, not `#=>`, so editing the spec
  adds nothing). → **Mitigation:** add cases to `docs/golden/examples.md` (the real corpus
  source) and regenerate the TSV.
- **Edge case: `mean []` is not goldenable** (it errors; golden checks stdout). → **Handling:**
  cover via unit (`TryRun().Error!.Kind`) and integration (`Error[empty-collection]`, exit 3).
- **Edge case: NaN in min/max** is unspecified by the spec. → **Handling:** propagate NaN
  (documented decision §5 above), consistent with sum/mean; nan-skipping is OUT (P3-016).
- **Edge case: `min []` / `max []`.** → **Handling:** `EmptyCollection` error (matching `mean`);
  no defined minimum of nothing.
- **Edge case: mixed int/float vectors.** → **Handling:** `sum`/`mean` accumulate in decimal
  (`FromDecimal` re-tightens for sum; `mean` forces float). `min`/`max` return the original
  selected element, so type follows the winner. Tested.
- **Edge case: non-numeric elements** (`true`/string/complex). → **Handling:** `sum`/`mean`/
  `min`/`max` reject via `ToDecimal` (`ErrorKind.Type`); `count` inspects only NaN-ness, so
  `count [true, false]` = 2 (deliberate, tested divergence).
- **Edge case: non-vector / matrix arg.** → **Handling:** `RequireVector` raises `ErrorKind.Type`;
  matrices intentionally rejected (scope is vectors).
- **Edge case: decimal overflow on extreme sums.** → **Handling:** match the `dot` precedent
  (no guard) for parity and simplicity; the scenario (>7.9e28 magnitude) is not in the observable
  or DoD. If a later review demands zero unhandled paths, wrap the accumulation loops in
  try/catch → `ErrorKind.Overflow` (mirrors `factorial`/`lcm`).
- **Edge case: coverage ≥ 80% / no warnings.** → **Handling:** every helper is exercised by the
  `[Theory]` matrices; XML-doc comments on the helpers keep the analyzer quiet (the file already
  documents every helper); no nullable/unused-variable pitfalls in the proposed code.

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
dotnet run --project src/Calc.Cli -- -e "sum [1, 2, 3, 4, 5]"   # 15
dotnet run --project src/Calc.Cli -- -e "mean [1, 2, 3, 4, 5]"  # 3.0
dotnet run --project src/Calc.Cli -- -e "count [1, NaN, 3]"     # 2
dotnet run --project src/Calc.Cli -- -e "min [3, 1, 4, 1, 5]"   # 1
dotnet run --project src/Calc.Cli -- -e "min 3 7"               # 3
dotnet run --project src/Calc.Cli -- -e "sum []"                # 0
```
