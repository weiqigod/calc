# Implementation Plan: P3-004

## Overview
Register four construction builtins — `zeros`, `ones`, `linspace` (returning `VectorValue`) and `identity` (returning `MatrixValue`) — in `Calc.Core.Functions.BuiltinFunctions`, with non-negative-integer count validation (`ErrorKind.Domain`) and spec §17 size limits (`ErrorKind.Overflow`).

## Task Details
- **ID:** P3-004
- **Title:** Construction functions: zeros, ones, identity, linspace
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-001 | Vector literals and indexing | done |
| P3-005 | Matrix literals | done |

Both dependencies are `done`. P3-001 established multi-argument juxtaposition application and `VectorValue` rendering; P3-005 established `MatrixValue` and `FormatMatrix`.

## Key Architectural Decisions

1. **Element types reconcile with the observables via existing helpers.**
   - `zeros n` → `VectorValue` of `IntegerValue(0)` → prints `[0, 0, 0, 0, 0]`.
   - `ones n` → `VectorValue` of `IntegerValue(1)` → prints `[1, 1, 1]`.
   - `identity n` → `MatrixValue` of `IntegerValue(0/1)` → prints `[1, 0, 0; 0, 1, 0; 0, 0, 1]`.
   - `linspace a b n` → each element built via the existing `FromDecimal` helper (BuiltinFunctions.cs:896-899): a whole value becomes `IntegerValue` (prints bare), a fractional value becomes a float `ScalarValue` (prints `0.25`). For `linspace 0 1 5` the values `0, 0.25, 0.5, 0.75, 1` are exact decimals, so the endpoints `0` and `1` re-tighten to integers and print bare — yielding exactly `[0, 0.25, 0.5, 0.75, 1]`, not `[0.0, …, 1.0]`. **This is the single load-bearing decision** — a naive "always float" scheme would fail the observable.

2. **Count validation reuses `ToNonNegativeInteger`** (BuiltinFunctions.cs:657-680), which already raises `ErrorKind.Domain` for fractional (`2.5`) and negative (`-1`) values with the spec's wording, and accepts `IntegerValue` or exactly-integral `ScalarValue`. A thin `ToVectorCount` wrapper adds the §17 vector size check on top.

3. **Size limits per spec §17** (calc-unified-spec.md:2069-2070): max vector 1,000,000 elements; max matrix 1000×1000. Over-limit → `ErrorKind.Overflow` (system-limit), mirroring the existing `EvalRange` precedent (Evaluator.cs:2236-2242). Constants live as `private const` in `BuiltinFunctions.cs` (`MaxVectorElements`, `MaxMatrixDimension`); `Evaluator.MaxCollectionElements` is `private`, so it cannot be shared without widening visibility — a single-source-of-truth `Limits` class is deferred as a future cleanup to keep this slice's blast radius minimal.

4. **`-1` reaches the function, not a parse error.** `zeros -1` parses as `App(zeros, Negate(1))` (the parser's `CanStartArgument` allows a leading minus when the callee is a known builtin) and evaluates to `IntegerValue(-1)`, which `ToNonNegativeInteger` rejects with `Domain`. So `zeros -1` is the correct realistic test input.

5. **Multi-argument juxtaposition already works.** `linspace 0 1 5` is structurally identical to the existing 3-arg `lerp`/`clamp` builtins (registered via `Ternary`, BuiltinFunctions.cs:47-48; golden `lerp 0 100 0.25 #=> 25`). No parser or evaluator change is needed.

6. **Ambiguous-point decisions (spec silent):**
   - `linspace 0 1 0` → `[]` (empty), for consistency with `zeros 0 → []`.
   - `identity 0` → empty 0×0 `MatrixValue`, prints `[]`. Must not crash.
   - `linspace 0 1 1` → `[a]` (single start point), per the task behavior.

7. **Module boundary respected.** All evaluation logic stays in `Calc.Core.Functions.BuiltinFunctions` (zero I/O). Help text is presentation in `Calc.Cli`. No new I/O dependency.

## Implementation Steps

### Step 1: Add failing unit tests (RED)
**Rationale:** TDD red beat — pins exact outputs and error kinds before any implementation. Tests fail because the four names are unregistered (undefined-function error).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add a `// ─── P3-004: construction ───` section with `[Theory]` cases for happy paths, domain errors, overflow limits, and info metadata. |

#### Tests to Write FIRST (RED phase)

```csharp
// ─── P3-004: construction functions (zeros, ones, identity, linspace) ───
[Theory]
[InlineData("zeros 5", "[0, 0, 0, 0, 0]")]
[InlineData("zeros 1", "[0]")]
[InlineData("zeros 0", "[]")]
[InlineData("ones 3", "[1, 1, 1]")]
[InlineData("ones 0", "[]")]
[InlineData("linspace 0 1 5", "[0, 0.25, 0.5, 0.75, 1]")]
[InlineData("linspace 0 1 1", "[0]")]
[InlineData("linspace 0 1 0", "[]")]
[InlineData("linspace 0 10 3", "[0, 5, 10]")]
[InlineData("linspace 2 2 3", "[2, 2, 2]")]
[InlineData("linspace 1 0 5", "[1, 0.75, 0.5, 0.25, 0]")]   // descending a > b
[InlineData("identity 3", "[1, 0, 0; 0, 1, 0; 0, 0, 1]")]
[InlineData("identity 1", "[1]")]
public void Run_Construction_ProducesExpected(string src, string expected) =>
    Assert.Equal(expected, Interpreter.Run(src));

[Theory]
[InlineData("zeros -1")]
[InlineData("zeros 2.5")]
[InlineData("ones -3")]
[InlineData("linspace 0 1 -2")]
[InlineData("linspace 0 1 2.5")]
[InlineData("identity -1")]
[InlineData("identity 2.5")]
public void Run_ConstructionBadCount_RaisesDomain(string src) =>
    Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(src).Error!.Kind);

[Theory]
[InlineData("identity 1001")]
[InlineData("zeros 2000000")]
[InlineData("linspace 0 1 2000000")]
public void Run_ConstructionOverLimit_RaisesOverflow(string src) =>
    Assert.Equal(ErrorKind.Overflow, Interpreter.TryRun(src).Error!.Kind);

[Theory]
[InlineData("zeros")]
[InlineData("ones")]
[InlineData("identity")]
[InlineData("linspace")]
public void Construction_HasInfoMetadata(string name) =>
    Assert.True(BuiltinFunctions.TryGetInfo(name, out _));
```

> Note: confirm the exact `Interpreter.Run` / `Interpreter.TryRun` helper names against the existing top of `BuiltinFunctionsTests.cs` before writing — match whatever the P3-006/P3-014 sections use. If `TryRun` is not the helper name, use the established error-asserting helper.

#### Impact on Existing Tests
- No existing tests affected (the four names are not currently registered, reserved, or referenced — verified by grep across `src/` and `tests/`).

### Step 2: Implement and register the four builtins (GREEN)
**Rationale:** Single file, the only place new evaluation logic belongs; isolated and self-contained. Reuses `ToNonNegativeInteger`, `ToDecimal`, `FromDecimal`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add 4 Table entries, 4 Info entries, 2 size constants, and the `Zeros`/`Ones`/`Identity`/`Linspace` methods + `FilledVector`/`ToVectorCount` helpers. |

#### Current Code (Table, BuiltinFunctions.cs:71-77)
```csharp
            // P3-014: statistics (spec §7)
            ["sum"] = Unary("sum", Sum),
            ["mean"] = Unary("mean", Mean),
            ["count"] = Unary("count", Count),
            ["min"] = (args, span) => MinMax(args, span, isMin: true),
            ["max"] = (args, span) => MinMax(args, span, isMin: false),
        };
```

#### New Code (Table)
```csharp
            // P3-014: statistics (spec §7)
            ["sum"] = Unary("sum", Sum),
            ["mean"] = Unary("mean", Mean),
            ["count"] = Unary("count", Count),
            ["min"] = (args, span) => MinMax(args, span, isMin: true),
            ["max"] = (args, span) => MinMax(args, span, isMin: false),
            // P3-004: construction functions (spec §7, §17 size limits)
            ["zeros"] = Unary("zeros", Zeros),
            ["ones"] = Unary("ones", Ones),
            ["identity"] = Unary("identity", Identity),
            ["linspace"] = Ternary("linspace", Linspace),
        };
```

#### Current Code (Info, BuiltinFunctions.cs:132-138)
```csharp
            // P3-014: statistics
            ["sum"] = new("1", "Sum of a vector's elements (0 for an empty vector). Propagates NaN."),
            ["mean"] = new("1", "Arithmetic mean of a non-empty vector (float-promoted). Propagates NaN."),
            ["count"] = new("1", "Number of non-NaN elements (contrast length, which counts all)."),
            ["min"] = new("1 vector or 2 scalars", "Minimum: smallest element of a vector, or the smaller of two scalars."),
            ["max"] = new("1 vector or 2 scalars", "Maximum: largest element of a vector, or the larger of two scalars."),
        };
```

#### New Code (Info)
```csharp
            // P3-014: statistics
            ["sum"] = new("1", "Sum of a vector's elements (0 for an empty vector). Propagates NaN."),
            ["mean"] = new("1", "Arithmetic mean of a non-empty vector (float-promoted). Propagates NaN."),
            ["count"] = new("1", "Number of non-NaN elements (contrast length, which counts all)."),
            ["min"] = new("1 vector or 2 scalars", "Minimum: smallest element of a vector, or the smaller of two scalars."),
            ["max"] = new("1 vector or 2 scalars", "Maximum: largest element of a vector, or the larger of two scalars."),
            // P3-004: construction
            ["zeros"] = new("1", "A length-n zero vector. n must be a non-negative integer."),
            ["ones"] = new("1", "A length-n ones vector. n must be a non-negative integer."),
            ["identity"] = new("1", "The n×n identity matrix. n must be a non-negative integer (≤ 1000)."),
            ["linspace"] = new("3", "n evenly-spaced points from a to b inclusive. n must be a non-negative integer."),
        };
```

#### New Code (implementation region — add near the other helper regions, e.g. after the `FromDecimal`/`ToInteger` block around BuiltinFunctions.cs:900)
```csharp
    // -------------------------------------------------------------------------
    // P3-004: construction functions — zeros, ones, identity, linspace (spec §7).
    // Counts are non-negative integers (Domain otherwise). Sizes are bounded by
    // spec §17: vectors ≤ 1,000,000 elements, matrices ≤ 1000×1000 (Overflow).
    // -------------------------------------------------------------------------

    // Spec §17 size limits. Duplicated from Evaluator.MaxCollectionElements (which is
    // private); consolidating into a shared Limits class is a future cleanup.
    private const long MaxVectorElements = 1_000_000;
    private const long MaxMatrixDimension = 1_000;

    /// <summary>zeros n — a length-n vector of integer 0 (spec §7). zeros 0 → [].</summary>
    private static CalcValue Zeros(CalcValue arg, SourceSpan span) =>
        FilledVector(arg, "zeros", span, new IntegerValue(0));

    /// <summary>ones n — a length-n vector of integer 1 (spec §7). ones 0 → [].</summary>
    private static CalcValue Ones(CalcValue arg, SourceSpan span) =>
        FilledVector(arg, "ones", span, new IntegerValue(1));

    // Build a length-n vector whose every element is the given fill value.
    private static CalcValue FilledVector(CalcValue arg, string name, SourceSpan span, CalcValue fill)
    {
        var n = ToVectorCount(arg, name, span);
        var builder = ImmutableArray.CreateBuilder<CalcValue>((int)n);
        for (var i = 0L; i < n; i++)
        {
            builder.Add(fill);
        }

        return new VectorValue(builder.MoveToImmutable());
    }

    /// <summary>identity n — the n×n identity matrix (spec §7). identity 0 → an empty
    /// 0×0 matrix; identity n with n > 1000 → Overflow (spec §17 1000×1000 limit).</summary>
    private static CalcValue Identity(CalcValue arg, SourceSpan span)
    {
        var n = ToNonNegativeInteger(arg, span, "identity");
        if (n > MaxMatrixDimension)
        {
            throw new CalcError(ErrorKind.Overflow, span,
                $"identity {n} exceeds the maximum matrix dimension of {MaxMatrixDimension}×{MaxMatrixDimension}",
                hint: "the largest constructible identity matrix is 1000×1000");
        }

        var zero = new IntegerValue(0);
        var one = new IntegerValue(1);
        var builder = ImmutableArray.CreateBuilder<CalcValue>((int)(n * n));
        for (var r = 0L; r < n; r++)
        {
            for (var c = 0L; c < n; c++)
            {
                builder.Add(r == c ? one : zero);
            }
        }

        return new MatrixValue((int)n, (int)n, builder.MoveToImmutable());
    }

    /// <summary>linspace a b n — n evenly-spaced points from a to b inclusive (spec §7).
    /// n == 1 → [a]; n == 0 → []. Element i = a + (b - a)*i/(n - 1); each element
    /// re-tightens via FromDecimal so endpoints print bare (linspace 0 1 5 → [0, 0.25, …, 1]).</summary>
    private static CalcValue Linspace(CalcValue aArg, CalcValue bArg, CalcValue nArg, SourceSpan span)
    {
        var a = ToDecimal(aArg, span);
        var b = ToDecimal(bArg, span);
        var n = ToVectorCount(nArg, "linspace", span);

        if (n == 0)
        {
            return new VectorValue([]);
        }

        if (n == 1)
        {
            return new VectorValue([FromDecimal(a)]);   // single point = start value
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>((int)n);
        var stepDenominator = n - 1;
        for (var i = 0L; i < n; i++)
        {
            // Exact decimal where representable; a non-terminating step (e.g. 1/3)
            // truncates at decimal precision and the formatter renders it per spec §10.
            var value = a + (b - a) * i / stepDenominator;
            builder.Add(FromDecimal(value));
        }

        return new VectorValue(builder.MoveToImmutable());
    }

    // Coerce a construction count: a non-negative integer (Domain otherwise) bounded
    // by the spec §17 vector size limit (Overflow when exceeded). Shared by zeros,
    // ones, and linspace (all produce vectors).
    private static long ToVectorCount(CalcValue arg, string name, SourceSpan span)
    {
        var n = ToNonNegativeInteger(arg, span, name);   // Domain for negative/fractional/non-integer
        if (n > MaxVectorElements)
        {
            throw new CalcError(ErrorKind.Overflow, span,
                $"{name} {n} exceeds the maximum vector length of {MaxVectorElements}",
                hint: "the largest constructible vector has 1,000,000 elements");
        }

        return n;
    }
```

> `ToNonNegativeInteger` calls `ToDecimal`, which raises `ErrorKind.Type` for a boolean/string/NaN/complex count. That is acceptable and consistent with other builtins; the task only mandates `Domain` for `-1`/`2.5`.

#### Impact on Existing Tests
- No existing tests break. Adding 4 builtin names enlarges the did-you-mean candidate set; no existing `Error[undefined]` suggestion test asserts a suggestion near `zeros`/`ones`/`identity`/`linspace` (verified by grep). Run the full suite after implementing to confirm.

### Step 3: Add golden corpus section and regenerate the TSV
**Rationale:** Locks the observables to the unfakeable golden corpus (DoD requires a golden test for the spec §7 construction examples). Depends on green builtins so the generated cases pass.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `## Construction functions (spec §7) — P3-004` section with a ` ```calc ` fence of `#=>` cases. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` to regenerate (do not hand-edit). |

#### New Code (append to `docs/golden/examples.md`)
````markdown
## Construction functions (spec §7) — P3-004

zeros/ones build filled integer vectors, identity builds the n×n identity matrix,
and linspace produces n evenly-spaced points (endpoints re-tighten to integers).

```calc
zeros 5         #=> [0, 0, 0, 0, 0]
ones 3          #=> [1, 1, 1]
identity 3      #=> [1, 0, 0; 0, 1, 0; 0, 0, 1]
linspace 0 1 5  #=> [0, 0.25, 0.5, 0.75, 1]
zeros 0         #=> []
linspace 0 1 1  #=> [0]
```
````
Then run `python3 scripts/gen-golden.py` and commit the regenerated `golden-examples.tsv`. CI's `gen-golden.py --check` fails if the TSV is stale.

#### Impact on Existing Tests
- `SpecGoldenTests.SpecExample_ProducesDocumentedOutput` (driven by `[MemberData]`) gains 6 new auto-generated cases. No existing golden case changes.

### Step 4: Update the CLI help text
**Rationale:** Completeness contract — the feature must describe itself, and the `--help` integration test asserts on the construction names. Smallest presentation change.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add a `Construction:` line to the feature-reference block (near the Linear-algebra/Statistics lines, ~line 203). |

#### New Code (insert into the help block)
```text
    Construction: zeros n and ones n build length-n vectors ([0,...] / [1,...]); identity n
    is the n*n identity matrix; linspace a b n gives n evenly-spaced points from a to b
    (linspace 0 1 5 is [0, 0.25, 0.5, 0.75, 1]). n must be a non-negative integer; a vector
    over 1,000,000 elements or a matrix over 1000x1000 is an error (exit 3).
```
> Match the exact surrounding string-literal style in `Program.cs` (verbatim string vs concatenation, indentation). Verify the precise insertion point against the current Matrices/Linear-algebra/Statistics lines before editing.

#### Impact on Existing Tests
- Existing `--help` tests use `Assert.Contains` on substrings; adding text does not break them.

### Step 5: Add integration tests (real binary)
**Rationale:** DoD requires an integration test exercising the real binary for construction plus a domain error. Largest blast radius (spawns the process), so it goes last.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a `// ─── P3-004 ───` section: construction happy paths (exit 0), domain error (exit 3), overflow error (exit 3), and `--help` advertises construction. |

#### Tests to Write
```csharp
// ─── P3-004: construction functions ───
[Theory]
[InlineData("zeros 5", "[0, 0, 0, 0, 0]")]
[InlineData("ones 3", "[1, 1, 1]")]
[InlineData("linspace 0 1 5", "[0, 0.25, 0.5, 0.75, 1]")]
[InlineData("identity 3", "[1, 0, 0; 0, 1, 0; 0, 0, 1]")]
public void Cli_Construction_PrintsResultExit0(string input, string expected)
{
    var result = RunCli("-e", input);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_ZerosNegative_WritesDomainErrorExit3()
{
    var result = RunCli("-e", "zeros -1");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[domain]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_IdentityOverLimit_WritesOverflowErrorExit3()
{
    var result = RunCli("-e", "identity 1001");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[overflow]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_Help_AdvertisesConstruction()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("zeros", result.Stdout);
    Assert.Contains("linspace", result.Stdout);
    Assert.Contains("identity", result.Stdout);
}
```
> Match the exact `RunCli` helper name, return-type shape (`ExitCode`/`Stdout`/`Stderr`), and the stderr error-tag format (`Error[domain]`) against existing P3 integration tests before writing.

#### Impact on Existing Tests
- No existing integration tests affected.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Run_Construction_ProducesExpected` | new | add |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Run_ConstructionBadCount_RaisesDomain` | new | add |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Run_ConstructionOverLimit_RaisesOverflow` | new | add |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Construction_HasInfoMetadata` | new | add |
| `tests/Calc.Golden.Tests/SpecGoldenTests.cs` | `SpecExample_ProducesDocumentedOutput` | +6 cases | regenerate TSV |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Construction_PrintsResultExit0` (+3 facts) | new | add |
| existing did-you-mean / `--help` tests | — | none | verify after build |

## Risks and Edge Cases
- **Risk: `linspace` endpoint formatting prints `1.0` instead of `1`.** → **Mitigation:** build every element via `FromDecimal`, which re-tightens whole values to `IntegerValue`. Pinned by the unit test and the golden case `linspace 0 1 5 #=> [0, 0.25, 0.5, 0.75, 1]`.
- **Risk: stale `golden-examples.tsv` fails CI `--check`.** → **Mitigation:** Step 3 regenerates via `python3 scripts/gen-golden.py` and commits the TSV.
- **Edge case: `zeros -1` / `zeros 2.5`** → handled: arg evaluates to `IntegerValue(-1)` / `ScalarValue(2.5)`, `ToNonNegativeInteger` raises `Domain`.
- **Edge case: `identity 0` / `linspace 0 1 0`** → empty `MatrixValue(0,0,[])` / empty `VectorValue([])`, both print `[]`. No crash.
- **Edge case: `linspace` descending (`a > b`)** → the formula handles naturally: `linspace 1 0 5 → [1, 0.75, 0.5, 0.25, 0]`. Tested.
- **Edge case: non-terminating step (`linspace 0 1 3`)** → `1/3` truncates at decimal precision; the formatter renders per spec §10. The task's "approx formatting" note covers this.
- **Edge case: over-limit before allocation** → the §17 check precedes `ImmutableArray.CreateBuilder<CalcValue>((int)n)`, so the `(int)` cast never overflows (1,000,000 and 1000 both fit `int`; `identity` allocates `n*n` ≤ 1,000,000).
- **Edge case: NaN/boolean/string count** → `ToDecimal` raises `ErrorKind.Type`. Acceptable (not in required behaviors); tighten later if the spec demands `Domain`.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "zeros 5"          # [0, 0, 0, 0, 0]
dotnet run --project src/Calc.Cli -- -e "ones 3"           # [1, 1, 1]
dotnet run --project src/Calc.Cli -- -e "linspace 0 1 5"   # [0, 0.25, 0.5, 0.75, 1]
dotnet run --project src/Calc.Cli -- -e "identity 3"       # [1, 0, 0; 0, 1, 0; 0, 0, 1]
```
