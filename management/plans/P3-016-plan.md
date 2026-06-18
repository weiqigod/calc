# Implementation Plan: P3-016

## Overview
Adds four NaN-skipping statistics functions (`nansum`/`nanmean`/`nanmedian`/`nanstdev`) that filter out `NaN` then delegate to the existing P3-014/P3-015 implementations, plus the boolean aggregators `any`/`all` over boolean vectors. Purely additive — six new built-ins in `Functions/BuiltinFunctions`, no existing behaviour changes.

## Task Details
- **ID:** P3-016
- **Title:** NaN-skipping statistics (nansum/nanmean/nanmedian/nanstdev) and any/all
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-015 | Statistics — median, variance, stdev | done |
| P3-014 | Statistics — sum, mean, count, min, max (transitive) | done |

## Key Decisions (resolved open questions)

1. **All-NaN policy is differentiated by delegation, not by a blanket rule.** Each nan-variant filters out `NaN` then calls the existing base function, inheriting that function's empty-vector policy:
   - `nansum [NaN, NaN]` → `0` (filters to `[]`; `sum []` = 0, the additive identity). **Not** EmptyCollection.
   - `nanmean`/`nanmedian`/`nanstdev` over all-NaN → **EmptyCollection** (their base functions throw on empty).

   The scope sentence "nan-variants over an all-NaN vector raise EmptyCollection" is a blanket generalization that holds for 3 of 4 functions; forcing `nansum` to throw would contradict `sum`'s own `sum [] = 0` contract (spec §7). Delegation is the most consistent, spec-honoring choice. This asymmetry is intentional and is encoded in tests, `:info`, and `--help` text.

2. **Help-text home is the CLI `--help` block (`Program.cs`).** The CLI `--help` is already the function reference (it lists the statistics family); the REPL `:help` is a meta-command/feature-blurb summary that does not enumerate `sum`/`mean`/etc. **`Calc.Repl/ReplCommands.cs` is not modified.** Per-function discoverability in the REPL is the `:info` command, covered by the `Info` dictionary additions.

3. **`any`/`all` validate every element (no short-circuit).** `any [true, 1]` must be a `Type` error even though `true` is present, so the fold visits all elements and throws on the first non-boolean — deterministic regardless of order or value.

4. **`any`/`all` empty-vector identities:** `any []` → `false` (OR identity), `all []` → `true` (AND identity, vacuous). Universal convention (Python/SQL/Haskell/NumPy). Covered by unit tests, not golden (kept out of the corpus to mirror how the `sum []`/`mean []` empties are split).

5. **Golden values use the ACTUAL render, not the spec's rounded comments.** Spec §7 shows `nanmean [1,NaN,3] # 2` and `nanstdev [1,NaN,3] # 1.41`; the real renders are `2.0` and `1.41421356237`. The spec examples use untagged fences with plain `#` so they are NOT auto-extracted; the corpus is authored separately in `docs/golden/examples.md`.

## Implementation Steps

### Step 1: NaN-skipping statistics implementation + unit tests
**Rationale:** Pure additive logic in one file, fully exercised via `Interpreter.Run`, no cross-cutting concerns — smallest blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add 4 `Table` keys; add `FilterNaN` helper + `NanSum`/`NanMean`/`NanMedian`/`NanStdev` |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add nan-variant `[Theory]`/`[Fact]` tests (RED first) |

#### Current Code (`Table`, after line 92)
```csharp
            // P3-015: statistics — median, variance, stdev (spec §7)
            ["median"] = Unary("median", Median),
            ["variance"] = Unary("variance", Variance),
            ["stdev"] = Unary("stdev", Stdev),
            // P3-004: construction functions (spec §7, §17 size limits)
```

#### New Code
```csharp
            // P3-015: statistics — median, variance, stdev (spec §7)
            ["median"] = Unary("median", Median),
            ["variance"] = Unary("variance", Variance),
            ["stdev"] = Unary("stdev", Stdev),
            // P3-016: NaN-skipping statistics + boolean aggregation (spec §7)
            ["nansum"] = Unary("nansum", NanSum),
            ["nanmean"] = Unary("nanmean", NanMean),
            ["nanmedian"] = Unary("nanmedian", NanMedian),
            ["nanstdev"] = Unary("nanstdev", NanStdev),
            ["any"] = Unary("any", Any),
            ["all"] = Unary("all", All),
            // P3-004: construction functions (spec §7, §17 size limits)
```

#### New methods (insert in the stats region, after `ContainsNaN`/before `RequireVector`)
```csharp
    // -------------------------------------------------------------------------
    // P3-016: NaN-skipping statistics + boolean aggregation (spec §7)
    // -------------------------------------------------------------------------

    /// <summary>A copy of <paramref name="v"/> with every <see cref="NaNValue"/>
    /// element removed; surviving elements are preserved unchanged (so the delegate's
    /// integer/float nature is unaffected). Shared by the nan-* variants.</summary>
    private static VectorValue FilterNaN(VectorValue v) =>
        new(v.Elements.Where(e => e is not NaNValue).ToImmutableArray());

    /// <summary>nansum v — <see cref="Sum"/> over the non-NaN elements (NaN skipped).
    /// An all-NaN (or empty) vector filters to <c>[]</c>, so nansum → 0, matching
    /// <c>sum []</c> (0 is the additive identity). Spec §7.</summary>
    private static CalcValue NanSum(CalcValue arg, SourceSpan span) =>
        Sum(FilterNaN(RequireVector(arg, "nansum", span)), span);

    /// <summary>nanmean v — <see cref="Mean"/> over the non-NaN elements (float-promoted).
    /// An all-NaN vector filters to <c>[]</c>, so nanmean raises
    /// <see cref="ErrorKind.EmptyCollection"/> (no non-NaN elements remain). Spec §7.</summary>
    private static CalcValue NanMean(CalcValue arg, SourceSpan span) =>
        Mean(FilterNaN(RequireVector(arg, "nanmean", span)), span);

    /// <summary>nanmedian v — <see cref="Median"/> over the non-NaN elements. All-NaN →
    /// <see cref="ErrorKind.EmptyCollection"/>. Spec §7.</summary>
    private static CalcValue NanMedian(CalcValue arg, SourceSpan span) =>
        Median(FilterNaN(RequireVector(arg, "nanmedian", span)), span);

    /// <summary>nanstdev v — <see cref="Stdev"/> over the non-NaN elements. Needs >= 2
    /// non-NaN elements (else <see cref="ErrorKind.Domain"/>); all-NaN →
    /// <see cref="ErrorKind.EmptyCollection"/>. Spec §7.</summary>
    private static CalcValue NanStdev(CalcValue arg, SourceSpan span) =>
        Stdev(FilterNaN(RequireVector(arg, "nanstdev", span)), span);
```

#### Tests to Write FIRST (RED phase)
```csharp
// ─── P3-016: NaN-skipping statistics ───
[Theory]
[InlineData("nansum [1, NaN, 3]", "4")]          // NaN skipped, stays integer
[InlineData("nansum [1.5, NaN, 2.5]", "4.0")]    // float element → float sum
[InlineData("nansum [NaN, NaN]", "0")]           // all-NaN filters to [] → 0
[InlineData("nansum []", "0")]
public void NanSum_SkipsNaN_ReturnsNaturalType(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("nanmean [1, NaN, 3]", "2.0")]       // mean of [1,3], float-promoted
[InlineData("nanmedian [1, NaN, 3]", "2.0")]     // median of [1,3] (even) → float
[InlineData("nanstdev [1, NaN, 3]", "1.41421356237")]
public void NanStats_SkipsNaN_DelegatesToBase(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("nanmean [NaN, NaN]")]
[InlineData("nanmedian [NaN, NaN]")]
[InlineData("nanstdev [NaN, NaN]")]
public void NanStats_AllNaN_RaisesEmptyCollection(string input) =>
    Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun(input).Error!.Kind);

[Fact]
public void NanStdev_OneRealElement_RaisesDomain() =>
    Assert.Equal(ErrorKind.Domain, Interpreter.TryRun("nanstdev [1, NaN]").Error!.Kind);

[Theory]
[InlineData("nansum 5")]                          // non-vector
[InlineData("nanmean [1, 2; 3, 4]")]              // matrix rejected
[InlineData("nansum [true, NaN]")]                // non-numeric survivor
public void NanStats_NonVectorOrNonNumeric_RaisesType(string input) =>
    Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);
```

#### Impact on Existing Tests
- No existing tests affected (additive: new keys + new methods).

### Step 2: any/all boolean aggregation implementation + unit tests
**Rationale:** Independent additive logic; second-smallest blast radius (new methods + 2 keys).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | `any`/`all` `Table` keys added in Step 1; add `Any`/`All`/`BoolAggregate` methods |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add any/all `[Theory]` tests (RED first) |

#### New Code (methods, after the nan-variant methods)
```csharp
    /// <summary>any v — true when any element of a boolean vector is true (logical OR).
    /// <c>any []</c> → false (the OR identity). Spec §7.</summary>
    private static CalcValue Any(CalcValue arg, SourceSpan span) =>
        BoolAggregate(arg, "any", isAny: true, span);

    /// <summary>all v — true when every element of a boolean vector is true (logical AND).
    /// <c>all []</c> → true (the AND identity, vacuously). Spec §7.</summary>
    private static CalcValue All(CalcValue arg, SourceSpan span) =>
        BoolAggregate(arg, "all", isAny: false, span);

    /// <summary>
    /// Boolean fold shared by <see cref="Any"/> and <see cref="All"/>. Every element
    /// must be a <see cref="BooleanValue"/>; a non-boolean element raises
    /// <see cref="ErrorKind.Type"/> regardless of position or value (so <c>any [true, 1]</c>
    /// is a type error, not <c>true</c> — the fold validates all elements, never
    /// short-circuits). Empty → the fold's identity (false for any, true for all).
    /// </summary>
    private static CalcValue BoolAggregate(CalcValue arg, string name, bool isAny, SourceSpan span)
    {
        var v = RequireVector(arg, name, span,
            hint: $"{name} is defined for boolean vectors, e.g. {name} [true, false]");

        var result = !isAny;   // any starts false (OR identity); all starts true (AND identity)
        foreach (var e in v.Elements)
        {
            if (e is not BooleanValue b)
            {
                throw new CalcError(ErrorKind.Type, span,
                    $"{name} requires a boolean vector, but found a {TypeName.Of(e)}",
                    hint: $"every element must be true or false, e.g. {name} [true, false]");
            }

            result = isAny ? result || b.Value : result && b.Value;
        }

        return new BooleanValue(result);
    }
```
> Note: the fold does **not** `break` on a decisive value — visiting every element is required to enforce the all-boolean rule (resolves `any [true, 1]` → Type).

#### Tests to Write FIRST (RED phase)
```csharp
// ─── P3-016: boolean aggregation (any/all) ───
[Theory]
[InlineData("any [true, false, true]", "true")]
[InlineData("any [false, false]", "false")]
[InlineData("all [true, true, true]", "true")]
[InlineData("all [true, false, true]", "false")]
public void AnyAll_BooleanVector_Folds(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("any []", "false")]   // OR identity
[InlineData("all []", "true")]    // AND identity (vacuous)
public void AnyAll_Empty_ReturnsIdentity(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Fact]
public void Any_OverMappedPredicate_AggregatesBooleans() =>
    Assert.Equal("true", Interpreter.Run("any (map (_ > 100) [50, 150, 20])"));

[Theory]
[InlineData("any [true, 1]")]     // non-boolean even though 'true' present
[InlineData("all [1, 2]")]
[InlineData("any 5")]             // non-vector
[InlineData("all [1, 2; 3, 4]")]  // matrix
public void AnyAll_NonBooleanOrNonVector_RaisesType(string input) =>
    Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("any true false")]    // arity 2 via Unary
[InlineData("all")]               // arity 0
public void AnyAll_BadArity_RaisesArity(string input) =>
    Assert.Equal(ErrorKind.Arity, Interpreter.TryRun(input).Error!.Kind);
```
> During implementation, confirm `map (_ > 100) [...]` yields a `BooleanValue` vector (comparison ops should produce booleans). If not, substitute a literal boolean vector for that single case; the core feature does not depend on it.

#### Impact on Existing Tests
- No existing tests affected.

### Step 3: `:info` arity metadata + test
**Rationale:** Metadata-only; touches the `Info` dict and one test.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add 6 `Info` entries (after line 174) |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Arity-metadata `[Theory]` test |

#### New Code (`Info`, after the `stdev` entry)
```csharp
            ["stdev"] = new("1", "Sample standard deviation: sqrt(variance). Needs >= 2 elements. Propagates NaN."),
            // P3-016: NaN-skipping statistics + boolean aggregation
            ["nansum"] = new("1", "Sum of a vector's non-NaN elements (NaN skipped). nansum [] / all-NaN → 0."),
            ["nanmean"] = new("1", "Mean of the non-NaN elements (float-promoted). All-NaN → empty-collection error."),
            ["nanmedian"] = new("1", "Median of the non-NaN elements. All-NaN → empty-collection error."),
            ["nanstdev"] = new("1", "Sample stdev of the non-NaN elements. Needs >= 2 non-NaN elements; all-NaN → empty-collection error."),
            ["any"] = new("1", "True when any element of a boolean vector is true (any [] → false). Non-boolean element → type error."),
            ["all"] = new("1", "True when all elements of a boolean vector are true (all [] → true). Non-boolean element → type error."),
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("nansum", "1")]
[InlineData("nanmean", "1")]
[InlineData("nanmedian", "1")]
[InlineData("nanstdev", "1")]
[InlineData("any", "1")]
[InlineData("all", "1")]
public void TryGetInfo_NanAndBoolAggregators_ReturnsArity(string name, string arity)
{
    Assert.True(BuiltinFunctions.TryGetInfo(name, out var info));
    Assert.Equal(arity, info.Arity);
}
```

#### Impact on Existing Tests
- If a "every Table key has an Info entry" parity test exists, it is satisfied by these additions (grep during implementation to confirm). No breakage.

### Step 4: CLI `--help` text
**Rationale:** Doc string; affects the `Cli_Help_AdvertisesStatistics` integration assertion.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Append nan-variant + any/all lines to the Statistics `--help` block (lines 205-209) |

#### Current Code (Program.cs ~208-209)
```
      median v, variance v (sample, n-1), stdev v (= sqrt variance); variance/stdev
      need >= 2 elements (single element is an error); all three propagate NaN.
```

#### New Code
```
      median v, variance v (sample, n-1), stdev v (= sqrt variance); variance/stdev
      need >= 2 elements (single element is an error); all three propagate NaN.
      nansum/nanmean/nanmedian/nanstdev skip NaN elements then apply the base stat
      (nansum [1, NaN, 3] is 4); nanmean/nanmedian/nanstdev on an all-NaN vector are
      empty-collection errors. any v / all v aggregate a boolean vector (any [] is
      false, all [] is true; a non-boolean element is a type error).
```

#### Impact on Existing Tests
- `Cli_Help_AdvertisesStatistics` (CliTests.cs ~2140) is extended (Step 6) to include the six new names. Existing names still appear → does not break.

### Step 5: Golden corpus
**Rationale:** Regenerated artifact; only success cases (error cases produce no stdout, so they live in unit/integration tests).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `## NaN-skipping statistics and boolean aggregation (spec §7) — P3-016` section with a ```calc fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` |

#### New Code (append after the P3-015 section in examples.md)
````
## NaN-skipping statistics and boolean aggregation (spec §7) — P3-016

nan* variants filter NaN then delegate; the `#=>` values are the ACTUAL render
(2.0, 1.41421356237), not the spec's rounded `2`/`1.41`. nansum on all-NaN is 0
(additive identity); nanmean/nanmedian/nanstdev on all-NaN are empty-collection
errors (no stdout) so they live in unit/integration tests. any/all aggregate
booleans; empty identities (any [] / all []) are unit-tested.

```calc
nansum [1, NaN, 3]         #=> 4
nansum [NaN, NaN]          #=> 0
nanmean [1, NaN, 3]        #=> 2.0
nanmedian [1, NaN, 3]      #=> 2.0
nanstdev [1, NaN, 3]       #=> 1.41421356237
any [true, false, true]    #=> true
any [false, false]         #=> false
all [true, true, true]     #=> true
all [true, false, true]    #=> false
```
````
> Then run `python3 scripts/gen-golden.py` to regenerate the `.tsv`. CI's `--check` and the pre-push freshness hook then pass.

#### Impact on Existing Tests
- The golden `--check` gate would FAIL only if `examples.md` is edited without regenerating the `.tsv`; this step regenerates it. No manual test code in Calc.Golden.Tests (consumed via `[MemberData]`).

### Step 6: Integration test (real binary)
**Rationale:** End-to-end through the published CLI; largest surface, last.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add real-binary test (nansum + any + all) and an all-NaN exit-3 test; extend `Cli_Help_AdvertisesStatistics` array |

#### New Code
```csharp
// ─── P3-016: nan-variant + boolean aggregation integration tests ─────────
[Theory]
[InlineData("nansum [1, NaN, 3]", "4")]
[InlineData("nanmean [1, NaN, 3]", "2.0")]
[InlineData("any [true, false, true]", "true")]
[InlineData("all [true, true, true]", "true")]
[InlineData("all [true, false, true]", "false")]
public void Cli_NanAndBoolAggregation_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_NanMeanAllNaN_WritesEmptyCollectionExit3()
{
    var result = RunCli("-e", "nanmean [NaN, NaN]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[empty-collection]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```
Extend the existing `Cli_Help_AdvertisesStatistics` name array:
```csharp
foreach (var fn in new[] { "sum", "mean", "count", "min", "max", "median", "variance", "stdev",
                           "nansum", "nanmean", "nanmedian", "nanstdev", "any", "all" })
```
> During implementation, confirm the exit-code (3) and `Error[empty-collection]` wire-format against an existing error integration test; adjust to the repo's actual error-render convention if it differs.

#### Impact on Existing Tests
- `Cli_Help_AdvertisesStatistics` is extended in place; existing assertions still hold.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | (new) `NanSum_*`, `NanStats_*`, `NanStdev_*` | new | add (RED first) |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | (new) `AnyAll_*`, `Any_OverMappedPredicate_*` | new | add (RED first) |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | (new) `TryGetInfo_NanAndBoolAggregators_ReturnsArity` | new | add |
| `tests/Calc.Integration.Tests/CliTests.cs` | (new) `Cli_NanAndBoolAggregation_*`, `Cli_NanMeanAllNaN_*` | new | add |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Help_AdvertisesStatistics` | extend | grow name array |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (MemberData) | regenerate | run gen-golden.py |
| all existing | — | none | — |

## Risks and Edge Cases
- **Risk:** All-NaN policy divergence (`nansum`→0 vs others→EmptyCollection). → **Mitigation:** documented decision; encoded in unit tests, `:info`, and `--help`; the asymmetry is intentional and visible.
- **Edge case:** `nanstdev [1, NaN]` (one real element) → **Domain** (n-1=0), not EmptyCollection/NaN. → **Handling:** dedicated `NanStdev_OneRealElement_RaisesDomain` fact.
- **Edge case:** `any`/`all` must type-check ALL elements (`any [true, 1]`→Type). → **Handling:** fold visits every element, no short-circuit; tests cover `[true, 1]` and `[1, 2]`.
- **Edge case:** empty `any []`→false, `all []`→true. → **Handling:** `AnyAll_Empty_ReturnsIdentity` test; documented.
- **Risk:** Golden render-vs-spec mismatch (`2.0` not `2`, `1.41421356237` not `1.41`). → **Mitigation:** golden uses actual renders with a corpus comment (mirrors the P3-015 stdev note).
- **Risk:** Float-nature preservation through `FilterNaN`. → **Mitigation:** `FilterNaN` keeps original elements unchanged; `nansum [1.5, NaN, 2.5]`→`4.0` test guards it.
- **Risk:** `map (_ > 100)` boolean-ness assumption in one test. → **Mitigation:** if comparison ops don't yield `BooleanValue`, substitute a literal boolean vector for that case.
- **Risk:** Help-text location ambiguity. → **Mitigation:** resolved to CLI `--help` only; `ReplCommands.cs` unchanged (documented so reviewers don't expect a REPL change).

## Verification

```bash
python3 scripts/gen-golden.py            # regenerate golden-examples.tsv (after editing examples.md)
python3 scripts/gen-golden.py --check    # CI freshness gate
dotnet build                             # no warnings / analyzer errors
dotnet test                              # unit + integration + golden
dotnet format --verify-no-changes        # style gate
./smoke/run.sh                           # smoke the built binary
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "nansum [1, NaN, 3]"      # => 4
dotnet run --project src/Calc.Cli -- -e "nanmean [1, NaN, 3]"     # => 2.0
dotnet run --project src/Calc.Cli -- -e "any [true, false, true]" # => true
dotnet run --project src/Calc.Cli -- -e "all [true, false, true]" # => false
```
