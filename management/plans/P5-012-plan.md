# Implementation Plan: P5-012

## Overview

Move the user-function call-depth counter (`_callDepth`) in `Evaluator.ApplyUserFunction`
so it increments **before** argument evaluation instead of after, and add a hard
`CalcError(ErrorKind.RecursionLimit)` at the spec §17 limit (1,000 calls). This closes a
gap where argument-position call nesting (`f (f (f (...))))`) recurses through the real
.NET call stack without ever tripping the existing P5-011 advisory-warning counter,
letting sufficiently deep input crash the process with an uncatchable
`StackOverflowException` (exit 134) instead of a modelled, catchable error (exit 3).

## Task Details
- **ID:** P5-012
- **Title:** Raise a graceful error before deep argument-position recursion overflows the stack
- **Phase:** P5: Polish and Configuration
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P5-011 | Performance warnings for large data (recursion-depth advisory warning) | done |

## Root-Cause Analysis (confirmed by reading the code and by running the built binary)

`src/Calc.Core/Evaluation/Evaluator.cs`, `ApplyUserFunction` (lines 930-978):

- Lines 941-945 evaluate every call argument (`Evaluate(args[i], callerEnv)`) **before**
  line 952's `_callDepth++`.
- For return-position chains (`let f1 x = f0 x` ... `f600 0`), each argument is trivial
  (`x`), so the recursive call happens in the *return expression* (line 968), which is
  evaluated **after** the depth increment — the existing counter correctly accumulates to
  600 and the P5-011 tests pass.
- For **argument-position** nesting (`f (f (f (...(0)...)))`), the outer call's single
  argument *is itself* a nested call. Evaluating it means recursing into
  `Evaluate → EvaluateApplication → ApplyUserFunction` again **before** the outer frame's
  own `_callDepth++` ever executes. Each frame only increments right before running its
  own (trivial) body and decrements in `finally` as it unwinds, so `_callDepth` never
  climbs above ~1 even though the genuine C# call stack has grown to N frames. Sufficiently
  deep N overflows the thread's real stack — a `StackOverflowException`, which the CLR
  does not allow catching — killing the process (exit 134) instead of producing a
  `CalcError` (exit 3).

**Empirically verified against the real binary** (`let f x = x` + `f (`×N + `0` + `)`×N):
N=1000 → exits 0 (bug: no warning, no error, should already be near spec's stated 1,000
limit); N=2000 → exits 0; **N=3000 → `Stack overflow.`, exit 134**. A pure-parser-only
shape (`((((0))))` or `1+1+...+1`) *also* crashes at N≈3000 — the recursive-descent parser
has its own, independent stack limit unrelated to this task's evaluator-side fix (see
Risks). Test/repro depths must sit strictly above the 1,000-call evaluator guard and
strictly below the ~3,000-level parser limit; **1,500** is used throughout.

Note: the task YAML's observable example, `2000+ levels of (1+1+...) nesting`, is actually
the *parser*-overflow shape, not the evaluator argument-position shape the `scope` field
names (`ApplyUserFunction`, `_callDepth`). The parser-side guard is out of scope for this
task (see Risks and Edge Cases) — the fix and its tests target the confirmed evaluator
root cause (`f (f (f (...))))`), which is what the `behaviors` and `scope` fields describe.

## Implementation Steps

### Step 1: Add `ErrorKind.RecursionLimit`
**Rationale:** Purely additive — a new closed-enum member with no callers yet. Compiles
and is independently testable (kebab-case rendering) before anything depends on it,
smallest possible blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add `RecursionLimit` member with XML doc |
| `tests/Calc.Core.Tests/RecursionLimitTests.cs` | create | New test file for this task's behaviors |

#### Current Code
```csharp
    /// <summary>
    /// A requested language version (via <c>--lang-version</c> or a
    /// <c>#!calc lang=</c> pragma) is not supported by this build (spec §12,
    /// Language Versioning). Renders as <c>unsupported</c>; the CLI maps it to
    /// exit code 2 (usage error).
    /// </summary>
    Unsupported,
}
```

#### New Code
```csharp
    /// <summary>
    /// A requested language version (via <c>--lang-version</c> or a
    /// <c>#!calc lang=</c> pragma) is not supported by this build (spec §12,
    /// Language Versioning). Renders as <c>unsupported</c>; the CLI maps it to
    /// exit code 2 (usage error).
    /// </summary>
    Unsupported,

    /// <summary>
    /// Evaluation exceeded the maximum user-function call depth (spec §17: 1,000
    /// calls). Raised before the .NET call stack overflows so a deeply nested or
    /// unbounded call chain fails as a modelled error instead of an uncatchable
    /// <c>StackOverflowException</c>. Renders as <c>recursion-limit</c>; the CLI
    /// maps it to exit code 3 (runtime error).
    /// </summary>
    RecursionLimit,
}
```

No change to `ErrorFormatter.KindToken` (auto-kebabs by char scan) or `ErrorHints.cs` (no
`ErrorKind`-keyed dispatch table exists; hint text is supplied inline at the throw site,
matching `Overflow`/`Domain`/`LambdaNotValue`). No change to `Program.cs ExitCodeFor` — the
new kind falls through to the `_ => 3` default, matching the observable's required exit
code with zero extra surface area.

#### Tests to Write FIRST (RED phase)

```csharp
[Fact]
public void KindToken_RecursionLimit_IsKebabCase() =>
    Assert.Equal("recursion-limit", ErrorFormatter.KindToken(ErrorKind.RecursionLimit));
```

#### Impact on Existing Tests
- No existing tests affected. New enum member with no existing exhaustive `switch` over
  `ErrorKind` in the codebase (confirmed by search — only `ExitCodeFor`, which has a
  default arm, and two `== ErrorKind.Timeout` equality checks reference `ErrorKind`
  outside declaration/formatting sites).

---

### Step 2: Restructure `ApplyUserFunction` — track depth before argument evaluation, enforce hard limit
**Rationale:** The core fix. Comes after Step 1 so the throw site has a real `ErrorKind`
to reference. This is the only step that changes runtime behavior; every later step is a
test that observes it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `MaxRecursionDepth` const; move `_callDepth++`/hard-limit check before the argument-evaluation loop |
| `tests/Calc.Core.Tests/RecursionLimitTests.cs` | modify | Add the four behavior tests (extends Step 1's file) |

#### Current Code
```csharp
    private const int PerfRecursionThreshold = 500;
```
(line 37, in the field/const block near the top of `Evaluator`)

```csharp
        // Arguments are evaluated in the CALLER's environment (call-by-value). An
        // error here belongs to the caller, so it is NOT wrapped with a call frame.
        var scope = fn.Closure;
        for (var i = 0; i < fn.Parameters.Length; i++)
        {
            var value = Evaluate(args[i], callerEnv);
            scope = scope.Bind(fn.Parameters[i], value);
        }

        // Body statements and the return expression evaluate in the growing body
        // scope, which is discarded afterwards — locals and nested functions never
        // leak. An error raised here is stamped with this frame (function name + the
        // call site's line) unless an inner frame already claimed it (spec §13).
        // P5-011: track call depth for the advisory 500-level performance warning.
        _callDepth++;
        if (_callDepth > PerfRecursionThreshold && !_stackWarned)
        {
            _stackWarned = true;
            _warnings.Add(new CalcWarning(
                "performance",
                $"recursion depth exceeded {PerfRecursionThreshold} levels (hard limit 1000); deep call chains may be slow"));
        }

        try
        {
            foreach (var statement in fn.Body.Statements)
            {
                scope = EvaluateBodyStatement(statement, scope);
            }

            return Evaluate(fn.Body.Return, scope);
        }
        catch (CalcError error)
        {
            throw error.WithCallSite(new CallFrame(fn.Name, calleeSpan.Line));
        }
        finally
        {
            _callDepth--;
        }
    }
```
(lines 937-978; the arity check at lines 933-936 precedes this block and stays untouched)

#### New Code
```csharp
    private const int PerfRecursionThreshold = 500;

    /// <summary>Spec §17 hard cap on user-function call depth. Exceeding it raises
    /// <see cref="ErrorKind.RecursionLimit"/> rather than letting the .NET call stack
    /// overflow with an uncatchable StackOverflowException (P5-012).</summary>
    private const int MaxRecursionDepth = 1000;
```

```csharp
        // P5-012: enter the call frame BEFORE evaluating arguments. Argument-position
        // nesting f(f(f(...))) recurses through Evaluate -> ApplyUserFunction while
        // building each argument, so the depth counter must climb during that descent —
        // otherwise it never trips and the real .NET call stack overflows uncatchably.
        // P5-011: the same counter still drives the advisory 500-level warning.
        _callDepth++;
        try
        {
            // Spec §17 hard limit (1,000 calls): refuse to descend further with a modelled
            // CalcError instead of letting the CLR raise an uncatchable StackOverflowException.
            // This throws during the caller's argument evaluation (the loop below sits outside
            // the inner body try/catch), so an argument-position limit surfaces without a
            // spurious call frame; a return-position limit is stamped by the enclosing frame.
            if (_callDepth > MaxRecursionDepth)
            {
                throw new CalcError(
                    ErrorKind.RecursionLimit,
                    calleeSpan,
                    $"recursion depth exceeded {MaxRecursionDepth} levels (spec §17 hard limit)",
                    hint: "the call chain is too deep to evaluate; check for unbounded or excessively nested calls");
            }

            // P5-011: advisory 500-level performance warning (unchanged threshold + wording).
            if (_callDepth > PerfRecursionThreshold && !_stackWarned)
            {
                _stackWarned = true;
                _warnings.Add(new CalcWarning(
                    "performance",
                    $"recursion depth exceeded {PerfRecursionThreshold} levels (hard limit 1000); deep call chains may be slow"));
            }

            // Arguments are evaluated in the CALLER's environment (call-by-value). An
            // error here belongs to the caller, so it is NOT wrapped with a call frame:
            // this loop is deliberately OUTSIDE the inner body try/catch below.
            var scope = fn.Closure;
            for (var i = 0; i < fn.Parameters.Length; i++)
            {
                var value = Evaluate(args[i], callerEnv);
                scope = scope.Bind(fn.Parameters[i], value);
            }

            // Body statements and the return expression evaluate in the growing body
            // scope, discarded afterwards. An error raised here is stamped with this
            // frame unless an inner frame already claimed it (spec §13).
            try
            {
                foreach (var statement in fn.Body.Statements)
                {
                    scope = EvaluateBodyStatement(statement, scope);
                }

                return Evaluate(fn.Body.Return, scope);
            }
            catch (CalcError error)
            {
                throw error.WithCallSite(new CallFrame(fn.Name, calleeSpan.Line));
            }
        }
        finally
        {
            _callDepth--;
        }
    }
```

Key invariants preserved:
- The arity check (lines 933-936, unchanged) still runs before `_callDepth++`, so no path
  increments without a matching decrement.
- The argument-evaluation loop stays **outside** the inner body `try/catch`, so an error
  raised while evaluating a caller-supplied argument is still not stamped with a spurious
  call frame belonging to the callee (spec §13 semantics unchanged).
- The outer `finally { _callDepth--; }` now spans both argument evaluation and body
  evaluation, keeping the counter balanced across the new hard-limit throw path too (the
  early-return `throw` for `RecursionLimit` still runs through this `finally`).
- The P5-011 warning's threshold, message text, and `_stackWarned` latch are byte-for-byte
  unchanged.

#### Tests to Write FIRST (RED phase)

New file `tests/Calc.Core.Tests/RecursionLimitTests.cs` (created in Step 1 with the
`KindToken` test; these four are added in this step):

```csharp
using System;
using System.Linq;
using System.Text;
using System.Threading;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Xunit;

namespace Calc.Core.Tests;

public class RecursionLimitTests
{
    // Deeply nested SOURCE must be parsed/evaluated on a large stack: the recursive-
    // descent parser uses ~6 frames/level and would overflow a 1 MB xunit worker thread
    // (uncatchably crashing the whole test host) before the evaluator's guard even runs.
    // 64 MB comfortably fits both the ~1500-level parse and the 1001-level eval descent,
    // so the modelled guard — not the host's own stack — is what stops evaluation.
    private static T RunWithLargeStack<T>(Func<T> body)
    {
        T result = default!;
        Exception? captured = null;
        var t = new Thread(() =>
        {
            try { result = body(); }
            catch (Exception ex) { captured = ex; }
        }, maxStackSize: 64 * 1024 * 1024);
        t.Start();
        t.Join();
        if (captured is not null) throw captured;
        return result;
    }

    // let f x = x  then  f (f (f (... (f 0) ...)))  nested `depth` levels.
    private static string ArgNest(int depth) =>
        "let f x = x\n" + string.Concat(Enumerable.Repeat("f (", depth)) + "0" + new string(')', depth);

    [Fact]
    public void KindToken_RecursionLimit_IsKebabCase() =>
        Assert.Equal("recursion-limit", ErrorFormatter.KindToken(ErrorKind.RecursionLimit));

    [Fact] // Behavior 1 + 4: argument-position depth is tracked; guard fires, no crash.
    public void Eval_DeepArgumentNesting_RaisesRecursionLimit_NotStackOverflow()
    {
        var r = RunWithLargeStack(() => new Session().Evaluate(ArgNest(1500)));
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.RecursionLimit, r.Error!.Kind);
    }

    [Fact] // Behavior 4: 500<depth<1000 argument-position now WARNS (was untracked -> no warning before fix).
    public void Eval_ArgumentNesting_Over500Under1000_WarnsButNoError()
    {
        var r = RunWithLargeStack(() => new Session().Evaluate(ArgNest(700)));
        Assert.Null(r.Error);
        Assert.Equal("0", r.Output);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "performance" && w.Message.Contains("500 levels"));
    }

    [Fact] // Behavior 3: moderate nesting -> no warning, no error, normal result.
    public void Eval_ModerateArgumentNesting_NoWarningNoError()
    {
        var r = RunWithLargeStack(() => new Session().Evaluate(ArgNest(200)));
        Assert.Null(r.Error);
        Assert.Equal("0", r.Output);
        Assert.DoesNotContain(r.SafeWarnings, w => w.Kind == "performance");
    }

    [Fact] // Behavior 2: return-position chain unchanged — still warns, still returns.
    public void Eval_ReturnPositionChain_700Deep_WarnsAndReturns()
    {
        var sb = new StringBuilder();
        sb.AppendLine("let f0 x = x");
        for (int i = 1; i <= 700; i++) sb.AppendLine($"let f{i} x = f{i - 1} x + 1");
        sb.Append("f700 0");
        var r = RunWithLargeStack(() => new Session().Evaluate(sb.ToString()));
        Assert.Null(r.Error);
        Assert.Equal("700", r.Output);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "performance" && w.Message.Contains("500 levels"));
    }
}
```

`Eval_ArgumentNesting_Over500Under1000_WarnsButNoError` is the sharpest discriminator: it
fails before the fix (the pre-fix counter never accumulates past ~1 for argument-position
nesting, so no warning fires) and passes after.

#### Impact on Existing Tests
Traced the reordering against every P5-011 test in
`tests/Calc.Core.Tests/EvaluatorTests.cs` (lines ~2790-2857 — **not modified**). Their
argument expressions are all trivial (`x`, `0`), so no nested `ApplyUserFunction` call runs
during the argument-evaluation loop; peak `_callDepth` and warning timing are therefore
identical to the pre-fix code:
- `Eval_DeepCallChain_Over500_EmitsStackWarningOnce` (600-deep return-position chain):
  peak depth 600 < 1000 → one warning at depth 501, no error. Unaffected.
- `Eval_ShallowCallChain_Under500_NoStackWarning` (100-deep): peak depth 100 → no warning.
  Unaffected.
- `Eval_DeepChain_StillReturnsResult` (550-deep): peak depth 550 < 1000 → warning fires,
  result still `42`. Unaffected.
- `Eval_DepthCounterResetsAcrossEvaluations`: the three reset sites
  (`EvaluateProgramWithWarnings` ~219-220, `EvaluateProgramItems` ~278-279 and ~350-351)
  are untouched by this change → second, shallow evaluation is still clean. Unaffected.

No P5-011 test reaches depth 1000, so the new hard limit never trips for any of them.

---

### Step 3: Golden test — lock the rendered error for the hard limit
**Rationale:** Depends on Step 2's throw site existing. Golden tests in this repo for
input shapes that cannot be a one-line spec `#=>` example (a 1500-level nested source
string) are hand-written `.cs` files under `tests/Calc.Golden.Tests/`, following the
existing `PerformanceWarningGoldenTests.cs` precedent from P5-011 — same rationale applies
here, so this step mirrors that file rather than touching `calc-unified-spec.md` or the
`gen-golden.py`-driven corpus (keeping `scripts/gen-golden.py --check` green with no
corpus changes).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/RecursionLimitGoldenTests.cs` | create | Locks the `Error[recursion-limit]` rendering for the 1,000-level hard limit |

#### Current Code
N/A — new file. Modeled directly on the existing `tests/Calc.Golden.Tests/PerformanceWarningGoldenTests.cs` (P5-011), which uses the same `RunWithLargeStack`-free pattern for smaller chains; this test needs the large-stack wrapper because its input is deep enough to threaten the xunit worker thread during parsing.

#### New Code
```csharp
using System;
using System.Linq;
using System.Threading;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Xunit;

namespace Calc.Golden.Tests;

/// <summary>
/// Golden test for P5-012: the spec §17 hard recursion-depth limit (1,000 calls)
/// renders as a modelled Error[recursion-limit], NOT an uncatchable StackOverflow.
/// </summary>
public class RecursionLimitGoldenTests
{
    private static T RunWithLargeStack<T>(Func<T> body)
    {
        T result = default!;
        Exception? captured = null;
        var t = new Thread(() =>
        {
            try { result = body(); } catch (Exception ex) { captured = ex; }
        }, maxStackSize: 64 * 1024 * 1024);
        t.Start(); t.Join();
        if (captured is not null) throw captured;
        return result;
    }

    [Fact]
    public void Golden_DeepArgumentRecursion_RaisesRecursionLimit_NotCrash()
    {
        var src = "let f x = x\n" + string.Concat(Enumerable.Repeat("f (", 1500)) + "0" + new string(')', 1500);
        var r = RunWithLargeStack(() => new Session().Evaluate(src));

        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.RecursionLimit, r.Error!.Kind);
        Assert.Equal("recursion-limit", ErrorFormatter.KindToken(r.Error.Kind));
        Assert.Contains("recursion depth exceeded 1000 levels", r.Error.Message);
    }
}
```

#### Tests to Write FIRST (RED phase)
The file above IS the test (golden tests in this repo are the assertion, not a separate
red/green pair) — it is written after Step 2's implementation exists but is still a real
xUnit `[Fact]` that fails if the rendering ever regresses.

#### Impact on Existing Tests
- No existing tests affected. `scripts/gen-golden.py --check` is unaffected since
  `calc-unified-spec.md`'s `#=>` corpus is not touched.

---

### Step 4: CLI integration test — end-to-end exit-code contract
**Rationale:** Slowest (spawns the real binary) and most end-to-end, so it comes last. It
is the only step that directly exercises the task's `observable` field and the DoD
requirement "Integration test exercises the real binary and asserts exit code 3, not 134."

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add one `[Fact]` near the existing P5-011 CLI performance-warning tests |

#### Current Code
Existing pattern used throughout the file (e.g. the division-by-zero exit-code test):
```csharp
[Fact]
public void Cli_DivisionByZero_WritesStderrExit3()
{
    var result = RunCli("-e", "1 / 0");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```
`RunCli(params string[])` launches the real built binary via `ArgumentList` (no shell
involved, so argument length is not a practical constraint) with a 30s timeout and returns
`(Stdout, Stderr, ExitCode)`.

#### New Code
```csharp
[Fact]
public void Cli_DeepArgumentRecursion_ExitsRecursionLimit_NotStackOverflow()
{
    // f (f (f (... (f 0) ...))) nested past the 1,000-level eval guard but well below the
    // parser's own ~3000-level nesting limit, so the subprocess (8 MB main-thread stack)
    // parses it fine and the evaluator raises a modelled error -> exit 3, NOT an
    // uncatchable StackOverflow (exit 134).
    var src = "let f x = x\n" + string.Concat(Enumerable.Repeat("f (", 1500)) + "0" + new string(')', 1500);

    var result = RunCli("-e", src);

    Assert.Equal(3, result.ExitCode);                                       // not 134
    Assert.Contains("Error[recursion-limit]", result.Stderr);
    Assert.DoesNotContain("Stack overflow", result.Stdout + result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```
Add `using System.Linq;` to the file's usings if not already present (needed for
`Enumerable.Repeat`).

#### Tests to Write FIRST (RED phase)
This test is written and run RED (observing the actual pre-fix crash: exit 134,
`Stack overflow.` on stderr, or a test host crash) before Step 2 lands, then GREEN after.
Per the step ordering above it is authored last in the plan narrative, but its RED
assertion should be verified against the pre-fix binary during implementation to confirm
it reproduces the real bug (not just a synthetic scenario), matching the task's
`observable` field exactly.

#### Impact on Existing Tests
- No existing CLI tests affected — new, independent `[Fact]`.

---

### Step 5 (repo convention): CHANGELOG entry
**Rationale:** Not part of the behavioral DoD, but every prior P5 task records a
`CHANGELOG.md` entry under `## [Unreleased]`; keeps the pattern for `/verify`'s expectation
that `CHANGELOG.md` is updated.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `CHANGELOG.md` | modify | Add a `### Fixed` bullet under `## [Unreleased]` referencing P5-012 |

#### New Code
```markdown
### Fixed
- Deeply nested argument-position function calls (`f (f (f (...))))`) now raise
  `Error[recursion-limit]` and exit 3 at the spec §17 hard limit (1,000 calls) instead of
  crashing the process with an uncatchable stack overflow (exit 134). (P5-012)
```

#### Impact on Existing Tests
- None; documentation-only change.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/RecursionLimitTests.cs` | `KindToken_RecursionLimit_IsKebabCase` | new | write (Step 1) |
| `tests/Calc.Core.Tests/RecursionLimitTests.cs` | `Eval_DeepArgumentNesting_RaisesRecursionLimit_NotStackOverflow` | new | write (Step 2) |
| `tests/Calc.Core.Tests/RecursionLimitTests.cs` | `Eval_ArgumentNesting_Over500Under1000_WarnsButNoError` | new | write (Step 2) |
| `tests/Calc.Core.Tests/RecursionLimitTests.cs` | `Eval_ModerateArgumentNesting_NoWarningNoError` | new | write (Step 2) |
| `tests/Calc.Core.Tests/RecursionLimitTests.cs` | `Eval_ReturnPositionChain_700Deep_WarnsAndReturns` | new | write (Step 2) |
| `tests/Calc.Golden.Tests/RecursionLimitGoldenTests.cs` | `Golden_DeepArgumentRecursion_RaisesRecursionLimit_NotCrash` | new | write (Step 3) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_DeepArgumentRecursion_ExitsRecursionLimit_NotStackOverflow` | new | write (Step 4) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_DeepCallChain_Over500_EmitsStackWarningOnce` | none | — (verified unaffected, do not edit) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_ShallowCallChain_Under500_NoStackWarning` | none | — (verified unaffected, do not edit) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_DeepChain_StillReturnsResult` | none | — (verified unaffected, do not edit) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_DepthCounterResetsAcrossEvaluations` | none | — (verified unaffected, do not edit) |

## Risks and Edge Cases

- **Risk: parser-side stack overflow is a separate, unfixed bug.** Empirically, pure
  parenthesis nesting or long `1+1+...+1` chains overflow the recursive-descent parser at
  around N=3000, independent of this task's evaluator fix — this is the actual shape named
  in the task YAML's `observable` field (`(1+1+...)`). → **Mitigation:** out of scope for
  P5-012 (the `scope` and `behaviors` fields name `ApplyUserFunction`/`_callDepth`, which
  is evaluator-only); all repro/test depths (1,500) are chosen to sit below the parser's
  ~3,000-level limit so this task's tests exercise only the evaluator guard. File a
  follow-up backlog task for a parser-side depth guard (`ParsePrefix`/`ParseExpr` recursion)
  rather than silently expanding this task's scope.
- **Risk: in-process deep-recursion tests could themselves crash the xUnit worker thread**
  with an uncatchable `StackOverflowException` before the code under test ever runs, since
  the default worker thread stack (~1 MB) is far smaller than what's needed to parse/evaluate
  1,500 nested levels. → **Mitigation:** every in-process test that constructs 700+ levels of
  nesting runs its body on an explicit `Thread` with `maxStackSize: 64 * 1024 * 1024` (64 MB)
  via the shared `RunWithLargeStack` helper (duplicated in the Core and Golden test files,
  matching this repo's convention of small self-contained test helpers rather than a shared
  test-infra project).
- **Edge case: builtin-function argument nesting** (`sqrt(sqrt(sqrt(...)))`) is evaluated by
  a separate loop in `EvaluateApplication` (~lines 888-892) that never calls
  `ApplyUserFunction` and therefore never touches `_callDepth` — deep nesting through
  builtins alone remains unguarded after this fix. → **Handling:** out of scope (task scope
  names `ApplyUserFunction` specifically); documented here as a residual risk for a future
  task rather than silently left undiscovered.
- **Edge case: higher-order callbacks** (`map`/`reduce`/`filter`/`sortBy` lambdas) dispatch
  through `ApplyCallable`/`ApplyCallable2` (~lines 1226/1286), which mirror
  `ApplyUserFunction`'s body-evaluation/catch structure but do not touch `_callDepth` either.
  Deeply nested HOF-driven recursion is unguarded by this fix. → **Handling:** out of scope;
  documented as residual risk. A more complete future fix could route
  `ApplyUserFunction`/`ApplyCallable`/`ApplyCallable2` through one shared depth-guarded
  helper.
- **Edge case: legitimate return-position chains between 501 and 999 levels deep** — no
  existing test exercises this range (P5-011's tests max out at 600), and after this fix
  they still only warn (never error), so behavior for that range is unchanged from what
  P5-011 already established. Chains from 1,001 to ~2,900 levels deep — previously able to
  succeed by luck before the .NET stack finally overflowed near 3,000 — will now correctly
  fail fast with `Error[recursion-limit]` per spec §17's documented 1,000-call hard limit.
  This is an intended behavior change, not a regression, and is called out in the
  CHANGELOG entry (Step 5).
- **Risk: CI stack-size margin.** The hard limit (1,000) sits roughly 3x below the observed
  overflow point (~3,000) on an 8 MB default thread stack; Linux CI runners default to a
  similar ~8 MB main-thread stack. → **Mitigation:** the chosen guard depth leaves ample
  margin; no CI-specific stack-size configuration is required for this fix. If a future
  constrained CI environment proves flaky, the documented fallback is running CLI
  evaluation on an explicit large-stack worker thread in `Program.cs` — not needed now.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
python3 scripts/gen-golden.py --check
./scripts/ci-local.sh
```

Targeted verification during TDD:
```bash
dotnet test tests/Calc.Core.Tests --filter RecursionLimitTests
dotnet test tests/Calc.Core.Tests --filter "FullyQualifiedName~Eval_DeepCallChain_Over500|FullyQualifiedName~Eval_ShallowCallChain_Under500|FullyQualifiedName~Eval_DeepChain_StillReturnsResult|FullyQualifiedName~Eval_DepthCounterResetsAcrossEvaluations"
dotnet test tests/Calc.Golden.Tests --filter RecursionLimitGoldenTests
dotnet test tests/Calc.Integration.Tests --filter Cli_DeepArgumentRecursion
```

Observable verification (from the task YAML):
```bash
SRC="$(python3 -c "print('let f x = x\n' + 'f ('*2000 + '0' + ')'*2000)")"
dotnet run --project src/Calc.Cli -- -e "$SRC"; echo "exit=$?"
# Expected: stderr prints Error[recursion-limit] ... ; exit=3 (not 134, not "Stack overflow.")
```
