# Implementation Plan: P3-015

## Overview

Add three statistics built-ins — `median`, `variance`, `stdev` — to `Functions/BuiltinFunctions`, mirroring the P3-014 single-vector reduction pattern (`mean`/`sum`/`count`). `median` returns the middle of a sorted copy (mean of the two middles for even counts); `variance`/`stdev` compute the *sample* statistic (divisor n-1) to match the spec's documented `variance [1,2,3,4,5] = 2.5`.

## Task Details
- **ID:** P3-015
- **Title:** Statistics: median, variance, stdev
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-014 | Statistics functions (sum/mean/count/min/max) | done |

## Key Architectural Decisions

These resolve the ambiguities flagged in the task YAML (`scope` says "document population vs sample choice"); decisions are made per "best judgment" pipeline rule.

1. **Sample variance (divisor n-1), not population.** The spec pins `variance [1,2,3,4,5] = 2.5`; population would be `2.0`. Locked by a golden. `stdev = sqrt(sample variance) = 1.58113883008`.
2. **n = 1 → `ErrorKind.Domain`.** Sample variance divides by `n-1 = 0`. Raising `Domain` (with a hint) ships the sad path with the happy path rather than silently emitting `Infinity`/`NaN`. `Domain` is the established kind for inputs that are mathematically undefined for the operation.
3. **Ordering contract (identical to `Mean`, extended): empty → NaN → single-element-Domain → compute.** Empty wins over NaN (`variance []` → EmptyCollection even with NaN present); NaN wins over the n=1 Domain check (`variance [NaN]` → NaN, not Domain).
4. **stdev precision: `(decimal)Math.Sqrt((double)variance)` wrapped in `ScalarValue(value, IsFloat: true)`, displayed at the default 12 significant digits** — mirrors `Norm`/`Det`. The observable/spec annotation `1.58` is a *rounded human note*; the real, golden-locked output is `1.58113883008`. This exactly mirrors how P3-014 reconciled spec `mean # 3` to the actual float render `3.0`.
5. **NaN propagates for all three** (returns `NaNValue`), including `median`, for consistency with the `mean`/`sum` siblings and the spec rule "standard versions propagate NaN". (Deliberate divergence from `sort`, which *rejects* NaN with Domain because ordering NaN is undefined; median short-circuits on NaN before any ordering occurs.)
6. **Mixed / unit-bearing elements: follow the P3-014 status quo.** Non-numeric elements (bool/string/complex) → `ErrorKind.Type` via the shared `ToDecimal` coercion. Unit-bearing numeric elements are computed on bare magnitudes (unit dropped), identical to current `sum`/`mean`/`norm`. Unit-aware stats are explicitly deferred to P3-019; no one-off unit-rejection path is added here.
7. **median element-type discipline:** odd count returns `FromDecimal(middle)` so an integer middle prints bare (`median [1,2,3,4,5]` → `3`, not `3.0`); even count is a division so it is always float-promoted (`median [1,2,3,4]` → `2.5`, `median [2,4,6,8]` → `5.0`).

This is a **purely additive** task: no public signature changes, no existing call sites affected, no existing test broken.

## Implementation Steps

Steps are ordered smallest blast radius first: tests (zero production impact) → the single additive source file → tiny help-string edit → golden corpus → integration tests.

### Step 1: Write failing unit + property tests in `BuiltinFunctionsTests.cs`

**Rationale:** RED first, per mandatory TDD. Tests have zero production blast radius and pin every behavior before any wiring exists.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add `[Theory]`/`[Fact]`/`[Property]` cases for median/variance/stdev |

#### Test helper context (verified)

`Interpreter` is the production type in `Calc.Core` (tests `using Calc.Core`). `Interpreter.Run(string)` returns the formatted output string; `Interpreter.TryRun(string)` returns a result with `.Output` and a nullable `.Error` (a `CalcError` exposing `.Kind`). Error assertions use `Interpreter.TryRun(input).Error!.Kind` (matching existing tests like `TryRun_DivisionByZero_CapturesError`).

#### Tests to Write FIRST (RED phase)

```csharp
// ─── P3-015: median / variance / stdev ────────────────────────────────────
[Theory]
[InlineData("median [1, 2, 3, 4, 5]", "3")]        // odd → middle element (bare int)
[InlineData("median [1, 2, 3, 4]", "2.5")]         // even → mean of two middles
[InlineData("median [3, 1, 2]", "2")]              // unsorted → sorted copy
[InlineData("median [42]", "42")]                  // single element
[InlineData("median [1, 2, 3, 4, 5, 6]", "3.5")]   // even, 6 elements
[InlineData("median [2, 4, 6, 8]", "5.0")]         // even, integral mean → float
[InlineData("median [-5, -1, -2]", "-2")]          // negatives, unsorted
public void Median_Vector(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("variance [1, 2, 3, 4, 5]", "2.5")]    // sample variance (n-1)
[InlineData("variance [2, 4]", "2.0")]             // ((2-3)^2+(4-3)^2)/(2-1)=2, float-promoted
public void Variance_Sample(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Fact]
public void Stdev_IsSqrtOfSampleVariance() =>
    Assert.Equal("1.58113883008", Interpreter.Run("stdev [1, 2, 3, 4, 5]"));

[Theory]
[InlineData("median []")]
[InlineData("variance []")]
[InlineData("stdev []")]
public void Stats2_Empty_RaisesEmptyCollection(string input) =>
    Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("median [1, NaN, 3]")]
[InlineData("variance [1, NaN, 3]")]
[InlineData("stdev [1, NaN, 3]")]
public void Stats2_WithNaN_PropagatesNaN(string input) =>
    Assert.Equal("NaN", Interpreter.Run(input));

[Theory]
[InlineData("variance [5]")]   // n-1 = 0 → Domain
[InlineData("stdev [5]")]
public void Stats2_SingleElement_RaisesDomain(string input) =>
    Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("median 5")]                // not a vector
[InlineData("variance [1, 2; 3, 4]")]   // matrix rejected
[InlineData("stdev [true, false]")]     // non-numeric element
public void Stats2_NonVectorOrNonNumeric_RaisesType(string input) =>
    Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);
```

Property tests (place near the existing P3-014 statistics-identity region). Build vectors with length ≥ 2 and no NaN; use small integer inputs to keep magnitudes exact.

```csharp
// stdev v ≈ sqrt(variance v) — numeric identity.
[Property]
public bool Stdev_EqualsSqrtVariance(...) { /* len>=2; compare within tolerance */ }

// variance v >= 0 — variance is never negative.
[Property]
public bool Variance_IsNonNegative(...) { /* len>=2 */ }

// median is order-independent: median (shuffle v) == median v.
[Property]
public bool Median_OrderIndependent(...) { /* len>=1 */ }
```

#### Impact on Existing Tests
- No existing tests affected (additive only).

### Step 2: Implement `median`, `variance`, `stdev` in `BuiltinFunctions.cs`

**Rationale:** Single additive source file; reuses existing helpers (`RequireVector`, `ContainsNaN`, `ToDecimal`, `FromDecimal`, `Math.Sqrt` pattern from `Norm`). Turns the RED tests GREEN.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Register 3 `Table` entries, 3 `Info` entries, 3 private methods + 1 shared helper |

#### Current Code (Table, after line 88)

```csharp
            // P3-014: statistics (spec §7)
            ["sum"] = Unary("sum", Sum),
            ["mean"] = Unary("mean", Mean),
            ["count"] = Unary("count", Count),
            ["min"] = (args, span) => MinMax(args, span, isMin: true),
            ["max"] = (args, span) => MinMax(args, span, isMin: false),
```

#### New Code (Table — insert the new block immediately after the `max` line)

```csharp
            // P3-014: statistics (spec §7)
            ["sum"] = Unary("sum", Sum),
            ["mean"] = Unary("mean", Mean),
            ["count"] = Unary("count", Count),
            ["min"] = (args, span) => MinMax(args, span, isMin: true),
            ["max"] = (args, span) => MinMax(args, span, isMin: false),
            // P3-015: statistics — median, variance, stdev (spec §7)
            ["median"] = Unary("median", Median),
            ["variance"] = Unary("variance", Variance),
            ["stdev"] = Unary("stdev", Stdev),
```

#### Current Code (Info, after the P3-014 `count` entry near line 163)

```csharp
            // P3-014: statistics
            ["sum"] = new("1", "Sum of a vector's elements (0 for an empty vector). Propagates NaN."),
            ["mean"] = new("1", "Arithmetic mean of a non-empty vector (float-promoted). Propagates NaN."),
            ["count"] = new("1", "Number of non-NaN elements (contrast length, which counts all)."),
            ["min"] = new("1 vector or 2 scalars", "Minimum: smallest element of a vector, or the smaller of two scalars."),
            ["max"] = new("1 vector or 2 scalars", "Maximum: largest element of a vector, or the larger of two scalars."),
```

#### New Code (Info — insert after the `max` Info entry)

```csharp
            // P3-015: statistics
            ["median"] = new("1", "Median of a non-empty vector (middle of the sorted copy; mean of the two middles for even counts). Propagates NaN."),
            ["variance"] = new("1", "Sample variance (divisor n-1) of a vector with >= 2 elements (float-promoted). Propagates NaN."),
            ["stdev"] = new("1", "Sample standard deviation: sqrt(variance). Needs >= 2 elements. Propagates NaN."),
```

(`BuiltinInfo` is `record BuiltinInfo(string Arity, string Description)`; `new("1", "...")` matches the existing entries.)

#### New Code (methods — place in the P3-014 statistics region, after `Count`, before `MinMax`)

```csharp
/// <summary>
/// <c>median v</c> — middle of a sorted copy of a non-empty vector (odd count),
/// or the mean of the two middle elements (even count, float-promoted). Empty →
/// <see cref="ErrorKind.EmptyCollection"/>; propagates NaN (spec §7). Unit-aware
/// median is deferred to P3-019; magnitudes are compared dimensionlessly here.
/// </summary>
private static CalcValue Median(CalcValue arg, SourceSpan span)
{
    var v = RequireVector(arg, "median", span);
    if (v.Elements.Length == 0)
    {
        throw new CalcError(ErrorKind.EmptyCollection, span,
            "'median' requires a non-empty vector");
    }

    if (ContainsNaN(v))
    {
        return new NaNValue();
    }

    var sorted = v.Elements.Select(e => ToDecimal(e, span)).OrderBy(d => d).ToArray();
    var n = sorted.Length;
    if (n % 2 == 1)
    {
        return FromDecimal(sorted[n / 2]);   // integer middle prints bare
    }

    return new ScalarValue((sorted[n / 2 - 1] + sorted[n / 2]) / 2m, IsFloat: true);
}

/// <summary>
/// <c>variance v</c> — sample variance (divisor n-1) of a vector with >= 2 elements
/// (spec §7: <c>variance [1,2,3,4,5] = 2.5</c>, float-promoted). Empty →
/// <see cref="ErrorKind.EmptyCollection"/>; single element → <see cref="ErrorKind.Domain"/>
/// (n-1 = 0); propagates NaN.
/// </summary>
private static CalcValue Variance(CalcValue arg, SourceSpan span)
{
    var v = RequireVector(arg, "variance", span);
    if (TrySampleVariance(v, "variance", span, out var variance))
    {
        return new ScalarValue(variance, IsFloat: true);
    }

    return new NaNValue();   // NaN element propagated
}

/// <summary>
/// <c>stdev v</c> — sample standard deviation: sqrt of the sample variance (spec §7).
/// Same domain rules as <see cref="Variance"/>; sqrt computed in double then re-decimal,
/// mirroring <see cref="Norm"/>. The spec's "1.58" is a rounded note; actual output is
/// 12 significant digits. Propagates NaN.
/// </summary>
private static CalcValue Stdev(CalcValue arg, SourceSpan span)
{
    var v = RequireVector(arg, "stdev", span);
    if (TrySampleVariance(v, "stdev", span, out var variance))
    {
        return new ScalarValue((decimal)Math.Sqrt((double)variance), IsFloat: true);
    }

    return new NaNValue();
}

/// <summary>
/// Sample variance (divisor n-1) shared by <see cref="Variance"/> and <see cref="Stdev"/>,
/// so <c>stdev == sqrt(variance)</c> is structurally guaranteed. Ordering: empty →
/// <see cref="ErrorKind.EmptyCollection"/>; any NaN → returns <see langword="false"/>
/// (caller yields NaN); single element → <see cref="ErrorKind.Domain"/>. Otherwise sets
/// <paramref name="result"/> and returns <see langword="true"/>.
/// </summary>
private static bool TrySampleVariance(VectorValue v, string fn, SourceSpan span, out decimal result)
{
    result = 0m;
    if (v.Elements.Length == 0)
    {
        throw new CalcError(ErrorKind.EmptyCollection, span,
            $"'{fn}' requires a non-empty vector");
    }

    if (ContainsNaN(v))
    {
        return false;   // caller returns NaNValue
    }

    if (v.Elements.Length < 2)
    {
        throw new CalcError(ErrorKind.Domain, span,
            $"'{fn}' requires at least 2 elements for sample variance",
            hint: "sample variance divides by n-1, which is 0 for a single element");
    }

    decimal mean = 0m;
    foreach (var e in v.Elements)
    {
        mean += ToDecimal(e, span);
    }

    mean /= v.Elements.Length;

    decimal sumSq = 0m;
    foreach (var e in v.Elements)
    {
        var d = ToDecimal(e, span) - mean;
        sumSq += d * d;
    }

    result = sumSq / (v.Elements.Length - 1);
    return true;
}
```

Note: the `CalcError` constructor `hint:` argument must match the actual signature used elsewhere (e.g. `new CalcError(ErrorKind, span, message, hint: ...)` — confirm the parameter name during execute; if it differs, drop or rename to the real optional-hint parameter). `Math.Sqrt`, `decimal`, and `Enumerable.Select/OrderBy` keep this I/O-free (Calc.Core boundary respected).

#### Impact on Existing Tests
- None. `Names` gains three entries; no test asserts a hard-coded builtin count (verified by grep). Confirm during execute by running the full `Calc.Core.Tests` suite.

### Step 3: Extend the CLI `--help` Statistics block

**Rationale:** Tiny string edit; satisfies the DoD "`:help` lists median/variance/stdev" and the integration help test. (P3-014 set the precedent that the `--help` Statistics block is the surface this DoD item maps to.)

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Append median/variance/stdev to the Statistics help block (lines 205-207) |

#### Current Code

```
    Statistics: sum v, mean v (float-promoted), count v (non-NaN count) over a vector;
      min and max take a vector (min [3,1,4] is 1) or two scalars (min 3 7 is 3).
      sum [] is 0; mean [] is an empty-collection error; sum/mean propagate NaN.
```

#### New Code (append one line to the block)

```
    Statistics: sum v, mean v (float-promoted), count v (non-NaN count) over a vector;
      min and max take a vector (min [3,1,4] is 1) or two scalars (min 3 7 is 3).
      sum [] is 0; mean [] is an empty-collection error; sum/mean propagate NaN.
      median v, variance v (sample, n-1), stdev v (= sqrt variance); variance/stdev
      need >= 2 elements (single element is an error); all three propagate NaN.
```

#### Impact on Existing Tests
- `Cli_Help_AdvertisesStatistics` is *extended* in Step 5 (names added). Existing assertions still hold (monotonic).

### Step 4: Add goldens and regenerate the corpus

**Rationale:** Goldens lock the *actual* output and are the unfakeable oracle. Append `#=>` lines to the existing P3-014 statistics fence in `docs/golden/examples.md`, then regenerate the TSV (CI runs `gen-golden.py --check` and fails if the committed TSV is stale).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Append a "P3-015" statistics fence with `#=>` lines |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` (do not hand-edit) |

#### New Code (append to `docs/golden/examples.md`, after the P3-014 statistics block)

````markdown
## Statistics — median, variance, stdev (spec §7) — P3-015

median picks the sorted-copy middle (mean of two middles for even counts);
variance/stdev are the sample statistic (divisor n-1). stdev's `#=>` is the
actual 12-significant-digit float render, not the spec's rounded `1.58`.

```calc
median [1, 2, 3, 4, 5]     #=> 3
median [1, 2, 3, 4]        #=> 2.5
median [3, 1, 2]           #=> 2
variance [1, 2, 3, 4, 5]   #=> 2.5
stdev [1, 2, 3, 4, 5]      #=> 1.58113883008
median [1, NaN, 3]         #=> NaN
variance [1, NaN, 3]       #=> NaN
stdev [1, NaN, 3]          #=> NaN
```
````

(Empty/single-element error cases produce no stdout, so they are covered by unit + integration tests, not goldens — mirroring P3-014's note for `mean []`.)

Then run:

```bash
python3 scripts/gen-golden.py
```

#### Impact on Existing Tests
- `SpecGoldenTests` gains rows via `[MemberData]` automatically. Existing golden rows are unchanged (the generator preserves source order and rewrites deterministically). Both `examples.md` and the regenerated TSV must be committed.

### Step 5: Add integration tests

**Rationale:** DoD requires the real binary exercised (median odd/even + variance). Mirror `Cli_Statistics_PrintsResultExit0` and `Cli_MeanEmpty_WritesEmptyCollectionExit3`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add result/exit-0 cases, empty-collection exit-3 cases; extend the help-names assertion |

#### New Code

```csharp
[Theory]
[InlineData("median [1, 2, 3, 4, 5]", "3")]
[InlineData("median [1, 2, 3, 4]", "2.5")]
[InlineData("variance [1, 2, 3, 4, 5]", "2.5")]
[InlineData("stdev [1, 2, 3, 4, 5]", "1.58113883008")]
public void Cli_Statistics2_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Theory]
[InlineData("median []")]
[InlineData("variance []")]
[InlineData("stdev []")]
public void Cli_Stats2Empty_WritesEmptyCollectionExit3(string expr)
{
    var result = RunCli("-e", expr);
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[empty-collection]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

Extend the existing help assertion (line ~2143):

```csharp
foreach (var fn in new[] { "sum", "mean", "count", "min", "max", "median", "variance", "stdev" })
{
    Assert.Contains(fn, result.Stdout);
}
```

#### Impact on Existing Tests
- `Cli_Help_AdvertisesStatistics` is extended (monotonic); the new names are present after Step 3.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | new `Median_*`, `Variance_*`, `Stdev_*`, `Stats2_*` + 3 properties | new | add (RED first) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Statistics2_PrintsResultExit0`, `Cli_Stats2Empty_WritesEmptyCollectionExit3` | new | add |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Help_AdvertisesStatistics` | extend | add 3 names to the array |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated `[MemberData]` rows) | append | regenerate via `gen-golden.py` |
| any test asserting builtin count | — | none | verified no such test exists |

## Risks and Edge Cases

- **Risk: stdev `1.58` vs `1.58113883008` mismatch.** The observable/spec `1.58` is a rounded annotation; at 12 sig digits the real output is `1.58113883008`. → **Mitigation:** every test (unit/golden/integration) asserts the actual `1.58113883008`; code comment notes the rounding. Mirrors P3-014's `mean # 3` → `3.0` reconciliation.
- **Edge case: n = 1 (single element).** `variance [5]` / `stdev [5]` would divide by `n-1 = 0`. → **Handling:** raise `ErrorKind.Domain` with a hint; tested.
- **Edge case: empty vs single-element vs NaN ordering.** `variance []` must be EmptyCollection (not Domain); `variance [NaN]` must be NaN (not Domain). → **Handling:** ordering empty → NaN → single-element-Domain → compute, enforced in `TrySampleVariance`; tested by `Stats2_Empty_*`, `Stats2_WithNaN_*`, `Stats2_SingleElement_*`.
- **Edge case: NaN propagation through median.** → **Handling:** `ContainsNaN` short-circuits to `NaNValue` before any sorting; tested.
- **Edge case: even-count integral median (`[2,4,6,8]` → `5.0`).** A division → float-promoted, not bare `5`. → **Handling:** even branch always returns `ScalarValue(IsFloat: true)`; tested.
- **Edge case: non-numeric / matrix / scalar argument.** → **Handling:** `RequireVector` rejects non-vectors with Type; `ToDecimal` rejects bool/string/complex elements with Type; tested.
- **Risk: golden corpus staleness.** Editing `examples.md` without regenerating the TSV fails CI `gen-golden.py --check`. → **Mitigation:** Step 4 regenerates and commits the TSV.
- **Risk: `CalcError` hint parameter name.** The `hint:` named argument must match the real constructor; → **Mitigation:** confirm the optional-hint parameter name in `Errors/CalcError.cs` during execute and adjust if needed.
- **Boundary: Calc.Core stays I/O-free.** The functions use only decimal arithmetic, `Math.Sqrt`, and LINQ — no I/O. Confirmed.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:

```bash
dotnet run --project src/Calc.Cli -- -e "median [1, 2, 3, 4, 5]"   # 3
dotnet run --project src/Calc.Cli -- -e "variance [1, 2, 3, 4, 5]" # 2.5
dotnet run --project src/Calc.Cli -- -e "stdev [1, 2, 3, 4, 5]"    # 1.58113883008 (spec note: ~1.58)
dotnet run --project src/Calc.Cli -- -e "median [1, 2, 3, 4]"      # 2.5
```
