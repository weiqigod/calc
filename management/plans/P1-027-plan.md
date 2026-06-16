# Implementation Plan: P1-027

## Overview
Finalize the `Calc.Cli` argument dispatch so that **piped (non-TTY) stdin is read and
evaluated as a single script** (the `-f -` semantics: one program, one shared scope,
not line-by-line), with outcomes mapped to exit codes 0 (success) / 2 (parse error) /
3 (runtime error). The `--repl` flag (from P1-022) continues to force the interactive
REPL even when stdin is piped. This closes the `cli_core` capability for Phase 1.

## Task Details
- **ID:** P1-027
- **Title:** CLI stdin piping as script, exit codes 0/2/3
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-020 | Multi-line function bodies, nested defs, call-frame errors | done |
| P1-022 | Interactive REPL loop (`--repl`) | done |

## Architectural Decisions

These resolve the open questions in the task; rationale is recorded here so `/execute`
does not re-litigate them.

1. **Piped stdin is evaluated through `Interpreter.TryRun`, not `Session`.**
   The spec (§3, line 121) is explicit: "Multi-line piped input is evaluated as a
   **complete script, not line-by-line**." `Interpreter.TryRun` already lexes/parses/
   evaluates the *entire* source string as one program in a single shared scope and
   returns a `RunResult(Output, Error)` — byte-identical to the `-e` path. `Session`
   is the REPL's *line-by-line* seam and is the wrong tool here. Reusing
   `Interpreter.TryRun` also means the stdin path inherits the exact same exit-code
   mapping already proven for `-e` (parse → 2, anything else → 3), with zero new
   error-classification logic.

2. **Exit-code mapping is shared with `-e` by extracting a helper.**
   `EvaluateExpression` already contains the canonical mapping
   (`error.Kind == ErrorKind.Parse ? 2 : 3`, success → 0, output printed to stdout).
   Rather than duplicate it, extract a private `RunSource(string source)` that both
   `-e` and the new stdin path call. Smallest possible blast radius; one source of
   truth for the 0/2/3 contract.

3. **`--repl` already forces the REPL on non-TTY stdin — no production change needed.**
   `Program.cs` line 31–34 dispatches `args[0] == "--repl"` to `RunRepl()`
   unconditionally; it never consults `Console.IsInputRedirected`. P1-022 already
   proved this with piped-stdin integration tests (`Cli_Repl_PipedSession_*`). This
   task only needs a *confirming* integration test for the observable
   (`calc --repl < /dev/null` starts then exits the REPL) — behavior already holds.

4. **The no-args branch flips from "print help" to "read stdin as script" when piped.**
   Today: `Console.IsInputRedirected ? PrintHelp() : RunRepl()`. The
   `IsInputRedirected ? PrintHelp()` half was an explicit placeholder
   ("Full stdin-as-script semantics land in P1-027", line 17). New behavior:
   - stdin **is** a TTY (not redirected) → `RunRepl()` (unchanged).
   - stdin **is** redirected (piped, `<file`, heredoc, `/dev/null`) → read all of
     stdin and run it as a script via the shared `RunSource` helper.

5. **Empty piped stdin prints nothing and exits 0.**
   `calc < /dev/null` reads `""`; `Interpreter.Run` already returns the empty string
   for whitespace-only input, so `RunSource("")` prints nothing and returns 0. This is
   consistent with `calc -e ""` (covered by `Cli_EmptyExpression_PrintsNothingExit0`).
   No special-casing required — but an integration test will lock it.

6. **No `Calc.Core` change; no new I/O dependency anywhere.**
   All I/O (reading `Console.In`) stays in `Calc.Cli`, which already owns the console.
   `Calc.Core` is untouched, preserving its zero-I/O boundary. No new packages.

7. **`-f -` and exit codes 4/5/130 stay out of scope.**
   The task scope and spec §21 are explicit that `-f` file loading and codes 4/5/130
   are Phase 4. We implement only the *implicit* stdin-as-script path (no `-f -` flag
   surface yet) and codes 0/2/3. The help text describes stdin behavior without
   advertising a `-f -` flag that does not exist yet (the "features are invisible
   until built" rule from the development philosophy).

## Implementation Steps

### Step 1: Extract the shared `RunSource` exit-code helper (pure refactor, RED-safe)
**Rationale:** Smallest blast radius first. Before adding the stdin path, factor the
0/2/3 mapping out of `EvaluateExpression` so there is exactly one implementation of the
exit-code contract. This is a behaviour-preserving refactor — every existing `-e`
integration test must stay green with no edits, which is the regression guard for the
extraction itself.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Extract `RunSource(string)` from `EvaluateExpression`; `-e` calls it. |

#### Current Code
```csharp
static int EvaluateExpression(string source)
{
    var result = Interpreter.TryRun(source);
    if (result.Error is { } error)
    {
        Console.Error.WriteLine(ErrorFormatter.Format(error));
        return error.Kind == ErrorKind.Parse ? 2 : 3;
    }

    if (result.Output.Length > 0)
    {
        Console.Out.WriteLine(result.Output);
    }

    return 0;
}
```

#### New Code
```csharp
static int EvaluateExpression(string source) => RunSource(source);

// Run a complete source program through the shared pipeline and map the outcome
// to an exit code: 0 success, 2 parse error, 3 any other runtime error.
// Output (one result per line) goes to stdout; a modelled error goes to stderr.
// This is the single source of truth for the 0/2/3 contract, shared by `-e`
// and piped-stdin (`-f -` semantics, spec section 3).
static int RunSource(string source)
{
    var result = Interpreter.TryRun(source);
    if (result.Error is { } error)
    {
        Console.Error.WriteLine(ErrorFormatter.Format(error));
        return error.Kind == ErrorKind.Parse ? 2 : 3;
    }

    if (result.Output.Length > 0)
    {
        Console.Out.WriteLine(result.Output);
    }

    return 0;
}
```

#### Tests to Write FIRST (RED phase)
No *new* test for this step — the extraction is covered by the entire existing `-e`
integration and golden suite (e.g. `Cli_EvalExpression_PrintsResultExit0`,
`Cli_ParseError_WritesStderrExit2`, `Cli_DivisionByZero_WritesStderrExit3`). They must
remain green unchanged. (Per the completeness contract, the behaviour tests that lock
this helper land with Step 2, where they exercise it via the new stdin path.)

#### Impact on Existing Tests
- No existing tests affected — behaviour is identical; `EvaluateExpression` simply
  delegates.

---

### Step 2: Read piped (non-TTY) stdin as a script in the no-args branch
**Rationale:** This is the task's core behaviour. It depends on Step 1's helper, so it
comes second. It is the only production change with observable effect.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | No-args branch: piped stdin → read-all + `RunSource`; TTY → `RunRepl`. Add `RunStdinScript()`. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add piped-stdin integration tests (script eval, exit codes 0/2/3, `--repl` forcing, empty stdin). |

#### Current Code
```csharp
// Guard: no-args dispatch first (avoids args[0] IndexOutOfRange below).
if (args.Length == 0)
{
    // Bare `calc`: open the REPL at an interactive terminal; otherwise
    // (stdin redirected/closed in a test harness) print help.
    // Full stdin-as-script semantics land in P1-027.
    return Console.IsInputRedirected ? PrintHelp() : RunRepl();
}
```

#### New Code
```csharp
// Guard: no-args dispatch first (avoids args[0] IndexOutOfRange below).
if (args.Length == 0)
{
    // Bare `calc`: at an interactive terminal, open the REPL. When stdin is
    // redirected (a pipe, `<file`, or heredoc), treat the piped input as a
    // script — equivalent to `-f -` (spec section 3): the whole stream is one
    // program, evaluated in a single shared scope, not line-by-line.
    return Console.IsInputRedirected ? RunStdinScript() : RunRepl();
}
```

Plus a new helper:
```csharp
// Read all of stdin and evaluate it as a single script (the `-f -` / piped-input
// semantics, spec section 3). Outcome maps to 0/2/3 via the shared RunSource.
static int RunStdinScript() => RunSource(Console.In.ReadToEnd());
```

#### Tests to Write FIRST (RED phase)
Add to `CliTests.cs`. The harness already has `RunCliWithStdin(stdin, params args)`
(used by the P1-022 `--repl` tests); call it with **no** args to exercise the
piped-script path.

```csharp
// --- P1-027: piped stdin as a script (exit codes 0/2/3) ---

[Fact]
public void Cli_PipedScript_SingleExpression_PrintsResultExit0()
{
    var result = RunCliWithStdin("sqrt(144)\n");          // no args → stdin is the script
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("12", result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_PipedScript_MultiLineSharedScope_PrintsResultExit0()
{
    // `let x = 5` then `x^2`: one program, shared scope → 25 (NOT line-by-line).
    var result = RunCliWithStdin("let x = 5\nx^2\n");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("25", result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_PipedScript_LetIsSilentExpressionPrints()
{
    // Behavior: bare expressions print, `let` lines are silent.
    var result = RunCliWithStdin("let x = 5\nx + 1\n");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("6", result.Stdout.Trim());            // only the expression's result
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_PipedScript_MultipleExpressions_OneResultPerLineExit0()
{
    var result = RunCliWithStdin("1 + 1\n2 + 2\n");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("2\n4", result.Stdout.Replace("\r\n", "\n").Trim());
}

[Fact]
public void Cli_PipedScript_ParseError_WritesStderrExit2()
{
    var result = RunCliWithStdin("2 +\n");
    Assert.Equal(2, result.ExitCode);
    Assert.Contains("Error[parse]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_PipedScript_RuntimeError_WritesStderrExit3()
{
    var result = RunCliWithStdin("1 / 0\n");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[division-by-zero]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_PipedScript_EmptyStdin_PrintsNothingExit0()
{
    var result = RunCliWithStdin("");                    // e.g. `calc < /dev/null`
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(string.Empty, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_Repl_ForcedOnPipedStdin_StartsAndExitsZero()
{
    // `--repl` forces interactive mode even though stdin is not a TTY.
    var result = RunCliWithStdin("", "--repl");          // immediate EOF
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("calc(rad, p=12)>", result.Stdout);  // REPL prompt was printed
}
```

#### Impact on Existing Tests
- `Cli_NoArgs_PrintsHelpExit0` (`RunCli()` with no args, no stdin redirected by the
  harness) — **needs review.** `RunCli` (the non-stdin harness) does **not** set
  `RedirectStandardInput`, so the child inherits the test runner's stdin. Under
  `dotnet test`, that inherited stdin is typically **redirected/closed**, which means
  `Console.IsInputRedirected` is `true` and the new branch will now try
  `Console.In.ReadToEnd()` → returns `""` → prints nothing, exit 0. That **breaks**
  the existing assertion `Assert.Contains("-e", result.Stdout)`.
  **Resolution:** retarget this test to assert the new piped-empty-stdin behaviour
  (nothing printed, exit 0) and rename it to `Cli_NoArgs_NonTty_PrintsNothingExit0`,
  OR keep an explicit help path. **Decision:** the no-args + redirected-stdin case is
  now genuinely "empty piped script", so update the existing test to assert
  `ExitCode == 0` and empty stdout (it becomes equivalent to
  `Cli_PipedScript_EmptyStdin_PrintsNothingExit0`). Help is still reachable and tested
  via `--help`/`-h` (`Cli_Help_AdvertisesEFlag`), so help coverage is not lost.
  The `/execute` step must confirm `Console.IsInputRedirected` is `true` under the test
  harness empirically (a one-line probe) before finalising; if it is somehow a TTY,
  the original assertion still holds and no change is needed.

---

### Step 3: Update help text and the smoke test
**Rationale:** Documentation and end-to-end smoke must reflect the new surface. Last,
because it has no behavioural risk and depends on Steps 1–2 being settled.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | `HelpText()`: document stdin piping and exit codes 0/2/3. |
| `smoke/run.sh` | modify | Add piped-script smoke assertions (`echo "sqrt(144)" \| calc` → 12; multi-line → 25). |
| `CHANGELOG.md` | modify | Add a P1-027 entry under `[Unreleased] > Added`. |

#### Current Code (HelpText, the Usage block + closing lines)
```
    Usage:
      calc -e <expression>    Evaluate <expression> and print the result
      calc --repl             Start the interactive REPL (reads expressions until EOF)
      calc                    Start the REPL at an interactive terminal
      calc --help, -h         Show this help
```

#### New Code (add a stdin line + an exit-codes note)
```
    Usage:
      calc -e <expression>    Evaluate <expression> and print the result
      calc --repl             Start the interactive REPL (reads expressions until EOF)
      calc                    Start the REPL at an interactive terminal
      echo "..." | calc       Evaluate piped stdin as a script (one shared scope)
      calc --help, -h         Show this help
```
And append near the REPL paragraph:
```
    Piped input: when stdin is not a terminal (a pipe, '<file', or heredoc), the
    whole stream is evaluated as one script in a shared scope — e.g.
    'echo "sqrt(144)" | calc' prints 12 and 'printf "let x=5\nx^2\n" | calc' prints 25.
    Use '--repl' to force the interactive REPL even when stdin is piped.

    Exit codes: 0 success, 2 parse error, 3 runtime error.
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Cli_Help_DocumentsStdinPipingAndExitCodes()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("| calc", result.Stdout);      // stdin-piping usage line
    Assert.Contains("Exit codes", result.Stdout);  // exit-code documentation
}
```

#### Impact on Existing Tests
- `Cli_Help_AdvertisesEFlag` (asserts help contains `-e`) — unaffected; the `-e` line
  stays. New text is additive.

#### Smoke additions (`smoke/run.sh`)
```bash
# P1-027: piped stdin as a script
check "stdin: echo sqrt(144) | calc" "12" \
  "$(echo 'sqrt(144)' | dotnet run --project "${CLI_PROJECT}" --no-build | tr -d '[:space:]')"
check "stdin: multi-line let then x^2" "25" \
  "$(printf 'let x = 5\nx^2\n' | dotnet run --project "${CLI_PROJECT}" --no-build | tr -d '[:space:]')"
```

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_NoArgs_PrintsHelpExit0` | breaks (no-args + redirected stdin now = empty script) | retarget to assert empty stdout + exit 0; rename `Cli_NoArgs_NonTty_PrintsNothingExit0` |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_PipedScript_*` (7 new) | new | add (RED first) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Repl_ForcedOnPipedStdin_StartsAndExitsZero` (new) | new | add (RED first) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Help_DocumentsStdinPipingAndExitCodes` (new) | new | add (RED first) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Help_AdvertisesEFlag` | none | — |
| `tests/Calc.Integration.Tests/CliTests.cs` | all `-e` tests | none (refactor is behaviour-preserving) | — |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | all | none (ReplEngine untouched) | — |
| `tests/Calc.Golden.Tests/SpecGoldenTests.cs` | all | none (`Interpreter.Run` untouched) | — |

## Risks and Edge Cases
- **Risk: `Console.IsInputRedirected` is `true` under the `dotnet test` harness for
  the existing no-args test.** → **Mitigation:** explicitly retarget
  `Cli_NoArgs_PrintsHelpExit0` to the new empty-script behaviour (documented in Step 2)
  and verify the harness's redirect state empirically during `/execute` before locking
  the assertion. Help text remains covered by `--help`/`-h` tests.
- **Edge case: empty piped stdin (`calc < /dev/null`).** → **Handling:** `ReadToEnd()`
  returns `""`; `Interpreter.Run("")` returns `""`; prints nothing, exit 0. Locked by
  `Cli_PipedScript_EmptyStdin_PrintsNothingExit0`.
- **Edge case: piped script with a trailing newline / CRLF.** → **Handling:** the
  lexer already treats newlines as statement separators (proven by existing
  `Cli_NewlineSeparator_PrintsBothResults`); CRLF is handled by the existing lexer.
  No new handling needed; the multi-line piped tests cover this.
- **Edge case: division-by-zero / undefined / domain errors in a piped script.** →
  **Handling:** all flow through `Interpreter.TryRun` → non-`Parse` `ErrorKind` →
  exit 3, identical to `-e`. Locked by `Cli_PipedScript_RuntimeError_WritesStderrExit3`.
- **Edge case: parse error mid-script.** → **Handling:** `Interpreter.Run` parses the
  *whole* program before evaluating, so a parse error anywhere aborts with exit 2 and
  nothing printed — fail-fast (spec §1170). Locked by
  `Cli_PipedScript_ParseError_WritesStderrExit2`.
- **Risk: `--repl` regressing to read stdin as a script.** → **Mitigation:** the
  `--repl` branch is checked *before* the no-args branch and never consults
  `IsInputRedirected`; `Cli_Repl_ForcedOnPipedStdin_StartsAndExitsZero` plus the
  pre-existing P1-022 `Cli_Repl_PipedSession_*` tests guard it.
- **Boundary: `Calc.Core` zero-I/O.** → All `Console.In` reads live in `Calc.Cli`;
  `Calc.Core` is not touched. No new package dependency.

## Proposed C# Signatures
```csharp
// src/Calc.Cli/Program.cs  (top-level statements; all static local-ish methods)

// Shared 0/2/3 exit-code mapping for a complete source program (used by -e and stdin).
static int RunSource(string source);

// Read all of stdin and run it as one script (the `-f -` / piped-input semantics).
static int RunStdinScript();

// EvaluateExpression now delegates to RunSource:
static int EvaluateExpression(string source);   // => RunSource(source)
```
No `Calc.Core` signature changes. No new types, packages, or namespaces.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (from the task YAML):
```bash
echo "sqrt(144)" | dotnet run --project src/Calc.Cli                 # prints 12
printf 'let x = 5\nx^2\n' | dotnet run --project src/Calc.Cli        # prints 25
dotnet run --project src/Calc.Cli -- --repl < /dev/null              # REPL starts, then exits (code 0)
```

Authoritative gate before `/verify`:
```bash
./scripts/ci-local.sh
```
