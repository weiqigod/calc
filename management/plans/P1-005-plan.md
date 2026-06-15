# Implementation Plan: P1-005

## Overview
Make the reserved name `ans` hold the result of the most recently evaluated **bare expression** (not `let` bindings), resolving through normal identifier lookup, and reject any attempt to rebind it (`let ans = …`) with `Error[reserved-word]`. Until the first bare expression runs, `ans` is undefined.

## Task Details
- **ID:** P1-005
- **Title:** ans holds the last bare-expression result
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** low

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-004 | let bindings + environment | done |

## Architectural Decisions

These resolve the open questions for this slice; each is the minimal choice consistent with the task scope and the spec.

1. **`ans` is stored in the existing `Environment`, not a separate slot field.**
   The task says *"`ans` resolves through normal identifier lookup but is sourced from this slot."* The `Environment` already *is* the name-resolution mechanism (immutable, snapshot-able). Binding `ans` into it after each bare expression makes lookup, did-you-mean, and immutability all fall out for free, with zero new resolution path. The "slot" is conceptual: the reserved key `"ans"` inside the environment dictionary. No new type or field is introduced — this keeps blast radius at one method (`EvaluateStatement`) and preserves the `Calc.Core` zero-I/O boundary.

2. **The reserved-word guard lives in the Evaluator (`EvaluateStatement`), not the parser.**
   Task scope is explicit: *"Extend the Evaluator statement loop … Add the minimal `ErrorKind.ReservedWord` guard for `ans` specifically."* Detecting `let ans = …` in `EvaluateStatement` (before the `Bind`) keeps it on the runtime path and out of the parser, which has no notion of reserved built-ins yet (full reserved-word enforcement is P1-021). This means the error carries `ErrorKind.ReservedWord` and the CLI maps it to **exit 3** (runtime), not exit 2 (parse). The task observable does not pin an exit code for the reserved-word case, so exit 3 (the runtime default) is acceptable and consistent with the `undefined` case.

3. **The reserved-word error is anchored at the binding's `Span`.**
   `LetBinding` carries only `Name` (string) and the whole-binding `Span` (from `let` to end of RHS); it does not carry a separate name-token span. Adding one would touch the parser and the AST node — out of scope for a "minimal guard." Anchoring at `binding.Span` is precise enough for a single-line `-e` input and requires no parser/AST change. A tighter name-token anchor is deferred to P1-021.

4. **New `ErrorKind.ReservedWord` enum member is added now.**
   The engineering design (§7.1) already lists `ReservedWord` in the canonical `ErrorKind` enum; this slice introduces the first use, so the member is added to `src/Calc.Core/Errors/ErrorKind.cs`. `ErrorFormatter.KindToken` already renders any enum name to kebab-case, so `ReservedWord` → `reserved-word` with no formatter change.

5. **Error message wording matches the spec's reserved-word example.**
   Spec §13 shows `Error[reserved-word] 'if' is a reserved keyword and cannot be used as an identifier`. For consistency this slice uses `'ans' is a reserved name and cannot be rebound` — wording adjusted because `ans` is a reserved *built-in name* (last-result), not a keyword (spec §11 "Identifiers" / "Reserved Words" distinguishes the two). The `Error[reserved-word]` kind token is identical to the spec.

6. **Golden corpus: no new `#=>` example for `ans`.**
   The golden seam (`Interpreter.Run` via `CalcRunner.Evaluate`) and the TSV corpus are **single-line, single-value, success-only**: the extractor reads one `input #=> expected` per line and the TSV reader (`line.Split('\t')`) cannot represent an embedded newline in the expected column, nor an error result (`Interpreter.Run` throws). Every meaningful `ans` example either produces multi-line output (`2 + 3; ans * 10` → `5`⏎`50`) or is an error (`ans` alone → `Error[undefined]`), so none fit the corpus format. The slice therefore adds **no** golden example; the DoD's "golden test for any *new spec example*" is vacuously satisfied (this slice introduces no corpus-representable single-line spec example). Coverage of the observable is provided instead by Evaluator/Interpreter unit tests and a real-binary integration test (which *can* assert multi-line stdout and exit codes). This is documented here so `/review` does not flag a "missing golden."

## Implementation Steps

Steps are ordered smallest-blast-radius first: (1) the enum member is a leaf with no dependents; (2) the evaluator change is the behavioural core; (3) interpreter-level and (4) integration/smoke tests exercise it end to end.

---

### Step 1: Add `ReservedWord` to `ErrorKind`
**Rationale:** A leaf enum addition with no existing dependents. Doing it first means the evaluator change in Step 2 compiles against a real member rather than a placeholder. `ErrorFormatter` needs no change (it derives the kebab-case token from the enum name).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add the `ReservedWord` member. |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Add a case asserting `ReservedWord` renders as `reserved-word`. |

#### Current Code
```csharp
    /// <summary>Reference to a name with no binding in scope.</summary>
    Undefined,
}
```

#### New Code
```csharp
    /// <summary>Reference to a name with no binding in scope.</summary>
    Undefined,

    /// <summary>Use of a reserved word or built-in name as a user identifier.</summary>
    ReservedWord,
}
```

#### Tests to Write FIRST (RED phase)
`ErrorFormatterTests` currently exists; add a kind-token assertion. (Exact existing test names are read at execute time; the new assertion is independent.)
```csharp
[Theory]
[InlineData(ErrorKind.ReservedWord, "reserved-word")]
[InlineData(ErrorKind.DivisionByZero, "division-by-zero")] // regression anchor
public void KindToken_RendersKebabCase(ErrorKind kind, string expected)
{
    Assert.Equal(expected, ErrorFormatter.KindToken(kind));
}
```
> If an equivalent `KindToken`/kebab-case theory already exists in `ErrorFormatterTests`, add the `ReservedWord` `[InlineData]` row to it instead of duplicating the method.

#### Impact on Existing Tests
- No existing test asserts an exhaustive `ErrorKind` switch, so adding a member breaks nothing. `ErrorFormatter.KindToken` handles any enum name generically.

---

### Step 2: `ans` tracking + reserved-word guard in the Evaluator
**Rationale:** This is the behavioural core of the slice and the only logic change. It lives entirely in `EvaluateStatement`, the one method that already distinguishes `let` bindings from bare expressions — so the change is local and respects the existing statement/expression split.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Guard `let ans = …`; after a bare expression, bind its value to `"ans"`. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add the `ans` behaviour theory + reserved-word + undefined-first cases. |

#### Current Code (`EvaluateStatement`)
```csharp
    // Evaluates one statement. A let binding mutates the local env reference and
    // returns null (silent); any other expression returns its value.
    private CalcValue? EvaluateStatement(Expr statement, ref Environment env)
    {
        if (statement is LetBinding binding)
        {
            // RHS is evaluated in the environment BEFORE the new binding is added,
            // so `let x = x + 1` sees the prior x (spec/task behaviour).
            var value = Evaluate(binding.Value, env);
            env = env.Bind(binding.Name, value);
            return null;
        }

        return Evaluate(statement, env);
    }
```

#### New Code (`EvaluateStatement`)
```csharp
    /// <summary>The reserved last-result name. Updated by every bare expression;
    /// never bindable by the user (spec §11, §12 "ans Semantics").</summary>
    private const string AnsName = "ans";

    // Evaluates one statement. A let binding advances the env reference and returns
    // null (silent) and does NOT update `ans`; any other (bare) expression returns
    // its value and is recorded as the new `ans` (spec §12).
    private CalcValue? EvaluateStatement(Expr statement, ref Environment env)
    {
        if (statement is LetBinding binding)
        {
            // `ans` is a reserved built-in name (last result); the user cannot rebind
            // it. Full reserved-word enforcement for other keywords lands in P1-021.
            if (binding.Name == AnsName)
            {
                throw new CalcError(
                    ErrorKind.ReservedWord,
                    binding.Span,
                    $"'{AnsName}' is a reserved name and cannot be rebound",
                    hint: $"'{AnsName}' holds the last result; choose a different name");
            }

            // RHS is evaluated in the environment BEFORE the new binding is added,
            // so `let x = x + 1` sees the prior x (spec/task behaviour). `let` does
            // not touch `ans`.
            var value = Evaluate(binding.Value, env);
            env = env.Bind(binding.Name, value);
            return null;
        }

        // A bare expression both yields a value AND becomes the new `ans`, sourced
        // from the environment via normal identifier lookup on subsequent statements.
        var result = Evaluate(statement, env);
        env = env.Bind(AnsName, result);
        return result;
    }
```

#### Tests to Write FIRST (RED phase)
Add to `EvaluatorTests` (uses the existing `EvaluateAll` helper, which returns the per-statement value array):

```csharp
[Fact]
public void EvaluateProgram_AnsHoldsPreviousBareResult()
{
    // 2 + 3 -> 5 (and ans=5); ans * 10 -> 50
    var values = EvaluateAll("2 + 3; ans * 10");
    Assert.Equal(2, values.Length);
    Assert.Equal(5L, Assert.IsType<IntegerValue>(values[0]).Value);
    Assert.Equal(50L, Assert.IsType<IntegerValue>(values[1]).Value);
}

[Fact]
public void EvaluateProgram_AnsTracksMostRecentBareExpression()
{
    // 2+2 -> 4 (ans=4); 3+3 -> 6 (ans=6); ans -> 6
    var values = EvaluateAll("2+2; 3+3; ans");
    Assert.Equal(3, values.Length);
    Assert.Equal(6L, Assert.IsType<IntegerValue>(values[2]).Value);
}

[Fact]
public void EvaluateProgram_LetDoesNotUpdateAns_ThrowsUndefined()
{
    // `let` does not set ans; referencing ans with no prior bare expr is undefined.
    var error = Assert.Throws<CalcError>(() => EvaluateAll("let x = 7; ans"));
    Assert.Equal(ErrorKind.Undefined, error.Kind);
}

[Fact]
public void EvaluateProgram_AnsAsFirstStatement_ThrowsUndefined()
{
    var error = Assert.Throws<CalcError>(() => EvaluateAll("ans"));
    Assert.Equal(ErrorKind.Undefined, error.Kind);
}

[Fact]
public void EvaluateProgram_LetRebindingAns_ThrowsReservedWord()
{
    var error = Assert.Throws<CalcError>(() => EvaluateAll("let ans = 5"));
    Assert.Equal(ErrorKind.ReservedWord, error.Kind);
}

[Fact]
public void EvaluateProgram_AnsCarriesScalarResult()
{
    // ans must carry a non-integer result too: 5/2 -> 2.5 (float), ans + ans -> 5.0
    var values = EvaluateAll("5 / 2; ans + ans");
    Assert.Equal(2, values.Length);
    Assert.Equal(5m, Assert.IsType<ScalarValue>(values[1]).Value);
}
```

#### Impact on Existing Tests
- `EvaluateProgram_LetBindings_ResolveThroughEnvironment`, `EvaluateProgram_LetIsSilent_ProducesNoValue`, `EvaluateProgram_ThreeBareExpressions_ReturnsThreeValues`, `EvaluateProgram_UndefinedName_ThrowsUndefined` — **unaffected**. Binding `ans` after each bare expression adds a key the existing tests never reference; their result arrays and values are unchanged.
- `EnvironmentTests` — **unaffected** (the `Environment` API is untouched).
- One nuance to watch: `EvaluateProgram_UndefinedName_ThrowsUndefined` evaluates `"y"` as the first (bare) statement; lookup fails *before* any `ans` bind, so behaviour is identical. No change.

---

### Step 3: Interpreter-level test (formatted, end-to-end through the facade)
**Rationale:** `Interpreter.Run` is the shared pipeline the CLI and golden seam use. A test here locks the *formatted, newline-joined* output (`5\n50`) one layer below the process boundary, where it is fast and deterministic — complementing the slower integration test in Step 4.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/InterpreterTests.cs` | modify | Add `ans` success + undefined + reserved-word cases. |

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("2 + 3; ans * 10", "5\n50")]
[InlineData("2+2; 3+3; ans", "4\n6\n6")]
public void Run_Ans_TracksLastBareResult(string source, string expected)
{
    Assert.Equal(expected, Interpreter.Run(source));
}

[Fact]
public void TryRun_AnsBeforeAnyExpression_CapturesUndefined()
{
    var result = Interpreter.TryRun("ans");
    Assert.NotNull(result.Error);
    Assert.Equal(ErrorKind.Undefined, result.Error.Kind);
    Assert.Equal(string.Empty, result.Output);
}

[Fact]
public void TryRun_LetRebindingAns_CapturesReservedWord()
{
    var result = Interpreter.TryRun("let ans = 5");
    Assert.NotNull(result.Error);
    Assert.Equal(ErrorKind.ReservedWord, result.Error.Kind);
    Assert.Equal(string.Empty, result.Output);
}
```

#### Impact on Existing Tests
- None. New methods/rows only.

---

### Step 4: Real-binary integration test + smoke assertion
**Rationale:** The completeness contract requires at least one test that exercises the actual binary (stdout, stderr, exit code). This is the only layer that proves the observable end to end, including the **exit 3** the task pins for the undefined case.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | `ans` multi-line stdout (exit 0) and `ans`-undefined (exit 3) cases. |
| `smoke/run.sh` | modify | One `ans` assertion alongside the existing checks. |

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Cli_Ans_TracksLastResult_PrintsBothLinesExit0()
{
    var result = RunCli("-e", "2 + 3; ans * 10");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("5\n50", result.Stdout.Replace("\r\n", "\n").Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_AnsBeforeAnyExpression_WritesStderrExit3()
{
    var result = RunCli("-e", "ans");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[undefined]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_LetRebindingAns_WritesStderrExit3()
{
    var result = RunCli("-e", "let ans = 5");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[reserved-word]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### smoke/run.sh assertion (add after the separators check)
```bash
check "ans: 2 + 3; ans * 10"     "5 50" "$(run -e '2 + 3; ans * 10' | tr '\n' ' ' | sed 's/ *$//')"
```

#### Impact on Existing Tests
- None. The CLI argument dispatch, help text, and exit-code mapping (`Parse → 2`, else `→ 3`) are unchanged: `ReservedWord` and `Undefined` both flow through the existing non-parse branch to exit 3.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | kind-token theory | extend | Add `ReservedWord → reserved-word` row |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new `ans` cases | add | 6 new tests (Step 2) |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | new `ans` cases | add | 4 new tests/rows (Step 3) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `EvaluateProgram_*` (existing) | none | Verify still green (ans bind is additive) |
| `tests/Calc.Core.Tests/EnvironmentTests.cs` | all | none | Untouched API |
| `tests/Calc.Integration.Tests/CliTests.cs` | new `ans` cases | add | 3 new tests (Step 4) |

## Risks and Edge Cases
- **Risk:** Binding `ans` into the shared `Environment` could let `ans` surface as a did-you-mean suggestion for unrelated typos. → **Mitigation:** This is benign and arguably desirable (`anss` → "did you mean 'ans'?"). No test asserts the *absence* of `ans` as a suggestion, so nothing breaks. Documented here so `/review` does not flag it.
- **Edge case:** `ans` referenced as the very first statement (empty environment). → **Handling:** Normal `Environment.Lookup("ans", span)` raises `Undefined` because `"ans"` is unbound; CLI exits 3. Covered by `EvaluateProgram_AnsAsFirstStatement_ThrowsUndefined` and `Cli_AnsBeforeAnyExpression_WritesStderrExit3`.
- **Edge case:** `let ans = 5` — guard must fire *before* the RHS is bound and before `ans` is ever set, so no partial state leaks. → **Handling:** The guard is the first statement in the `LetBinding` branch, before `Evaluate(binding.Value, …)`.
- **Edge case:** `ans` carries a non-integer (`ScalarValue`/float) result. → **Handling:** `ans` stores the exact `CalcValue` returned, regardless of variant; the DU is preserved. Covered by `EvaluateProgram_AnsCarriesScalarResult` and the `5 / 2; ans + ans` path.
- **Edge case:** Repeated `ans` updates across many bare expressions (`2+2; 3+3; ans`). → **Handling:** Each bare expression re-binds (shadows) `ans` in the immutable env; lookup always sees the most recent. Covered by `EvaluateProgram_AnsTracksMostRecentBareExpression`.
- **Risk:** Reserved-word error anchored at the whole-binding span (not the name token) is coarser than ideal. → **Mitigation:** Accepted for this minimal slice; precise name-token anchoring is deferred to P1-021 (full reserved-word enforcement). Single-line `-e` input makes the coarse span harmless.
- **Boundary check:** No new I/O, console, or filesystem dependency is introduced in `Calc.Core` — the change is a pure value-flow edit in the evaluator. `ans` is modelled as an environment binding (immutable `Environment` record), and the error is a `CalcError` with the correct `ErrorKind`. The `Calc.Core` zero-I/O boundary holds.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
python3 scripts/gen-golden.py --check   # must stay fresh (no new corpus rows)
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "2 + 3; ans * 10"   # prints 5 then 50
dotnet run --project src/Calc.Cli -- -e "ans"               # prints Error[undefined], exits 3
```
