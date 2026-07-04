# Implementation Plan: P3-023

## Overview

Make `median`, `variance`, and `stdev` unit-aware, matching the precedent set by `sum`/`mean`
(P3-018). `median` and `stdev` reuse the existing `ReattachAggregateUnit` helper (result unit
equals the input unit). `variance` requires a **squared** unit (`cm` → `cm^2`), computed via
`UnitArithmetic.CombinePower(unit, null, 2m, span)` — **not** `CombineMultiplicative` as the
task's `scope` field suggests; empirical verification shows `CombineMultiplicative` produces
the wrong spelling (`cm*cm`) because it has no registry to normalize the compound name, while
`CombinePower` produces the correct `cm^2` via `UnitNaming.Power`.

## Task Details
- **ID:** P3-023
- **Title:** Make median, variance, and stdev unit-aware like mean and sum
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-015 | Statistics: median, variance, stdev | done |
| P3-018 | Unit-aware stats (sum/mean) + elementwise vector ops | done |

## Root-Cause / Current-State Analysis (confirmed by reading the code and running the built binary)

`src/Calc.Core/Functions/BuiltinFunctions.cs`:

- `ReattachAggregateUnit(VectorValue v, CalcValue result, bool tightenIntegral)` (line 1531)
  is the helper `Sum` (line ~2147, `tightenIntegral: false`) and `Mean` (line ~2175,
  `tightenIntegral: true`) already call. If `v.Unit is null` it returns `result` unchanged;
  otherwise it re-attaches `v.Unit`, with `tightenIntegral: true` re-tightening an
  exact-integer float result to a bare `IntegerValue` + unit (the "179 cm" rule, spec §7).
- `Median` (line 2191), `Variance` (line 2222), and `Stdev` (line 2239) operate only on
  `v.Elements` (pre-normalized bare magnitudes, per P3-017's `NormalizeVectorUnits`) and
  never read `v.Unit` — the unit is silently dropped. `Median`'s own doc comment (line
  2188-2189) says *"Unit-aware median is deferred to P3-019"* — stale, must be corrected.
- `TrySampleVariance` (line 2257) is the shared helper for `Variance`/`Stdev`; it guards
  empty (→ `ErrorKind.EmptyCollection`), NaN-containing (→ returns `false`, caller yields
  `NaNValue`), and single-element (→ `ErrorKind.Domain`, n-1=0) cases *before* any unit logic
  would run — none of these guards need to change.
- `Median`/`Variance`/`Stdev` are called only from the dispatch table (lines 93-95) and from
  `NanMedian`/`NanStdev` (there is no `NanVariance`), which delegate through `FilterNaN` —
  already unit-preserving since P3-018. So `nanmedian`/`nanstdev` become unit-aware **for
  free** once `Median`/`Stdev` are fixed; no separate code change needed for them.

**The squared-unit call — verified against `src/Calc.Core/Units/UnitArithmetic.cs`:**

```csharp
// CombineMultiplicative (line 91) returns (UnitDimension? Unit, decimal MagnitudeScaleFixup).
// With no registry (registry: null, the default), the display-name fallback chain
// (line 158-160) is: registry?.NormalizeDisplayName(...) ?? registry?.NormalizeBaseUnitName(...)
// ?? compoundName — both registry calls short-circuit to null, so it falls through to
// compoundName = UnitNaming.Multiply(leftName, rightName) = $"{left}*{right}" = "cm*cm".
//
// CombinePower (line 178) takes (UnitDimension? baseUnit, UnitDimension? exponentUnit,
// decimal exponentValue, SourceSpan operatorSpan) and returns UnitDimension? directly.
// For a unit-bearing base with integer exponent 2, it returns
// baseUnit.Value.Pow(2) with { DisplayName = UnitNaming.Power(baseName, 2) }, and
// UnitNaming.Power spells this "cm^2" (confirmed by the existing (5 cm)^2 -> 25 cm^2 path).
// For a null (dimensionless) base it returns null (line 195-198) — the correct no-op.
```

Empirically verified against the real binary:

```
5 cm * 5 cm   ->  25 cm*cm      (CombineMultiplicative path — wrong spelling for our purpose)
(5 cm)^2      ->  25 cm^2       (CombinePower path — correct)
```

**Current (broken) behavior, verified against the real binary:**

```
median   [180 cm, 175 cm, 183 cm]  -> 180              (want: 180 cm)
variance [180 cm, 175 cm, 183 cm]  -> 16.3333333333    (want: 16.3333333333 cm^2)
stdev    [180 cm, 175 cm, 183 cm]  -> 4.04145188433    (want: 4.04145188433 cm)
median   [2 cm, 4 cm]              -> 3.0              (want: 3 cm, integer-tightened)
median   [180 cm, 183 cm]          -> 181.5            (want: 181.5 cm)
median   [5 m, 300 cm]             -> 4.0              (want: 4 m; normalizes to [5,3] Unit=m at
                                                          construction, even count -> mean 4)
stdev    [2 cm, 4 cm]              -> 1.41421356237    (want: 1.41421356237 cm)
variance [2 cm, 4 cm]              -> 2.0              (want: 2 cm^2, integer-tightened)
variance [1 km, 2 km, 3 km]        -> 1.0              (want: 1 km^2, integer-tightened)
nanmedian [180 cm, NaN cm, 183 cm] -> 181.5            (want: 181.5 cm, free via Median fix)
nanstdev  [180 cm, NaN cm, 183 cm] -> 2.12132034356    (want: 2.12132034356 cm, free via Stdev fix)
median   [1, 2, 3]                 -> 2                (dimensionless — must stay unchanged)
median []  / variance []  / stdev []      -> Error[empty-collection], exit 3 (must stay unchanged)
variance [5 cm] / stdev [5 cm]            -> Error[domain], exit 3 (must stay unchanged)
median [5 m, 3 kg] / variance / stdev     -> Error[unit-mismatch], exit 3 (must stay unchanged;
                                              inherited from P3-017 construction-time normalization)
median [1 m, NaN m, 3 m] / variance / stdev -> NaN (unit-less NaN, must stay unchanged)
```

## Design Decisions (resolved; no open questions remain)

1. **Squared-unit computation uses `CombinePower`, not `CombineMultiplicative`.** The task's
   `scope` field names `CombineMultiplicative` but empirical verification (above) shows it
   yields `cm*cm`, which fails acceptance behavior #3 (`cm^2`). `CombinePower(v.Unit,
   exponentUnit: null, exponentValue: 2m, span)` is correct and is already proven correct
   elsewhere in the codebase (`(5 cm)^2 -> 25 cm^2`).
2. **`Median`/`Stdev` reuse `ReattachAggregateUnit` directly** (their result is dimensionally
   equal to the input) with `tightenIntegral: true`, matching `Mean`'s precedent — so an
   integral unit-bearing median/stdev/variance result displays bare + unit (`4 m`, `3 cm`,
   `2 cm^2`) rather than `4.0 m`. This affects only integral results on unit vectors; every
   dimensionless result is untouched (the `v.Unit is null` short-circuit), and no acceptance
   behavior depends on the flag value either way, but it keeps the family internally
   consistent (odd-count median already returns a bare int unconditionally).
3. **`Variance` needs a new `ReattachAggregateUnit(UnitDimension? unit, CalcValue result, bool
   tightenIntegral)` overload** taking the unit directly (rather than a `VectorValue`), since
   its unit differs from `v.Unit`. The existing `VectorValue` overload becomes a one-line
   delegate to the new overload — a pure, behavior-preserving refactor for `Sum`/`Mean`.
4. **Mixed-unit and incompatible-unit collections** need no new handling — P3-017's
   construction-time `NormalizeVectorUnits` already normalizes compatible mixed units
   (`[5 m, 300 cm]` -> `[5, 3] {Unit=m}`) and raises `ErrorKind.UnitMismatch` for incompatible
   ones, before any aggregate function runs. Verified against the binary above.
5. **Empty / single-element / NaN edge cases** are unaffected — all three guards in
   `Median`/`TrySampleVariance` fire before the new unit-reattachment code path is reached,
   and `ReattachAggregateUnit`/`CombinePower` both no-op on `NaNValue`/`null`. Verified above.

## Implementation Steps

### Step 1: Add a unit-taking overload of `ReattachAggregateUnit` (pure refactor, no behavior change)
**Rationale:** Smallest possible blast radius — a delegating overload that changes no
observable behavior for the two existing callers (`Sum`, `Mean`). Landing this first, alone,
keeps the full existing test suite green and isolates any regression in later steps to the
new call sites.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Split `ReattachAggregateUnit` into a `UnitDimension?`-taking implementation plus a `VectorValue`-taking delegate |

#### Current Code (lines 1519-1543)
```csharp
    // Re-attach a vector's shared unit to a scalar aggregate (sum/mean).
    //
    // <paramref name="tightenIntegral"/> controls the "179 cm" rule (spec §7):
    //   true  — mean path: if the float-promoted result is an exact integer, re-tighten to
    //           IntegerValue+unit so "179.0 cm" formats as "179 cm".
    //   false — sum path: float-ness from a genuinely-float element is intentional; preserve
    //           it. Unit-vector elements are normalised to non-float at construction, so
    //           sum [1.5 m, 2.5 m] → "4 m" (not "4.0 m"); the float path applies only to
    //           dimensionless float vectors (e.g. sum [1.5, 2.5] → "4.0").
    //
    // Dimensionless vectors (Unit null) return the result unchanged.
    // NaN carries no unit and is returned as-is.
    private static CalcValue ReattachAggregateUnit(VectorValue v, CalcValue result, bool tightenIntegral) =>
        v.Unit is not { } unit
            ? result
            : result switch
            {
                IntegerValue i => i with { Unit = unit },
                ScalarValue { Value: var d } when tightenIntegral
                    && d == Math.Truncate(d) && d >= long.MinValue && d <= long.MaxValue
                    => new IntegerValue((long)d) { Unit = unit },
                ScalarValue s => s with { Unit = unit },
                NaNValue => result,
                _ => result with { Unit = unit },
            };
```

#### New Code
```csharp
    // Re-attach a vector's shared unit to a scalar aggregate (sum/mean/median/stdev).
    // Delegates to the unit-taking overload below using the vector's own unit — the common
    // case where the aggregate's result is dimensionally equal to the input (spec §7).
    //
    // Dimensionless vectors (Unit null) return the result unchanged.
    // NaN carries no unit and is returned as-is.
    private static CalcValue ReattachAggregateUnit(VectorValue v, CalcValue result, bool tightenIntegral) =>
        ReattachAggregateUnit(v.Unit, result, tightenIntegral);

    // Re-attach an explicit unit to a scalar aggregate. Used directly when the result's unit
    // differs from the input vector's unit — e.g. variance (P3-023), whose result is
    // dimensionally the SQUARED input unit (cm -> cm^2 via UnitArithmetic.CombinePower), not
    // the input unit itself.
    //
    // <paramref name="tightenIntegral"/> controls the "179 cm" rule (spec §7):
    //   true  — mean/median/stdev/variance path: if the float-promoted result is an exact
    //           integer, re-tighten to IntegerValue+unit so "179.0 cm" formats as "179 cm".
    //   false — sum path: float-ness from a genuinely-float element is intentional; preserve
    //           it. Unit-vector elements are normalised to non-float at construction, so
    //           sum [1.5 m, 2.5 m] → "4 m" (not "4.0 m"); the float path applies only to
    //           dimensionless float vectors (e.g. sum [1.5, 2.5] → "4.0").
    //
    // A null unit (dimensionless) returns the result unchanged. NaN carries no unit and is
    // returned as-is.
    private static CalcValue ReattachAggregateUnit(UnitDimension? unit, CalcValue result, bool tightenIntegral) =>
        unit is not { } u
            ? result
            : result switch
            {
                IntegerValue i => i with { Unit = u },
                ScalarValue { Value: var d } when tightenIntegral
                    && d == Math.Truncate(d) && d >= long.MinValue && d <= long.MaxValue
                    => new IntegerValue((long)d) { Unit = u },
                ScalarValue s => s with { Unit = u },
                NaNValue => result,
                _ => result with { Unit = u },
            };
```

#### Tests to Write FIRST (RED phase)
No new tests for this step alone (it is a pure, behavior-preserving refactor of an internal
private helper covered end-to-end by the existing `Stats_UnitVector_CarriesUnit` /
`Stats_DimensionlessVector_Unchanged` tests). The full existing suite (`dotnet test`) must
stay green after this step — that is the acceptance check for Step 1.

#### Impact on Existing Tests
- No existing tests affected (behavior-preserving refactor; `Sum`/`Mean` call sites unchanged).

---

### Step 2: Make `Median` unit-aware
**Rationale:** Second-smallest change — a single function, reusing the now-available helper
directly with no new unit-arithmetic call. Also fixes `nanmedian` for free via `FilterNaN`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | `Median`: reattach `v.Unit` to the result; correct the stale doc comment |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add `[Theory]` unit tests (write first) |

#### Current Code (lines 2185-2214)
```csharp
    /// <summary>
    /// <c>median v</c> — middle of a sorted copy of a non-empty vector (odd count),
    /// or the mean of the two middle elements (even count, float-promoted). Empty →
    /// <see cref="ErrorKind.EmptyCollection"/>; propagates NaN (spec §7). Unit-aware
    /// median is deferred to P3-019; magnitudes are compared dimensionlessly here.
    /// </summary>
    private static CalcValue Median(CalcValue arg, SourceSpan span, string fn = "median")
    {
        var v = RequireVector(arg, fn, span);
        if (v.Elements.Length == 0)
        {
            throw new CalcError(ErrorKind.EmptyCollection, span,
                $"'{fn}' requires a non-empty vector",
                hint: ErrorHints.EmptyCollection);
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
```

#### New Code
```csharp
    /// <summary>
    /// <c>median v</c> — middle of a sorted copy of a non-empty vector (odd count),
    /// or the mean of the two middle elements (even count, float-promoted). Empty →
    /// <see cref="ErrorKind.EmptyCollection"/>; propagates NaN (spec §7). Unit-aware
    /// (P3-023): a unit-bearing vector carries its shared unit onto the result
    /// (<c>median [180 cm, 175 cm, 183 cm] -&gt; 180 cm</c>), matching <see cref="Mean"/>.
    /// </summary>
    private static CalcValue Median(CalcValue arg, SourceSpan span, string fn = "median")
    {
        var v = RequireVector(arg, fn, span);
        if (v.Elements.Length == 0)
        {
            throw new CalcError(ErrorKind.EmptyCollection, span,
                $"'{fn}' requires a non-empty vector",
                hint: ErrorHints.EmptyCollection);
        }

        if (ContainsNaN(v))
        {
            return new NaNValue();
        }

        var sorted = v.Elements.Select(e => ToDecimal(e, span)).OrderBy(d => d).ToArray();
        var n = sorted.Length;
        CalcValue raw = n % 2 == 1
            ? FromDecimal(sorted[n / 2])   // integer middle prints bare
            : new ScalarValue((sorted[n / 2 - 1] + sorted[n / 2]) / 2m, IsFloat: true);
        return ReattachAggregateUnit(v, raw, tightenIntegral: true);
    }
```

#### Tests to Write FIRST (RED phase)

Add to `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs`, class `BuiltinFunctionPropertyTests`,
immediately after the `// ─── P3-018: unit-aware sum/mean` block (after line 1834, the end of
`Stats_IncompatibleUnitVector_RaisesUnitMismatch`):

```csharp
    // ─── P3-023: unit-aware median / variance / stdev ─────────────────────────

    [Theory]
    [InlineData("median [180 cm, 175 cm, 183 cm]", "180 cm")]      // odd -> element, unit carried (behavior 1)
    [InlineData("median [2 cm, 4 cm]", "3 cm")]                    // even, integral mean -> tightened
    [InlineData("median [180 cm, 183 cm]", "181.5 cm")]            // even, fractional mean -> float + unit
    [InlineData("median [5 m, 300 cm]", "4 m")]                    // 300cm normalises to 3m; sorted [3,5]; mean 4
    [InlineData("stdev [180 cm, 175 cm, 183 cm]", "4.04145188433 cm")]  // same unit (behavior 2)
    [InlineData("stdev [2 cm, 4 cm]", "1.41421356237 cm")]         // non-integral float + unit
    [InlineData("variance [180 cm, 175 cm, 183 cm]", "16.3333333333 cm^2")]  // SQUARED unit (behavior 3)
    [InlineData("variance [2 cm, 4 cm]", "2 cm^2")]                // integral variance -> tightened squared unit
    [InlineData("variance [1 km, 2 km, 3 km]", "1 km^2")]          // km^2 spelling preserved
    public void UnitStats2_CarriesUnit(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    // nan-variants inherit unit-awareness via FilterNaN (bonus, free with Median/Stdev fix)
    [Theory]
    [InlineData("nanmedian [180 cm, NaN cm, 183 cm]", "181.5 cm")]
    [InlineData("nanstdev [180 cm, NaN cm, 183 cm]", "2.12132034356 cm")]
    public void NanStats2_UnitVector_CarriesUnit(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    // Regression guards: dimensionless unchanged (behavior 5)
    [Theory]
    [InlineData("median [1, 2, 3, 4, 5]", "3")]
    [InlineData("median [1, 2, 3, 4]", "2.5")]
    [InlineData("variance [1, 2, 3, 4, 5]", "2.5")]
    [InlineData("stdev [1, 2, 3, 4, 5]", "1.58113883008")]
    [InlineData("variance [2, 4]", "2.0")]
    public void UnitStats2_Dimensionless_Unchanged(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    // Regression guards: empty-collection edge case unchanged (behavior 4)
    [Theory]
    [InlineData("median []")]
    [InlineData("variance []")]
    [InlineData("stdev []")]
    public void UnitStats2_Empty_StillRaisesEmptyCollection(string input) =>
        Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("variance [5 cm]")]   // n-1 = 0 -> Domain, even with a unit
    [InlineData("stdev [5 cm]")]
    public void UnitStats2_SingleElement_StillRaisesDomain(string input) =>
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(input).Error!.Kind);

    [Theory]
    [InlineData("median [1 m, NaN m, 3 m]")]
    [InlineData("variance [1 m, NaN m, 3 m]")]
    [InlineData("stdev [1 m, NaN m, 3 m]")]
    public void UnitStats2_WithNaN_StillPropagatesNaN(string input) =>
        Assert.Equal("NaN", Interpreter.Run(input));

    [Theory]
    [InlineData("median [5 m, 3 kg]")]
    [InlineData("variance [5 m, 3 kg]")]
    [InlineData("stdev [5 m, 3 kg]")]
    public void UnitStats2_IncompatibleUnits_RaisesUnitMismatch(string input) =>
        Assert.Equal(ErrorKind.UnitMismatch, Interpreter.TryRun(input).Error!.Kind);
```

All values above were verified directly against the built binary during planning (see
Root-Cause / Current-State Analysis).

After Step 2 alone, the `median`/`nanmedian` rows above pass; the `variance`/`stdev`/
`nanstdev` rows remain RED until Steps 3-4 land — expected and acceptable for a single
`dotnet test` run at the end of Step 2 (only the `median`-prefixed `[InlineData]` rows in the
combined `[Theory]` will flip green; xUnit reports per-`InlineData` results independently).

#### Impact on Existing Tests
- No existing tests affected. `Median_Vector` (line 1577), `Median_OrderIndependent` (line
  1668), and all `Stats2_*` guard tests (lines 1590-1615) use dimensionless vectors only, so
  `v.Unit is null` keeps them byte-identical.

---

### Step 3: Make `Stdev` unit-aware (same-unit rule)
**Rationale:** Same shape as Step 2 (direct reuse of `ReattachAggregateUnit`, no new
unit-arithmetic call) — ordered before `Variance` because it has zero interaction with the new
`UnitDimension?` overload's squared-unit caller, keeping that riskier change isolated to one
step.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | `Stdev`: reattach `v.Unit` to the result |

#### Current Code (lines 2233-2248)
```csharp
    /// <summary>
    /// <c>stdev v</c> — sample standard deviation: sqrt of the sample variance (spec §7).
    /// Same domain rules as <see cref="Variance"/>; sqrt computed in double then re-decimal,
    /// mirroring <see cref="Norm"/>. The spec's "1.58" is a rounded note; actual output is
    /// 12 significant digits. Propagates NaN.
    /// </summary>
    private static CalcValue Stdev(CalcValue arg, SourceSpan span, string fn = "stdev")
    {
        var v = RequireVector(arg, fn, span);
        if (TrySampleVariance(v, fn, span, out var variance))
        {
            return new ScalarValue((decimal)Math.Sqrt((double)variance), IsFloat: true);
        }

        return new NaNValue();
    }
```

#### New Code
```csharp
    /// <summary>
    /// <c>stdev v</c> — sample standard deviation: sqrt of the sample variance (spec §7).
    /// Same domain rules as <see cref="Variance"/>; sqrt computed in double then re-decimal,
    /// mirroring <see cref="Norm"/>. The spec's "1.58" is a rounded note; actual output is
    /// 12 significant digits. Propagates NaN. Unit-aware (P3-023): the result carries the
    /// SAME unit as the input (dimensionally, stdev has the same units as the data), e.g.
    /// <c>stdev [180 cm, 175 cm, 183 cm] -&gt; 4.04145188433 cm</c> — unlike <see cref="Variance"/>,
    /// which carries the squared unit.
    /// </summary>
    private static CalcValue Stdev(CalcValue arg, SourceSpan span, string fn = "stdev")
    {
        var v = RequireVector(arg, fn, span);
        if (TrySampleVariance(v, fn, span, out var variance))
        {
            var raw = new ScalarValue((decimal)Math.Sqrt((double)variance), IsFloat: true);
            return ReattachAggregateUnit(v, raw, tightenIntegral: true);
        }

        return new NaNValue();
    }
```

#### Tests to Write FIRST (RED phase)
Already written in Step 2 (the combined `UnitStats2_CarriesUnit`, `NanStats2_UnitVector_CarriesUnit`,
and regression-guard theories cover `stdev` rows too — TDD here means those specific
`[InlineData]` rows are red until this step's code lands, which is the intended incremental
RED->GREEN progression across Steps 2-4 within one already-written test block).

#### Impact on Existing Tests
- No existing tests affected. `Stdev_IsSqrtOfSampleVariance` (dimensionless, line 1587) and
  the `Stdev_EqualsSqrtVariance` property test (dimensionless generator, line 1619) are
  unaffected by the `v.Unit is null` short-circuit.

---

### Step 4: Make `Variance` unit-aware (squared unit)
**Rationale:** Ordered last — the only step introducing a new unit-arithmetic call
(`UnitArithmetic.CombinePower`) and the only one where the result unit differs from the input
unit, so it carries the most risk and benefits from the previous three steps' green baseline
to isolate any regression precisely to this change.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | `Variance`: compute the squared unit via `CombinePower` and reattach it |

#### Current Code (lines 2216-2231)
```csharp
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
```

#### New Code
```csharp
    /// <summary>
    /// <c>variance v</c> — sample variance (divisor n-1) of a vector with >= 2 elements
    /// (spec §7: <c>variance [1,2,3,4,5] = 2.5</c>, float-promoted). Empty →
    /// <see cref="ErrorKind.EmptyCollection"/>; single element → <see cref="ErrorKind.Domain"/>
    /// (n-1 = 0); propagates NaN. Unit-aware (P3-023): the result carries the SQUARED input
    /// unit — variance of length-valued data is dimensionally length² — computed via
    /// <see cref="UnitArithmetic.CombinePower"/> (e.g.
    /// <c>variance [180 cm, 175 cm, 183 cm] -&gt; 16.3333333333 cm^2</c>). Dimensionless input
    /// is unaffected.
    /// </summary>
    private static CalcValue Variance(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "variance", span);
        if (TrySampleVariance(v, "variance", span, out var variance))
        {
            var raw = new ScalarValue(variance, IsFloat: true);
            // cm -> cm^2 (null when v is dimensionless, leaving raw untouched).
            var squaredUnit = UnitArithmetic.CombinePower(v.Unit, exponentUnit: null, exponentValue: 2m, span);
            return ReattachAggregateUnit(squaredUnit, raw, tightenIntegral: true);
        }

        return new NaNValue();   // NaN element propagated
    }
```

#### Tests to Write FIRST (RED phase)
Already written in Step 2 (the `variance`-prefixed `[InlineData]` rows in `UnitStats2_CarriesUnit`,
`UnitStats2_Dimensionless_Unchanged`, `UnitStats2_SingleElement_StillRaisesDomain`,
`UnitStats2_WithNaN_StillPropagatesNaN`, and `UnitStats2_IncompatibleUnits_RaisesUnitMismatch`).
After this step, the entire block from Step 2 should be fully green.

#### Impact on Existing Tests
- No existing tests affected. `Variance_Sample` (dimensionless, line 1583) and
  `Variance_IsNonNegative` (dimensionless property test, line 1647) are unaffected.

---

### Step 5: Golden corpus, CLI integration tests, CHANGELOG, help text
**Rationale:** Completeness contract (`docs/DEVELOPMENT_PHILOSOPHY.md`) — every slice ships
with golden/integration coverage and user-visible documentation, not just unit tests. Ordered
last because it only locks in behavior already implemented and verified in Steps 1-4.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `## ... — P3-023` section with `#=>` examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Via `python3 scripts/gen-golden.py` (generated; do not hand-edit) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add CLI-level `[Theory]` tests exercising the real binary |
| `CHANGELOG.md` | modify | Add an `### Added`/`### Fixed` entry under `## [Unreleased]` |
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify (optional, low-risk) | `variance`'s `InfoEntry` description gains a one-clause note about squared units |

#### 5a. Golden corpus

Add to `docs/golden/examples.md`, immediately after the existing `## Unit-aware statistics and
elementwise vector ops (spec §7) — P3-018` section (after line 672), matching that section's
exact style:

```markdown
## Unit-aware median, variance, and stdev (spec §7) — P3-023

median/stdev carry the input unit; variance carries the SQUARED unit
(variance of length data is dimensionally length²).

\`\`\`calc
median [180 cm, 175 cm, 183 cm]     #=> 180 cm
stdev [180 cm, 175 cm, 183 cm]      #=> 4.04145188433 cm
variance [180 cm, 175 cm, 183 cm]   #=> 16.3333333333 cm^2
median [1, 2, 3, 4, 5]              #=> 3
\`\`\`
```

Then regenerate the TSV: `python3 scripts/gen-golden.py` (CI runs `--check`;
`tests/Calc.Golden.Tests/golden-examples.tsv` is a generated artifact keyed by
`docs/golden/examples.md:<line>` — do **not** hand-edit it).

#### 5b. CLI integration tests

Add to `tests/Calc.Integration.Tests/CliTests.cs`, immediately after the
`// ─── P3-018: unit-aware statistics and elementwise vector ops` block (after line 2526,
before the `// ─── P3-022` section at line 2528), matching that block's exact style
(`RunCli`, exit-code + stdout/stderr assertions):

```csharp
    // ─── P3-023: unit-aware median / variance / stdev ─────────────────────────

    [Theory]
    [InlineData("median [180 cm, 175 cm, 183 cm]", "180 cm")]
    [InlineData("stdev [180 cm, 175 cm, 183 cm]", "4.04145188433 cm")]
    [InlineData("variance [180 cm, 175 cm, 183 cm]", "16.3333333333 cm^2")]
    public void Cli_UnitStats2_PrintsResultExit0(string expr, string expected)
    {
        var result = RunCli("-e", expr);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected, result.Stdout.Trim());
        Assert.Equal(string.Empty, result.Stderr.Trim());
    }

    [Fact]
    public void Cli_VarianceIncompatibleUnits_Exit3()
    {
        var result = RunCli("-e", "variance [5 m, 3 kg]");
        Assert.Equal(3, result.ExitCode);
        Assert.Contains("Error[unit-mismatch]", result.Stderr);
        Assert.Equal(string.Empty, result.Stdout.Trim());
    }
```

This satisfies the DoD's "integration test exercises the real binary" and matches the exact
`observable` field of the task YAML.

#### 5c. CHANGELOG

Add a bullet under `## [Unreleased]` / `### Fixed` in `CHANGELOG.md` (after line 9, matching
the prose density/style of the existing P3-018/P3-022 entries), e.g.:

> **`median` and `stdev` now carry the input vector's unit, and `variance` carries its squared
> unit, matching `sum`/`mean`'s existing unit-aware behavior (P3-023).**
> `median [180 cm, 175 cm, 183 cm]` previously printed `180` (unit silently dropped); it now
> prints `180 cm`. `stdev` carries the same unit as the input (`stdev [180 cm, 175 cm, 183 cm]
> -> 4.04145188433 cm`); `variance` carries the *squared* unit, since variance of length-valued
> data is dimensionally length² (`variance [180 cm, 175 cm, 183 cm] -> 16.3333333333 cm^2`),
> computed via `UnitArithmetic.CombinePower` rather than `CombineMultiplicative` (the latter
> would spell the result `cm*cm` instead of `cm^2`). `nanmedian`/`nanstdev` inherit
> unit-awareness for free via the existing unit-preserving `FilterNaN`. Dimensionless vectors,
> empty-collection/single-element/NaN edge cases, and incompatible-unit errors are unchanged.

#### 5d. Help text (optional, low-risk, recommended for accuracy)

`BuiltinFunctions.cs` line 254, `variance`'s `InfoEntry` description, currently:
```csharp
["variance"] = new("1", "Sample variance (divisor n-1) of a vector with >= 2 elements (float-promoted). Propagates NaN.",
    new(["v"], 1), "statistics"),
```
Append a clause noting the squared-unit behavior:
```csharp
["variance"] = new("1", "Sample variance (divisor n-1) of a vector with >= 2 elements (float-promoted); unit-bearing input yields squared units (cm -> cm^2). Propagates NaN.",
    new(["v"], 1), "statistics"),
```
If this text is asserted verbatim anywhere (e.g. a `--help` snapshot test), update that
assertion in the same commit. (Grep check performed during planning found no test asserting
this exact string verbatim — only category/name membership tests like
`Cli_Help_AdvertisesStatistics`, which are unaffected.)

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Median_Vector`, `Variance_Sample`, `Stdev_IsSqrtOfSampleVariance`, `Stats2_*` guards, `Stdev_EqualsSqrtVariance`, `Variance_IsNonNegative`, `Median_OrderIndependent` | none | dimensionless-only inputs; `v.Unit is null` short-circuit keeps them byte-identical |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Stats_UnitVector_CarriesUnit`, `Stats_DimensionlessVector_Unchanged`, `Stats_IncompatibleUnitVector_RaisesUnitMismatch`, `NanSum_UnitVector_CarriesUnit`, `NanMean_UnitVector_CarriesUnit` | none | `Sum`/`Mean`/`FilterNaN` untouched; new `ReattachAggregateUnit` overload is behavior-preserving for the existing `VectorValue` overload |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | new: `UnitStats2_CarriesUnit`, `NanStats2_UnitVector_CarriesUnit`, `UnitStats2_Dimensionless_Unchanged`, `UnitStats2_Empty_StillRaisesEmptyCollection`, `UnitStats2_SingleElement_StillRaisesDomain`, `UnitStats2_WithNaN_StillPropagatesNaN`, `UnitStats2_IncompatibleUnits_RaisesUnitMismatch` | new, green after Steps 2-4 | add per plan Step 2 |
| `tests/Calc.Integration.Tests/CliTests.cs` | existing statistics tests (lines 2242-2327) | none | dimensionless-only or already-unit-aware (`sum`/`mean`) inputs |
| `tests/Calc.Integration.Tests/CliTests.cs` | new: `Cli_UnitStats2_PrintsResultExit0`, `Cli_VarianceIncompatibleUnits_Exit3` | new, green after Step 5 | add per plan Step 5b |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | generated | grows | regenerate via `scripts/gen-golden.py` after Step 5a; CI's `--check` fails until regenerated |
| `scripts/reconcile-backlog.sh` / task schema validation | N/A | none | no schema/backlog structural change beyond status field |

No existing test asserts the current unit-dropping behavior for `median`/`variance`/`stdev` —
confirmed by grep: the only unit-stats assertions in the repo are for `sum`/`mean`. Nothing
breaks.

## Risks and Edge Cases

- **Risk: following the task's literal hint (`CombineMultiplicative`) would ship the wrong
  spelling (`cm*cm` instead of `cm^2`).** → **Mitigation:** verified empirically against the
  built binary that `CombinePower(unit, null, 2m, span)` is the correct call; locked by golden
  and integration tests asserting the exact string `cm^2`.
- **Risk: dimensionless variance accidentally gains a spurious unit.** → **Mitigation:**
  `CombinePower(null, ...)` returns `null` (dimensionless base short-circuit at line 195-198
  of `UnitArithmetic.cs`); `ReattachAggregateUnit(null, ...)` returns `raw` unchanged. Guarded
  by `UnitStats2_Dimensionless_Unchanged`.
- **Edge case: empty / single-element / NaN-bearing unit vectors.** → **Handling:** all three
  guards in `Median`/`TrySampleVariance` fire and `throw`/return before the new
  unit-reattachment code executes; `ReattachAggregateUnit`/`CombinePower` both no-op on
  `NaNValue` results. Guarded by `UnitStats2_Empty_StillRaisesEmptyCollection`,
  `UnitStats2_SingleElement_StillRaisesDomain`, `UnitStats2_WithNaN_StillPropagatesNaN`.
- **Edge case: mixed-compatible-unit and incompatible-unit collections.** → **Handling:**
  fully inherited from P3-017's construction-time `NormalizeVectorUnits`/`UnitMismatch`
  check, which runs before any aggregate function sees the vector — no new code required.
  Guarded by `UnitStats2_IncompatibleUnits_RaisesUnitMismatch` and
  `Cli_VarianceIncompatibleUnits_Exit3`.
- **Edge case: integer-tightening changes the *display* of integral unit results**
  (`median [2 cm, 4 cm]` -> `3 cm`, not `3.0 cm`). → **Handling:** deliberate design decision
  matching the `Mean` precedent (decision #2 above); affects unit vectors only, no acceptance
  behavior is sensitive to it either way, and it is locked by explicit `[InlineData]` rows.
- **Risk: `nanmedian`/`nanstdev` silently change behavior as a side effect.** → **Mitigation:**
  intended and desirable — mirrors how `nansum`/`nanmean` already became unit-aware via the
  same `FilterNaN` mechanism in P3-018. Explicitly covered by `NanStats2_UnitVector_CarriesUnit`
  rather than left as an untested side effect. There is no `nanvariance`, so no squared-unit
  NaN-path risk exists.
- **Risk: stale doc comment left uncorrected.** → **Mitigation:** `Median`'s XML doc
  (previously claiming unit support "deferred to P3-019") is corrected in Step 2.
- **Risk: build warnings / analyzer errors / coverage regression (DoD).** → **Mitigation:**
  new overload and all three modified functions are fully exercised by the new `[Theory]`
  rows (covering both the unit and no-unit branch of each `switch` arm in
  `ReattachAggregateUnit`); run `dotnet build`, `dotnet test`, `dotnet format
  --verify-no-changes`, `./smoke/run.sh`, and `python3 scripts/gen-golden.py --check` before
  calling the task done.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
python3 scripts/gen-golden.py --check
./scripts/ci-local.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "median [180 cm, 175 cm, 183 cm]"
# expected: 180 cm   (currently: 180, unit dropped)

dotnet run --project src/Calc.Cli -- -e "stdev [180 cm, 175 cm, 183 cm]"
# expected: 4.04145188433 cm

dotnet run --project src/Calc.Cli -- -e "variance [180 cm, 175 cm, 183 cm]"
# expected: 16.3333333333 cm^2
```
