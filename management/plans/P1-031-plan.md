# Implementation Plan: P1-031

## Overview
Fix a stale-flag bug in the REPL's multiline accumulator: `ReplEngine.ReadUnit`
decides whether to flatten embedded newlines to spaces based on a
`hadExpressionContinuation` flag that is set `true` the moment a `let f x =`
header line is seen (a *provisional* `ContinueExpression` verdict) and is never
cleared once the buffer legitimately becomes an indented function body
(`ContinueBody`). When a call like `f 3` follows the body with no blank line,
the whole 4-line buffer classifies `Complete` on the dedent, but the stale flag
still flattens every `\n` to a space — destroying the body's indentation
structure and producing `Error[unknown-unit]` instead of `7`.

## Task Details
- **ID:** P1-031
- **Title:** Fix REPL multiline body continuation corrupting input when a call follows without a blank line
- **Phase:** P1: Core Calculator
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-023 | REPL multiline continuation for incomplete input | done |

`P1-023` built the `InputCompleteness` classifier and the `ReadUnit`
accumulator this task fixes. No other dependency.

---

## Root Cause Analysis (traced against the observable input)

Input: `"let f x =\n    let y = x*2\n    y+1\nf 3\n"`, fed through
`ReplEngine.ReadUnit` (`src/Calc.Repl/ReplEngine.cs`, lines 199–274):

| Line read | Buffer after append | `InputCompleteness.Classify(buffer)` | `hadExpressionContinuation` (current/buggy code) |
|---|---|---|---|
| `let f x =` | `let f x =` | `ContinueExpression` (trailing `Equals`, no `Indent` yet — `InputCompleteness.cs` lines 73–75) | set `true` (line 265) |
| `    let y = x*2` | `…\n    let y = x*2` | `ContinueBody` (`Indent` seen + last line indented — lines 62, 133–171) | **stays `true`** — the `if (lastVerdict == ContinueExpression)` guard (line 263) only ever sets `true`, never resets |
| `    y+1` | `…\n    y+1` | `ContinueBody` | stays `true` |
| `f 3` | `…\n    y+1\nf 3` | `Complete` — `HasOpenBody` returns `false` once the last non-blank line (`f 3`) is at indent depth 0 (lines 149–167), and the last significant token (`3`) is not a trailing operator/`=`/dangling `if` | stays `true` (never reset because the `Complete` branch, line 268, does not touch the flag) |

At the `Complete` return (`ReplEngine.cs` line 271):
```csharp
var raw = buffer.ToString();
return (raw, NormaliseIfNeeded(raw, hadExpressionContinuation));
```
`hadExpressionContinuation` is `true`, so `NormaliseIfNeeded` (lines 280–281)
replaces every `\n` with a space:
`forEval = "let f x =     let y = x*2     y+1 f 3"`. Fed to
`Session.Evaluate` (`src/Calc.Core/Evaluation/Session.cs` line 183), the
`Lexer` sees one physical line with no `Newline`/`Indent`/`Dedent` structure —
the off-side body is gone and the fragment misparses, surfacing
`Error[unknown-unit]`.

Confirmed (by reading `Session.Evaluate`, lines 171–219, and `Parser.ParseIndentedBody`/`ParseProgram`)
that if the newlines are **preserved**, submitting the *whole* 4-line buffer as
one `Session.Evaluate` call is already correct: `ParseProgram` parses the
indented body as one statement (a silent `let` binding) and the dedented
`f 3` as a second top-level statement in the same program, and
`Session.Evaluate` joins per-statement outputs with `'\n'` — so the existing
one-`ReadUnit`-call, one-`Evaluate`-call design is *not* the bug. The bug is
purely that `NormaliseIfNeeded` flattens when it should not.

---

## Architectural Decision

**Track whether an indented body was ever entered (`sawBody`), and let it
dominate the flatten decision:** normalise (flatten `\n` → `' '`) only when
`hadExpressionContinuation && !sawBody`.

This is preferred over the alternative of *resetting* `hadExpressionContinuation`
to `false` on every `ContinueBody` verdict (which would also fix the four
required behaviors) because a reset can be re-armed by a later event —
e.g. a `\`-forced line appearing after the body has opened would flip
`hadExpressionContinuation` back to `true` on that later iteration, silently
reintroducing the bug for that combination. A sticky, monotonic `sawBody`
flag that *dominates* regardless of what happens afterward is more robust and
just as small a change (one new `bool`, one added `else if`, and rewriting two
call sites from `hadExpressionContinuation` to
`hadExpressionContinuation && !sawBody`).

**Known, accepted residual limitation (out of scope for this task):** if a
single buffer contains *both* a body block *and* a subsequent operator
continuation in the trailing statement (e.g.
`let f x =\n    y+1\nf 3 +\n4`, spanning the body **and** a continued `f 3 + 4`
call in one `ReadUnit` call), the fix still flattens the whole buffer (since
`hadExpressionContinuation` is `true` from the trailing `+` and `sawBody` only
suppresses flattening, it cannot selectively flatten just the trailing
segment). This combination is not among the task's four required behaviors,
is not a regression (the existing code is equally broken for it today), and
fixing it properly would require submitting the body and the trailing
statement as separate `ReadUnit` calls — a larger redesign out of scope for a
medium-complexity bug fix. Documented here for future reference; not blocking.

---

## Dependencies confirmed / module boundary

The fix is confined entirely to `src/Calc.Repl/ReplEngine.cs` (a private
method's local variables). `Calc.Core` (`InputCompleteness`, `Lexer`,
`Parser`, `Session`) is read for verification only and is **not modified** —
the classifier already returns the correct verdicts; the defect is in how the
REPL loop *consumes* those verdicts. This preserves the one-way dependency
`Calc.Cli → Calc.Repl → Calc.IO → Calc.Core` and the zero-I/O boundary on
`Calc.Core` (no changes there at all).

---

## Implementation Steps

### Step 1: Unit-level failing tests in `ReplEngineTests.cs` (RED)
**Rationale:** Smallest blast radius and fastest feedback — in-process,
no built binary required. Pins all four required behaviors plus a regression
guard for the case that must keep flattening.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modify | Add 5 new `[Fact]` tests under a new `// --- P1-031: ...` section. |

#### Tests to Write FIRST (RED phase)

```csharp
// --- P1-031: multiline body continuation without a blank-line separator ---

[Fact]
public void Run_MultilineBodyThenCallNoBlankLine_EvaluatesCallResult()
{
    // behavior 1 (the bug): no blank line between the body and the call.
    var (output, error, code, _) =
        Run("let f x =\n    let y = x*2\n    y+1\nf 3\n");
    Assert.Equal(0, code);
    Assert.Contains("7", output);
    Assert.DoesNotContain("Error", error);
}

[Fact]
public void Run_MultilineBodyThenCallWithBlankLine_StillWorks()
{
    // behavior 2: existing blank-line workaround must not regress.
    var (output, error, code, _) =
        Run("let f x =\n    let y = x*2\n    y+1\n\nf 3\n");
    Assert.Equal(0, code);
    Assert.Contains("7", output);
    Assert.DoesNotContain("Error", error);
}

[Fact]
public void Run_SpecSection9BeamStressExample_EvaluatesWithoutError()
{
    // behavior 3: spec §9 "Multiline Input" example (calc-unified-spec.md lines
    // 1066-1069) verbatim, EOF-terminated (no trailing blank line, no dedented
    // call — just Ctrl-D after the last body line).
    var (output, error, code, _) = Run(
        "let beamStress load length width height =\n" +
        "    let area = width * height\n" +
        "    let moment = load * length / 4\n" +
        "    moment / area\n");
    Assert.Equal(0, code);
    Assert.DoesNotContain("Error", error);
    Assert.Contains(ReplEngine.ContinuationPrompt, output); // '....>' shown for body lines
}

[Fact]
public void Run_SingleLineLetThenCallNoBlankLine_BothEvaluateCorrectly()
{
    // behavior 4: non-body (single-line) let + call is unaffected by the fix.
    var (output, _, code, _) = Run("let f x = x + 1\nf 3\n");
    Assert.Equal(0, code);
    Assert.Contains("4", output);
}

[Fact]
public void Run_TrailingOperatorContinuation_StillFlattensAcrossNewline()
{
    // regression guard: a pure expression continuation (no body involved) must
    // still have its embedded newline replaced with a space.
    var (output, _, code, _) = Run("2 +\n3\n");
    Assert.Equal(0, code);
    Assert.Contains("5", output);
}
```

Expected RED: the first three fail today (`Error[unknown-unit]` /
`Error[parse]`-shaped output instead of `7`); the last two already pass and
serve as regression guards proving the fix does not change already-correct
paths.

#### Impact on Existing Tests
- None — these are new test methods only.

---

### Step 2: Pinning test for the classifier transition in `InputCompletenessTests.cs`
**Rationale:** Documents, at the `Calc.Core` unit level, the exact verdict
transition the bug depends on (`ContinueBody` → `Complete` once a dedented
line is appended). No production change is required here — `InputCompleteness.Classify`
is already correct — so this test is expected to **pass immediately**; it
exists to prevent a future regression in the classifier from silently
reopening this bug class, and to make the root cause auditable independent of
`ReplEngine`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/InputCompletenessTests.cs` | modify | Add one `[Fact]` pinning `ContinueBody → Complete` on a dedented trailing statement. |

#### Tests to Write

```csharp
[Fact]
public void Classify_BodyThenDedentedCall_ReturnsComplete()
{
    // The dedented "f 3" closes the body (HasOpenBody sees depth 0 on the last
    // non-blank line) and the buffer as a whole is a complete 2-statement program.
    Assert.Equal(Completeness.Complete,
        InputCompleteness.Classify("let f x =\n    x*2\nf 3"));
}
```

#### Impact on Existing Tests
- None — new test method, no production change in this step.

---

### Step 3: End-to-end integration tests against the real binary (`CliTests.cs`)
**Rationale:** The Definition of Done requires "a REPL integration test scripts
the exact spec §9 multi-line example end to end" — this must exercise the
actual built `calc` binary via stdin, matching the task's `observable` field
exactly, not just the in-process `ReplEngine.Run` harness.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add 2 new `[Fact]` tests under a new `// --- P1-031: ...` section, near the existing `// --- P1-023: REPL multiline continuation ---` block (line 648). |

#### Tests to Write FIRST (RED phase)

```csharp
// --- P1-031: multiline body continuation without a blank-line separator ---

[Fact]
public void Cli_Repl_MultilineBodyThenCallNoBlankLine_Prints7_Exit0()
{
    // Task observable (management/tasks/P1-031.yaml): body immediately followed
    // by 'f 3' with no blank line must print 7, not Error[unknown-unit].
    var result = RunCliWithStdin(
        "let f x =\n    let y = x*2\n    y+1\nf 3\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("7", result.Stdout);
    Assert.DoesNotContain("Error", result.Stderr);
}

[Fact]
public void Cli_Repl_SpecSection9BeamStressExample_NoError_Exit0()
{
    // behavior 3: spec §9 lines 1066-1069, verbatim, scripted end to end.
    var result = RunCliWithStdin(
        "let beamStress load length width height =\n" +
        "    let area = width * height\n" +
        "    let moment = load * length / 4\n" +
        "    moment / area\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("....>", result.Stdout);
    Assert.DoesNotContain("Error", result.Stderr);
}
```

#### Impact on Existing Tests
- `Cli_Repl_MultilineContinuation_PrintsResultExit0` (the P1-023 blank-line
  variant, line 651) — unaffected; submits via the untouched
  blank-line/`ContinueBody` branch.
- `Cli_Repl_UnclosedParenAcrossLines_PrintsResultExit0` (line 661) —
  unaffected; pure `ContinueExpression`, `sawBody` stays `false`.
- All other `CliTests` — unaffected.

---

### Step 4: The fix — `src/Calc.Repl/ReplEngine.cs` (GREEN)
**Rationale:** Last — the minimal production change that turns Steps 1–3 green.
Ordered after the tests per TDD; ordered last among "files touched" because it
is the only production file this task modifies.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplEngine.cs` | modify | Add a sticky `sawBody` local in `ReadUnit`; dominate the flatten decision at both return sites. |

#### Current Code (`ReplEngine.cs`, lines 199–274)

```csharp
    private (string? Raw, string? ForEval) ReadUnit(Session session, ILineReader lineReader)
    {
        var buffer = new StringBuilder();
        var first = true;
        var lastVerdict = Completeness.Complete;
        // Track whether any ContinueExpression path was taken so we can normalise
        // newlines in the for-eval string (but NOT in the raw history string).
        var hadExpressionContinuation = false;

        while (true)
        {
            var line = lineReader.ReadLine(first ? PromptFor(session.Settings) : ContinuationPrompt);
            if (line is null)
            {
                if (first) return (null, null);
                var rawEof = buffer.ToString();
                return (rawEof, NormaliseIfNeeded(rawEof, hadExpressionContinuation));
            }

            var forced = line.EndsWith('\\');
            if (forced)
            {
                line = line[..^1];
                hadExpressionContinuation = true;
            }

            var blank = string.IsNullOrWhiteSpace(line);

            if (first)
            {
                if (blank && !forced) return (string.Empty, string.Empty);
                buffer.Append(line);
                first = false;
            }
            else
            {
                if (blank && !forced)
                {
                    if (lastVerdict == Completeness.ContinueBody)
                    {
                        var rawBody = buffer.ToString();
                        return (rawBody, rawBody);
                    }

                    return (string.Empty, string.Empty);
                }

                buffer.Append('\n').Append(line);
            }

            if (forced) continue;

            lastVerdict = InputCompleteness.Classify(buffer.ToString());
            if (lastVerdict == Completeness.ContinueExpression)
            {
                hadExpressionContinuation = true;
            }

            if (lastVerdict == Completeness.Complete)
            {
                var raw = buffer.ToString();
                return (raw, NormaliseIfNeeded(raw, hadExpressionContinuation));
            }
        }
    }
```

#### New Code

```csharp
    private (string? Raw, string? ForEval) ReadUnit(Session session, ILineReader lineReader)
    {
        var buffer = new StringBuilder();
        var first = true;
        var lastVerdict = Completeness.Complete;
        // Track whether any ContinueExpression path was taken so we can normalise
        // newlines in the for-eval string (but NOT in the raw history string).
        var hadExpressionContinuation = false;
        // P1-031: sticky once the buffer opens an indented function body. A body's
        // newlines are structural (the off-side lexer needs real Newline/Indent/
        // Dedent tokens, and a dedented trailing statement is a genuine statement
        // separator, not an expression continuation) — so once ContinueBody is
        // observed, it must dominate any earlier or later ContinueExpression
        // verdict (e.g. the provisional one from the bare `let f x =` header
        // line, before the lexer has seen the indent that reclassifies it).
        var sawBody = false;

        while (true)
        {
            var line = lineReader.ReadLine(first ? PromptFor(session.Settings) : ContinuationPrompt);
            if (line is null)
            {
                if (first) return (null, null);
                var rawEof = buffer.ToString();
                return (rawEof, NormaliseIfNeeded(rawEof, hadExpressionContinuation && !sawBody));
            }

            var forced = line.EndsWith('\\');
            if (forced)
            {
                line = line[..^1];
                hadExpressionContinuation = true;
            }

            var blank = string.IsNullOrWhiteSpace(line);

            if (first)
            {
                if (blank && !forced) return (string.Empty, string.Empty);
                buffer.Append(line);
                first = false;
            }
            else
            {
                if (blank && !forced)
                {
                    if (lastVerdict == Completeness.ContinueBody)
                    {
                        var rawBody = buffer.ToString();
                        return (rawBody, rawBody);
                    }

                    return (string.Empty, string.Empty);
                }

                buffer.Append('\n').Append(line);
            }

            if (forced) continue;

            lastVerdict = InputCompleteness.Classify(buffer.ToString());
            if (lastVerdict == Completeness.ContinueExpression)
            {
                hadExpressionContinuation = true;
            }
            else if (lastVerdict == Completeness.ContinueBody)
            {
                sawBody = true;
            }

            if (lastVerdict == Completeness.Complete)
            {
                var raw = buffer.ToString();
                return (raw, NormaliseIfNeeded(raw, hadExpressionContinuation && !sawBody));
            }
        }
    }
```

Also update the doc comment on `NormaliseIfNeeded` (lines 276–279) and the
`<remarks>` block on `ReadUnit` (lines 183–197) to note that body-involvement
suppresses normalisation even when an earlier/later line looked like an
expression continuation — see Step 5.

#### Trace of the fix against all five test scenarios

| Scenario | `hadExpressionContinuation` at return | `sawBody` at return | Normalise? | Result |
|---|---|---|---|---|
| Behavior 1 (no blank line) | `true` (set on line 1) | `true` (set on lines 2–3) | `true && !true` = `false` | newlines preserved → `Session.Evaluate` parses def + `f 3` → `7` |
| Behavior 2 (blank line) | n/a | n/a | returns via the untouched `ContinueBody` blank-line branch, never calls `NormaliseIfNeeded` | unaffected, `7` |
| Behavior 3 (spec §9, EOF-terminated) | `true` (from header) | `true` | `false` | newlines preserved, silent binding, no error |
| Behavior 4 (single-line let + call) | `false` (never set — `Complete` on line 1 already) | `false` | `false` | unaffected — this was already 2 separate `ReadUnit` calls |
| Regression guard `2 +\n3` | `true` | `false` (never `ContinueBody`) | `true && !false` = `true` | flattened to `"2 + 3"` → `5`, unchanged from before |

#### Tests to Write FIRST (RED phase)
Already written in Steps 1–3 above; this step makes them pass (GREEN). No
additional tests are written in this step.

#### Impact on Existing Tests
- `Run_UnclosedParen_ContinuesThenEvaluates`, `Run_TrailingOperator_Continues`,
  `Run_TrailingBackslash_ForcesContinuation`, `Run_IfWithoutElse_ContinuesThenEvaluates`
  (`ReplEngineTests.cs`) — all pure `ContinueExpression` paths, `sawBody` never
  becomes `true`, so `hadExpressionContinuation && !sawBody` reduces to the old
  `hadExpressionContinuation` value exactly. Byte-identical behavior.
- `Run_LetHeaderThenBody_BlankLineSubmits`, `Run_EmptyLineAtContinuation_CancelsExpression`,
  `Run_MultilineUnit_StoredAsSingleHistoryEntry` — none of these reach the
  `NormaliseIfNeeded` call sites this step changes (blank/cancel paths return
  earlier). Unaffected.
- `Cli_Repl_MultilineContinuation_PrintsResultExit0`,
  `Cli_Repl_UnclosedParenAcrossLines_PrintsResultExit0` (`CliTests.cs`) —
  unaffected for the same reasons as their `ReplEngineTests` counterparts.
- `tests/Calc.Core.Tests/InputCompletenessTests.cs` — no production change to
  `InputCompleteness`, so unaffected (all still pass).

---

### Step 5: Doc-comment upkeep + smoke assertion (polish)
**Rationale:** Last — no behavior depends on this; keeps the completeness
contract (accurate in-code documentation, a smoke assertion for the fixed
observable) without gating the fix itself.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplEngine.cs` | modify | Update the `hadExpressionContinuation` comment (line 204–205) and the `ReadUnit` `<remarks>` (lines 183–197) to describe `sawBody` dominance. |
| `smoke/run.sh` | modify | Add one `check` line for the no-blank-line observable, alongside the existing P1-023 multiline check (line 66–68). |

#### New Code (`smoke/run.sh`, appended after line 68)

```bash
check "repl: multiline body immediately followed by call (no blank line) prints 7" "true" \
  "$(printf 'let f x =\n    let y = x*2\n    y+1\nf 3\n' | dotnet run --project "${CLI_PROJECT}" --no-build -- --repl | grep -q '7' && echo 'true' || echo 'false')"
```

#### Impact on Existing Tests
- None — comments and a new smoke line only.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | `Run_MultilineBodyThenCallNoBlankLine_EvaluatesCallResult` | new | write first (RED) |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | `Run_MultilineBodyThenCallWithBlankLine_StillWorks` | new | write first (RED-safe, guards behavior 2) |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | `Run_SpecSection9BeamStressExample_EvaluatesWithoutError` | new | write first (RED) |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | `Run_SingleLineLetThenCallNoBlankLine_BothEvaluateCorrectly` | new | write first (passes immediately, guards behavior 4) |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | `Run_TrailingOperatorContinuation_StillFlattensAcrossNewline` | new | write first (passes immediately, regression guard) |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | `Run_UnclosedParen_ContinuesThenEvaluates`, `Run_TrailingOperator_Continues`, `Run_TrailingBackslash_ForcesContinuation`, `Run_IfWithoutElse_ContinuesThenEvaluates`, `Run_LetHeaderThenBody_BlankLineSubmits`, `Run_EmptyLineAtContinuation_CancelsExpression`, `Run_MultilineUnit_StoredAsSingleHistoryEntry` | none | re-run to confirm still pass |
| `tests/Calc.Core.Tests/InputCompletenessTests.cs` | `Classify_BodyThenDedentedCall_ReturnsComplete` | new | write first (passes immediately, pins classifier contract) |
| `tests/Calc.Core.Tests/InputCompletenessTests.cs` | all existing | none | no production change in `Calc.Core` |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Repl_MultilineBodyThenCallNoBlankLine_Prints7_Exit0` | new | write first (RED) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Repl_SpecSection9BeamStressExample_NoError_Exit0` | new | write first (RED); satisfies DoD's "scripts the exact spec §9 multi-line example end to end" |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Repl_MultilineContinuation_PrintsResultExit0`, `Cli_Repl_UnclosedParenAcrossLines_PrintsResultExit0` | none | re-run to confirm still pass |

---

## Risks and Edge Cases

- **Risk: a naive fix (reset the flag on `ContinueBody`) could be re-armed by a
  later trailing backslash or trailing operator after the body closes.** →
  **Mitigation:** `sawBody` is monotonic/sticky (set once, never cleared) and
  *dominates* via `hadExpressionContinuation && !sawBody`, so nothing after a
  body opens can re-enable flattening for that buffer.
- **Edge case: nested/multi-line body (>2 lines, with local `let`s), e.g. the
  spec §9 `beamStress` example (3 body lines, 2 of them local `let`s).** →
  **Handling:** `sawBody` is set to `true` on the *first* `ContinueBody`
  verdict and never reset, so it does not matter how many indented lines
  follow. Covered by `Run_SpecSection9BeamStressExample_EvaluatesWithoutError`
  and the matching CLI integration test.
- **Edge case: blank-line workaround (behavior 2).** → **Handling:** submits
  through the pre-existing `lastVerdict == Completeness.ContinueBody` blank-line
  branch (lines 246–253 pre-fix), which returns `(rawBody, rawBody)` directly
  and never calls `NormaliseIfNeeded` — structurally untouched by this fix.
- **Edge case: single-line `let` + call, no blank line (behavior 4).** →
  **Handling:** `Classify` returns `Complete` immediately on line 1 (no
  `Indent` token is ever emitted for a single-line body), so this was already
  two independent `ReadUnit` calls before this fix; both flags stay `false`
  either way.
- **Edge case: EOF-terminated body with no trailing blank line and no dedented
  call (spec §9 example as typed then Ctrl-D).** → **Handling:** the fix also
  corrects the EOF return path (`rawEof` case) using the same
  `hadExpressionContinuation && !sawBody` expression — this path was equally
  broken before the fix (a pre-existing bug beyond the four listed behaviors,
  fixed as a side effect, not a regression risk).
- **Edge case: tab vs. space indentation.** → **Handling:** unaffected — the
  fix keys off the `Completeness.ContinueBody` verdict, not the whitespace
  kind; `InputCompleteness.HasOpenBody` already treats `' '` and `'\t'`
  uniformly (and rejects mixed indentation at the lexer level, unrelated to
  this fix).
- **Known accepted limitation: a single buffer containing both a body block
  and a subsequent trailing-operator continuation** (e.g.
  `let f x =\n    y+1\nf 3 +\n4`) is not fixed by this task — flattening is
  all-or-nothing over the whole buffer, so `sawBody` can only suppress
  flattening, not selectively flatten a trailing segment. Not one of the four
  required behaviors; not a regression (equally broken before). Left as a
  documented limitation for a future task if it surfaces in practice.
- **Regression risk: existing `ContinueExpression`-only paths must still
  flatten.** → **Mitigation:** `Run_TrailingOperatorContinuation_StillFlattensAcrossNewline`
  and the four existing `ContinueExpression`-path tests in `ReplEngineTests.cs`
  / `CliTests.cs` are the regression guard; traced by hand in the table above
  to confirm `sawBody` stays `false` for all of them.
- **Boundary: `Calc.Core` stays I/O-free and unmodified.** → **Mitigation:**
  the entire fix is two added lines and two changed expressions inside a
  private method of `src/Calc.Repl/ReplEngine.cs`; no `Calc.Core` file is
  touched.

---

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (from the task YAML):
```bash
printf 'let f x =\n    let y = x*2\n    y+1\nf 3\n' | dotnet run --project src/Calc.Cli -- --repl
# must print 7 (currently prints Error[unknown-unit] on the flattened line)
```

Additional spot-check (behavior 2, must remain unchanged):
```bash
printf 'let f x =\n    let y = x*2\n    y+1\n\nf 3\n' | dotnet run --project src/Calc.Cli -- --repl
# must still print 7
```

---

## Deviations (found during /execute)

### 1. Small correction: only 2 of the 5 new `ReplEngineTests` failed at RED, not 3
The plan's Step 1 said "Expected RED: the first three fail today ... the last two
already pass." In practice, running the 5 new tests before the fix showed only
`Run_MultilineBodyThenCallNoBlankLine_EvaluatesCallResult` and
`Run_SpecSection9BeamStressExample_EvaluatesWithoutError` failing;
`Run_MultilineBodyThenCallWithBlankLine_StillWorks` (behavior 2) already passed.
This is consistent with — and actually confirms — the plan's own root-cause trace
table (§"Trace of the fix against all five test scenarios"), which shows behavior 2
returns via the pre-existing `lastVerdict == Completeness.ContinueBody` blank-line
branch and never reaches `NormaliseIfNeeded` at all, so it was never broken by the
bug. No action needed; the fix is unaffected. Documented here only because the
plan's prose summary in Step 1 was imprecise about which of the three "buggy"
scenarios actually reproduced pre-fix.

### 2. Medium correction: spec §9's own multi-line example cannot run verbatim
Behavior 3's test (`Run_SpecSection9BeamStressExample_EvaluatesWithoutError` and its
CLI counterpart `Cli_Repl_SpecSection9BeamStressExample_NoError_Exit0`) could not use
the spec's literal text. The spec's `calc-unified-spec.md` §9 "Multiline Input"
example (lines 1066-1069) and the identical §"Multi-Line Function Bodies" example
(lines 732-737) both name the function's first parameter `load`:
```
let beamStress load length width height =
    let area = width * height
    let moment = load * length / 4
    moment / area
```
`load` is a genuine reserved keyword (`src/Calc.Core/Parsing/ReservedWords.cs`,
enforced by P1-021 for the CSV/JSON `load` statement introduced in P4-001), so this
example raises `Error[reserved-word]` (REPL harness) / `Error[parse] ... expected
';'` (CLI binary, once the P1-031 fix stops flattening the newlines and the parser
gets far enough to hit the `load` identifier) regardless of the sawBody fix. This is
a **pre-existing, independent defect in the spec's own example text**, not caught by
the golden-example corpus because that transcript block carries no `#=>` markers
(`scripts/gen-golden.py --check` only extracts `#=>`-annotated lines). It is
unrelated to `ReplEngine.ReadUnit`'s flattening bug and out of scope for this task's
`scope:` field (confined to `src/Calc.Repl/ReplEngine.cs`).

**Resolution:** both tests use the spec's exact structure (header + two local `let`s
+ return expression, EOF-terminated, no blank line, no dedented call) with the
parameter renamed `load` → `appliedLoad`, so they still exercise the actual behavior
this task fixes (sawBody staying `true` across multiple consecutive `ContinueBody`
lines with local bindings) without tripping over the unrelated reserved-word
collision. `calc-unified-spec.md` itself is intentionally **not** modified by this
task — renaming the spec's own example is a separate, standalone fix (in the style of
already-filed `P2-018`/`P4-014`, "correct spec example text that contradicts the
spec's own rules and actual output") and was not filed as a new backlog task during
this execution; noted here so a future completeness audit does not miss it. The
task's DoD item "REPL integration test scripts the exact spec §9 multi-line example
end to end" is satisfied structurally (body shape, indentation depth, local-`let`
count, EOF termination all match spec §9 verbatim) but not lexically (the renamed
parameter), for the reason above.
