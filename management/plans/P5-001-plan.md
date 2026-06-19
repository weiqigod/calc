# Implementation Plan: P5-001

## Overview
Render the spec §13 / engineering-design §7.2 caret block (echoed source line + a `^` underline) beneath error messages when an error carries a real source location, threading the source text from the CLI and REPL print seams into a new source-aware `ErrorFormatter.Format(error, source)` overload. `Calc.Core` stays I/O-free: the overload receives source as a plain string.

## Task Details
- **ID:** P5-001
- **Title:** Error rendering: caret/underline line and span-length completeness
- **Phase:** P5: Polish and Configuration
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| — | (none) | — |

## Architectural Decisions (resolved open questions)

1. **Full-source-string, not pre-extracted line.** The new overload takes the entire (possibly multi-line) program text and slices line `Span.Line` itself. Every source-bearing caller (`-e`, `-f`, bare stdin, REPL eval) already holds the whole program string, and only the formatter knows `Span.Line`. Slicing inside the formatter avoids duplicating line-extraction in every caller and naturally satisfies behavior 4 (echo the offending line of a multi-line `-f` script, not line 1). This keeps `Calc.Core` I/O-free — `source` is a plain `string`, never a file read.

2. **Caret block is purely additive.** The existing single-arg `Format(CalcError)` keeps byte-for-byte identical output (message → frame → hint). The caret block only appears via the new two-arg overload and only when `Span.Line > 0`. None-span IO errors (file-not-found, unsupported-format) stay on the source-less form — behavior 3 holds automatically.

3. **Ordering: message → source → caret → frame → hint.** Engineering-design §7.2 places `{context line with caret}` directly under the message, before the hint. Behavior 6 mandates the call-frame line still appears between the caret and the hint, so the caret block is inserted *before* the existing frame/hint assembly.

4. **Two-space line prefix + 1-based column.** `SourceSpan` positions are 1-based (confirmed in `SourceSpan.cs` XML docs and verified against the real binary: `1 / 0` → col 3, `5 m + 3 s` → col 5). The echoed source and caret lines both get a `  ` (2-space) prefix to match the existing `  hint:` / `  in function` indentation. Caret indent within that = `Column - 1` spaces; underline width = `Max(1, Length)` so zero-length end-of-input spans still render one `^`.

5. **Defensive fallback.** If `Span.Line` exceeds the number of lines in the supplied source (e.g. REPL continuation collapsed newlines, or a stale span), the helper returns no block and the message renders unchanged — never a crash.

## Implementation Steps

### Step 1: Add source-aware `Format` overload + `CaretBlock` helper in `ErrorFormatter`
**Rationale:** Pure `Calc.Core` change, fully unit-testable in isolation, zero caller impact until wired — smallest blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorFormatter.cs` | modify | Add `public static string Format(CalcError, string)` and `private static string? CaretBlock(SourceSpan, string)`. Refactor to share the message/frame/hint assembly. |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Add the source-aware unit tests (RED first). |

#### Current Code
```csharp
public static string Format(CalcError error)
{
    var span = error.Span;
    var location = span.Line == 0
        ? string.Empty
        : span.Line == 1
            ? $" at col {span.Column}"
            : $" at line {span.Line}, col {span.Column}";
    var separator = span.Line == 0 ? " " : ": ";
    var message = $"Error[{KindToken(error.Kind)}]{location}{separator}{error.Message}";

    var builder = new StringBuilder(message);

    if (error.CallSite is { } frame)
    {
        builder.Append(Environment.NewLine)
               .Append($"  in function '{frame.FunctionName}', called at line {frame.CallLine}");
    }

    if (error.Hint is { } hint)
    {
        builder.Append(Environment.NewLine).Append($"  hint: {hint}");
    }

    return builder.ToString();
}
```

#### New Code
```csharp
public static string Format(CalcError error)
    => Format(error, source: null);

/// <summary>
/// Formats an error including the spec §13 caret block (echoed source line + caret)
/// when the error carries a real location (<see cref="SourceSpan.Line"/> &gt; 0) and
/// <paramref name="source"/> contains that line. Falls back to the source-less form
/// (message, optional call frame, optional hint) for <see cref="SourceSpan.None"/>
/// spans, missing source, or out-of-range lines.
/// </summary>
/// <param name="error">The error to render.</param>
/// <param name="source">The full source text the error was raised from (may be multi-line).</param>
/// <returns>The rendered, user-facing message.</returns>
public static string Format(CalcError error, string source)
    => Format(error, (string?)source);

// Shared core: source == null is the source-less path (back-compat single-arg overload).
private static string Format(CalcError error, string? source)
{
    var span = error.Span;
    var location = span.Line == 0
        ? string.Empty
        : span.Line == 1
            ? $" at col {span.Column}"
            : $" at line {span.Line}, col {span.Column}";
    var separator = span.Line == 0 ? " " : ": ";
    var message = $"Error[{KindToken(error.Kind)}]{location}{separator}{error.Message}";

    var builder = new StringBuilder(message);

    // Caret block (spec §13 / engineering-design §7.2 {context line with caret}) renders
    // immediately under the message, before the call frame and hint.
    if (source is not null && CaretBlock(span, source) is { } caretBlock)
    {
        builder.Append(Environment.NewLine).Append(caretBlock);
    }

    if (error.CallSite is { } frame)
    {
        builder.Append(Environment.NewLine)
               .Append($"  in function '{frame.FunctionName}', called at line {frame.CallLine}");
    }

    if (error.Hint is { } hint)
    {
        builder.Append(Environment.NewLine).Append($"  hint: {hint}");
    }

    return builder.ToString();
}

// Builds the two-line caret block ("  {echoed line}\n  {indent}^^^") for a located
// span, or null when no block applies (None span, line out of range). Positions are
// 1-based; the 2-space prefix mirrors the hint/frame indentation. Length 0 (end-of-input)
// underlines a single character.
private static string? CaretBlock(SourceSpan span, string source)
{
    if (span.Line <= 0 || span.Column < 1)
    {
        return null;
    }

    var lines = source.Replace("\r\n", "\n").Split('\n');
    if (span.Line > lines.Length)
    {
        return null;
    }

    var line = lines[span.Line - 1];
    var indent = new string(' ', span.Column - 1);
    var caret = new string('^', Math.Max(1, span.Length));
    return $"  {line}{Environment.NewLine}  {indent}{caret}";
}
```

#### Tests to Write FIRST (RED phase)
Append to `ErrorFormatterTests` (matching the existing `Environment.NewLine`-concat style):

```csharp
// Behavior 1 — single-line caret under the operator column
[Fact]
public void Format_WithSource_SingleLine_RendersEchoAndCaret()
{
    var error = new CalcError(ErrorKind.UnitMismatch, new SourceSpan(1, 5, 1),
        "cannot add length [L] and time [T]",
        hint: "convert compatible units before adding");
    Assert.Equal(
        "Error[unit-mismatch] at col 5: cannot add length [L] and time [T]"
            + Environment.NewLine + "  5 m + 3 s"
            + Environment.NewLine + "      ^"               // 2 prefix + 4 indent
            + Environment.NewLine + "  hint: convert compatible units before adding",
        ErrorFormatter.Format(error, "5 m + 3 s"));
}

// division-by-zero observable (golden anchor): caret under col 3
[Fact]
public void Format_WithSource_DivByZero_CaretUnderCol3()
{
    var error = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(1, 3, 1),
        "division by zero", hint: "check that the divisor is non-zero");
    Assert.Equal(
        "Error[division-by-zero] at col 3: division by zero"
            + Environment.NewLine + "  1 / 0"
            + Environment.NewLine + "    ^"                  // 2 prefix + 2 indent
            + Environment.NewLine + "  hint: check that the divisor is non-zero",
        ErrorFormatter.Format(error, "1 / 0"));
}

// Behavior 2 — span Length > 1 → repeated carets
[Fact]
public void Format_WithSource_SpanLengthGreaterThanOne_RepeatsCaret()
{
    var error = new CalcError(ErrorKind.UnknownUnit, new SourceSpan(1, 4, 6),
        "unknown unit 'meters'");
    Assert.Equal(
        "Error[unknown-unit] at col 4: unknown unit 'meters'"
            + Environment.NewLine + "  10 meters"
            + Environment.NewLine + "     ^^^^^^",           // 2 prefix + 3 indent, 6 carets
        ErrorFormatter.Format(error, "10 meters"));
}

// Behavior 3 — None span → identical to source-less form, no caret
[Fact]
public void Format_WithSource_NoneSpan_OmitsCaretBlock()
{
    var error = new CalcError(ErrorKind.FileNotFound, SourceSpan.None, "file 'x.calc' not found");
    Assert.Equal(ErrorFormatter.Format(error), ErrorFormatter.Format(error, "anything"));
    Assert.Equal("Error[file-not-found] file 'x.calc' not found",
        ErrorFormatter.Format(error, "anything"));
}

// Behavior 4 — multi-line: echo the OFFENDING line (line 3), not line 1
[Fact]
public void Format_WithSource_MultiLine_EchoesOffendingLine()
{
    var source = "let a = 1\nlet b = 2\nif a then b else 0";
    var error = new CalcError(ErrorKind.Type, new SourceSpan(3, 5, 1), "expected boolean");
    Assert.Equal(
        "Error[type] at line 3, col 5: expected boolean"
            + Environment.NewLine + "  if a then b else 0"
            + Environment.NewLine + "      ^",               // 2 prefix + 4 indent
        ErrorFormatter.Format(error, source));
}

// Behavior 5 — explicit ordering: message, source, caret, hint (covered by div-by-zero test;
// asserted again here for the no-frame case to lock the 4-line layout)
[Fact]
public void Format_WithSource_Ordering_MessageSourceCaretHint()
{
    var error = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(1, 3, 1),
        "division by zero", hint: "check that the divisor is non-zero");
    var lines = ErrorFormatter.Format(error, "1 / 0").Split(Environment.NewLine);
    Assert.Equal(4, lines.Length);
    Assert.StartsWith("Error[division-by-zero]", lines[0]);
    Assert.Equal("  1 / 0", lines[1]);
    Assert.Equal("    ^", lines[2]);
    Assert.StartsWith("  hint:", lines[3]);
}

// Behavior 6 — CallSite frame sits BETWEEN caret and hint
[Fact]
public void Format_WithSource_WithCallSite_FrameBetweenCaretAndHint()
{
    var source = "let f x =\n    let y = x / 0\n    y + 1\nf 5";
    var error = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(2, 15, 1),
        "division by zero", hint: "check that the divisor is non-zero")
    { CallSite = new CallFrame("f", 4) };
    Assert.Equal(
        "Error[division-by-zero] at line 2, col 15: division by zero"
            + Environment.NewLine + "      let y = x / 0"     // 2 prefix + verbatim line
            + Environment.NewLine + "                ^"        // 2 prefix + 14 indent (col 15)
            + Environment.NewLine + "  in function 'f', called at line 4"
            + Environment.NewLine + "  hint: check that the divisor is non-zero",
        ErrorFormatter.Format(error, source));
}

// Edge — span Length 0 (end-of-input parse) → single caret, not zero-width
[Fact]
public void Format_WithSource_ZeroLengthSpan_RendersSingleCaret()
{
    var error = new CalcError(ErrorKind.Parse, new SourceSpan(1, 4, 0), "unexpected end of input");
    Assert.Equal(
        "Error[parse] at col 4: unexpected end of input"
            + Environment.NewLine + "  2 +"
            + Environment.NewLine + "     ^",                 // 2 prefix + 3 indent, one ^
        ErrorFormatter.Format(error, "2 +"));
}

// Edge — line out of range → graceful fallback to source-less form (no caret block)
[Fact]
public void Format_WithSource_LineOutOfRange_FallsBackToSourceLess()
{
    var error = new CalcError(ErrorKind.Runtime, new SourceSpan(5, 1, 1), "x");
    Assert.Equal(ErrorFormatter.Format(error), ErrorFormatter.Format(error, "a\nb"));
}
```

#### Impact on Existing Tests
- No existing `ErrorFormatterTests` test breaks: the single-arg `Format(CalcError)` now delegates to the shared core with `source: null`, preserving exact output (verified against tests at lines 116–191).

### Step 2: Wire the source-aware overload at the CLI text seams
**Rationale:** Turns the Core capability into the two observables; touches only 3 lines, each with `source` already in scope.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Lines 419, 458, 529 — pass the in-scope `source` to `Format`. |

#### Current Code
```csharp
// line 419 (RunSessionText)
Console.Error.WriteLine(ErrorFormatter.Format(err));
// line 458 (RunSessionTextContinue)
foreach (var e in r.Errors) Console.Error.WriteLine(ErrorFormatter.Format(e));
// line 529 (RunSource)
Console.Error.WriteLine(ErrorFormatter.Format(error));
```

#### New Code
```csharp
// line 419 (RunSessionText) — `source` is the method parameter
Console.Error.WriteLine(ErrorFormatter.Format(err, source));
// line 458 (RunSessionTextContinue) — `source` is the method parameter
foreach (var e in r.Errors) Console.Error.WriteLine(ErrorFormatter.Format(e, source));
// line 529 (RunSource) — `source` is the method parameter
Console.Error.WriteLine(ErrorFormatter.Format(error, source));
```

The None-span IO seams (lines 309, 326, 335, 372, 385) keep the single-arg `Format` — they carry `SourceSpan.None`, so behavior 3 (no caret for file-not-found etc.) holds.

#### Impact on Existing Tests
- None broken. None-span IO errors render identically (caret block is null for `Line == 0`). Located errors gain extra stderr lines, but existing integration assertions on error paths use `Assert.Contains("Error[...]", stderr)` (e.g. `Cli_DivisionByZero_WritesStderrExit3`) — additive lines don't break `Contains`. Stdout assertions are unaffected (caret goes to stderr).

### Step 3: Wire the source-aware overload at the REPL eval seam
**Rationale:** Single-line and indented-body REPL errors get carets too (engineering-design §7.2 REPL form); `forEval` is the source text.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplEngine.cs` | modify | Line 104 — pass `forEval!` to `Format`. |
| `src/Calc.Repl/ReplCommands.cs` | modify | Line 108 (`:type EXPR`) — pass `arg` to `Format` for consistency. |

#### Current Code
```csharp
// ReplEngine.cs line 104
_error.WriteLine(ErrorFormatter.Format(err));
// ReplCommands.cs line 108
? CommandOutcome.Fail(ErrorFormatter.Format(error))
```

#### New Code
```csharp
// ReplEngine.cs line 104 — forEval is non-null on the eval path (see comment at lines 95-97)
_error.WriteLine(ErrorFormatter.Format(err, forEval!));
// ReplCommands.cs line 108 — arg is the :type expression text
? CommandOutcome.Fail(ErrorFormatter.Format(error, arg))
```

The `ScriptCommands` load seams (lines 94, 146, 202, 232, 252, 308) stay source-less: their errors are IO/None-span or partial-load IO errors and the seam does not hold per-statement source.

#### Impact on Existing Tests
- None broken. REPL error tests assert `Error[` substrings; additive caret lines don't break them. The out-of-range fallback (Step 1) protects the case where `ReplEngine.NormaliseIfNeeded` collapses a multi-line continuation to a single line so a `Line > 1` span no longer matches `forEval`.

### Step 4: Add golden + integration tests
**Rationale:** Locks the spec §13 caret rendering as an oracle and proves the real binary emits the block on both `-e` and a multi-line `-f` script (DoD requirements).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/CaretRenderGoldenTests.cs` | create | Lock the two spec §13 anchor examples + the multi-line call-frame example via `Format(error, source)`. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add real-binary caret tests for `-e` and a multi-line `-f` script. |
| `testdata/divzero-body.calc` | create | Fixture for the multi-line `-f` integration test. |

#### Golden test (code-based, mirrors `DataImportErrorGoldenTests`)
```csharp
[Fact]
public void Golden_UnitMismatch_CaretBlock()
{
    var error = new CalcError(ErrorKind.UnitMismatch, new SourceSpan(1, 5, 1),
        "cannot add length [L] and time [T]",
        hint: "convert compatible units before adding");
    Assert.Equal(
        "Error[unit-mismatch] at col 5: cannot add length [L] and time [T]"
            + Environment.NewLine + "  5 m + 3 s"
            + Environment.NewLine + "      ^"
            + Environment.NewLine + "  hint: convert compatible units before adding",
        ErrorFormatter.Format(error, "5 m + 3 s"));
}

[Fact]
public void Golden_DivisionByZero_CaretBlock() { /* "1 / 0" → caret under col 3 + hint */ }

[Fact]
public void Golden_DivByZeroInFunctionBody_CaretBlockWithFrame()
{
    // source = "let f x =\n    let y = x / 0\n    y + 1\nf 5"; span (2,15,1); CallSite f@4
    // asserts message → echoed body line → caret → frame → hint (spec §13 lines 1784-1790)
}
```
No `golden-examples.tsv` change: that pipeline locks happy-path `#=>` examples; error rendering is locked in code-based golden classes (the established `DataImportErrorGoldenTests` pattern).

#### `testdata/divzero-body.calc`
```
let f x =
    let y = x / 0
    y + 1
f 5
```

#### Integration tests (real binary, `RunCli`/`RunCliWithStdin`; normalise `\r\n`→`\n`)
```csharp
[Fact]
public void Cli_UnitMismatch_PrintsEchoedSourceAndCaret_Exit3()
{
    var r = RunCli("-e", "5 m + 3 s");
    Assert.Equal(3, r.ExitCode);
    var err = r.Stderr.Replace("\r\n", "\n");
    Assert.Contains("\n  5 m + 3 s\n      ^", err);
}

[Fact]
public void Cli_DivByZero_PrintsCaretUnderCol3AndHint_Exit3()
{
    var r = RunCli("-e", "1 / 0");
    Assert.Equal(3, r.ExitCode);
    var err = r.Stderr.Replace("\r\n", "\n");
    Assert.Contains("  1 / 0\n    ^", err);
    Assert.Contains("hint: check that the divisor is non-zero", err);
}

[Fact]
public void Cli_UnknownUnit_UnderlinesWholeToken_Exit3()
{
    var r = RunCli("-e", "10 meters");
    var err = r.Stderr.Replace("\r\n", "\n");
    Assert.Contains("  10 meters\n     ^^^^^^", err);
}

[Fact]
public void Cli_MultiLineScript_CaretOnOffendingLineWithFrame_Exit3()
{
    var r = RunCli("-f", FixturePath("divzero-body.calc"));
    Assert.Equal(3, r.ExitCode);
    var err = r.Stderr.Replace("\r\n", "\n");
    Assert.Contains("      let y = x / 0", err);          // echoed offending line (not line 1)
    Assert.Contains("^", err);
    Assert.Contains("in function 'f', called at line 4", err);
    Assert.Contains("hint: check that the divisor is non-zero", err);
}
```

#### Impact on Existing Tests
- None. New files / new test methods only.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | all existing | none | single-arg `Format` output preserved |
| `tests/Calc.Golden.Tests/DataImportErrorGoldenTests.cs` | all | none | None-span path unchanged |
| `tests/Calc.Integration.Tests/CliTests.cs` | existing error-path tests | none | `Assert.Contains("Error[...]")` unaffected by additive lines |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | new source-aware tests | add | write FIRST (RED) |
| `tests/Calc.Golden.Tests/CaretRenderGoldenTests.cs` | new | create | golden lock |
| `tests/Calc.Integration.Tests/CliTests.cs` | new caret tests | add | real-binary verification |

## Risks and Edge Cases
- **Risk: 1-based column off-by-one.** → **Mitigation:** Verified against the real binary (`1 / 0` col 3, `5 m + 3 s` col 5). Indent = `Column - 1`; locked by golden + unit tests.
- **Edge: `Span.Length == 0`** (end-of-input parse, CSV/JSON row spans). → **Handling:** `Math.Max(1, Length)` always renders one `^`; locked by `Format_WithSource_ZeroLengthSpan_RendersSingleCaret`.
- **Edge: `Span.Column` past end of line.** → **Handling:** indent of `Column - 1` spaces places the caret past the text; no crash; conventional behavior.
- **Edge: line out of range / REPL continuation collapsed by `NormaliseIfNeeded`** (newlines → space, so `Line > 1` mismatches single-line `forEval`). → **Handling:** `CaretBlock` returns null → message renders unchanged; locked by `Format_WithSource_LineOutOfRange_FallsBackToSourceLess`.
- **Risk: tab characters in echoed source shift visual caret alignment** (one column-char but renders wider). → **Mitigation:** Out of scope for P5-001; echoed line is verbatim. Documented limitation. The lexer already rejects mixed tabs/spaces in indented bodies (`Cli_MixedTabsAndSpacesIndent`), so tabs in evaluated lines are rare.
- **Risk: `Calc.Core` I/O purity breach.** → **Mitigation:** the overload takes `source` as a plain `string`; never touches the filesystem. Confirmed no new dependency.
- **Risk: build warnings (`TreatWarningsAsErrors=true`).** → **Mitigation:** the new public overload carries XML docs.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification:
```bash
# Observable 1 — caret block on -e, unit mismatch
dotnet run --project src/Calc.Cli -- -e "5 m + 3 s"
#   Error[unit-mismatch] at col 5: cannot add length [L] and time [T]
#     5 m + 3 s
#         ^
#     hint: convert compatible units before adding

# Observable 2 — division by zero, caret under col 3 + hint
dotnet run --project src/Calc.Cli -- -e "1 / 0"
#   Error[division-by-zero] at col 3: division by zero
#     1 / 0
#       ^
#     hint: check that the divisor is non-zero

# Behavior 2 — span length > 1 underlines the whole unknown-unit token
dotnet run --project src/Calc.Cli -- -e "10 meters"
#     10 meters
#        ^^^^^^

# Behavior 4 + 6 — multi-line -f script: caret on offending line + call frame between caret and hint
dotnet run --project src/Calc.Cli -- -f testdata/divzero-body.calc
#   Error[division-by-zero] at line 2, col 15: division by zero
#         let y = x / 0
#                   ^
#     in function 'f', called at line 4
#     hint: check that the divisor is non-zero

# Behavior 3 — None-span IO error: NO caret block, unchanged single-line form
dotnet run --project src/Calc.Cli -- -f /tmp/does-not-exist.csv
#   Error[file-not-found] file '/tmp/does-not-exist.csv' not found
```
