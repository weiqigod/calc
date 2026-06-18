# Implementation Plan: P3-012

## Overview
Adds five vector collection operations — `first`, `last`, `reverse`, `take`, `drop` — to
`BuiltinFunctions`, with empty-collection and domain error handling, help-text updates, and
golden + integration coverage. (`length` already shipped in P3-005, so this task only adds
test/golden coverage for it.)

## Task Details
- **ID:** P3-012
- **Title:** Collection ops: length, first, last, reverse, take, drop
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-001 | Vector literals and indexing | done |

## Key Architectural Findings (from Plan-agent exploration, verified against source)

1. **`take 3 [...]` reaches a plain 2-arg builtin.** Function application desugars to nested
   single-arg `FunctionApplication` nodes; the evaluator's `Flatten` collapses `take 3 [1,2,3]`
   into `head=Identifier("take"), args=[IntegerValue(3), VectorValue(...)]`, eagerly evaluates
   each arg, then calls `BuiltinFunctions.Apply("take", [3, vec], span)`. `take`/`drop` are
   **not** higher-order (no lambda arg), so they belong in `BuiltinFunctions`, registered via the
   existing `Binary(...)` adapter; `first`/`last`/`reverse` via `Unary(...)`. No currying machinery
   exists or is needed. Precedent: existing 2-arg builtins `dot`, `solve`, `linspace`.

2. **`length` is already implemented** (`BuiltinFunctions.cs:63` in `Table`, `:129` in `Info`,
   `:1084` `Length`). It already counts all elements including NaN and returns rows×cols for a
   matrix (consistent with P3-005). **P3-012 does NOT modify `length`** — it only adds golden +
   test coverage for it (the DoD asks for golden coverage of the §7 examples, which include
   `length`).

3. **No `ErrorKind` change.** `EmptyCollection` (`ErrorKind.cs:94`) and `Domain` (`ErrorKind.cs:34`)
   already exist; `EmptyCollection` is already used by `mean`/`min`/`max`. The task YAML's "new
   error kind" note is stale. `ErrorFormatter.KindToken` derives the kebab token algorithmically
   (`empty-collection`, `domain`) — no per-kind switch arm. The CLI exit-code mapping
   (`Program.cs`) is a binary `Kind == Parse ? 2 : 3` check, so both errors map to exit 3 (runtime)
   with no edit. A search of `src/` found no exhaustive `switch` over `ErrorKind` that a new arm
   would be required for (there is none to break — but also none needed since both kinds pre-exist).

4. **Vector-only scope decision.** `first`/`last`/`reverse`/`take`/`drop` operate on vectors only;
   a matrix or scalar argument raises `ErrorKind.Type` via the existing `RequireVector` helper
   (`BuiltinFunctions.cs:1585`, raises `Type` with a hint). `length` remains the only op that
   accepts a matrix (unchanged, per P3-005). This matches the spec §7 examples (all vectors) and
   the task scope. Matrix support for these ops is a deliberate future extension, out of P3-012 scope.

5. **Type-error vs domain-error ordering for `take`/`drop`.** The count is coerced first, then the
   vector. So `take -1 [1,2,3]` → `Domain` (bad count wins); `take 1 5` → `Type` (bad collection).
   Deterministic, and matches source-token order (count is the first token).

6. **Element/unit preservation.** `VectorValue` carries a `Unit` (used in its `Equals`).
   `reverse`/`take`/`drop` use `v with { Elements = ... }` so a unit-bearing vector keeps its unit;
   `first`/`last` return the original element value, preserving its type and unit (same pattern as
   `min`/`max` at `BuiltinFunctions.cs:1561`). These ops never inspect element values, so NaN flows
   through transparently.

## Implementation Steps

### Step 1: RED — unit tests in `BuiltinFunctionsTests.cs`
**Rationale:** TDD mandates the failing test first; this is a pure test change with zero production
blast radius, and it pins every behavior (happy, clamp, empty, domain, type, arity, init idiom, unit)
before any code exists.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add a P3-012 region with `[Theory]` cases for first/last/reverse/take/drop + error cases |

#### Tests to Write FIRST (RED phase)

```csharp
// ─── P3-012: collection ops — first, last, reverse, take, drop ─────────────

[Theory]
[InlineData("first [1, 2, 3]", "1")]
[InlineData("last [1, 2, 3]", "3")]
[InlineData("first [42]", "42")]
[InlineData("last [42]", "42")]
public void FirstLast_NonEmptyVector_ReturnsEndElement(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("first []")]
[InlineData("last []")]
public void FirstLast_Empty_RaisesEmptyCollection(string input) =>
    Assert.Equal(ErrorKind.EmptyCollection, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("reverse [1, 2, 3]", "[3, 2, 1]")]
[InlineData("reverse []", "[]")]
[InlineData("reverse [1]", "[1]")]
public void Reverse_Vector_ReversesOrder(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("take 3 [1, 2, 3, 4, 5]", "[1, 2, 3]")]
[InlineData("take 10 [1, 2, 3]", "[1, 2, 3]")]   // never over-reads
[InlineData("take 0 [1, 2, 3]", "[]")]
[InlineData("take 3 []", "[]")]
public void Take_Vector_ClampsToBounds(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("drop 2 [1, 2, 3, 4, 5]", "[3, 4, 5]")]
[InlineData("drop 10 [1, 2, 3]", "[]")]
[InlineData("drop 0 [1, 2, 3]", "[1, 2, 3]")]
[InlineData("drop 1 [1, 2, 3, 4]", "[2, 3, 4]")]   // tail idiom (spec §7)
public void Drop_Vector_ClampsToBounds(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("take -1 [1, 2, 3]")]
[InlineData("drop -1 [1, 2, 3]")]
[InlineData("take 1.5 [1, 2, 3]")]   // non-integer count
[InlineData("drop 2.5 [1, 2, 3]")]
public void TakeDrop_BadCount_RaisesDomain(string input) =>
    Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("first 5")]               // scalar → Type
[InlineData("last true")]             // bool → Type
[InlineData("reverse 5")]             // scalar → Type
[InlineData("take 1 5")]              // scalar collection → Type
[InlineData("drop 1 true")]           // bool collection → Type
[InlineData("first [1, 2; 3, 4]")]    // matrix → Type (vector-only scope)
public void CollectionOps_NonVector_RaisesType(string input) =>
    Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);

[Fact]
public void Take_InitIdiom_ReturnsAllButLast() =>
    // spec §7: take (length v - 1) v  →  all but the last element
    Assert.Equal("[1, 2]", Interpreter.Run("let v = [1, 2, 3]; take (length v - 1) v"));

[Fact]
public void First_PreservesElementUnit() =>
    Assert.Equal("180 cm", Interpreter.Run("first [180 cm, 175 cm]"));

[Fact]
public void Reverse_PreservesVectorUnit() =>
    Assert.Equal("[3, 2, 1] cm", Interpreter.Run("reverse [1, 2, 3] cm"));
```

Plus arity coverage (mirroring the existing arity-test style; assert via wrong arg count):

```csharp
[Theory]
[InlineData("take [1]")]              // 1 arg → Arity
[InlineData("drop [1]")]             // 1 arg → Arity
[InlineData("first [1] [2]")]        // 2 args to a unary → Arity
public void CollectionOps_WrongArity_RaisesArity(string input) =>
    Assert.Equal(ErrorKind.Arity, Interpreter.TryRun(input).Error!.Kind);
```

> Note on the unit-preservation tests: confirm during GREEN that `reverse [1,2,3] cm` formats as
> `[3, 2, 1] cm`. If the formatter renders a unit-bearing vector differently, adjust the expected
> string to match the actual `ValueFormatter` output (the behavior — unit preserved — is what
> matters; the exact rendering follows the existing formatter). If unit-on-vector parsing is not
> yet supported, drop `Reverse_PreservesVectorUnit` and keep `First_PreservesElementUnit` (element
> units are well established).

#### Impact on Existing Tests
- None. New test methods only.

### Step 2: GREEN — implement the five builtins in `BuiltinFunctions.cs`
**Rationale:** The core change; self-contained to one file. `EmptyCollection`/`Domain`/`RequireVector`/
`ToDecimal`/`Render`/`Unary`/`Binary` all already exist, so this is additive only.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Register 5 ops in `Table` + `Info`; add 5 impls + a `ToCount` helper |

#### New Code — registrations

Add to `Table` (a P3-012 block, e.g. after the `["length"]` line at :63):

```csharp
            // P3-012: collection ops (spec §7)
            ["first"] = Unary("first", First),
            ["last"] = Unary("last", Last),
            ["reverse"] = Unary("reverse", Reverse),
            ["take"] = Binary("take", Take),
            ["drop"] = Binary("drop", Drop),
```

Add to `Info` (after the `["length"]` Info entry at :129) — **required**, the
`EveryBuiltin_HasInfoMetadata` test fails otherwise:

```csharp
            ["first"] = new("1", "First element of a non-empty vector (empty -> empty-collection)."),
            ["last"] = new("1", "Last element of a non-empty vector (empty -> empty-collection)."),
            ["reverse"] = new("1", "A vector with its elements in reverse order."),
            ["take"] = new("2", "take n v — first n elements of v (clamped; n a non-negative integer)."),
            ["drop"] = new("2", "drop n v — v without its first n elements (clamped; n a non-negative integer)."),
```

> During GREEN, copy the exact phrasing/format of the existing `Info` entries (the `BuiltinInfo`
> record shape — arity string + description — is at the `Info` table; match neighbors verbatim).

#### New Code — implementations

Add in the P3-005 collection region (after `Length`, ~:1092):

```csharp
    /// <summary>first v — the first element of a non-empty vector (spec §7).
    /// An empty vector raises <see cref="ErrorKind.EmptyCollection"/>.</summary>
    private static CalcValue First(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "first", span);
        if (v.Elements.Length == 0)
        {
            throw new CalcError(ErrorKind.EmptyCollection, span,
                "'first' requires a non-empty vector");
        }

        return v.Elements[0];   // original element → type and unit preserved
    }

    /// <summary>last v — the last element of a non-empty vector (spec §7).
    /// An empty vector raises <see cref="ErrorKind.EmptyCollection"/>.</summary>
    private static CalcValue Last(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "last", span);
        if (v.Elements.Length == 0)
        {
            throw new CalcError(ErrorKind.EmptyCollection, span,
                "'last' requires a non-empty vector");
        }

        return v.Elements[^1];
    }

    /// <summary>reverse v — the vector with its elements reversed (spec §7). reverse [] → [].</summary>
    private static CalcValue Reverse(CalcValue arg, SourceSpan span)
    {
        var v = RequireVector(arg, "reverse", span);
        return v with { Elements = ImmutableArray.CreateRange(v.Elements.Reverse()) };
    }

    /// <summary>take n v — the first n elements of v, clamped to [0, length] (spec §7).
    /// take 10 [1,2,3] → [1,2,3] (never over-reads); take 0 v → []. n must be a
    /// non-negative integer (<see cref="ErrorKind.Domain"/> otherwise).</summary>
    private static CalcValue Take(CalcValue countArg, CalcValue vecArg, SourceSpan span)
    {
        var n = ToCount(countArg, "take", span);
        var v = RequireVector(vecArg, "take", span);
        var k = (int)Math.Min(n, v.Elements.Length);
        return v with { Elements = ImmutableArray.CreateRange(v.Elements, 0, k) };
    }

    /// <summary>drop n v — v without its first n elements, clamped (spec §7).
    /// drop 10 [1,2,3] → []. n must be a non-negative integer.</summary>
    private static CalcValue Drop(CalcValue countArg, CalcValue vecArg, SourceSpan span)
    {
        var n = ToCount(countArg, "drop", span);
        var v = RequireVector(vecArg, "drop", span);
        var k = (int)Math.Min(n, v.Elements.Length);
        return v with { Elements = ImmutableArray.CreateRange(v.Elements, k, v.Elements.Length - k) };
    }

    /// <summary>Coerce a take/drop count to a non-negative long. Accepts an integer or an
    /// exactly-integral scalar; a fractional or negative value raises
    /// <see cref="ErrorKind.Domain"/>. No upper clamp (the count is bounded by the operand length).</summary>
    private static long ToCount(CalcValue value, string name, SourceSpan span)
    {
        var d = ToDecimal(value, span);   // raises Type for a non-number
        if (d != Math.Truncate(d))
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{name}' requires an integer count, got {Render(d)}");
        }

        if (d < 0m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{name}' requires a non-negative count, got {Render(d)}");
        }

        return d > long.MaxValue ? long.MaxValue : (long)d;   // clamped by length anyway
    }
```

> Implementation notes for GREEN:
> - `RequireVector` returns `VectorValue` and raises `ErrorKind.Type` (verified at :1585).
> - `ToDecimal` (:891) raises on non-number; for a `BooleanValue` confirm it yields `Type` (the
>   `last true` / `drop 1 true` tests assert `Type` — if `ToDecimal` produces a different kind for
>   bools, route bools through `RequireVector`/an explicit `Type` check, or adjust the test
>   expectation to the actual kind. The behavior contract is "non-vector collection → type error";
>   keep the kind consistent with how sibling ops reject bools).
> - `ImmutableArray.CreateRange(ImmutableArray<T>, int start, int length)` is the slicing overload;
>   if unavailable, fall back to `v.Elements.Skip(k).Take(...)` `.ToImmutableArray()` — same result.
> - `Math.Min(long, int)` promotes to `long`; the cast to `int` is safe post-clamp.

#### Impact on Existing Tests
- `EveryBuiltin_HasInfoMetadata` (BuiltinFunctionsTests) — stays green **only if** each new `Table`
  entry has a matching `Info` entry; both are added together here.
- No other existing tests break (additive registrations; did-you-mean/shadow tests only enlarge the
  candidate set).

### Step 3: Help text — REPL `:help` and CLI `--help`
**Rationale:** DoD requires `:help` to list the six ops; the completeness contract requires
`--help` to advertise what the binary does. Pure text, isolated to two files.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` | modify | Add a collection-ops line to `HelpText()` |
| `src/Calc.Cli/Program.cs` | modify | Add a collection-ops line to `HelpText()` |

#### New Code

REPL `ReplCommands.cs` `HelpText()` (after the higher-order block):

```
  Collection ops: length v, first v, last v, reverse v, take n v, drop n v
    (first/last on [] is an empty-collection error; take/drop clamp to bounds —
     take 10 [1,2,3] is [1, 2, 3], drop 10 [1,2,3] is []; take (length v - 1) v
     drops the last element; a negative or non-integer count is an error)
```

CLI `Program.cs` `HelpText()` (after the Higher-order block):

```
    Collection ops: length v, first v / last v, reverse v, take n v, drop n v
      (first/last on [] errors; take/drop clamp; take (length v - 1) v = all but last)
```

> Match the indentation/format of the surrounding help lines in each file when editing.

#### Impact on Existing Tests
- Existing `Cli_Help_Advertises*` tests use `Contains` — adding text only adds substrings, so they
  stay green.

### Step 4: Golden corpus — `docs/golden/examples.md` + regenerate TSV
**Rationale:** The DoD requires a golden test for the §7 collection-op examples; goldens are the
unfakeable oracle. Generated from authored `#=>` fences, so they cannot drift from real output.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a P3-012 `calc` fence with `#=>` examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` |

#### New Code — `docs/golden/examples.md` (new section near the other P3 collection sections)

```
## Collection ops (spec §7) — P3-012

length/first/last/reverse and the clamping take/drop. The init idiom
`take (length v - 1) v` drops the last element. Error cases (first/last on [], a
negative count) produce no stdout and are covered by unit + integration tests.

​```calc
length [1, 2, 3]                  #=> 3
length []                         #=> 0
first [1, 2, 3]                   #=> 1
last [1, 2, 3]                    #=> 3
reverse [1, 2, 3]                 #=> [3, 2, 1]
take 3 [1, 2, 3, 4, 5]            #=> [1, 2, 3]
take 10 [1, 2, 3]                 #=> [1, 2, 3]
drop 2 [1, 2, 3, 4, 5]            #=> [3, 4, 5]
drop 10 [1, 2, 3]                 #=> []
​```
```

Then regenerate and verify:

```bash
python3 scripts/gen-golden.py
python3 scripts/gen-golden.py --check   # must pass (TSV committed in sync)
```

> Only include `#=>` lines whose real output you have confirmed by running the binary. If a
> multi-statement init-idiom one-liner (`let v = [1,2,3]; take (length v - 1) v #=> [1, 2]`) is
> accepted by the golden generator's single-line format, add it too; otherwise leave the init idiom
> to the unit test (Step 1) and the integration suite (Step 5). Error cases are NOT golden (no stdout).

#### Impact on Existing Tests
- `SpecGoldenTests` gains new `[MemberData]` rows; existing rows unchanged (append-only).
- The golden `--check` CI gate passes once the regenerated TSV is committed.

### Step 5: Integration tests — `CliTests.cs` (+ REPL `:help` assertion)
**Rationale:** Outermost seam — exercises the real binary for the take/drop happy path, the
empty-collection and domain error paths (exit 3), and `--help` advertisement. Added last because it
depends on everything above.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add P3-012 region: happy-path Theory + empty/domain error facts + help fact |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modify | Extend the `:help` fact to assert collection-op names appear |

#### New Code — `CliTests.cs`

```csharp
// ─── P3-012: collection ops integration tests ─────────────────────────────

[Theory]
[InlineData("length [1, 2, 3]", "3")]
[InlineData("first [1, 2, 3]", "1")]
[InlineData("last [1, 2, 3]", "3")]
[InlineData("reverse [1, 2, 3]", "[3, 2, 1]")]
[InlineData("take 3 [1, 2, 3, 4, 5]", "[1, 2, 3]")]
[InlineData("take 10 [1, 2, 3]", "[1, 2, 3]")]
[InlineData("drop 2 [1, 2, 3, 4, 5]", "[3, 4, 5]")]
[InlineData("drop 10 [1, 2, 3]", "[]")]
public void Cli_CollectionOps_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_FirstEmpty_WritesEmptyCollectionExit3()
{
    var result = RunCli("-e", "first []");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[empty-collection]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_TakeNegative_WritesDomainErrorExit3()
{
    var result = RunCli("-e", "take -1 [1, 2, 3]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[domain]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_Help_AdvertisesCollectionOps()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    foreach (var fn in new[] { "length", "first", "last", "reverse", "take", "drop" })
    {
        Assert.Contains(fn, result.Stdout);
    }
}
```

> Match the existing `RunCli` helper signature/return-tuple names (`Stdout`/`Stderr`/`ExitCode`) and
> the error-token format (`Error[empty-collection]`) exactly as used by `Cli_MeanEmpty_*`.

#### New Code — `ReplCommandsTests.cs`

Extend the existing `:help` fact with:

```csharp
Assert.Contains("take", outcome.Output);
Assert.Contains("reverse", outcome.Output);
```

#### Impact on Existing Tests
- None — additive.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | new P3-012 region | new | write first (RED) |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `EveryBuiltin_HasInfoMetadata` | stays green | add `Info` entries with `Table` entries |
| `tests/Calc.Golden.Tests/SpecGoldenTests.cs` | `[MemberData]` rows | new rows | regenerate TSV |
| `tests/Calc.Integration.Tests/CliTests.cs` | new P3-012 region | new | add after GREEN |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `:help` fact | extend | add `Contains` asserts |
| (all other existing tests) | — | none | — |

## Risks and Edge Cases
- **Risk:** Forgetting an `Info` entry for a registered builtin → `EveryBuiltin_HasInfoMetadata`
  fails. **Mitigation:** Step 2 adds `Table` and `Info` entries together.
- **Risk:** `ToDecimal`/bool coercion may not yield `ErrorKind.Type` for a `BooleanValue`.
  **Mitigation:** During GREEN, verify the kind for `last true`/`drop 1 true`; if it differs, route
  bools through an explicit `Type` check or adjust the test expectation to the actual sibling
  behavior — contract is "non-vector → type error".
- **Risk:** Unit-on-vector rendering (`reverse [1,2,3] cm`) format unknown. **Mitigation:** confirm
  the formatter output during GREEN and set the expected string to match; drop the test if
  unit-bearing vector literals are unsupported (keep element-unit test).
- **Edge case:** `take 0` / `drop 0` → `[]` / whole vector. **Handling:** `Math.Min(0, len) = 0`;
  slices `[0,0)` and `[0,len)`.
- **Edge case:** count larger than length → clamp. **Handling:** `Math.Min(n, len)`. Tested.
- **Edge case:** negative / non-integer count → `Domain`. **Handling:** `ToCount` rejects `< 0` and
  `d != Truncate(d)`. Tested. (An integral float like `take 3.0` is accepted — consistent with
  other count-taking builtins.)
- **Edge case:** huge count (`> long.MaxValue`) → clamps. **Handling:** `ToCount` clamps to
  `long.MaxValue`, then `Math.Min` clamps to length. No overflow.
- **Edge case:** `first []` / `last []` → `EmptyCollection`. **Handling:** explicit length check
  before indexing. Tested + integration.
- **Edge case:** matrix / scalar / bool argument → `Type`. **Handling:** `RequireVector`. Tested.
- **Edge case:** NaN elements → counted by `length`, passed through by the others. **Handling:**
  ops don't inspect element values. `length [1, NaN, 3]` already golden.
- **Edge case:** unit preservation. **Handling:** `v with { Elements = ... }` keeps vector `Unit`;
  `first`/`last` return the original element (keeps element unit/type).

## Verification

```bash
dotnet build                                  # no warnings
dotnet test                                   # all green
dotnet format --verify-no-changes             # style
python3 scripts/gen-golden.py --check         # golden TSV in sync
./smoke/run.sh                                # smoke
```

Observable verification (from task YAML):

```bash
dotnet run --project src/Calc.Cli -- -e "length [1, 2, 3]"          # => 3
dotnet run --project src/Calc.Cli -- -e "first [1, 2, 3]"          # => 1
dotnet run --project src/Calc.Cli -- -e "last [1, 2, 3]"           # => 3
dotnet run --project src/Calc.Cli -- -e "reverse [1, 2, 3]"        # => [3, 2, 1]
dotnet run --project src/Calc.Cli -- -e "take 3 [1, 2, 3, 4, 5]"   # => [1, 2, 3]
dotnet run --project src/Calc.Cli -- -e "drop 2 [1, 2, 3, 4, 5]"   # => [3, 4, 5]
```
