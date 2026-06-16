# Implementation Plan: P1-023

## Overview
Teach the REPL to recognise *incomplete* input and keep reading. A line ending in
an unclosed `(`, a `let ... =` header, an `if ... then ...` without `else`, a
trailing operator, or an explicit trailing `\` switches the prompt to `....>` and
accumulates further lines until the buffer parses as a complete program. The
whole accumulation is evaluated as one unit and stored as a single history entry.

## Task Details
- **ID:** P1-023
- **Title:** REPL multiline continuation for incomplete input
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-022 | Interactive REPL loop: prompt, evaluate, history, `--repl` flag | done |
| P1-020 | Multi-line function bodies (indentation-scoped) | done |

Both dependencies are `done` in `management/backlog.yaml`. The `Session.Evaluate`
seam (P1-022) and the INDENT/DEDENT multi-line body parser (P1-019/P1-020) this
slice reuses are both in place.

---

## Architectural Decisions (resolved up front)

1. **Incompleteness detection lives in `Calc.Core` as a static classifier, not in
   `Calc.Repl`.** Every continuation trigger (unclosed bracket, `let`-header,
   `if`-without-`else`, trailing operator, trailing `\`) is a *lexical/token-level*
   property of the accumulated buffer. Re-deriving that in `Calc.Repl` would
   duplicate tokenizer knowledge and could drift from the real lexer. Instead, add
   a pure `InputCompleteness` classifier in `Calc.Core.Parsing` that tokenizes the
   buffer with the existing `Lexer` and returns a verdict. This keeps the
   `Calc.Repl` loop thin (accumulate lines; ask "complete?"), keeps the logic
   unit-testable in isolation, and respects the `Calc.Core` zero-I/O boundary
   (string in → enum out, no console/filesystem).

2. **Detection is token-based, not a trial-parse.** A trial-parse ("did
   `ParseProgram` throw?") cannot distinguish *recoverable* incompleteness ("more
   input would fix this", e.g. `2 +`) from a *genuine* error (`2 ) 3`). The
   classifier inspects the token stream directly: it counts bracket depth and
   examines the last significant token. This is exactly the spec's §8.3 list and
   gives precise control over which states continue vs. submit-and-let-the-parser-
   error.

3. **Blank-line semantics depend on the trigger (the key edge case).** The task
   carries an apparent conflict: behavior 2 says an indented `let` body is
   collected *until a blank line at the outer level ends input* (blank = **submit**),
   while behavior 6 says an empty line at the continuation prompt **cancels**. The
   spec resolves this: a multi-line function body follows the off-side rule
   (`calc-unified-spec.md` §8) where a blank line at the outer indentation closes
   the block, whereas the bracket/operator/`if` continuations (§8.3 / §9 multiline)
   are mid-expression and a blank line abandons them. **Decision:** the loop tracks
   *why* it is continuing. When the buffer is in the **indented-body** state
   (`let NAME PARAMS =` opened a block and ≥1 indented body line has been read), a
   blank line **submits** the accumulated buffer. In every other continuation state,
   a blank line **cancels** (discards the buffer, returns to the main prompt).
   This makes the observable `let f x =\n    x * 2\n\nf 5\n` print `10`:
   the blank submits `let f x =\n    x * 2` (a silent function def), then `f 5`
   evaluates to `10`.

4. **The classifier returns a small enum, not a bool**, so the loop can implement
   decision 3 without re-tokenizing. Verdict values:
   `Complete`, `ContinueExpression` (bracket / `if` / trailing operator / `let =`
   header before any body line / explicit `\`), and `ContinueBody` (indented
   function body in progress). Only `ContinueBody` treats a blank line as submit.

5. **Explicit `\` continuation is stripped from the buffer, not evaluated.** A
   trailing backslash is a *line-continuation* marker (spec §8.3 item 5), not calc
   syntax — the lexer has no `\` token and would reject it. The loop strips a single
   trailing `\` (and the newline it implies) before appending to the buffer, then
   forces another read. The classifier never sees the `\`.

6. **No new NuGet line-editor dependency.** As in P1-022, every observable and
   testable behavior here is driveable via piped stdin and `Console.In.ReadLine()`.
   Arrow-key recall of multiline history is not in the `observable` field and is not
   piped-testable, so it is not advertised. The sanctioned-dependency set is
   unchanged.

7. **History stores one entry per submitted unit.** The accumulated multiline
   buffer is appended to history exactly once, as a single string with embedded
   newlines (spec §8 History: "Multiline entries are stored as a single history
   item"). Cancelled buffers are not recorded.

---

## Implementation Steps

### Step 1: `InputCompleteness` classifier in `Calc.Core` (pure, no I/O)
**Rationale:** Smallest blast radius — a brand-new, self-contained type with no
existing callers. Everything else depends on it, so it is built and unit-tested
first against the lexer it already consumes.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/InputCompleteness.cs` | create | Static classifier: tokenize buffer, return `Completeness` verdict. |
| `src/Calc.Core/Parsing/Completeness.cs` | create | `enum Completeness { Complete, ContinueExpression, ContinueBody }`. |
| `tests/Calc.Core.Tests/Parsing/InputCompletenessTests.cs` | create | `[Theory]` table of buffer → verdict. |

#### New Code

`Completeness.cs`:
```csharp
namespace Calc.Core.Parsing;

/// <summary>
/// The continuation verdict for a REPL input buffer: whether it forms a complete
/// program, or why it is incomplete. Drives the REPL's prompt (main vs. `....>`)
/// and its blank-line handling (submit vs. cancel).
/// </summary>
public enum Completeness
{
    /// <summary>The buffer parses as a complete program; evaluate it now.</summary>
    Complete,

    /// <summary>
    /// The buffer ends mid-expression — an unclosed bracket, a trailing operator,
    /// an `if`/`then` without `else`, a `let ... =` header before any body line,
    /// or an explicit trailing backslash. A blank line here cancels the input.
    /// </summary>
    ContinueExpression,

    /// <summary>
    /// The buffer has opened an indented function body and is collecting its lines
    /// (off-side rule, spec §8). A blank line at the outer level submits the buffer.
    /// </summary>
    ContinueBody,
}
```

`InputCompleteness.cs`:
```csharp
using Calc.Core.Lexing;

namespace Calc.Core.Parsing;

/// <summary>
/// Classifies whether a REPL input buffer is a complete program or needs more
/// input, by inspecting its token stream (spec §8.3). Pure: string in, verdict
/// out — no I/O, so it is safe inside the <see cref="Calc.Core"/> boundary and
/// unit-testable in isolation. An explicit trailing backslash is handled by the
/// caller (stripped before classification); this type never sees one.
/// </summary>
public static class InputCompleteness
{
    /// <summary>
    /// Returns the continuation verdict for <paramref name="buffer"/>.
    /// </summary>
    /// <param name="buffer">The accumulated REPL input so far.</param>
    /// <returns>
    /// <see cref="Completeness.Complete"/> when the buffer forms a whole program;
    /// otherwise the reason it is incomplete.
    /// </returns>
    public static Completeness Classify(string buffer)
    {
        // A lexer error on a partial buffer (e.g. an unterminated literal) is not a
        // continuation trigger here — let the evaluator surface it on submit. We
        // only treat the *structural* incomplete states below as continuations.
        IReadOnlyList<Token> tokens;
        try
        {
            tokens = new Lexer(buffer).Tokenize();
        }
        catch (Errors.CalcError)
        {
            return Completeness.Complete; // submit; the real error is reported on eval
        }

        // 1. Unbalanced parentheses → continue (the open bracket is still pending).
        var depth = 0;
        foreach (var t in tokens)
        {
            if (t.Kind == TokenKind.LParen) depth++;
            else if (t.Kind == TokenKind.RParen) depth--;
        }
        if (depth > 0) return Completeness.ContinueExpression;

        // 2. An open indented body (off-side rule): an INDENT with no matching DEDENT
        //    means a function body is still being collected. The lexer flushes all
        //    DEDENTs at EOF, so a *balanced* body looks complete — to detect an
        //    *in-progress* body we re-derive from the header: the program contains a
        //    `let NAME PARAMS =` whose body block is still open. See IsBodyOpen below.
        if (IsBodyOpen(tokens)) return Completeness.ContinueBody;

        // 3. Last significant token (ignoring trailing Newline/Dedent/Eof) drives the
        //    remaining triggers: trailing operator, `=` after a let header, dangling
        //    `if`/`then`.
        var last = LastSignificant(tokens);
        if (last is { } k && IsContinuationTail(k, tokens))
        {
            return Completeness.ContinueExpression;
        }

        return Completeness.Complete;
    }

    // … helpers: LastSignificant, IsContinuationTail (trailing binary/unary op,
    //   trailing Equals that belongs to a `let`, an `if` whose `else` is missing),
    //   IsBodyOpen (a `let NAME ident+ =` header followed by ≥1 newline whose body
    //   has not yet dedented back to column 0 *and* the last source line is non-blank).
}
```

**Design notes captured for `/execute`:**
- *Trailing-operator set:* `Plus Minus Star Slash Caret Percent Less LessEqual
  Greater GreaterEqual EqualEqual BangEqual AmpAmp PipePipe Bang Equals`. A trailing
  `Equals` is a continuation only when the statement is a `let` header (`let x =`);
  the lexer cannot produce a bare top-level `=` otherwise, so in practice any
  trailing `Equals` is a let header → `ContinueExpression` (becomes `ContinueBody`
  once an indented line follows).
- *`if` without `else`:* scan the token stream; if the count of `If` tokens exceeds
  the count of `Else` tokens **and** the buffer is otherwise balanced, the
  conditional is dangling → `ContinueExpression`. (`then` alone is also incomplete;
  covered by the same If/Else imbalance check plus a trailing-`Then` check.)
- *`ContinueBody` vs `ContinueExpression` for the let header:* `let f x =` with no
  following line is `ContinueExpression` (trailing `=`); once the next line is
  indented deeper, the off-side rule has opened a block → `ContinueBody`. The loop
  uses the distinction only for blank-line handling.
- *Multiple statements:* `1 + 2; 3 +` — the trailing `+` still triggers continuation
  because `LastSignificant` looks at the final token regardless of separators.

#### Tests to Write FIRST (RED phase)

```csharp
using Calc.Core.Parsing;

public class InputCompletenessTests
{
    [Theory]
    // complete
    [InlineData("2 + 2", Completeness.Complete)]
    [InlineData("(1 + 2)", Completeness.Complete)]
    [InlineData("if true then 1 else 2", Completeness.Complete)]
    [InlineData("let x = 5", Completeness.Complete)]            // value let: '=' then expr present
    [InlineData("1 + 2; 3 + 4", Completeness.Complete)]
    // continue: unclosed bracket
    [InlineData("(1 +", Completeness.ContinueExpression)]
    [InlineData("(1 + 2", Completeness.ContinueExpression)]
    [InlineData("((1)", Completeness.ContinueExpression)]
    // continue: trailing operator
    [InlineData("2 +", Completeness.ContinueExpression)]
    [InlineData("3 *", Completeness.ContinueExpression)]
    [InlineData("true &&", Completeness.ContinueExpression)]
    // continue: let header (trailing '=')
    [InlineData("let f x =", Completeness.ContinueExpression)]
    // continue: if without else
    [InlineData("if x > 0 then 1", Completeness.ContinueExpression)]
    [InlineData("if x > 0", Completeness.ContinueExpression)]   // missing 'then' too
    public void Classify_ReturnsExpectedVerdict(string buffer, Completeness expected)
    {
        Assert.Equal(expected, InputCompleteness.Classify(buffer));
    }

    [Fact]
    public void Classify_IndentedBodyInProgress_ReturnsContinueBody()
    {
        // header + one indented body line, no closing dedent line yet.
        Assert.Equal(Completeness.ContinueBody,
            InputCompleteness.Classify("let f x =\n    x * 2"));
    }

    [Fact]
    public void Classify_ClosedExtraParen_IsComplete_NotContinuation()
    {
        // 2 ) 3 is a genuine parse error, NOT recoverable — depth never goes positive.
        Assert.Equal(Completeness.Complete, InputCompleteness.Classify("2 ) 3"));
    }
}
```

#### Impact on Existing Tests
- None. New types with no existing callers.

---

### Step 2: Multiline accumulation loop in `ReplEngine`
**Rationale:** Depends on Step 1's classifier. It rewrites the single-line read in
`ReplEngine.Run` into a read-until-complete accumulator, but keeps the existing
evaluate/print/history/EOF contract byte-identical for the single-line case (so all
P1-022 tests still pass).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplEngine.cs` | modify | Add `ContinuationPrompt`; extract a `ReadUnit()` accumulator; route blank-line submit/cancel by verdict. |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modify | Add multiline-continuation, backslash, and cancel tests. |

#### Current Code (`ReplEngine.Run`, lines 31–62)
```csharp
    /// <summary>Runs the loop until EOF. Returns process exit code 0.</summary>
    public int Run()
    {
        var session = new Session();
        while (true)
        {
            _output.Write(Prompt);
            _output.Flush();

            var line = _input.ReadLine();
            if (line is null)
            {
                _output.WriteLine();   // tidy newline after the dangling prompt at EOF
                return 0;              // EOF / Ctrl-D → clean exit
            }

            if (!string.IsNullOrWhiteSpace(line))
            {
                _history.Append(line); // persist non-blank inputs only
            }

            var result = session.Evaluate(line);
            if (result.Error is { } err)
            {
                _error.WriteLine(ErrorFormatter.Format(err));
            }
            else if (result.Output.Length > 0)
            {
                _output.WriteLine(result.Output);
            }
        }
    }
```

#### New Code (shape; final details in `/execute`)
```csharp
    /// <summary>The continuation prompt shown while collecting incomplete input.</summary>
    public const string ContinuationPrompt = "....> ";

    /// <summary>Runs the loop until EOF. Returns process exit code 0.</summary>
    public int Run()
    {
        var session = new Session();
        while (true)
        {
            var unit = ReadUnit();      // accumulate one complete (possibly multiline) input
            if (unit is null)
            {
                _output.WriteLine();    // tidy newline after the dangling prompt at EOF
                return 0;               // EOF / Ctrl-D → clean exit
            }

            if (unit.Length == 0)
            {
                continue;               // blank line at main prompt or cancelled buffer
            }

            _history.Append(unit);      // one history entry per submitted unit

            var result = session.Evaluate(unit);
            if (result.Error is { } err)
            {
                _error.WriteLine(ErrorFormatter.Format(err));
            }
            else if (result.Output.Length > 0)
            {
                _output.WriteLine(result.Output);
            }
        }
    }

    // Read lines until the accumulated buffer is a complete program. Returns the
    // buffer to evaluate (possibly multiline, never including a trailing '\'),
    // the empty string for a blank line at the main prompt or a cancelled buffer,
    // or null at EOF. The first line is read at the main Prompt; subsequent lines
    // at ContinuationPrompt.
    private string? ReadUnit()
    {
        var buffer = new System.Text.StringBuilder();
        var first = true;

        while (true)
        {
            _output.Write(first ? Prompt : ContinuationPrompt);
            _output.Flush();

            var line = _input.ReadLine();
            if (line is null)
            {
                // EOF: at the main prompt with nothing buffered → end the loop.
                // EOF mid-continuation → submit what we have (best effort; the
                // evaluator reports any parse error).
                if (first) return null;
                return buffer.ToString();
            }

            // Explicit backslash continuation: strip a single trailing '\' and force
            // another read regardless of completeness (spec §8.3 item 5).
            var forced = line.EndsWith('\\');
            if (forced) line = line[..^1];

            var blank = string.IsNullOrWhiteSpace(line);

            if (first)
            {
                if (blank && !forced) return string.Empty; // blank at main prompt → ignore
                buffer.Append(line);
                first = false;
            }
            else
            {
                // Blank line while continuing: submit for ContinueBody, cancel otherwise.
                if (blank && !forced)
                {
                    return _lastVerdict == Completeness.ContinueBody
                        ? buffer.ToString()
                        : string.Empty;        // cancel
                }
                buffer.Append('\n').Append(line);
            }

            if (forced) continue;              // '\' forces another line, skip the check

            _lastVerdict = InputCompleteness.Classify(buffer.ToString());
            if (_lastVerdict == Completeness.Complete)
            {
                return buffer.ToString();
            }
        }
    }
```

*(`_lastVerdict` is a local in the final version — shown as a field-style name here
for readability; `/execute` keeps it a local passed through the loop.)*

#### Tests to Write FIRST (RED phase)
```csharp
    [Fact]
    public void Run_UnclosedParen_ContinuesThenEvaluates()
    {
        var (output, _, code, _) = Run("(1 +\n2)\n");
        Assert.Equal(0, code);
        Assert.Contains(ReplEngine.ContinuationPrompt, output); // '....>' was shown
        Assert.Contains("3", output);
    }

    [Fact]
    public void Run_LetHeaderThenBody_BlankLineSubmits()
    {
        var (output, _, code, _) = Run("let f x =\n    x * 2\n\nf 5\n");
        Assert.Equal(0, code);
        Assert.Contains("10", output);
    }

    [Fact]
    public void Run_TrailingOperator_Continues()
    {
        var (output, _, _, _) = Run("2 +\n3\n");
        Assert.Contains("5", output);
    }

    [Fact]
    public void Run_TrailingBackslash_ForcesContinuation()
    {
        var (output, _, _, _) = Run("2 + \\\n3\n");
        Assert.Contains("5", output);
    }

    [Fact]
    public void Run_EmptyLineAtContinuation_CancelsExpression()
    {
        // '(1 +' opens a continuation; the blank cancels it; '4' then evaluates alone.
        var (output, error, code, _) = Run("(1 +\n\n4\n");
        Assert.Equal(0, code);
        Assert.Contains("4", output);
        Assert.DoesNotContain("Error", error); // cancelled buffer is never evaluated
    }

    [Fact]
    public void Run_MultilineUnit_StoredAsSingleHistoryEntry()
    {
        var (_, _, _, history) = Run("(1 +\n2)\n");
        Assert.Single(history);
        Assert.Equal("(1 +\n2)", history[0]);
    }
```

#### Impact on Existing Tests
- `ReplEngineTests.Run_EachLineIsPromptPrefixed` — still passes (main `Prompt` is
  still written for the first line of every unit).
- `ReplEngineTests.Run_NonBlankInputsAppendedToHistory_BlanksSkipped` — still passes:
  each single-line input is one unit → one history entry; blank lines at the main
  prompt return `string.Empty` and are skipped. Verify the exact assertion still
  holds (`"2 + 3"`, `"let x = 1"`).
- `ReplEngineTests.Run_*` (ans, let, error-continues, EOF) — unaffected: a complete
  single line classifies `Complete` on the first pass, so `ReadUnit` returns it
  immediately, preserving the old behavior.
- `CliTests.Cli_Repl_*` (P1-022 integration) — unaffected for the same reason.

---

### Step 3: REPL help text + CLI integration + smoke
**Rationale:** Last — it documents and end-to-end-verifies behavior that only
exists once Steps 1–2 land. Smallest risk, depends on everything above.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Extend `HelpText()` REPL paragraph to document `....>`, backslash continuation, and blank-line cancel. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a scripted multiline `--repl` session test (the observable). |
| `smoke/run.sh` | modify | Add a P1-023 piped multiline smoke assertion. |

#### Current Code (`Program.cs`, REPL help paragraph, lines 135–138)
```csharp
    REPL: run `calc --repl` (or just `calc` in a terminal) to evaluate expressions
    interactively. `let` bindings and `ans` persist across lines; errors are printed
    and the session continues. Press Ctrl-D (EOF) to exit. Input history is saved to
    $XDG_STATE_HOME/calc/history.
```

#### New Code
```csharp
    REPL: run `calc --repl` (or just `calc` in a terminal) to evaluate expressions
    interactively. `let` bindings and `ans` persist across lines; errors are printed
    and the session continues. Press Ctrl-D (EOF) to exit. Input history is saved to
    $XDG_STATE_HOME/calc/history.

    Multiline input: when a line is incomplete — an unclosed '(', a 'let name … ='
    header, an 'if … then …' without 'else', or a trailing operator — the prompt
    changes to '....>' and reading continues. End a trailing '\' forces the next
    line even when the line is complete. Inside an indented function body, a blank
    line submits the block; at any other '....>' prompt a blank line cancels the
    input and returns to the main prompt. A multiline entry is one history item.
```
*(Wording tightened in `/execute`; the load-bearing tokens for the test are
`....>`, `cancel`, and `Multiline`.)*

#### Tests to Write FIRST (RED phase)
```csharp
    [Fact]
    public void Cli_Repl_MultilineContinuation_PrintsResultExit0()
    {
        // The task observable: a let header + indented body, blank submits, then f 5.
        var result = RunCliWithStdin("let f x =\n    x * 2\n\nf 5\n", "--repl");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("10", result.Stdout);
        Assert.Contains("....>", result.Stdout);   // continuation prompt was shown
    }

    [Fact]
    public void Cli_Repl_UnclosedParenAcrossLines_PrintsResultExit0()
    {
        var result = RunCliWithStdin("(1 +\n2)\n", "--repl");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("3", result.Stdout);
    }

    [Fact]
    public void Cli_Help_DocumentsMultilineContinuation()
    {
        var result = RunCli("--help");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("....>", result.Stdout);
    }
```

#### Impact on Existing Tests
- `CliTests.Cli_Help_*` — still pass; help text only grows.
- All other `CliTests` — unaffected.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/Parsing/InputCompletenessTests.cs` | (new theory + facts) | new | write first (RED) |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | `Run_NonBlankInputsAppendedToHistory_BlanksSkipped` | verify | re-confirm single-line units still 1 entry each |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | `Run_EachLineIsPromptPrefixed`, `Run_*` (ans/let/error/eof) | none | should pass unchanged |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | (new continuation/backslash/cancel/history facts) | new | write first (RED) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Repl_*` (P1-022) | none | should pass unchanged |
| `tests/Calc.Integration.Tests/CliTests.cs` | (new multiline `--repl` + help facts) | new | write first (RED) |
| `tests/Calc.Golden.Tests/*` | — | none | no `#=>` examples added by this slice |

---

## Risks and Edge Cases

- **Risk: blank-line behavior conflict (behaviors 2 vs 6).** → **Mitigation:**
  resolved by Decision 3 — `ContinueBody` blank = submit, every other continuation
  blank = cancel. The `InputCompleteness` enum carries the distinction so the loop
  never guesses.
- **Edge case: genuine parse error vs. recoverable incompleteness.** `2 ) 3` (extra
  close paren) must **not** continue forever. → **Handling:** bracket depth only
  triggers continuation when `depth > 0`; a negative/zero depth is `Complete` and
  the evaluator reports the real parse error (exit path unchanged).
- **Edge case: lexer error on a partial buffer** (e.g. an unterminated construct the
  lexer rejects). → **Handling:** `Classify` catches `CalcError` from the lexer and
  returns `Complete`, so the buffer is submitted and the real error surfaces on
  evaluation — we never loop forever on un-lexable input.
- **Edge case: EOF mid-continuation.** Piped input that ends while a buffer is open
  (e.g. `(1 +` then EOF). → **Handling:** `ReadUnit` submits the partial buffer on
  EOF (the evaluator emits the parse error, session continues to the natural EOF
  exit 0). Keeps the loop from hanging and matches "errors never end the loop".
- **Edge case: backslash on an already-complete line** (`2 + 3 \`). → **Handling:**
  `forced` short-circuits the completeness check and forces another read, so the
  next line is appended even though `2 + 3` alone is `Complete` (spec §8.3 item 5).
- **Edge case: trailing `\` then EOF.** → **Handling:** the next `ReadLine` returns
  null; `ReadUnit` submits the buffer-so-far (with the `\` already stripped).
- **Edge case: `if … then …` dangling vs. nested `if`.** `if a then if b then 1`
  has two `If` and zero `Else` → continue; once both `else` arrive it is `Complete`.
  → **Handling:** If/Else count imbalance, evaluated only when brackets are balanced.
- **Risk: regressing P1-022 single-line behavior.** → **Mitigation:** a `Complete`
  first line returns from `ReadUnit` on the first pass, so the evaluate/print/history
  path is byte-identical; the full P1-022 `ReplEngineTests` and `Cli_Repl_*` suites
  are the regression guard and must stay green.
- **Boundary: `Calc.Core` stays I/O-free.** → **Mitigation:** `InputCompleteness`
  takes a `string` and returns an enum; no `Console`, no streams. All reading stays
  in `Calc.Repl`.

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
printf 'let f x =\n    x * 2\n\nf 5\n' | dotnet run --project src/Calc.Cli -- --repl   # prints 10
printf '(1 +\n2)\n' | dotnet run --project src/Calc.Cli -- --repl                      # prints 3
```
