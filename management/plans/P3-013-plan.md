# Implementation Plan: P3-013

## Overview
Register five dimensionless collection builtins — `sort`, `unique`, `zip`, `flatten`, `contains` — in `Calc.Core.Functions.BuiltinFunctions`, reusing existing helpers (`RequireVector`, `ToDecimal`, `ContainsNaN`). `zip` yields an N×2 `MatrixValue`, `flatten` row-major-flattens a vector-of-vectors or a matrix, and `contains` returns a `BooleanValue` via numeric value equality.

## Task Details
- **ID:** P3-013
- **Title:** Collection ops: sort, unique, zip, flatten, contains
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-001 | Vector literals and indexing | done |
| P3-005 | Matrix literals | done |

Both dependencies are `done`. The sibling task **P3-012** (`first/last/reverse/take/drop/length`) is also `done` and is the primary structural reference — P3-013 mirrors its registration, error-handling, help-text, golden, and integration-test patterns.

## Key Architectural Decisions

1. **`sort` is new here, not from P3-012.** Despite the phase backlog listing `sort` in the overall P3 collection-ops set, the authoritative artifacts (P3-012 task YAML, `P3-012-verified.md`, and the current `Table` in `BuiltinFunctions.cs`) show P3-012 added only `length/first/last/reverse/take/drop`. There is no `["sort"]` entry. **P3-013 registers all five names fresh.** P3-019 will later *extend* `sort` to be unit-aware.

2. **No parser change.** `Parser.CanStartArgument` routes a following `[` as a function argument iff the head is a registered builtin (`BuiltinFunctions.IsBuiltin`). Verified empirically: `length [1, 2, 3]` → `3` works because `length` is a builtin. Registering the five names in `Table` automatically makes `sort [..]`, `zip [..] [..]`, `contains [..] x`, `flatten [..]` parse correctly. (Confirmed: a RED unit test will fail with a *parse* error until Step 2 registers the names — that is the "fail for the right reason" signal.)

3. **`flatten` input shapes.** Verified empirically: `[[1, 4], [2, 5], [3, 6]]` parses as a **`VectorValue` of `VectorValue`s** (renders `[[1, 4], [2, 5], [3, 6]]`), while `[1, 4; 2, 5; 3, 6]` parses as a **`MatrixValue`** (renders `[1, 4; 2, 5; 3, 6]`). `flatten` handles both: a matrix's `Elements` are already row-major, and a vector-of-vectors is concatenated sub-vector by sub-vector. A flat vector passes through unchanged (idempotent).

4. **`contains` / `unique` equality reuses `ToDecimal` magnitude comparison** (the same coercion `MinMax` uses), so `contains [1, 2, 3] 2.0` → `true` (matching the evaluator's `2 == 2.0`). Non-numeric elements fall back to structural record `Equals`. The full evaluator `==` machinery (`EvaluateRelational`/`ReconcileForComparison`) lives in `Calc.Core.Evaluation` and is not callable from `BuiltinFunctions`; the magnitude-equality approach is the correct in-`Core`, zero-I/O choice for the dimensionless scope.

5. **`sort` of a vector containing NaN raises `ErrorKind.Domain`** (with a "filter NaNs out first" hint), matching the sibling `sortBy` op exactly (`SortKeyComparer.Compare`, `Evaluator.cs:2507`, which throws `Domain` for a NaN key). **An explicit `ContainsNaN` guard is required** — without it, `ToDecimal(NaNValue)` would leak a generic `ErrorKind.Type` (via `DomainOrType`, `BuiltinFunctions.cs:910`), which is the wrong kind and a worse message. (Note: reduction ops like `sum`/`mean` *propagate* NaN; but ordering has no defined NaN position, so `sort` follows `sortBy`'s erroring convention instead.)

6. **`zip` unequal length → `ErrorKind.DimensionMismatch`** — matches the task YAML and the established convention for `dot`/`cross`/`solve`/`zipWith`. Enum member confirmed to exist (`ErrorKind.cs`, renders `dimension-mismatch`).

7. **`Calc.Core` boundary preserved.** All code lands in `BuiltinFunctions.cs` (zero I/O). No new dependencies; `System.Collections.Immutable` and `System.Linq` already imported. No public API, value type, parser, formatter, or evaluator change.

## Implementation Steps

### Step 1: RED — unit tests in `BuiltinFunctionsTests.cs`
**Rationale:** TDD mandate; zero production blast radius. Pins every behavior (happy, empty, single, zip-mismatch, type, arity, Info-metadata) before any code. The tests will fail at RED — sort/unique/etc. with a parse error until Step 2 registers the names, which is the correct RED signal.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add a P3-013 region after the P3-012 region (~line 1219) with the `[Theory]`/`[Fact]` methods below. |

#### Tests to Write FIRST (RED phase)

```csharp
// ─── P3-013: collection ops — sort, unique, zip, flatten, contains ──────────

[Theory]
[InlineData("sort [3, 1, 4, 1, 5]", "[1, 1, 3, 4, 5]")]
[InlineData("sort [5, 4, 3, 2, 1]", "[1, 2, 3, 4, 5]")]
[InlineData("sort []", "[]")]
[InlineData("sort [42]", "[42]")]
[InlineData("sort [2.5, 1.5, 3.0]", "[1.5, 2.5, 3.0]")]   // float ordering preserved
public void Sort_DimensionlessVector_SortsAscending(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("unique [1, 2, 2, 3, 3, 3]", "[1, 2, 3]")]
[InlineData("unique []", "[]")]
[InlineData("unique [5, 5, 5]", "[5]")]
[InlineData("unique [3, 1, 3, 2, 1]", "[3, 1, 2]")]       // first-occurrence order preserved
public void Unique_Vector_KeepsFirstOccurrenceOrder(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("zip [1, 2, 3] [4, 5, 6]", "[1, 4; 2, 5; 3, 6]")]
[InlineData("zip [1] [2]", "[1, 2]")]                      // 1×2 matrix
public void Zip_EqualLengthVectors_ProducesNx2Matrix(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Fact]
public void Zip_EmptyVectors_ProducesEmptyMatrix() =>
    Assert.Equal("[]", Interpreter.Run("zip [] []"));   // 0×2 matrix renders []

[Theory]
[InlineData("zip [1, 2] [4, 5, 6]")]
[InlineData("zip [1, 2, 3] [4, 5]")]
[InlineData("zip [] [1]")]
public void Zip_UnequalLengths_RaisesDimensionMismatch(string input) =>
    Assert.Equal(ErrorKind.DimensionMismatch, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("flatten [[1, 4], [2, 5], [3, 6]]", "[1, 4, 2, 5, 3, 6]")]   // vector-of-vectors
[InlineData("flatten [1, 4; 2, 5; 3, 6]", "[1, 4, 2, 5, 3, 6]")]         // matrix, row-major
[InlineData("flatten []", "[]")]
[InlineData("flatten [[1], [2], [3]]", "[1, 2, 3]")]
public void Flatten_NestedOrMatrix_ProducesRowMajorFlatVector(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("contains [1, 2, 3] 2", "true")]
[InlineData("contains [1, 2, 3] 9", "false")]
[InlineData("contains [] 1", "false")]
[InlineData("contains [1, 2, 3] 2.0", "true")]            // int/float value equality (2 == 2.0)
public void Contains_Vector_ReturnsMembershipBoolean(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Fact]
public void Sort_VectorWithNaN_RaisesDomain() =>
    Assert.Equal(ErrorKind.Domain, Interpreter.TryRun("sort [1, nan, 2]").Error!.Kind);

[Theory]
[InlineData("sort 5")]                 // scalar → Type
[InlineData("unique true")]            // bool → Type
[InlineData("contains 5 2")]           // non-vector collection → Type
[InlineData("flatten 5")]              // scalar → Type
public void CollectionOps2_NonVector_RaisesType(string input) =>
    Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("sort [1] [2]")]           // 2 args to a unary → Arity
[InlineData("zip [1]")]                // 1 arg to a binary → Arity
[InlineData("contains [1, 2, 3]")]     // 1 arg to a binary → Arity
[InlineData("flatten [1] [2]")]        // 2 args to a unary → Arity
public void CollectionOps2_WrongArity_RaisesArity(string input) =>
    Assert.Equal(ErrorKind.Arity, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("sort")]
[InlineData("unique")]
[InlineData("zip")]
[InlineData("flatten")]
[InlineData("contains")]
public void CollectionOps2_HasInfoMetadata(string name) =>
    Assert.True(BuiltinFunctions.TryGetInfo(name, out _));
```

> Every expected string is confirmed against the running binary during GREEN before locking. The `nan` literal is the established way to introduce a NaN (`NaNLiteral`, `Evaluator.cs:167`); if `nan` is not yet a usable literal in scope, substitute a NaN-producing expression (e.g. `0/0` if it yields `NaNValue`) — confirm at GREEN.

#### Impact on Existing Tests
- None — additive methods only. `EveryBuiltin_HasInfoMetadata` (line 796) stays green only because Step 2 adds the matching `Info` entries.

### Step 2: GREEN — implement and register the five builtins
**Rationale:** The core change, isolated to one file. All helpers already exist. Registration also fixes the parser routing automatically (Decision 2).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add 5 `Table` entries, 5 `Info` entries, 5 implementations + 1 helper. |

#### Current Code (the P3-012 `Table` block, lines 63-69)
```csharp
            ["length"] = Unary("length", Length),

            ["first"] = Unary("first", First),
            ["last"] = Unary("last", Last),
            ["reverse"] = Unary("reverse", Reverse),
            ["take"] = Binary("take", Take),
            ["drop"] = Binary("drop", Drop),
```

#### New Code — add to `Table` (immediately after line 69)
```csharp
            // P3-013: collection ops (spec §7)
            ["sort"] = Unary("sort", Sort),
            ["unique"] = Unary("unique", Unique),
            ["zip"] = Binary("zip", Zip),
            ["flatten"] = Unary("flatten", Flatten),
            ["contains"] = Binary("contains", Contains),
```

#### New Code — add to `Info` (after the P3-012 Info block, ~line 141)
```csharp
            ["sort"] = new("1", "A vector sorted ascending (dimensionless; unit-aware sort lands later)."),
            ["unique"] = new("1", "A vector with duplicate elements removed, first-occurrence order preserved."),
            ["zip"] = new("2", "zip a b — pair two equal-length vectors into an N×2 matrix."),
            ["flatten"] = new("1", "Flatten a vector-of-vectors or a matrix into a row-major flat vector."),
            ["contains"] = new("2", "contains v x — whether vector v contains the element x."),
```

#### New Code — implementations (add a P3-013 region after the P3-012 ops, ~line 1207)
```csharp
    // -------------------------------------------------------------------------
    // P3-013: collection ops — sort, unique, zip, flatten, contains (spec §7)
    // -------------------------------------------------------------------------

    /// <summary>sort v — a vector sorted ascending by numeric value (spec §7).
    /// Dimensionless / homogeneous-unit only in this slice; P3-019 extends this to
    /// normalize compatible units to the first element's unit and raise
    /// <see cref="ErrorKind.UnitMismatch"/> on incompatible dimensions (engineering
    /// §14.1). sort [] → []. A NaN element raises <see cref="ErrorKind.Domain"/>
    /// (no defined order), matching sortBy.</summary>
    private static CalcValue Sort(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "sort", span);
        if (v.Elements.Length <= 1)
        {
            return v;   // empty / single — already sorted; unit preserved
        }

        if (ContainsNaN(v))
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                "'sort' cannot order a vector containing NaN",
                hint: "filter NaNs out before sorting");
        }

        // P3-019 will extend: normalize each element to the first element's unit
        // before taking the comparison key (engineering §14.1). For now the keys
        // are bare magnitudes. OrderBy is a stable sort.
        var sorted = v.Elements
            .OrderBy(e => ToDecimal(e, span))
            .ToImmutableArray();
        return v with { Elements = sorted };
    }

    /// <summary>unique v — v with duplicates removed, first-occurrence order
    /// preserved (spec §7). unique [] → []. Element equality reuses
    /// <see cref="ElementsEqual"/>.</summary>
    private static CalcValue Unique(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "unique", span);
        var result = ImmutableArray.CreateBuilder<CalcValue>();
        foreach (var e in v.Elements)
        {
            if (!result.Any(kept => ElementsEqual(kept, e, span)))
            {
                result.Add(e);
            }
        }

        return v with { Elements = result.ToImmutable() };
    }

    /// <summary>zip a b — pair two equal-length vectors into an N×2 matrix where
    /// row i is [a[i], b[i]] (spec §7; calc has no tuple type). Unequal lengths
    /// raise <see cref="ErrorKind.DimensionMismatch"/>.</summary>
    private static CalcValue Zip(CalcValue aArg, CalcValue bArg, SourceSpan span)
    {
        var a = RequireVector(aArg, "zip", span);
        var b = RequireVector(bArg, "zip", span);
        if (a.Elements.Length != b.Elements.Length)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"zip requires vectors of equal length, got {a.Elements.Length} and {b.Elements.Length}");
        }

        var n = a.Elements.Length;
        var builder = ImmutableArray.CreateBuilder<CalcValue>(n * 2);
        for (var i = 0; i < n; i++)
        {
            builder.Add(a.Elements[i]);
            builder.Add(b.Elements[i]);
        }

        return new MatrixValue(n, 2, builder.MoveToImmutable());
    }

    /// <summary>flatten c — a row-major flat vector from a vector-of-vectors or a
    /// matrix (spec §7). A matrix's elements are already row-major; an already-flat
    /// vector passes through unchanged. flatten [] → [].</summary>
    private static CalcValue Flatten(CalcValue arg, SourceSpan span)
    {
        switch (arg)
        {
            case MatrixValue m:
                return new VectorValue(m.Elements);   // already row-major flat
            case VectorValue v:
                var builder = ImmutableArray.CreateBuilder<CalcValue>();
                foreach (var e in v.Elements)
                {
                    if (e is VectorValue inner)
                    {
                        builder.AddRange(inner.Elements);
                    }
                    else
                    {
                        builder.Add(e);   // flat / mixed: pass the element through
                    }
                }

                return new VectorValue(builder.ToImmutable());
            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"flatten requires a vector or matrix, not a {TypeName.Of(arg)}",
                    hint: "flatten is defined for a vector-of-vectors or a matrix, e.g. flatten [[1, 2], [3, 4]]");
        }
    }

    /// <summary>contains v x — whether vector v contains element x (spec §7), via
    /// numeric value equality (so 2 contains 2.0). contains [] x → false.</summary>
    private static CalcValue Contains(CalcValue vecArg, CalcValue elem, SourceSpan span)
    {
        var v = RequireVector(vecArg, "contains", span);
        return new BooleanValue(v.Elements.Any(e => ElementsEqual(e, elem, span)));
    }

    /// <summary>Element equality for unique/contains: numeric values compare by
    /// decimal magnitude (so 2 equals 2.0), reusing <see cref="ToDecimal"/>;
    /// non-numeric elements fall back to structural record equality.</summary>
    private static bool ElementsEqual(CalcValue a, CalcValue b, SourceSpan span)
    {
        if (a is (IntegerValue or ScalarValue) && b is (IntegerValue or ScalarValue))
        {
            return ToDecimal(a, span) == ToDecimal(b, span);
        }

        return a.Equals(b);   // VectorValue/BooleanValue/etc. structural record equality
    }
```

> GREEN confirmation notes:
> - `BooleanValue(bool Value)`, `VectorValue(ImmutableArray<CalcValue>)`, `MatrixValue(int, int, ImmutableArray<CalcValue>)` constructors confirmed by reading the type files.
> - `RequireVector(CalcValue, string, SourceSpan, string? hint = null)`, `ToDecimal(CalcValue, SourceSpan)`, `ContainsNaN(VectorValue)`, `TypeName.Of(CalcValue)`, `BuiltinInfo(string Arity, string Description)` all confirmed present.
> - `using System.Linq;` and `using System.Collections.Immutable;` are already in the file (LINQ `.Any`, `ContainsNaN` use them).
> - Confirm `ToDecimal`-keyed `OrderBy` yields `[1.5, 2.5, 3.0]` with correct `.0`/`.5` rendering.

#### Impact on Existing Tests
- `EveryBuiltin_HasInfoMetadata` stays green because each new `Table` entry gets a matching `Info` entry in the same step.
- Did-you-mean / shadow tests only enlarge their candidate set (additive). No breakage.

### Step 3: Help text — REPL `:help` and CLI `--help`
**Rationale:** Completeness contract — the tool's self-description must list the new ops. Pure text, two files, depends only on the names being final.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` | modify | Extend the "Collection ops" block in `HelpText()` (~line 159-162) to list `sort/unique/zip/flatten/contains`. |
| `src/Calc.Cli/Program.cs` | modify | Extend the "Collection ops" block in `HelpText()` (~line 215-217) similarly. |

#### New Code (illustrative; match surrounding indentation)
```
  Collection ops: ... sort v, unique v, zip a b, flatten c, contains v x
    (sort/unique on [] is []; zip needs equal lengths (else dimension-mismatch);
     flatten concatenates a vector-of-vectors or a matrix; contains tests membership)
```

#### Impact on Existing Tests
- Existing `Cli_Help_Advertises*` and REPL `:help` tests use substring `Contains`, so added text keeps them green.

### Step 4: Golden corpus — `docs/golden/examples.md` + regenerate TSV
**Rationale:** DoD requires golden coverage of the spec §7 examples; goldens are the unfakeable oracle. Spec §7 (lines 614-638) uses plain `#` descriptions (not `#=>`), so the goldens are authored in `docs/golden/examples.md`, mirroring the P3-012 block (lines 547-562).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a P3-013 ```` ```calc ```` fence with `#=>` lines for the five ops. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py`, then `--check`. |

#### New Code (fence in `docs/golden/examples.md`)
```
## Collection ops: sort, unique, zip, flatten, contains (spec §7) — P3-013

Dimensionless sort, first-occurrence unique, the N×2 zip matrix, row-major flatten,
and membership. Error cases (zip unequal lengths) produce no stdout and are covered
by unit + integration tests instead.

```calc
sort [3, 1, 4, 1, 5]              #=> [1, 1, 3, 4, 5]
sort []                          #=> []
unique [1, 2, 2, 3, 3, 3]        #=> [1, 2, 3]
unique []                        #=> []
zip [1, 2, 3] [4, 5, 6]          #=> [1, 4; 2, 5; 3, 6]
flatten [[1, 4], [2, 5], [3, 6]] #=> [1, 4, 2, 5, 3, 6]
contains [1, 2, 3] 2             #=> true
contains [1, 2, 3] 9             #=> false
```
```

#### Impact on Existing Tests
- `SpecGoldenTests` gains new `[MemberData]` rows (append-only); existing rows unchanged. CI `gen-golden.py --check` passes once the TSV is regenerated and committed.

### Step 5: Integration tests — `CliTests.cs` (+ REPL `:help` assertion)
**Rationale:** Outermost seam — exercises the real binary. DoD explicitly requires sort + zip + contains. Added last; depends on everything above.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a P3-013 region (after P3-012's, ~line 2272). |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modify | Extend the `:help` fact to assert the new names appear. |

#### New Code (integration)
```csharp
// ─── P3-013: collection ops integration tests ──────────────────────────────

[Theory]
[InlineData("sort [3, 1, 4, 1, 5]", "[1, 1, 3, 4, 5]")]
[InlineData("unique [1, 2, 2, 3, 3, 3]", "[1, 2, 3]")]
[InlineData("zip [1, 2, 3] [4, 5, 6]", "[1, 4; 2, 5; 3, 6]")]
[InlineData("flatten [[1, 4], [2, 5], [3, 6]]", "[1, 4, 2, 5, 3, 6]")]
[InlineData("contains [1, 2, 3] 2", "true")]
[InlineData("contains [1, 2, 3] 9", "false")]
public void Cli_CollectionOps2_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_ZipUnequalLengths_WritesDimensionMismatchExit3()
{
    var result = RunCli("-e", "zip [1, 2] [4, 5, 6]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[dimension-mismatch]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_Help_AdvertisesCollectionOps2()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    foreach (var fn in new[] { "sort", "unique", "zip", "flatten", "contains" })
    {
        Assert.Contains(fn, result.Stdout);
    }
}
```

#### Impact on Existing Tests
- Additive. (Confirm `RunCli` signature and exit-code conventions against the existing P3-012 region at GREEN — parse → 2, runtime → 3, success → 0.)

### Step 6: CHANGELOG
**Rationale:** Convention — every prior slice adds a `[Unreleased]/Added` bullet.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `CHANGELOG.md` | modify | One bullet under `[Unreleased]/Added` describing the five ops, the N×2 zip matrix, row-major flatten, dimensionless sort (NaN → Domain; unit-aware deferred to P3-019), and zip unequal → `Error[dimension-mismatch]` (exit 3). |

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | new P3-013 methods | added | write FIRST (RED) |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `EveryBuiltin_HasInfoMetadata` | none (stays green) | add `Info` entries with `Table` entries |
| `tests/Calc.Golden.Tests/SpecGoldenTests.cs` | `[MemberData]` rows | added | regenerate TSV |
| `tests/Calc.Integration.Tests/CliTests.cs` | new P3-013 methods | added | write after GREEN |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `:help` fact | extended | add `Contains` assertions |
| (all other existing tests) | — | none | — |

## Risks and Edge Cases

- **Risk: `sort` NaN leaks `Type` instead of `Domain`.** → **Mitigation:** explicit `ContainsNaN` guard raising `ErrorKind.Domain` (matching `sortBy`) *before* the `OrderBy(ToDecimal)`, since `ToDecimal(NaNValue)` throws `Type`. Tested by `Sort_VectorWithNaN_RaisesDomain`.
- **Edge case: `zip [] []`.** → **Handling:** `MatrixValue(0, 2, [])`; `FormatMatrix` with `Rows=0` joins zero rows → `[]` (confirmed by reading the formatter). Tested.
- **Edge case: `zip` empty + unequal (`zip [] [1]`).** → **Handling:** lengths 0≠1 → `DimensionMismatch`. Covered by the unequal-length theory.
- **Edge case: `flatten` of an already-flat vector / mixed elements.** → **Handling:** the `else` branch passes non-vector elements through (idempotent on a flat vector). Documented in the XML doc; not a required case, but total and defensible.
- **Edge case: `contains` Integer vs Scalar (`2` vs `2.0`).** → **Handling:** `ElementsEqual` compares `ToDecimal` magnitudes → `true`, matching the evaluator's `2 == 2.0`. Tested.
- **Risk: parser routing depends on registration.** → **Mitigation:** registering the five names in `Table` flips `IsBuiltin` to true, which routes the bracket as an argument (verified via `length [1, 2, 3]` → `3`). RED tests fail with a *parse* error until Step 2 — the expected RED signal.
- **Risk: `nan` literal usability in tests.** → **Mitigation:** use the `nan` literal (`NaNLiteral`); if not in scope, substitute a NaN-producing expression confirmed at GREEN.
- **Edge case: non-collection / wrong-arity arguments.** → **Handling:** `RequireVector` → `Type`; `Unary`/`Binary` adapters → `Arity`. Both tested.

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
dotnet run --project src/Calc.Cli -- -e "sort [3, 1, 4, 1, 5]"        # [1, 1, 3, 4, 5]
dotnet run --project src/Calc.Cli -- -e "unique [1, 2, 2, 3, 3, 3]"   # [1, 2, 3]
dotnet run --project src/Calc.Cli -- -e "zip [1, 2, 3] [4, 5, 6]"     # [1, 4; 2, 5; 3, 6]
dotnet run --project src/Calc.Cli -- -e "flatten [[1,4], [2,5], [3,6]]"  # [1, 4, 2, 5, 3, 6]
dotnet run --project src/Calc.Cli -- -e "contains [1, 2, 3] 2"        # true
```
