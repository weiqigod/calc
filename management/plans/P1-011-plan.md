# Implementation Plan: P1-011

## Overview
Add the multi-argument math builtins `atan2`, `hypot`, `clamp`, `lerp`, `gcd`,
`lcm`, and `rem` to the `Calc.Core` `BuiltinFunctions` registry, each with arity
checks. `rem` implements Euclidean (always-non-negative) remainder; `clamp` raises
`Domain` on `lo > hi`; `rem _ 0` raises `DivisionByZero`.

## Task Details
- **ID:** P1-011
- **Title:** atan2, hypot, clamp, lerp, gcd, lcm, rem builtins
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-009 | Constants and built-in functions | done |

P1-009 delivered the `BuiltinFunctions` registry, the `Unary` adapter, `ToDecimal`,
`FromRoot`/`FromDouble`, and the arity/domain/overflow error scaffolding. P1-010
extended that registry with variadic dispatch (`round`) — the same table-of-lambdas
shape this slice plugs into. Both are `done`.

## Key Architectural Decisions

1. **Pure additive change to one production file.** The parser already folds
   space-separated arguments into a left-nested `FunctionApplication`
   (`ParseApplication` in `Parser.cs`), and `CanStartArgument` already accepts a
   leading `-` when the callee is a known builtin (case a) or the chain has already
   consumed ≥ 1 argument (case b). So `rem -7 3`, `rem 7 -3`, `clamp -3 0 10`, and
   `clamp 5 -3 10` parse correctly with **no parser change** — the registry just
   needs the seven new names (`IsBuiltin` reads the same `Table`). The evaluator's
   `EvaluateApplication` already evaluates every argument and forwards the whole
   list to `BuiltinFunctions.Apply`, which owns arity. **No change to `Parser.cs`,
   `Lexer.cs`, `Evaluator.cs`, `Interpreter.cs`, or `Program.cs`.**

2. **Three multi-arg adapter shapes added next to the existing `Unary` adapter.**
   Six of the seven functions have a fixed arity: `atan2`/`hypot`/`gcd`/`lcm`/`rem`
   are binary (2 args), `clamp`/`lerp` are ternary (3 args). Rather than re-validate
   the count in every body (as the variadic `Round` does), add two small private
   adapters `Binary(name, fn)` and `Ternary(name, fn)` mirroring `Unary` — they
   enforce the count and raise `ErrorKind.Arity` via the existing `ArityError`
   helper, then delegate to a clean 2-/3-arg implementation. This keeps each math
   body free of arity boilerplate and matches the existing `Unary` idiom.

3. **`atan2`/`hypot`/`lerp` go through the `double`/`FromDouble` path** (like the
   trig family) and re-tighten exact integers to `IntegerValue` via `FromRoot`
   (so `hypot 3 4` → `5` and `lerp 0 100 0.25` → `25`, both bare integers, while
   `atan2 1 1` → `0.785398163397` stays a float). This reuses the existing,
   battle-tested integer-retighten logic — no new formatting rules.

4. **`clamp` is value-preserving, not double-backed.** `clamp` returns one of its
   three operands unchanged (`x`, `lo`, or `hi`), so it must preserve the operand's
   own `CalcValue` (an `IntegerValue` stays an integer; a float scalar stays float).
   Implemented with `decimal` comparisons on the operands' values and returning the
   **original** `CalcValue`, never reconstructing it. Bound validation `lo > hi`
   raises `ErrorKind.Domain` before any comparison.

5. **`gcd`/`lcm` operate on integer-valued inputs** (spec §8 "Integer math"). They
   accept `IntegerValue` directly and also a `ScalarValue` that is exactly integral
   (e.g. `4.0`); a non-integral scalar (e.g. `4.5`) raises `ErrorKind.Domain`. Both
   reduce on `long` using `Math.Abs` + Euclid's algorithm; `gcd 0 0 = 0`;
   `lcm(a,0) = 0`. `lcm` computes `abs(a / gcd(a,b) * b)` (divide before multiply to
   reduce overflow), guarding `checked` for `long` overflow → `ErrorKind.Overflow`.
   Result is always an `IntegerValue` (non-negative, per convention).

6. **`rem` is Euclidean remainder, distinct from the `%` floored-modulo operator.**
   Euclidean: `r = a - b * floor(a / |b|) * sign…` — concretely
   `r = a mod |b|` adjusted to be non-negative: `let m = a % b; r = m < 0 ? m + |b| : m`
   using `decimal` truncated `%`. This yields `rem 7 3 = 1`, `rem -7 3 = 2`,
   `rem 7 -3 = 1`, `rem -7 -3 = 2` (always non-negative, matching spec §5 and the
   task). `rem _ 0` raises `ErrorKind.DivisionByZero`. Result type mirrors the
   operands: two integers → `IntegerValue`, any scalar → `ScalarValue` (non-float,
   bare). Computed on `decimal` to stay in the exact base-10 model (no `double`).

7. **Error anchoring uses the callee span** (the function name), consistent with
   every other builtin — `BuiltinFunctions.Apply` receives `calleeSpan` and all
   bodies thread it into `CalcError`.

8. **Golden corpus: add a P1-011 `calc` fence to `docs/golden/examples.md`.** The
   spec's §8 examples use descriptive ` # ` comments (not the `#=>` marker), so
   `gen-golden.py` does not scan them — same situation P1-010 faced. To satisfy the
   DoD "Golden test added for any new spec example" non-vacuously (and because these
   examples are now buildable), add a curated `` ```calc `` block to
   `docs/golden/examples.md` with the seven happy-path examples, then regenerate the
   corpus with `python3 scripts/gen-golden.py`. This keeps the unfakeable oracle in
   sync and passes the pre-push/CI freshness check.

## Implementation Steps

Steps are ordered smallest-blast-radius first: the arity-only tests and adapters
land before each function body, and the integration/golden artifacts land last.

### Step 1: Register the seven names + arity adapters (RED → GREEN)

**Rationale:** The smallest observable change is name registration + arity
enforcement. Registering the names makes `IsBuiltin` true (so the parser folds
arguments and the evaluator routes to the registry) and lets the arity error path
ship first, before any math is correct. Each function's lambda initially delegates
to its body (added in this same step — they are tiny and cohesive).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add 7 table entries, `Binary`/`Ternary` adapters, and 7 private bodies |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add `[Theory]` cases for happy paths, arity, and the sad paths |

#### Current Code (registry table, BuiltinFunctions.cs lines 22–43)
```csharp
            // P1-009: core math unary functions
            ["sqrt"] = Unary("sqrt", Sqrt),
            // … existing entries …
            // P1-010: round — variadic: 1 or 2 args
            ["round"] = Round,
        };
```

#### New Code (append the seven entries before the closing brace)
```csharp
            // P1-010: round — variadic: 1 or 2 args
            ["round"] = Round,
            // P1-011: multi-argument math builtins
            ["atan2"] = Binary("atan2", Atan2),
            ["hypot"] = Binary("hypot", Hypot),
            ["clamp"] = Ternary("clamp", Clamp),
            ["lerp"] = Ternary("lerp", Lerp),
            ["gcd"] = Binary("gcd", Gcd),
            ["lcm"] = Binary("lcm", Lcm),
            ["rem"] = Binary("rem", Rem),
        };
```

#### New Code (adapters, added next to `Unary`)
```csharp
    // Adapt a 2-arg implementation into the variadic table shape, enforcing arity 2.
    private static Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue> Binary(
        string name, Func<CalcValue, CalcValue, SourceSpan, CalcValue> fn) =>
        (args, span) =>
        {
            if (args.Length != 2)
            {
                throw ArityError(name, expected: "2 arguments", got: args.Length, span);
            }

            return fn(args[0], args[1], span);
        };

    // Adapt a 3-arg implementation into the variadic table shape, enforcing arity 3.
    private static Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue> Ternary(
        string name, Func<CalcValue, CalcValue, CalcValue, SourceSpan, CalcValue> fn) =>
        (args, span) =>
        {
            if (args.Length != 3)
            {
                throw ArityError(name, expected: "3 arguments", got: args.Length, span);
            }

            return fn(args[0], args[1], args[2], span);
        };
```

#### New Code (the seven bodies, in a new `// P1-011` region)
```csharp
    // -------------------------------------------------------------------------
    // P1-011: multi-argument math builtins
    // -------------------------------------------------------------------------

    /// <summary>Quadrant-correct arctangent of y/x, in radians (spec §8).</summary>
    private static CalcValue Atan2(CalcValue y, CalcValue x, SourceSpan span) =>
        FromDouble(Math.Atan2((double)ToDecimal(y, span), (double)ToDecimal(x, span)));

    /// <summary>sqrt(x² + y²) computed without intermediate overflow (spec §8).</summary>
    private static CalcValue Hypot(CalcValue x, CalcValue y, SourceSpan span)
    {
        var dx = (double)ToDecimal(x, span);
        var dy = (double)ToDecimal(y, span);
        return FromDouble(Math.Sqrt(dx * dx + dy * dy)); // see Risk: prefer double.Hypot if available
    }

    /// <summary>Linear interpolation a + t*(b - a) (spec §8). Computed on decimal
    /// for exactness, then integer-retightened so lerp 0 100 0.25 prints 25.</summary>
    private static CalcValue Lerp(CalcValue a, CalcValue b, CalcValue t, SourceSpan span)
    {
        var da = ToDecimal(a, span);
        var db = ToDecimal(b, span);
        var dt = ToDecimal(t, span);
        return FromDecimal(da + dt * (db - da));
    }

    /// <summary>Bounds x to [lo, hi], returning the surviving operand unchanged.
    /// Invalid bounds (lo &gt; hi) raise <see cref="ErrorKind.Domain"/>.</summary>
    private static CalcValue Clamp(CalcValue x, CalcValue lo, CalcValue hi, SourceSpan span)
    {
        var lov = ToDecimal(lo, span);
        var hiv = ToDecimal(hi, span);
        if (lov > hiv)
        {
            throw new CalcError(ErrorKind.Domain, span,
                "clamp requires lo <= hi",
                hint: "the lower bound must not exceed the upper bound");
        }

        var xv = ToDecimal(x, span);
        if (xv < lov) return lo;   // return the ORIGINAL operand value, preserving its type
        if (xv > hiv) return hi;
        return x;
    }

    /// <summary>Greatest common divisor of two integer-valued inputs (spec §8).</summary>
    private static CalcValue Gcd(CalcValue a, CalcValue b, SourceSpan span) =>
        new IntegerValue(GcdLong(ToInteger(a, span, "gcd"), ToInteger(b, span, "gcd")));

    /// <summary>Least common multiple of two integer-valued inputs (spec §8).</summary>
    private static CalcValue Lcm(CalcValue a, CalcValue b, SourceSpan span)
    {
        var ai = ToInteger(a, span, "lcm");
        var bi = ToInteger(b, span, "lcm");
        if (ai == 0 || bi == 0)
        {
            return new IntegerValue(0);
        }

        var g = GcdLong(ai, bi);
        try
        {
            // Divide before multiply to limit overflow; abs for the non-negative convention.
            return new IntegerValue(checked(Math.Abs(ai / g * bi)));
        }
        catch (OverflowException)
        {
            throw new CalcError(ErrorKind.Overflow, span,
                "lcm result is too large to represent as a 64-bit integer");
        }
    }

    /// <summary>Euclidean remainder — always non-negative (spec §5, §8). Distinct
    /// from the floored-modulo `%` operator. rem _ 0 is division-by-zero.</summary>
    private static CalcValue Rem(CalcValue a, CalcValue b, SourceSpan span)
    {
        var av = ToDecimal(a, span);
        var bv = ToDecimal(b, span);
        if (bv == 0m)
        {
            throw new CalcError(ErrorKind.DivisionByZero, span,
                "remainder by zero",
                hint: "check that the divisor is non-zero");
        }

        var m = av % bv;                      // C# decimal % is truncated (sign of dividend)
        var r = m < 0m ? m + Math.Abs(bv) : m; // shift into [0, |b|)
        return a is IntegerValue && b is IntegerValue
            ? new IntegerValue((long)r)
            : new ScalarValue(r);
    }
```

#### New Code (shared helpers added to the "Shared helpers" region)
```csharp
    // A decimal result that is exactly integer-valued in long range becomes an
    // IntegerValue; otherwise a non-float ScalarValue is wrong here — lerp/decimal
    // results that are fractional must print with a decimal point, so use IsFloat.
    private static CalcValue FromDecimal(decimal result) =>
        result == Math.Truncate(result) && result >= long.MinValue && result <= long.MaxValue
            ? new IntegerValue((long)result)
            : new ScalarValue(result, IsFloat: true);

    // Coerce an argument to a long for integer-only functions (gcd/lcm). Accepts an
    // IntegerValue or an exactly-integral ScalarValue; a fractional scalar (or a
    // value outside long range) is a Domain error naming the function.
    private static long ToInteger(CalcValue value, SourceSpan span, string name)
    {
        var d = ToDecimal(value, span);
        if (d != Math.Truncate(d) || d < long.MinValue || d > long.MaxValue)
        {
            throw new CalcError(ErrorKind.Domain, span,
                $"{name} requires integer arguments");
        }

        return (long)d;
    }

    // Euclid's algorithm on the absolute values; gcd(0, 0) = 0.
    private static long GcdLong(long a, long b)
    {
        a = a == long.MinValue ? long.MaxValue : Math.Abs(a); // avoid Abs(long.MinValue) overflow
        b = b == long.MinValue ? long.MaxValue : Math.Abs(b);
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return a;
    }
```

> Note: `FromDecimal` differs from `FromRoot`/`FromDouble` (which return a
> **non-float** integer-origin scalar for big values) — for `lerp` a fractional
> result must keep its decimal point, so the scalar arm uses `IsFloat: true`.

#### Tests to Write FIRST (RED phase) — `BuiltinFunctionsTests.cs`
```csharp
// Happy paths via the real pipeline (Interpreter.Run) — exercises parse→eval→format.
[Theory]
[InlineData("hypot 3 4", "5")]
[InlineData("hypot 5 12", "13")]
[InlineData("atan2 1 1", "0.785398163397")]
[InlineData("atan2 0 1", "0")]
[InlineData("clamp 15 0 10", "10")]
[InlineData("clamp -3 0 10", "0")]
[InlineData("clamp 5 0 10", "5")]
[InlineData("lerp 0 100 0.25", "25")]
[InlineData("lerp 0 10 0.5", "5")]
[InlineData("gcd 12 8", "4")]
[InlineData("gcd 0 0", "0")]
[InlineData("lcm 4 6", "12")]
[InlineData("rem 7 3", "1")]
[InlineData("rem -7 3", "2")]
[InlineData("rem 7 -3", "1")]
[InlineData("rem -7 -3", "2")]
public void Run_MultiArgBuiltins_ProducesExpected(string src, string expected) =>
    Assert.Equal(expected, Interpreter.Run(src));

// Euclidean rem stays distinct from floored % (spec §5).
[Theory]
[InlineData("rem -7 3", "2")]   // % gives 2 here too, but…
[InlineData("rem 7 -3", "1")]   // …% gives -2; rem must be 1 (non-negative)
public void Run_Rem_IsEuclidean_NotFlooredModulo(string src, string expected) =>
    Assert.Equal(expected, Interpreter.Run(src));

// Sad paths.
[Fact]
public void Run_RemByZero_RaisesDivisionByZero()
{
    var result = Interpreter.TryRun("rem 5 0");
    Assert.Equal(ErrorKind.DivisionByZero, result.Error!.Kind);
}

[Fact]
public void Run_ClampInvalidBounds_RaisesDomain()
{
    var result = Interpreter.TryRun("clamp 5 10 0");   // lo > hi
    Assert.Equal(ErrorKind.Domain, result.Error!.Kind);
}

[Theory]
[InlineData("gcd 4.5 6")]   // non-integer arg
[InlineData("lcm 4 6.5")]
public void Run_GcdLcm_NonInteger_RaisesDomain(string src)
{
    var result = Interpreter.TryRun(src);
    Assert.Equal(ErrorKind.Domain, result.Error!.Kind);
}

// Arity: each fixed-arity builtin rejects the wrong count.
[Theory]
[InlineData("hypot 3")]        // binary, 1 arg
[InlineData("hypot 3 4 5")]    // binary, 3 args
[InlineData("clamp 1 2")]      // ternary, 2 args
[InlineData("clamp 1 2 3 4")]  // ternary, 4 args
[InlineData("rem 7")]          // binary, 1 arg
public void Run_WrongArity_RaisesArity(string src)
{
    var result = Interpreter.TryRun(src);
    Assert.Equal(ErrorKind.Arity, result.Error!.Kind);
}

// IsBuiltin recognises the new names (extends the existing IsBuiltin_KnownNames test).
[Fact]
public void IsBuiltin_NewMultiArgNames_ReturnsTrue()
{
    foreach (var name in new[] { "atan2", "hypot", "clamp", "lerp", "gcd", "lcm", "rem" })
    {
        Assert.True(BuiltinFunctions.IsBuiltin(name), $"Expected '{name}' to be a builtin");
    }
}
```

#### Impact on Existing Tests
- `IsBuiltin_KnownNames_ReturnsTrue` (line 81) — **not broken**; it only asserts the
  *old* names are present, and the new names are additive. Optionally extend its
  array, but a separate `IsBuiltin_NewMultiArgNames_ReturnsTrue` is cleaner.
- No existing test asserts the *full* set of builtin names, so registering seven new
  ones breaks nothing.

### Step 2: Property tests for the mathematical invariants (RED → GREEN)

**Rationale:** Property tests lock the laws independent of specific values, catching
sign/overflow regressions the table tests miss. They come after the bodies exist
(Step 1) because they invoke the real functions.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add `[Property]` cases to `BuiltinFunctionPropertyTests` |

#### Tests to Write (FsCheck)
```csharp
// rem result is always in [0, |b|)  — the Euclidean contract.
[Property]
public bool Rem_ResultIsNonNegativeAndBelowAbsDivisor(int aSmall, int bSmall)
{
    if (bSmall == 0) return true;                     // divisor 0 is a separate error path
    var a = aSmall % 1000;                            // keep magnitudes modest
    var b = bSmall % 1000;
    if (b == 0) return true;
    var r = Interpreter.Run($"rem {a} {b}");
    var rv = decimal.Parse(r, System.Globalization.CultureInfo.InvariantCulture);
    return rv >= 0m && rv < Math.Abs((decimal)b);
}

// gcd divides both operands exactly (for non-both-zero inputs).
[Property]
public bool Gcd_DividesBothOperands(int a, int b)
{
    if (a == 0 && b == 0) return true;                // gcd(0,0)=0, division undefined
    if (a == int.MinValue || b == int.MinValue) return true; // abs overflow guard
    var g = long.Parse(Interpreter.Run($"gcd {a} {b}"));
    return g > 0 && a % g == 0 && b % g == 0;
}

// hypot is symmetric: hypot a b == hypot b a.
[Property]
public bool Hypot_IsSymmetric(byte a, byte b)
{
    return Interpreter.Run($"hypot {a} {b}") == Interpreter.Run($"hypot {b} {a}");
}

// clamp is idempotent: clamp (clamp x lo hi) lo hi == clamp x lo hi.
[Property]
public bool Clamp_IsIdempotent(int x, byte loB, byte hiSpan)
{
    var lo = (int)loB;
    var hi = lo + (int)hiSpan;                        // guarantee lo <= hi
    var once = Interpreter.Run($"clamp {x} {lo} {hi}");
    var twice = Interpreter.Run($"clamp {once} {lo} {hi}");
    return once == twice;
}
```

#### Impact on Existing Tests
- None — new `[Property]` methods are additive to `BuiltinFunctionPropertyTests`.

### Step 3: Integration tests against the real binary (RED → GREEN)

**Rationale:** DoD requires an integration test exercising the real binary for the
`rem` sign and `clamp` bounds error. These run last because they depend on the
built `calc.dll` and on the happy/sad paths from Steps 1–2 being correct.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a P1-011 `[Theory]` + two error `[Fact]`s |

#### Tests to Write
```csharp
// P1-011: multi-arg math builtins
[Theory]
[InlineData("hypot 3 4", "5")]
[InlineData("atan2 1 1", "0.785398163397")]
[InlineData("clamp 15 0 10", "10")]
[InlineData("clamp -3 0 10", "0")]
[InlineData("clamp 5 0 10", "5")]
[InlineData("lerp 0 100 0.25", "25")]
[InlineData("gcd 12 8", "4")]
[InlineData("lcm 4 6", "12")]
[InlineData("rem -7 3", "2")]   // Euclidean: non-negative
[InlineData("rem 7 -3", "1")]   // differs from `%` (which is -2)
public void Cli_MultiArgBuiltins_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_RemByZero_WritesDivisionByZeroErrorExit3()
{
    var result = RunCli("-e", "rem 5 0");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[division-by-zero]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_ClampInvalidBounds_WritesDomainErrorExit3()
{
    var result = RunCli("-e", "clamp 5 10 0");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[domain]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- None — additive.

### Step 4: Golden corpus + CHANGELOG (docs)

**Rationale:** Last, because the golden corpus must reflect finished behaviour and
the freshness check (`gen-golden.py --check`) runs in pre-push/CI. CHANGELOG is a
release-notes record updated once behaviour is locked.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a P1-011 `` ```calc `` fence with the 7 happy-path examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `CHANGELOG.md` | modify | Add a P1-011 bullet under `[Unreleased] → Added` |

#### New Code (`docs/golden/examples.md`, appended before "Not yet evaluable")
```text
## Multi-argument math builtins (spec §5, §8) — P1-011

```calc
hypot 3 4        #=> 5
atan2 1 1        #=> 0.785398163397
clamp 15 0 10    #=> 10
clamp -3 0 10    #=> 0
clamp 5 0 10     #=> 5
lerp 0 100 0.25  #=> 25
gcd 12 8         #=> 4
lcm 4 6          #=> 12
rem 7 3          #=> 1
rem -7 3         #=> 2
rem 7 -3         #=> 1
rem -7 -3        #=> 2
```
```

> The outer fence above is illustrative; in the file it is a real `` ```calc ``
> fence whose lines are scanned by `gen-golden.py`. Regenerate the `.tsv` after
> editing and commit both.

#### Impact on Existing Tests
- `Calc.Golden.Tests` gains 12 new `[MemberData]` cases (all happy paths). The
  freshness check passes only if the `.tsv` is regenerated and committed.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `Run_MultiArgBuiltins_*`, arity, sad-path, property | new | add (Steps 1–2) |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `IsBuiltin_KnownNames_ReturnsTrue` | none | unaffected (asserts only old names) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_MultiArgBuiltins_*`, `Cli_RemByZero_*`, `Cli_ClampInvalidBounds_*` | new | add (Step 3) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | 12 generated cases | new | regenerate (Step 4) |
| All other existing tests | — | none | — |

## Risks and Edge Cases

- **Risk: `Math.Sqrt(dx*dx + dy*dy)` can overflow `double` for huge operands,**
  defeating the "without overflow" promise in the spec comment for `hypot`.
  → **Mitigation:** Prefer `double.Hypot(dx, dy)` (.NET Core 3.0+, available on
  .NET 10) which is overflow-safe; fall back to the manual formula only if
  unavailable. The implementer should use `double.Hypot` directly. Task observables
  (`hypot 3 4`, `5 12`) are tiny, so either works for the tests, but `double.Hypot`
  honours the spec intent. **Decision: use `double.Hypot`.**

- **Edge case: `rem` with `decimal %`.** C#'s `decimal % decimal` is truncated
  (result takes the dividend's sign), so `(-7m) % 3m == -1m`; adding `|b|` gives
  `2`. `7m % (-3m) == 1m` (already non-negative) → `1`. `(-7m) % (-3m) == -1m`
  → `+3 = 2`. All four spec rows verified by hand. → **Handling:** covered by the
  table test `Run_MultiArgBuiltins_ProducesExpected` and the property test.

- **Edge case: `clamp` must return the operand unchanged, not a reconstructed
  value.** Reconstructing `new ScalarValue(lov)` would drop the `IsFloat` flag and
  the integer/scalar distinction. → **Handling:** return the original `lo`/`hi`/`x`
  `CalcValue`; tests assert formatted output (`clamp 15 0 10` → `10`, an integer).

- **Edge case: `gcd`/`lcm` with `long.MinValue`.** `Math.Abs(long.MinValue)`
  throws. → **Handling:** `GcdLong` maps `long.MinValue` to `long.MaxValue` before
  `Abs`; `lcm` uses `checked` and raises `ErrorKind.Overflow` on a too-large result.
  Property test `Gcd_DividesBothOperands` skips `int.MinValue` to stay in safe range.

- **Edge case: `gcd 0 0`.** Euclid's loop returns `0` immediately (b==0). Result
  `IntegerValue(0)` → prints `0`. Covered by a table case.

- **Edge case: `lcm` with a zero operand.** `lcm(a, 0) = 0` by the early guard
  (avoids a div-by-zero inside `a / g * b`). Covered implicitly; add `lcm 4 0` if
  desired.

- **Risk: `atan2`/`lerp` integer re-tightening.** `atan2 0 1 = 0.0` (exact) → `0`
  bare; `atan2 1 1 = 0.785…` → float. `lerp 0 100 0.25 = 25m` (exact decimal) → `25`
  bare via `FromDecimal`. `lerp` uses the **decimal** path (`FromDecimal`), not
  `FromDouble`, to keep `0.25 * 100` exact (no `double` rounding). → **Handling:**
  table tests pin both the integer and float cases.

- **Risk: golden freshness check fails if `.tsv` not regenerated.** → **Mitigation:**
  Step 4 explicitly runs `python3 scripts/gen-golden.py` and commits the `.tsv`;
  `ci-local.sh` re-checks.

- **Non-risk: parser/REPL changes.** Confirmed none needed — `CanStartArgument`
  already admits leading `-` for builtins and mid-chain; `BuiltinFunctions.IsBuiltin`
  drives both the parser heuristic and the evaluator dispatch from the same `Table`.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check   # corpus is fresh
./smoke/run.sh
./scripts/ci-local.sh                   # authoritative gate
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "hypot 3 4"      # => 5
dotnet run --project src/Calc.Cli -- -e "clamp 15 0 10"  # => 10
dotnet run --project src/Calc.Cli -- -e "rem -7 3"       # => 2
```
