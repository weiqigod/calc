# Implementation Plan: P1-012

## Overview
Add the combinatorics builtins `factorial`, `nCr`, and `nPr` to the `Calc.Core`
`BuiltinFunctions` registry. All three require non-negative integer arguments
(`ErrorKind.Domain` otherwise); results that exceed the `decimal` representable
range raise `ErrorKind.Overflow`; results that exceed `long` but still fit
`decimal` promote to an integer-origin `ScalarValue` (the same promotion path as
the numeric edge-case slice P1-016).

## Task Details
- **ID:** P1-012
- **Title:** factorial, nCr, nPr with domain/overflow handling
- **Phase:** P1: Core Calculator
- **Priority:** 3
- **Complexity:** low

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-009 | Constants and built-in functions | done |

P1-009 delivered the `BuiltinFunctions` registry, the `Unary`/`Binary` adapters,
`ToDecimal`/`ToInteger`, `FromRoot`/`FromDecimal`, and the
arity/domain/overflow `CalcError` scaffolding. P1-010 added variadic dispatch and
P1-011 added `Binary`/`Ternary` adapters and the `gcd`/`lcm` overflow precedents —
this slice plugs into exactly that table-of-lambdas shape. P1-009 is `done`
(P1-010/P1-011 are also `done`, providing the `Binary` adapter this slice reuses).

## Key Architectural Decisions

1. **Pure additive change to one production file.** Registering three names in
   the `BuiltinFunctions.Table` makes them recognised by `IsBuiltin` (so they
   resolve as builtins, not undefined names) and callable via `Apply`. The parser
   already folds space-separated arguments into a left-nested
   `FunctionApplication` (verified: `gcd 12 8` → `4` today, and `nCr 10 3` /
   `factorial 5` already reach the evaluator and report `Error[undefined]` —
   i.e. parsing and arg-collection already work; only the registry entry is
   missing). The evaluator's `EvaluateApplication` evaluates every argument and
   forwards the whole list to `BuiltinFunctions.Apply`, which owns arity. **No
   change to `Parser.cs`, `Lexer.cs`, `Evaluator.cs`, `Interpreter.cs`, or
   `Program.cs`.** (`nCr`/`nPr` are ordinary ASCII-letter identifiers — the lexer
   tokenises them as `Identifier`, no keyword conflict, no `i`-suffix ambiguity.)

2. **`factorial` is unary; `nCr`/`nPr` are binary — reuse the existing adapters.**
   `factorial` registers via `Unary("factorial", Factorial)`; `nCr`/`nPr` register
   via `Binary("nCr", Ncr)` / `Binary("nPr", Npr)`. The adapters already enforce
   arity and raise `ErrorKind.Arity`. No new adapter shape is needed.

3. **Integer-domain validation reuses the `ToInteger` idiom, but with a
   *non-negative* constraint.** The existing `ToInteger(value, span, name)` helper
   coerces an `IntegerValue` or an exactly-integral `ScalarValue` to `long` and
   raises `ErrorKind.Domain` for fractional or out-of-`long`-range values. That is
   the right base, but factorial/nCr/nPr additionally reject **negative** inputs
   and must produce the spec's exact wording. Rather than overload `ToInteger`
   (used by `gcd`/`lcm` with a *different* message), add a focused private helper
   `ToNonNegativeInteger(value, span, name)` that:
   - rejects a non-integer with `Domain`: `"'{name}' requires an integer, got {v}"`
     (covers `factorial 3.5`);
   - rejects a negative with `Domain`: `"'{name}' requires a non-negative integer, got {v}"`
     (covers `factorial -1`; spec §"errors" line 1769 — exact message
     `'factorial' requires a non-negative integer, got -1`);
   - rejects an out-of-`long`-range magnitude with `Domain` (an argument that large
     would overflow `decimal` long before the result is computed, so a domain
     rejection on the *argument* is correct and avoids a meaningless loop).
   The displayed `{v}` is the original decimal rendered invariantly (so `-1`, not
   `-1.0`).

4. **Result computation is exact on `decimal`, with overflow detected by the
   `decimal` range, not `checked long`.** A `long`-only factorial would overflow at
   `21!` and force a premature error for values the calculator can still represent
   exactly as `decimal`. Empirically (verified): `20!` is the largest factorial
   fitting `long` (`2432902008176640000`); `27!` is the largest fitting `decimal`
   (`≈1.09e28`); `28!` and beyond overflow `decimal`. Computing the product in
   `decimal` and catching `OverflowException` gives the widest exact range and the
   correct `ErrorKind.Overflow` boundary. `factorial 1000` (2568 digits) overflows
   immediately and deterministically.

5. **Result typing follows the established integer-vs-scalar contract.** The
   `decimal` result is funneled through a shared `FromCountingResult(decimal)`
   helper:
   - if it fits `long` → `IntegerValue` (so `factorial 5` → `120`, `nCr 10 3` →
     `120`, `nPr 10 3` → `720`, all bare integers, satisfying the observable);
   - else (fits `decimal` but exceeds `long`, e.g. `21!`) →
     `ScalarValue(value, IsFloat: false)` — an *integer-origin* scalar. This is the
     P1-016 promotion path the task scope names: the `ValueFormatter` prints it
     bare for magnitude ≤ 12 and switches to scientific for larger magnitudes
     (`21!` → `5.10909e19`), consistent with `9223372036854775807 + 1` → `9.22337e18`.
   This is essentially the existing `FromDecimal` logic minus its float fallback —
   factorial/nCr/nPr never produce a *fractional* result, so the overflow arm is a
   scalar with `IsFloat: false`, not `IsFloat: true`.

6. **`nCr`/`nPr` with `r > n` return `0` per the chosen convention (spec/task).**
   The task behaviour fixes the convention: `nCr 3 5` → `0` and `nPr 3 5` → `0`.
   Both helpers special-case `r > n` (after validating both are non-negative
   integers) and return `IntegerValue(0)` before any product is computed.

7. **`nCr`/`nPr` are computed by a bounded falling-product, not via three full
   factorials, to maximise the representable range.**
   - `nPr n r = n · (n-1) · … · (n-r+1)` — exactly `r` descending factors.
   - `nCr n r = nPr n r / r!` — computed as the same falling product divided
     incrementally so the running value stays integral and small. To keep `nCr`
     exact and overflow-late, compute it as
     `result = 1; for i in 1..r: result = result * (n - r + i) / i`, which is
     integral at every step (the binomial-coefficient incremental identity). Using
     `r' = min(r, n - r)` further shrinks the loop and the intermediates so e.g.
     `nCr 50 1` stays tiny. Each multiply/divide is `decimal`; an `OverflowException`
     on the multiply becomes `ErrorKind.Overflow`. (The product is always exactly
     divisible at each step, so `decimal` division is exact — no rounding.)

## Implementation Steps

### Step 1: factorial — unary, non-negative-integer domain, decimal-range overflow

**Rationale:** Smallest blast radius and the task's headline observable. It
introduces the two new shared helpers (`ToNonNegativeInteger`, `FromCountingResult`)
that Step 2 reuses, so it must come first.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | add factorial `[Theory]` cases + domain/overflow facts + `IsBuiltin` names (RED) |
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | register `"factorial"`; add `Factorial`, `ToNonNegativeInteger`, `FromCountingResult` (GREEN) |

#### Current Code (registry table tail, BuiltinFunctions.cs)
```csharp
            ["gcd"] = Binary("gcd", Gcd),
            ["lcm"] = Binary("lcm", Lcm),
            ["rem"] = Binary("rem", Rem),
        };
```

#### New Code (registry table tail)
```csharp
            ["gcd"] = Binary("gcd", Gcd),
            ["lcm"] = Binary("lcm", Lcm),
            ["rem"] = Binary("rem", Rem),
            // P1-012: combinatorics — non-negative integer domain, decimal-range overflow
            ["factorial"] = Unary("factorial", Factorial),
            ["nCr"] = Binary("nCr", Ncr),
            ["nPr"] = Binary("nPr", Npr),
        };
```
*(the `nCr`/`nPr` entries are added in Step 2; shown together here for context.)*

#### New Code (implementation section, added after the P1-011 block)
```csharp
    // -------------------------------------------------------------------------
    // P1-012: combinatorics — factorial / nCr / nPr
    // Inputs are non-negative integers (Domain otherwise). Results are computed
    // exactly on decimal; a value exceeding decimal range raises Overflow. A
    // result exceeding long but within decimal promotes to an integer-origin
    // ScalarValue (the P1-016 promotion path), printed bare / scientific.
    // -------------------------------------------------------------------------

    /// <summary>n! — the product 1·2·…·n. Domain: non-negative integers
    /// (spec §8). <c>factorial 0</c> = 1. Overflows decimal at 28! → Overflow.</summary>
    private static CalcValue Factorial(CalcValue arg, SourceSpan span)
    {
        var n = ToNonNegativeInteger(arg, span, "factorial");
        try
        {
            decimal result = 1m;
            for (long k = 2; k <= n; k++)
            {
                result = checked(result * k);
            }

            return FromCountingResult(result);
        }
        catch (OverflowException)
        {
            throw new CalcError(ErrorKind.Overflow, span,
                "factorial result is too large to represent",
                hint: "the largest representable factorial is 27!");
        }
    }
```

```csharp
    // Coerce an argument to a non-negative long for combinatorics functions.
    // Accepts an IntegerValue or an exactly-integral ScalarValue. A fractional
    // value, a negative value, or a value outside long range raises Domain, with
    // the spec's wording ('<name>' requires a non-negative integer, got <v>).
    private static long ToNonNegativeInteger(CalcValue value, SourceSpan span, string name)
    {
        var d = ToDecimal(value, span);   // raises Type for non-numeric (e.g. boolean)
        if (d != Math.Truncate(d))
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{name}' requires an integer, got {Render(d)}");
        }

        if (d < 0m)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{name}' requires a non-negative integer, got {Render(d)}");
        }

        if (d > long.MaxValue)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"'{name}' argument is too large",
                hint: "the argument exceeds the 64-bit integer range");
        }

        return (long)d;
    }

    // A non-negative counting result: fits long → exact IntegerValue; otherwise
    // (within decimal range but over long) → integer-origin ScalarValue, which the
    // formatter prints bare / in scientific notation (P1-016 promotion path).
    private static CalcValue FromCountingResult(decimal result) =>
        result <= long.MaxValue
            ? new IntegerValue((long)result)
            : new ScalarValue(result, IsFloat: false);

    // Render a decimal argument for an error message, invariantly and without a
    // spurious ".0" for whole numbers (so factorial -1 reports "-1", not "-1.0").
    private static string Render(decimal d) =>
        d == Math.Truncate(d)
            ? ((long)d).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : d.ToString(System.Globalization.CultureInfo.InvariantCulture);
```
*(`Render`'s `(long)d` cast is reached only when `|d| ≤ long.MaxValue`; the
out-of-range branch in `ToNonNegativeInteger` returns before `Render` is called
on such a value. For the non-integer branch, `d` is a small fractional like `3.5`,
well within `long` for the truncation guard — but to be safe `Render` checks
`d == Math.Truncate(d)` and only casts to `long` when whole, else prints the
decimal directly, so `3.5` renders as `3.5`.)*

#### Tests to Write FIRST (RED phase) — append to `BuiltinFunctionsTests` class
```csharp
    // P1-012: factorial / nCr / nPr

    [Theory]
    [InlineData("factorial 5", "120")]
    [InlineData("factorial 0", "1")]
    [InlineData("factorial 1", "1")]
    [InlineData("factorial 10", "3628800")]
    [InlineData("factorial 20", "2432902008176640000")] // largest fitting long
    public void Run_Factorial_ProducesExpected(string src, string expected) =>
        Assert.Equal(expected, Interpreter.Run(src));

    [Fact]
    public void Run_Factorial_OverLongFitsDecimal_PromotesToScientific()
    {
        // 21! = 51090942171709440000 (magnitude 19) > long, fits decimal →
        // integer-origin ScalarValue → scientific per spec §10 auto.
        Assert.Equal("5.10909e19", Interpreter.Run("factorial 21"));
    }

    [Theory]
    [InlineData("factorial -1")]   // negative
    [InlineData("factorial 3.5")]  // non-integer
    public void Run_Factorial_BadDomain_RaisesDomain(string src) =>
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(src).Error!.Kind);

    [Fact]
    public void Run_Factorial_NegativeOne_MessageMatchesSpec()
    {
        var error = Interpreter.TryRun("factorial -1").Error!;
        Assert.Equal(ErrorKind.Domain, error.Kind);
        Assert.Contains("requires a non-negative integer", error.Message);
        Assert.Contains("-1", error.Message);
    }

    [Theory]
    [InlineData("factorial 28")]    // first decimal overflow
    [InlineData("factorial 1000")]  // task observable (far overflow)
    public void Run_Factorial_TooLarge_RaisesOverflow(string src) =>
        Assert.Equal(ErrorKind.Overflow, Interpreter.TryRun(src).Error!.Kind);
```

#### Impact on Existing Tests
- No existing assertion changes. The `IsBuiltin` name-list facts
  (`IsBuiltin_KnownNames_ReturnsTrue`, `IsBuiltin_NewMultiArgNames_ReturnsTrue`)
  are *positive* allow-lists, so adding new builtins does not break them. A new
  fact `IsBuiltin_CombinatoricsNames_ReturnsTrue` is added for the three names.

### Step 2: nCr / nPr — binary, r > n → 0, overflow-late incremental computation

**Rationale:** Depends on the helpers introduced in Step 1 (`ToNonNegativeInteger`,
`FromCountingResult`). Larger surface than factorial (the convention + the
incremental binomial loop), so it comes second.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | add `nCr`/`nPr` `[Theory]` + r>n + overflow + arity cases (RED) |
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | register `"nCr"`/`"nPr"`; add `Ncr`/`Npr` (GREEN) |

#### New Code (implementation, after `Factorial`)
```csharp
    /// <summary>nPr — permutations: n·(n-1)·…·(n-r+1). Domain: non-negative
    /// integers; r &gt; n yields 0 (no permutations) per spec convention.</summary>
    private static CalcValue Npr(CalcValue nArg, CalcValue rArg, SourceSpan span)
    {
        var n = ToNonNegativeInteger(nArg, span, "nPr");
        var r = ToNonNegativeInteger(rArg, span, "nPr");
        if (r > n)
        {
            return new IntegerValue(0);
        }

        try
        {
            decimal result = 1m;
            for (long i = 0; i < r; i++)
            {
                result = checked(result * (n - i));
            }

            return FromCountingResult(result);
        }
        catch (OverflowException)
        {
            throw OverflowFor("nPr", span);
        }
    }

    /// <summary>nCr — combinations (n choose r). Domain: non-negative integers;
    /// r &gt; n yields 0. Computed by the incremental binomial identity so the
    /// running value is integral at every step and overflow is deferred.</summary>
    private static CalcValue Ncr(CalcValue nArg, CalcValue rArg, SourceSpan span)
    {
        var n = ToNonNegativeInteger(nArg, span, "nCr");
        var r = ToNonNegativeInteger(rArg, span, "nCr");
        if (r > n)
        {
            return new IntegerValue(0);
        }

        // Symmetry: C(n, r) == C(n, n-r); pick the smaller r to shrink the loop.
        var k = Math.Min(r, n - r);
        try
        {
            decimal result = 1m;
            for (long i = 1; i <= k; i++)
            {
                // result *= (n - k + i); result /= i  — exact at each step.
                result = checked(result * (n - k + i)) / i;
            }

            return FromCountingResult(result);
        }
        catch (OverflowException)
        {
            throw OverflowFor("nCr", span);
        }
    }

    private static CalcError OverflowFor(string name, SourceSpan span) =>
        new(ErrorKind.Overflow, span, $"{name} result is too large to represent");
```

#### Tests to Write FIRST (RED phase)
```csharp
    [Theory]
    [InlineData("nCr 10 3", "120")]
    [InlineData("nPr 10 3", "720")]
    [InlineData("nCr 5 0", "1")]        // choose nothing
    [InlineData("nCr 5 5", "1")]        // choose all
    [InlineData("nCr 52 5", "2598960")] // poker hands — exercises symmetry path
    [InlineData("nPr 5 5", "120")]      // = 5!
    [InlineData("nCr 3 5", "0")]        // r > n convention
    [InlineData("nPr 3 5", "0")]        // r > n convention
    public void Run_Combinatorics_ProducesExpected(string src, string expected) =>
        Assert.Equal(expected, Interpreter.Run(src));

    [Theory]
    [InlineData("nCr -1 2")]
    [InlineData("nPr 5 -1")]
    [InlineData("nCr 5 2.5")]
    public void Run_Combinatorics_BadDomain_RaisesDomain(string src) =>
        Assert.Equal(ErrorKind.Domain, Interpreter.TryRun(src).Error!.Kind);

    [Fact]
    public void Run_Npr_Overflow_RaisesOverflow()
    {
        // nPr 30 30 = 30! ≈ 2.65e32 > decimal max → Overflow.
        Assert.Equal(ErrorKind.Overflow, Interpreter.TryRun("nPr 30 30").Error!.Kind);
    }

    [Theory]
    [InlineData("nCr 10")]       // binary, 1 arg
    [InlineData("nPr 10 3 1")]   // binary, 3 args
    [InlineData("factorial 5 6")] // unary, 2 args
    public void Run_Combinatorics_WrongArity_RaisesArity(string src) =>
        Assert.Equal(ErrorKind.Arity, Interpreter.TryRun(src).Error!.Kind);

    [Fact]
    public void IsBuiltin_CombinatoricsNames_ReturnsTrue()
    {
        foreach (var name in new[] { "factorial", "nCr", "nPr" })
        {
            Assert.True(BuiltinFunctions.IsBuiltin(name), $"Expected '{name}' to be a builtin");
        }
    }
```

#### Property tests (added to `BuiltinFunctionPropertyTests`)
```csharp
    // nCr n r == nCr n (n-r) — Pascal symmetry — for small non-negative n, r ≤ n.
    [Property]
    public bool Ncr_IsSymmetric(byte nB, byte rB)
    {
        var n = nB % 25;                 // keep within exact decimal range
        var r = rB % (n + 1);            // 0 ≤ r ≤ n
        var a = Interpreter.Run($"nCr {n} {r}");
        var b = Interpreter.Run($"nCr {n} {n - r}");
        return a == b;
    }

    // nPr n r == nCr n r * factorial r — for small n, r ≤ n (all exact).
    [Property]
    public bool Npr_Equals_Ncr_Times_RFactorial(byte nB, byte rB)
    {
        var n = nB % 12;                 // keep r! and nPr within long
        var r = rB % (n + 1);
        var npr = long.Parse(Interpreter.Run($"nPr {n} {r}"));
        var ncr = long.Parse(Interpreter.Run($"nCr {n} {r}"));
        var rfac = long.Parse(Interpreter.Run($"factorial {r}"));
        return npr == ncr * rfac;
    }
```

#### Impact on Existing Tests
- None broken. New positive cases only.

### Step 3: Integration tests + golden examples (real-binary coverage)

**Rationale:** The completeness contract requires at least one integration test
exercising the real binary (value + domain error) and a golden test for any new
spec example. Comes last — depends on Steps 1–2 being green and is observable-only.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | add factorial/nCr/nPr value cases + domain-error exit-3 fact |
| `docs/golden/examples.md` | modify | add a `P1-012` `calc` fence with `#=>` examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` (do not hand-edit) |

#### New integration tests (append to `CliTests`)
```csharp
    // --- P1-012: combinatorics builtins ---

    [Theory]
    [InlineData("factorial 5", "120")]
    [InlineData("factorial 0", "1")]
    [InlineData("nCr 10 3", "120")]
    [InlineData("nPr 10 3", "720")]
    [InlineData("nCr 3 5", "0")]
    [InlineData("nPr 3 5", "0")]
    public void Cli_Combinatorics_PrintsResultExit0(string expr, string expected)
    {
        var result = RunCli("-e", expr);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected, result.Stdout.Trim());
        Assert.Equal(string.Empty, result.Stderr.Trim());
    }

    [Fact]
    public void Cli_FactorialNegative_WritesDomainErrorExit3()
    {
        var result = RunCli("-e", "factorial -1");
        Assert.Equal(3, result.ExitCode);
        Assert.Contains("Error[domain]", result.Stderr);
        Assert.Contains("non-negative integer", result.Stderr);
        Assert.Equal(string.Empty, result.Stdout.Trim());
    }

    [Fact]
    public void Cli_FactorialTooLarge_WritesOverflowErrorExit3()
    {
        var result = RunCli("-e", "factorial 1000");
        Assert.Equal(3, result.ExitCode);
        Assert.Contains("Error[overflow]", result.Stderr);
        Assert.Equal(string.Empty, result.Stdout.Trim());
    }
```

#### New golden examples (append to `docs/golden/examples.md`)
```calc
## Combinatorics (spec §8) — P1-012

```calc
factorial 5   #=> 120
factorial 0   #=> 1
nCr 10 3      #=> 120
nPr 10 3      #=> 720
nCr 3 5       #=> 0
nPr 3 5       #=> 0
```
```
After editing, run `python3 scripts/gen-golden.py` so the committed
`golden-examples.tsv` corpus is regenerated; CI runs `--check` and fails on drift.
Only happy-path, single-line, value-producing examples go in the corpus (error
cases like `factorial -1` are *not* `#=>` lines — the generator records value
outputs, and error-path coverage lives in the integration/unit tests above).

#### Impact on Existing Tests
- The golden `[MemberData]` set gains 6 rows; all must pass against the real
  evaluator. No existing golden row changes.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | new factorial/nCr/nPr theories + facts | add | new tests (RED→GREEN) |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `BuiltinFunctionPropertyTests` (symmetry, nPr identity) | add | new property tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Combinatorics_*` | add | new integration tests |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | `SpecExample_ProducesDocumentedOutput` | add | regenerate corpus via gen-golden.py |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `IsBuiltin_KnownNames_*` / `IsBuiltin_NewMultiArgNames_*` | none | positive allow-lists, unaffected |

## Risks and Edge Cases
- **Risk: `long`-range factorial cap would error too early (21!–27! are exactly
  representable as decimal).** → **Mitigation:** compute the product in `decimal`,
  not `checked long`; route the result through `FromCountingResult` so 21!–27!
  promote to an integer-origin `ScalarValue` (P1-016 path) and only 28!+ raise
  `Overflow`. Boundaries empirically verified (20! last long-fit, 27! last
  decimal-fit).
- **Edge case: `factorial 0` and `factorial 1` = 1.** → loop `for k = 2..n`
  starts at 2, so n ∈ {0,1} yields the seed `1m`. Covered by tests.
- **Edge case: `nCr`/`nPr` with `r > n`.** → return `IntegerValue(0)` before any
  product (spec/task convention). Covered.
- **Edge case: `nCr n 0` = 1, `nCr n n` = 1.** → `k = min(r, n-r) = 0`; loop body
  never runs; seed `1m`. Covered.
- **Edge case: non-integer / negative / boolean argument.** → `ToDecimal` raises
  `Type` for a non-numeric (e.g. `factorial true`); `ToNonNegativeInteger` raises
  `Domain` for fractional or negative. The spec's exact wording is asserted for
  `factorial -1`.
- **Risk: `nCr` incremental division rounding.** → the binomial incremental
  identity keeps `result` integral at every step (`result * (n-k+i)` is always
  divisible by `i`), so `decimal` division is exact — no `MidpointRounding`
  concern. Property test (`nCr n r == nCr n (n-r)`) guards this.
- **Edge case: error-message decimal rendering.** → `Render` prints whole numbers
  without a `.0` (so `-1`, not `-1.0`) to match the spec message exactly.
- **Boundary: `Calc.Core` I/O purity.** → all changes are pure numeric code in
  `BuiltinFunctions`; no new `using` of any I/O/console/filesystem namespace. The
  module boundary is preserved.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "factorial 5"    # → 120
dotnet run --project src/Calc.Cli -- -e "nCr 10 3"       # → 120
dotnet run --project src/Calc.Cli -- -e "factorial -1"; echo "exit:$?"  # → Error[domain] ... ; exit:3
```
