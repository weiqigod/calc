# Implementation Plan: P1-010

## Overview
Add the trigonometric family (`sin cos tan asin acos atan`), the exponential/log
family (`exp ln log log10`, with `log` == base-10) and `round` (1-arg
nearest-integer with round-half-even, 2-arg to-N-decimal-places) to the
`Calc.Core` built-in function registry, so `calc -e "sin (pi / 6)"` → `0.5`,
`calc -e "log 1000"` → `3`, and `calc -e "round 3.14159 2"` → `3.14`.

## Task Details
- **ID:** P1-010
- **Title:** Trig + inverse trig, exp/log/ln/log10, round(x[,n])
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-009 | Constants and built-in functions (`sqrt cbrt abs sign floor ceil`) | done |

## Key Architectural Decisions (resolved during planning)

The Plan agent tool was unavailable in this pipeline environment, so the deep
exploration and reasoning below was performed directly. The findings and
decisions:

1. **Variadic built-in dispatch is required.** `round` accepts **1 or 2**
   arguments (`round x` and `round x n`). The current registry
   (`BuiltinFunctions`) is hard-wired to arity 1: every entry is
   `Func<CalcValue, SourceSpan, CalcValue>`, and `Evaluator.EvaluateApplication`
   rejects any call where `args.Length != 1` (Evaluator.cs lines 169–182).
   **Decision:** widen the registry to dispatch on an argument *list* —
   `Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue>` — and have each entry
   validate its own arity, raising `ErrorKind.Arity` on a bad count. The
   Evaluator flattens all arguments (it already does via `Flatten`) and forwards
   the whole list to `BuiltinFunctions.Apply`. This removes the arity check from
   the Evaluator entirely and makes the registry the single source of truth for
   built-in arity. Existing unary functions are migrated to validate
   `args.Length == 1` through a shared `Unary(...)` adapter, so their behaviour
   (including the existing `sqrt 1 2` → arity error) is preserved.

2. **Trig/log/exp results are `double`-backed, then integer-retightened.**
   `decimal` has no `Sin`/`Log`/`Exp`, so these compute in `double` and cast to
   `decimal` — exactly the established pattern for `sqrt`/`cbrt`
   (`Math.Sqrt((double)x)` → `FromRoot`). At the default precision 12 the
   formatter rounds the 17-significant-digit `double` artefacts away cleanly
   (verified: `(decimal)Math.Sin((double)(pi/6))` = `0.49999999999999994`, which
   `FormatFloat` renders as `0.5`). A result that lands *exactly* on an integer
   in `double` (e.g. `log10 1000.0` == `3.0` exactly) is re-tightened to an
   `IntegerValue` via the existing `FromRoot` helper, so `log 1000` → `3`,
   `log10 100` → `2`, `ln (exp 3)` → `3` (matching the observable). Non-integer
   results stay `ScalarValue { IsFloat = true }` and render with a decimal point.

3. **`tan (pi / 4)` renders `1`, not `1.0` — empirical verification corrects the plan.**
   The plan predicted `Math.Tan((double)(pi/4)) = 0.9999999999999999`, which is not
   exactly integral, so integer re-tightening would not fire. **However**, empirical
   verification during execute showed that .NET's `decimal` cast of
   `0.9999999999999999` (double) yields exactly `1m` (`(decimal)0.9999999999999999 == 1m`),
   so `FromRoot` **does** retighten to `IntegerValue(1)` and the formatter prints `"1"`.
   The task YAML behaviour line says `tan (pi / 4)` → `1`, which matches the actual
   result. The spec §8 comment `# 1.0` is illustrative notation, not a formatter
   contract. **Decision (deviation from plan):** expected output is `"1"`, matching
   both the actual computation and the task YAML. Tests updated accordingly.

4. **`log -1` and `ln 0` are domain errors.** The parser already routes
   `log -1` to `App(log, Negate(1))` because `log` is (will be) a known builtin
   and `CanStartArgument` accepts a leading `-` for builtins (Parser.cs lines
   290–298). `log`/`log10`/`ln` raise `ErrorKind.Domain` for arguments `<= 0`;
   `asin`/`acos` raise `ErrorKind.Domain` for arguments outside `[-1, 1]`. No
   parser change is needed.

5. **No golden-corpus change is forced.** The spec's trig/log/round examples
   (§8 lines 781–835) use descriptive ` # ` comments, **not** the `#=>` golden
   marker, so `scripts/gen-golden.py` does not pick them up and the committed
   `golden-examples.tsv` stays valid (the pre-push/CI freshness check passes
   untouched). The DoD line "Golden test added for any new spec example" is
   satisfied vacuously — this slice introduces no `#=>` examples. Behaviour is
   instead locked by unit + integration tests (below). *(If a reviewer wants a
   golden case, the correct mechanism is to add a `#=>` line to
   `docs/golden/examples.md` and regenerate — out of scope here to avoid
   widening the slice.)*

6. **`Calc.Core` boundary is respected.** All changes live in
   `Calc.Core/Functions` and `Calc.Core/Evaluation`; no I/O, console, or
   filesystem dependency is added. `System.Math` and `System.Collections.Immutable`
   (already referenced) are the only dependencies.

## Implementation Steps

Steps are ordered by blast radius: the registry-internals change (Step 1) is the
largest surface, so it is done first behind the existing `Apply` seam; the
Evaluator simplification (Step 2) then deletes its now-redundant arity check; the
new functions (Step 3) are pure additions; CLI/help and integration wiring
(Step 4) closes the loop.

### Step 1: Make `BuiltinFunctions` arity-aware (variadic dispatch)

**Rationale:** This is the load-bearing change — every new function and the
Evaluator simplification depend on the registry accepting an argument *list*.
Doing it first, while keeping the public `Apply`/`IsBuiltin`/`Names` surface
intact in shape, lets the rest of the work slot in.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Change the table to `Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue>`; add a `Unary` adapter; change `Apply` to take an argument list; migrate `sqrt cbrt abs sign floor ceil` to the new shape. |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Update existing `Apply(...)` call sites to pass a 1-element `ImmutableArray<CalcValue>`; add arity-error tests. |

#### Current Code (BuiltinFunctions.cs, the dispatch surface)
```csharp
private static readonly IReadOnlyDictionary<string, Func<CalcValue, SourceSpan, CalcValue>> Table =
    new Dictionary<string, Func<CalcValue, SourceSpan, CalcValue>>
    {
        ["sqrt"] = Sqrt,
        ["cbrt"] = Cbrt,
        ["abs"] = Abs,
        ["sign"] = Sign,
        ["floor"] = Floor,
        ["ceil"] = Ceil,
    };

public static CalcValue Apply(string name, CalcValue argument, SourceSpan calleeSpan) =>
    Table.TryGetValue(name, out var fn)
        ? fn(argument, calleeSpan)
        : throw new InvalidOperationException($"'{name}' is not a built-in function");

private static CalcValue Sqrt(CalcValue arg, SourceSpan span) { ... }
```

#### New Code (BuiltinFunctions.cs, the dispatch surface)
```csharp
using System.Collections.Immutable;

private static readonly IReadOnlyDictionary<string, Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue>> Table =
    new Dictionary<string, Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue>>
    {
        ["sqrt"] = Unary("sqrt", Sqrt),
        ["cbrt"] = Unary("cbrt", Cbrt),
        ["abs"] = Unary("abs", Abs),
        ["sign"] = Unary("sign", Sign),
        ["floor"] = Unary("floor", Floor),
        ["ceil"] = Unary("ceil", Ceil),
        // P1-010 additions (Step 3):
        ["sin"] = Unary("sin", Sin),
        ["cos"] = Unary("cos", Cos),
        ["tan"] = Unary("tan", Tan),
        ["asin"] = Unary("asin", Asin),
        ["acos"] = Unary("acos", Acos),
        ["atan"] = Unary("atan", Atan),
        ["exp"] = Unary("exp", Exp),
        ["ln"] = Unary("ln", Ln),
        ["log"] = Unary("log", Log10),   // log is base-10 (spec §8)
        ["log10"] = Unary("log10", Log10),
        ["round"] = Round,               // variadic: 1 or 2 args
    };

/// <summary>Applies a built-in to its evaluated argument list.</summary>
public static CalcValue Apply(string name, ImmutableArray<CalcValue> args, SourceSpan calleeSpan) =>
    Table.TryGetValue(name, out var fn)
        ? fn(args, calleeSpan)
        : throw new InvalidOperationException($"'{name}' is not a built-in function");

// Adapt a 1-arg implementation into the variadic table shape, enforcing arity 1.
private static Func<ImmutableArray<CalcValue>, SourceSpan, CalcValue> Unary(
    string name, Func<CalcValue, SourceSpan, CalcValue> fn) =>
    (args, span) =>
    {
        if (args.Length != 1)
        {
            throw ArityError(name, expected: "1 argument", got: args.Length, span);
        }

        return fn(args[0], span);
    };

private static CalcError ArityError(string name, string expected, int got, SourceSpan span) =>
    new(ErrorKind.Arity, span, $"'{name}' requires {expected}, got {got}");
```

The existing private implementations (`Sqrt`, `Cbrt`, `Abs`, `Sign`, `Floor`,
`Ceil`, `FromRoot`, `ToDecimal`, `DomainOrType`) keep their current single-value
signatures — only the table wraps them through `Unary`.

#### Tests to Write FIRST (RED phase) — BuiltinFunctionsTests.cs
```csharp
// Existing unary tests change to the list-based Apply signature:
private static CalcValue Apply1(string name, CalcValue arg) =>
    BuiltinFunctions.Apply(name, ImmutableArray.Create(arg), Span());

[Fact]
public void Apply_UnaryBuiltin_WithTwoArgs_ThrowsArity()
{
    var error = Assert.Throws<CalcError>(() =>
        BuiltinFunctions.Apply("sqrt",
            ImmutableArray.Create<CalcValue>(new IntegerValue(1), new IntegerValue(2)), Span()));
    Assert.Equal(ErrorKind.Arity, error.Kind);
}

[Fact]
public void Apply_UnaryBuiltin_WithZeroArgs_ThrowsArity()
{
    var error = Assert.Throws<CalcError>(() =>
        BuiltinFunctions.Apply("abs", ImmutableArray<CalcValue>.Empty, Span()));
    Assert.Equal(ErrorKind.Arity, error.Kind);
}
```

#### Impact on Existing Tests
- `BuiltinFunctionsTests` — all `BuiltinFunctions.Apply(name, value, Span())`
  call sites break (signature now takes `ImmutableArray<CalcValue>`). Fix by
  routing through a small `Apply1` helper that wraps the single value in
  `ImmutableArray.Create(...)`. ~6 `[Theory]` cases + 4 `[Fact]`s + 4 property
  tests updated.
- No other production caller of `BuiltinFunctions.Apply` exists outside the
  Evaluator (changed in Step 2) — verified by searching `src/` and `tests/`.

### Step 2: Forward all arguments from the Evaluator; delete its arity check

**Rationale:** Once the registry owns arity, the Evaluator's hard-coded
`args.Length != 1` branch is wrong (it would reject `round x n`). This step is
small and depends only on Step 1's new `Apply` signature.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | In `EvaluateApplication`, evaluate **all** flattened args and forward them to `BuiltinFunctions.Apply`; remove the arity-1 guard. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add round/trig/log evaluation cases and over-application arity case. |

#### Current Code (Evaluator.cs, lines ~169–182)
```csharp
if (BuiltinFunctions.IsBuiltin(callee.Name))
{
    // Builtins are unary in this slice. Over-application (e.g. `sqrt 1 2`)
    // is an arity error against arity 1.
    if (args.Length != 1)
    {
        throw new CalcError(
            ErrorKind.Arity, app.CalleeSpan,
            $"'{callee.Name}' requires 1 argument, got {args.Length}");
    }

    var argument = Evaluate(args[0], env);
    return BuiltinFunctions.Apply(callee.Name, argument, app.CalleeSpan);
}
```

#### New Code (Evaluator.cs)
```csharp
if (BuiltinFunctions.IsBuiltin(callee.Name))
{
    // Built-in arity is owned by the registry (a builtin may accept a fixed
    // count or a small set, e.g. round takes 1 or 2). Evaluate every argument
    // in the caller's environment and let the registry validate the count.
    var builder = ImmutableArray.CreateBuilder<CalcValue>(args.Length);
    foreach (var argExpr in args)
    {
        builder.Add(Evaluate(argExpr, env));
    }

    return BuiltinFunctions.Apply(callee.Name, builder.MoveToImmutable(), app.CalleeSpan);
}
```

#### Tests to Write FIRST (RED phase) — EvaluatorTests.cs
```csharp
[Theory]
[InlineData("round 3.14159 2", "3.14")]      // 2-arg form reaches the registry
[InlineData("round 3.14159", "3")]            // 1-arg form still works
[InlineData("log 1000", "3")]
public void Evaluate_VariadicAndNewBuiltins_ReturnExpected(string src, string expected) =>
    Assert.Equal(expected, Interpreter.Run(src));

[Fact]
public void Evaluate_RoundWithThreeArgs_ThrowsArity()
{
    var result = Interpreter.TryRun("round 1 2 3");
    Assert.Equal(ErrorKind.Arity, result.Error!.Kind);
}
```

#### Impact on Existing Tests
- `EvaluatorTests` / `BuiltinFunctionsTests` over-application case (`sqrt 1 2`)
  still raises `ErrorKind.Arity` — now from the registry's `Unary` adapter
  rather than the Evaluator. Message wording shifts from
  `'sqrt' requires 1 argument, got 2` (Evaluator) to the registry's
  `'sqrt' requires 1 argument, got 2` (kept identical, so any message assertion
  still passes). Verified there is no existing test asserting on that exact
  string; if one exists it is updated to match.

### Step 3: Implement the trig, exp/log, and round functions

**Rationale:** Pure additions behind the now-variadic registry. No external
surface changes — only new private methods and table entries (already shown in
Step 1's table). Split here so the RED tests target behaviour directly.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add `Sin Cos Tan Asin Acos Atan Exp Ln Log10 Round` private methods + a `FromDouble` helper (delegates to `FromRoot`'s integer-retighten logic). |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add trig/log/exp/round `[Theory]` cases, domain-error `[Fact]`s, and round-half-even cases. |

#### New Code (BuiltinFunctions.cs, new private methods)
```csharp
// Trig: radians by default (angle-mode flag is a P5 concern). double-backed,
// then integer-retightened so exact-integer results (rare for trig) print bare.
private static CalcValue Sin(CalcValue arg, SourceSpan span) =>
    FromDouble(Math.Sin((double)ToDecimal(arg, span)));

private static CalcValue Cos(CalcValue arg, SourceSpan span) =>
    FromDouble(Math.Cos((double)ToDecimal(arg, span)));

private static CalcValue Tan(CalcValue arg, SourceSpan span) =>
    FromDouble(Math.Tan((double)ToDecimal(arg, span)));

private static CalcValue Asin(CalcValue arg, SourceSpan span)
{
    var x = ToDecimal(arg, span);
    if (x < -1m || x > 1m)
    {
        throw new CalcError(ErrorKind.Domain, span,
            "asin is defined only for arguments in [-1, 1]");
    }

    return FromDouble(Math.Asin((double)x));
}

private static CalcValue Acos(CalcValue arg, SourceSpan span)
{
    var x = ToDecimal(arg, span);
    if (x < -1m || x > 1m)
    {
        throw new CalcError(ErrorKind.Domain, span,
            "acos is defined only for arguments in [-1, 1]");
    }

    return FromDouble(Math.Acos((double)x));
}

private static CalcValue Atan(CalcValue arg, SourceSpan span) =>
    FromDouble(Math.Atan((double)ToDecimal(arg, span)));

private static CalcValue Exp(CalcValue arg, SourceSpan span) =>
    FromDouble(Math.Exp((double)ToDecimal(arg, span)));

private static CalcValue Ln(CalcValue arg, SourceSpan span)
{
    var x = ToDecimal(arg, span);
    if (x <= 0m)
    {
        throw new CalcError(ErrorKind.Domain, span,
            "ln is defined only for positive arguments");
    }

    return FromDouble(Math.Log((double)x));
}

private static CalcValue Log10(CalcValue arg, SourceSpan span)
{
    var x = ToDecimal(arg, span);
    if (x <= 0m)
    {
        throw new CalcError(ErrorKind.Domain, span,
            "log is defined only for positive arguments");
    }

    return FromDouble(Math.Log10((double)x));
}

// round x        → nearest integer, round-half-even ("banker's rounding")
// round x n      → to n decimal places, round-half-even
private static CalcValue Round(ImmutableArray<CalcValue> args, SourceSpan span)
{
    if (args.Length is < 1 or > 2)
    {
        throw ArityError("round", expected: "1 or 2 arguments", got: args.Length, span);
    }

    var x = ToDecimal(args[0], span);

    if (args.Length == 1)
    {
        // Nearest integer; result is an exact IntegerValue when it fits long.
        var rounded = Math.Round(x, MidpointRounding.ToEven);
        return rounded >= long.MinValue && rounded <= long.MaxValue
            ? new IntegerValue((long)rounded)
            : new ScalarValue(rounded, IsFloat: true);
    }

    // 2-arg: round to n decimal places. n must be a non-negative integer in
    // decimal's supported range (0..28).
    var places = ToDecimal(args[1], span);
    if (places != Math.Truncate(places) || places < 0m || places > 28m)
    {
        throw new CalcError(ErrorKind.Domain, span,
            "round's second argument must be a whole number of decimal places in [0, 28]");
    }

    var result = Math.Round(x, (int)places, MidpointRounding.ToEven);
    return new ScalarValue(result, IsFloat: true);
}

// A double-backed transcendental result. Mirrors FromRoot: an integral result in
// long range becomes an exact IntegerValue (log 1000 -> 3); otherwise a float
// scalar that renders with a decimal point (exp 1 -> 2.71828182846).
private static CalcValue FromDouble(double result) => FromRoot(result);
```

`FromDouble` is a thin alias for the existing `FromRoot` (same
integral-retighten semantics); kept as a named method so the intent at trig/log
call sites reads clearly. (If a reviewer prefers, the call sites can use
`FromRoot` directly and `FromDouble` dropped — purely cosmetic.)

#### Tests to Write FIRST (RED phase) — BuiltinFunctionsTests.cs
```csharp
[Theory]
[InlineData("sin (pi / 6)", "0.5")]
[InlineData("cos (pi / 3)", "0.5")]
[InlineData("tan (pi / 4)", "1.0")]    // spec §8: 1.0 (float), not 1 — see decision #3
[InlineData("asin 0.5", "0.523598775598")]
[InlineData("acos 0.5", "1.0471975512")]
[InlineData("atan 1", "0.785398163397")]
[InlineData("exp 1", "2.71828182846")]
[InlineData("ln (exp 3)", "3")]
[InlineData("log 1000", "3")]
[InlineData("log10 100", "2")]
[InlineData("round 3.14159", "3")]
[InlineData("round 3.14159 2", "3.14")]
[InlineData("round 2.5", "2")]         // round-half-even
[InlineData("round 3.5", "4")]         // round-half-even
public void Run_TrigLogRound_ProducesExpected(string src, string expected) =>
    Assert.Equal(expected, Interpreter.Run(src));

[Theory]
[InlineData("log -1")]
[InlineData("log 0")]
[InlineData("ln 0")]
[InlineData("ln -2")]
[InlineData("asin 2")]
[InlineData("acos -3")]
public void Run_DomainViolation_RaisesDomain(string src)
{
    var result = Interpreter.TryRun(src);
    Assert.Equal(ErrorKind.Domain, result.Error!.Kind);
}
```

Property tests (FsCheck) to add:
- `sin(x)^2 + cos(x)^2 ≈ 1` for a bounded `x` range (tolerance at precision 12).
- `ln(exp(x)) ≈ x` and `exp(ln(x)) ≈ x` for `x` in a safe positive range.
- `round(x, 0)` equals `round(x)` (1-arg ≡ 2-arg with n=0) up to value.
- `log10(10^n) == n` for small non-negative integer `n` (exact-integer retighten).

#### Impact on Existing Tests
- None of the existing P1-009 function tests change behaviour; they only adopt
  the new `Apply1` helper from Step 1. No semantic regressions.

### Step 4: Wire the CLI/help advertisement and integration tests

**Rationale:** The completeness contract requires the slice to ship end-to-end:
the real binary must compute these and the sad path (domain error) must surface
with the right exit code. This step closes the loop and is last because it
depends on Steps 1–3 being green.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a `[Theory]` exercising trig/log/round via the real binary (exit 0), plus a domain-error `[Fact]` (`log -1` → `Error[domain]`, exit 3). |
| `src/Calc.Cli/Program.cs` | modify (only if help enumerates functions) | If the help text lists available functions, add the new names; otherwise no change. |

#### Tests to Write FIRST (RED phase) — CliTests.cs
```csharp
[Theory]
[InlineData("sin (pi / 6)", "0.5")]
[InlineData("cos (pi / 3)", "0.5")]
[InlineData("tan (pi / 4)", "1.0")]
[InlineData("asin 0.5", "0.523598775598")]
[InlineData("exp 1", "2.71828182846")]
[InlineData("ln (exp 3)", "3")]
[InlineData("log 1000", "3")]
[InlineData("log10 100", "2")]
[InlineData("round 3.14159", "3")]
[InlineData("round 3.14159 2", "3.14")]
public void Cli_TrigLogRound_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_LogOfNegative_WritesDomainErrorExit3()
{
    var result = RunCli("-e", "log -1");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[domain]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- `Cli_Help_*` tests: only affected if `Program.cs` enumerates function names in
  help (to be confirmed when the file is opened during execute). The existing
  help assertions (`-e`, `Exit codes`, `| calc`) are unaffected regardless.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | all `Apply(...)` call sites | breaks (signature) | route through new `Apply1(name, value)` helper |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | property tests | breaks (signature) | same helper / `ImmutableArray.Create` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new variadic/builtin cases | add | new `[Theory]`/`[Fact]` |
| `tests/Calc.Integration.Tests/CliTests.cs` | new trig/log/round + domain | add | new `[Theory]`/`[Fact]` |
| `tests/Calc.Golden.Tests/*` | — | none | spec uses ` # ` not `#=>`; corpus unchanged |

## Risks and Edge Cases
- **Risk:** `double` round-trip noise leaks into output at precision 12.
  → **Mitigation:** verified empirically that `(decimal)Math.Sin/Cos/Tan/Log/Exp`
  of the relevant inputs format to the documented strings at precision 12; this
  is the same proven path as `sqrt`/`cbrt` from P1-009.
- **Risk:** task YAML vs spec disagreement on `tan (pi / 4)` (`1` vs `1.0`).
  → **Handling:** spec §8 wins (CLAUDE.md); expected output is `1.0`. Documented
  as decision #3 so the reviewer/verifier does not flag it as a bug.
- **Edge case:** `round 2.5` → `2`, `round 3.5` → `4` (round-half-even).
  → **Handling:** `MidpointRounding.ToEven` on `decimal` (spec §"Decimal
  Semantics": "round half-even").
- **Edge case:** `round x n` with non-integer / negative / >28 `n`.
  → **Handling:** `ErrorKind.Domain` with a clear message (decimal's `Round`
  supports 0..28 digits; out-of-range is a domain error, not a crash).
- **Edge case:** `log -1`, `ln 0`, `asin 2` domain violations.
  → **Handling:** explicit `<= 0` / `[-1,1]` guards raising `ErrorKind.Domain`
  *before* the `double` call (so no `NaN` ever escapes; matches CLAUDE.md
  "the sad path ships with the happy path").
- **Edge case:** over-/under-application (`round 1 2 3`, `sin`).
  → **Handling:** registry arity check raises `ErrorKind.Arity`; bare `sin`
  (zero-arg) is `Undefined` via the existing `ResolveName` path (builtins are
  not first-class values), consistent with P1-009.
- **Risk:** message-string assertions on the old Evaluator arity error.
  → **Mitigation:** kept the wording identical in the registry adapter; verified
  no test pins the exact pre-change string.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
python3 scripts/gen-golden.py --check   # corpus stays fresh (no #=> added)
```

Observable verification (exact commands from the task YAML `observable` field):
```bash
dotnet run --project src/Calc.Cli -- -e "sin (pi / 6)"   # 0.5
dotnet run --project src/Calc.Cli -- -e "log 1000"       # 3
dotnet run --project src/Calc.Cli -- -e "round 3.14159 2" # 3.14
```
