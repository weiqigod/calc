# Implementation Plan: P1-021

## Overview
Enforce the spec's reserved-word policy as one consolidated rule: binding names, function names, and function parameter names may not be a reserved word (`let if then else for in true false ans unit load NaN`) nor a bare `_`, raising `Error[reserved-word]` (exit 3). Shadowing a built-in function name (e.g. `sin`) stays allowed but emits a non-fatal warning to stderr (exit code unaffected).

## Task Details
- **ID:** P1-021
- **Title:** Reserved-word enforcement for identifiers and bindings
- **Phase:** P1: Core Calculator
- **Priority:** 3
- **Complexity:** low

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-018 | Function definitions and application | done |

## Background: current state (from code exploration)

The reserved-word policy is **partially and inconsistently** enforced today; this slice consolidates it:

- **`NaN`** — guarded in `Parser.ParseLet` (raises `ReservedWord`). `let NaN = 5` → exit 3. Works.
- **`ans`** — guarded in `Evaluator.GuardName` (raises `ReservedWord`). `let ans = 5` → exit 3. Works.
- **`if then else let true false`** — these are distinct `TokenKind`s. `let if = 5` currently hits the generic `if (Current.Kind != TokenKind.Identifier)` check in `ParseLet` and raises **`Error[parse]` (exit 2)** with "expected a name after 'let'". The observable requires **`Error[reserved-word]` (exit 3)**. **This is the central gap.**
- **`for in unit load`** — these lex as plain `Identifier`s (no keyword token). `let for = 5; for` currently **succeeds and prints `5`**. They must be rejected. **Gap.**
- **`_`** — a bare `_` lexes as `Identifier "_"` (the lexer allows `_` as an identifier start). `let _ = 5` currently succeeds. Must be rejected. **Gap.**
- **Function/parameter names** — `FunctionDefinition` names and parameter names are collected in `ParseLet` with no reserved-word check at all. `let f if = if` must raise `ReservedWord`. **Gap.**
- **Built-in shadowing** — `let sin x = …` already works (user functions shadow builtins in `EvaluateApplication`), but **emits no warning**. Spec §"Reserved Words" requires a warning. **Gap (no warning channel exists anywhere in the codebase).**

Two evaluation pipelines must both honour the policy and the warning:
- One-shot: `Interpreter.Run` / `Interpreter.TryRun` → `RunResult` → `src/Calc.Cli/Program.cs` (`RunSource`). Used by `-e` and piped stdin.
- Stateful: `Evaluation.Session.Evaluate` → `SessionResult` → `src/Calc.Repl/ReplEngine.cs`. Used by the REPL.

Spec authority: `calc-unified-spec.md` §"Reserved Words" (lines 1565–1578), §"Identifiers" (`_` reserved as lambda placeholder, line 1568), error example line 1782 (`let if = 5` → `Error[reserved-word] 'if' is a reserved keyword and cannot be used as an identifier`). That example lives in a `>` REPL transcript block, **not** a `#=>` golden line, so no golden-corpus entry is generated/required; coverage is via parser, evaluator, and integration tests.

## Key architectural decisions

1. **One policy module.** New `ReservedWords` static class in `Calc.Core` holds the canonical reserved set and a single `Validate(name, span)` that throws `ReservedWord`. All call sites delegate to it. This is the "one enforced policy" the task asks for.
2. **Enforce names in the Parser, where every binding/param/function name is first introduced** — `ParseLet`. The parser sees reserved *keyword tokens* (`if`/`then`/…) before they are discarded, and sees soft-keyword/`_` identifiers as lexemes. Enforcing here covers value bindings, function names, and parameter names in one place and makes the error a parse-time `ReservedWord` (exit 3), matching the observable.
   - Keep the existing `Evaluator.GuardName('ans')` guard as a defensive backstop (it also covers `ans`), but route it through `ReservedWords` so the message/policy is single-sourced. The new parser check makes `ans` a parse-time error too — this is a strict improvement (still exit 3, still `reserved-word`).
3. **`NaN` token** — already raises `ReservedWord` in `ParseLet`; fold its check into the new shared keyword-token check so the message style is consistent. Behaviour and error kind unchanged.
4. **Built-in shadow warning needs a warning channel.** Introduce an immutable `CalcWarning` record + thread an `ImmutableArray<CalcWarning> Warnings` through `RunResult` and `SessionResult`. The Evaluator collects warnings when a binding/function name equals a built-in name. CLI/REPL print warnings to **stderr** without changing the exit code. Detection lives in the Evaluator (not the Parser) because `BuiltinFunctions.IsBuiltin` is a Functions concern and the binding is what shadows — but it is pure Core, no I/O.

   **Decision (resolving an open question):** warnings are surfaced as `Warning[shadow] '<name>' shadows a built-in function` on stderr. They never affect the exit code (`-e "let sin x = x; sin 2"` → stdout `3`, stderr warning, exit 0). The warning is emitted at the point the shadowing binding/definition is evaluated, so it fires once per shadowing statement.

## Implementation Steps

Ordered by blast radius: the self-contained policy module first (no callers yet), then wire it into the parser (the core behaviour), then the warning channel (additive record fields), then the CLI/REPL surface.

---

### Step 1: `ReservedWords` policy module (Calc.Core)

**Rationale:** Pure, dependency-free, no callers yet — smallest blast radius. Establishes the single source of truth the rest of the slice delegates to.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/ReservedWords.cs` | create | The canonical reserved set + `Validate`/`IsReserved`. |
| `tests/Calc.Core.Tests/ReservedWordsTests.cs` | create | Unit tests for the set membership and the thrown error. |

#### New Code
```csharp
// src/Calc.Core/Parsing/ReservedWords.cs
using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;

namespace Calc.Core.Parsing;

/// <summary>
/// The single source of truth for words that may not be used as user identifiers
/// (binding names, function names, or parameter names). See spec §"Reserved Words".
/// A bare <c>_</c> is also reserved (the lambda placeholder, spec §"Identifiers").
/// Built-in function names (sin, cos, …) are NOT reserved — they may be shadowed
/// with a warning, handled in the evaluator, not here.
/// </summary>
public static class ReservedWords
{
    /// <summary>The reserved keywords and special names (spec §"Reserved Words"),
    /// plus the bare lambda placeholder <c>_</c>.</summary>
    public static readonly ImmutableHashSet<string> All = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "let", "if", "then", "else", "for", "in",
        "true", "false", "ans", "unit", "load", "NaN", "_");

    /// <summary>Whether <paramref name="name"/> is a reserved word.</summary>
    public static bool IsReserved(string name) => All.Contains(name);

    /// <summary>
    /// Throws <see cref="ErrorKind.ReservedWord"/> when <paramref name="name"/> is
    /// reserved; otherwise returns it unchanged so call sites can use it inline.
    /// </summary>
    /// <param name="name">The candidate identifier.</param>
    /// <param name="span">The source location to anchor the error to.</param>
    /// <returns><paramref name="name"/> when it is not reserved.</returns>
    /// <exception cref="CalcError">The name is reserved.</exception>
    public static string Validate(string name, SourceSpan span)
    {
        if (!IsReserved(name))
        {
            return name;
        }

        var (description, hint) = name switch
        {
            "_" => ("the lambda placeholder", "'_' is the lambda placeholder; choose a different name"),
            "ans" => ("a reserved name", "'ans' holds the last result; choose a different name"),
            "NaN" => ("a reserved literal", "'NaN' is the not-a-number value; choose a different name"),
            _ => ("a reserved keyword", $"'{name}' is a keyword; choose a different name"),
        };

        throw new CalcError(
            ErrorKind.ReservedWord, span,
            $"'{name}' is {description} and cannot be used as an identifier",
            hint: hint);
    }
}
```

#### Tests to Write FIRST (RED phase)
```csharp
public class ReservedWordsTests
{
    [Theory]
    [InlineData("let")] [InlineData("if")] [InlineData("then")] [InlineData("else")]
    [InlineData("for")] [InlineData("in")] [InlineData("true")] [InlineData("false")]
    [InlineData("ans")] [InlineData("unit")] [InlineData("load")] [InlineData("NaN")]
    [InlineData("_")]
    public void IsReserved_ReservedWord_ReturnsTrue(string word) =>
        Assert.True(ReservedWords.IsReserved(word));

    [Theory]
    [InlineData("my_var")] [InlineData("temp_c")] [InlineData("sin")]
    [InlineData("x")] [InlineData("_x")] [InlineData("ans2")] [InlineData("If")]
    public void IsReserved_NonReserved_ReturnsFalse(string word) =>
        Assert.False(ReservedWords.IsReserved(word));

    [Fact]
    public void Validate_Reserved_ThrowsReservedWord()
    {
        var error = Assert.Throws<CalcError>(
            () => ReservedWords.Validate("if", new SourceSpan(1, 5, 2)));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
        Assert.Contains("'if'", error.Message);
    }

    [Fact]
    public void Validate_NonReserved_ReturnsNameUnchanged() =>
        Assert.Equal("my_var", ReservedWords.Validate("my_var", SourceSpan.None));
}
```

#### Impact on Existing Tests
- None — new file, no callers yet.

---

### Step 2: Enforce reserved words in `ParseLet` (Calc.Core Parser)

**Rationale:** This is the core behaviour change and where the observable is realised. It comes after Step 1 because it depends on `ReservedWords`. Touches the parser only; the evaluator and CLI are downstream and unaffected by the *rejection* path.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | In `ParseLet`: reject reserved *keyword tokens* and reserved/`_` identifier lexemes for the binding/function name and every parameter name. |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add reserved-word rejection theories for names and parameters. |

#### Current Code (`Parser.ParseLet`, lines 63–110)
```csharp
private Expr ParseLet()
{
    var letToken = Advance(); // consume 'let'

    // 'NaN' is a reserved literal …
    if (Current.Kind == TokenKind.NaN)
    {
        throw new CalcError(
            ErrorKind.ReservedWord, Current.Span,
            "'NaN' is a reserved literal and cannot be rebound",
            hint: "'NaN' is the not-a-number value; choose a different name");
    }

    if (Current.Kind != TokenKind.Identifier)
    {
        throw new CalcError(ErrorKind.Parse, Current.Span, "expected a name after 'let'");
    }

    var nameToken = Advance();

    // Collect zero or more parameter names before '='.
    var parameters = ImmutableArray.CreateBuilder<string>();
    while (Current.Kind == TokenKind.Identifier)
    {
        parameters.Add(Advance().Lexeme);
    }
    // …
```

#### New Code
```csharp
private Expr ParseLet()
{
    var letToken = Advance(); // consume 'let'

    // A reserved *keyword token* (if/then/else/true/false/NaN) appearing where a
    // binding name is expected is a reserved-word error, NOT a generic parse error
    // (spec §"Reserved Words"; the let-if example exits 3, not 2).
    if (IsReservedKeywordToken(Current.Kind))
    {
        throw ReservedWordError(Current.Lexeme, Current.Span);
    }

    if (Current.Kind != TokenKind.Identifier)
    {
        throw new CalcError(ErrorKind.Parse, Current.Span, "expected a name after 'let'");
    }

    // Soft keywords (for/in/unit/load/ans) and a bare '_' lex as identifiers;
    // reject them by lexeme. Embedded underscores (my_var) pass through.
    var nameToken = Advance();
    ReservedWords.Validate(nameToken.Lexeme, nameToken.Span);

    // Collect zero or more parameter names before '='. Each parameter is validated
    // the same way: a reserved keyword token or a reserved/'_' identifier is rejected.
    var parameters = ImmutableArray.CreateBuilder<string>();
    while (Current.Kind == TokenKind.Identifier || IsReservedKeywordToken(Current.Kind))
    {
        if (IsReservedKeywordToken(Current.Kind))
        {
            throw ReservedWordError(Current.Lexeme, Current.Span);
        }

        var paramToken = Advance();
        ReservedWords.Validate(paramToken.Lexeme, paramToken.Span);
        parameters.Add(paramToken.Lexeme);
    }
    // … unchanged …
}

// The reserved keyword *tokens* that the lexer produces (as opposed to soft
// keywords that lex as identifiers). Used to give a reserved-word error where a
// name is expected. 'let' itself is excluded: a nested 'let' starts a body
// statement, not a name in this position.
private static bool IsReservedKeywordToken(TokenKind kind) => kind switch
{
    TokenKind.If or TokenKind.Then or TokenKind.Else or
    TokenKind.True or TokenKind.False or TokenKind.NaN => true,
    _ => false,
};

private static CalcError ReservedWordError(string lexeme, SourceSpan span) =>
    new(ErrorKind.ReservedWord, span,
        $"'{lexeme}' is a reserved keyword and cannot be used as an identifier",
        hint: $"'{lexeme}' is a keyword; choose a different name");
```

**Notes on the parameter loop guard:** the existing loop is `while (Current.Kind == TokenKind.Identifier)`. Widening it to also enter on a reserved keyword token lets `let f if = …` produce a `ReservedWord` error rather than stopping the loop and mis-reporting at `=`. The `let` token is deliberately *not* in `IsReservedKeywordToken`: it is never a valid parameter position and the existing flow handles it.

**`NaN` consolidation:** the old explicit `NaN` block is removed; `TokenKind.NaN` is now in `IsReservedKeywordToken`, so `let NaN = 5` still raises `ReservedWord`. The message changes from "reserved literal … cannot be rebound" to "reserved keyword … cannot be used as an identifier". The existing test `Parse_LetNaN_ThrowsReservedWord` only asserts on `error.Kind`, so it still passes; the integration test `Cli_LetNaN_WritesStderrExit3` only asserts `Contains("Error[reserved-word]")`, so it still passes.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("let if = 5")]
[InlineData("let then = 5")]
[InlineData("let else = 5")]
[InlineData("let true = 5")]
[InlineData("let false = 5")]
[InlineData("let for = 5")]
[InlineData("let in = 5")]
[InlineData("let unit = 5")]
[InlineData("let load = 5")]
[InlineData("let NaN = 5")]
[InlineData("let ans = 5")]
[InlineData("let _ = 5")]
public void Parse_LetReservedWordName_ThrowsReservedWord(string src)
{
    var error = Assert.Throws<CalcError>(() => ParseProgram(src));
    Assert.Equal(ErrorKind.ReservedWord, error.Kind);
}

[Theory]
[InlineData("let f if = if")]      // reserved keyword token as a parameter
[InlineData("let f for = for")]    // soft keyword as a parameter
[InlineData("let f _ = 5")]        // bare placeholder as a parameter
public void Parse_LetReservedWordParameter_ThrowsReservedWord(string src)
{
    var error = Assert.Throws<CalcError>(() => ParseProgram(src));
    Assert.Equal(ErrorKind.ReservedWord, error.Kind);
}

[Theory]
[InlineData("let my_var = 5")]     // embedded underscore is fine
[InlineData("let _x = 5")]         // leading underscore + char is fine (not a bare _)
[InlineData("let ans2 = 5")]       // 'ans' as a prefix is fine
public void Parse_LetNonReservedName_Succeeds(string src) =>
    ParseProgram(src);   // does not throw
```

#### Impact on Existing Tests
- `ParserTests.Parse_LetNaN_ThrowsReservedWord` — still passes (asserts `Kind` only).
- `EvaluatorTests.EvaluateProgram_LetRebindingAns_ThrowsReservedWord`, `…NestedLetAns…`, `…FunctionDefNamedAns…`, `…NestedFunctionDefAns…`, `Eval_LetNaN_ThrowsReservedWord` — all assert `Kind == ReservedWord` only; the top-level `ans`/`NaN` cases now error in the parser instead of the evaluator, but the kind is unchanged → still pass. The **nested** `ans` cases (`let f x = … let ans = …`) still flow through `ParseLet` (which parses body statements), so they are now caught at parse time too — same kind, still pass.
- `InterpreterTests.TryRun_LetRebindingAns_CapturesReservedWord` — `TryRun` catches the `CalcError` regardless of which stage throws → still passes.
- `CliTests.Cli_LetRebindingAns_WritesStderrExit3`, `Cli_LetNaN_WritesStderrExit3` — assert `Contains("Error[reserved-word]")` + exit 3 → still pass.

---

### Step 3: Warning channel — `CalcWarning` + result-type fields (Calc.Core)

**Rationale:** Additive only (new record, new array fields with empty defaults). No behaviour change until the Evaluator (Step 4) populates it. Done before Step 4 because Step 4 depends on these types existing.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/CalcWarning.cs` | create | Immutable warning record (kind + message). |
| `src/Calc.Core/Interpreter.cs` | modify | Add `Warnings` to `RunResult`; collect from the evaluator. |
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add `Warnings` to `SessionResult`; collect from the evaluator. |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Expose warnings produced during `EvaluateProgram`. |

#### New Code
```csharp
// src/Calc.Core/Errors/CalcWarning.cs
namespace Calc.Core.Errors;

/// <summary>A non-fatal advisory surfaced to the user (e.g. shadowing a built-in
/// function name). Warnings never affect the exit code.</summary>
/// <param name="Kind">A short kebab-case category, e.g. <c>shadow</c>.</param>
/// <param name="Message">The human-readable advisory text.</param>
public sealed record CalcWarning(string Kind, string Message)
{
    /// <summary>Renders as <c>Warning[{kind}] {message}</c> for stderr.</summary>
    public override string ToString() => $"Warning[{Kind}] {Message}";
}
```

`Evaluator.EvaluateProgram` gains a collected-warnings output. The cleanest minimal change keeps the existing tuple shape but adds warnings:

```csharp
// Evaluator: accumulate warnings during a program evaluation.
private readonly ImmutableArray<CalcWarning>.Builder _warnings =
    ImmutableArray.CreateBuilder<CalcWarning>();

public (ImmutableArray<CalcValue> Values, Environment Environment, ImmutableArray<CalcWarning> Warnings)
    EvaluateProgramWithWarnings(Ast.Program program, Environment env) { /* as today, plus return _warnings.ToImmutable() */ }
```

> **Decision:** rather than change the signature of the existing public `EvaluateProgram` overloads (which many tests call), add one new method `EvaluateProgramWithWarnings` returning the 3-tuple, and have the existing 2-tuple/array overloads delegate to it and drop the warnings. This keeps all existing `EvaluateProgram` call sites compiling unchanged. `Interpreter` and `Session` call the new method.

`RunResult` and `SessionResult` gain a `Warnings` field with an empty default:
```csharp
public readonly record struct RunResult(
    string Output, CalcError? Error, ImmutableArray<CalcWarning> Warnings = default)
{
    /// <summary>Warnings as a never-null array (treats the default as empty).</summary>
    public ImmutableArray<CalcWarning> SafeWarnings =>
        Warnings.IsDefault ? ImmutableArray<CalcWarning>.Empty : Warnings;
}
```
(Equivalent `Warnings`/`SafeWarnings` added to `SessionResult`.) `Interpreter.Run` keeps returning a bare `string` for the golden seam; a new internal path threads warnings into `TryRun`/`RunResult`. `Interpreter.Run` is changed to call `EvaluateProgramWithWarnings` but still return only the joined output string (warnings ignored on that path — golden tests assert stdout only).

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void TryRun_ShadowBuiltin_ReturnsWarningExitClean()
{
    var result = Interpreter.TryRun("let sin x = x + 1; sin 2");
    Assert.Null(result.Error);
    Assert.Equal("3", result.Output);
    var warning = Assert.Single(result.SafeWarnings);
    Assert.Equal("shadow", warning.Kind);
    Assert.Contains("sin", warning.Message);
}

[Fact]
public void TryRun_NoShadow_HasNoWarnings()
{
    var result = Interpreter.TryRun("let f x = x + 1; f 2");
    Assert.Empty(result.SafeWarnings);
}
```

#### Impact on Existing Tests
- All existing `EvaluateProgram` callers compile unchanged (new method added, old overloads retained).
- `RunResult` / `SessionResult` constructions in source use the 2-arg form; the new optional param defaults to `default` (empty via `SafeWarnings`). Existing `new RunResult(…, null)` / `new SessionResult(…, null)` calls still compile.

---

### Step 4: Emit the shadow warning in the Evaluator (Calc.Core)

**Rationale:** Depends on Steps 1 and 3. Detects when a binding/function-definition name equals a built-in function name and records a `CalcWarning`. Pure Core (uses `BuiltinFunctions.IsBuiltin`, already a Core dependency).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | When a `LetBinding`/`FunctionDefinition` name is a built-in, record a `shadow` warning. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Assert the warning is produced (and not for non-shadowing names). |

#### New Code (in `EvaluateStatement` and `EvaluateBodyStatement`)
```csharp
// After computing the name to bind (both the function-def and let-binding arms,
// and the nested body-statement arms), before/at Bind:
private void WarnIfShadowsBuiltin(string name)
{
    if (Functions.BuiltinFunctions.IsBuiltin(name))
    {
        _warnings.Add(new CalcWarning(
            "shadow", $"'{name}' shadows a built-in function"));
    }
}
```
Called from the `FunctionDefinition` and `LetBinding` arms of `EvaluateStatement` and from `EvaluateBodyStatement`. `GuardName` is refactored to call `ReservedWords.Validate` (single-sourced policy) — though by Step 2 the parser already rejects reserved names, `GuardName` stays as a defensive backstop for direct-`Evaluate` API callers and is updated to use the shared policy.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void EvaluateProgram_ShadowBuiltinFunction_RecordsShadowWarning()
{
    var program = new Parser(new Lexer("let sin x = x + 1; sin 2").Tokenize()).ParseProgram();
    var (values, _, warnings) = new Evaluator().EvaluateProgramWithWarnings(program, Environment.Empty);
    Assert.Equal("3", ValueFormatter.Format(Assert.Single(values)));
    Assert.Equal("shadow", Assert.Single(warnings).Kind);
}

[Fact]
public void EvaluateProgram_NonShadowBinding_RecordsNoWarning()
{
    var program = new Parser(new Lexer("let g x = x + 1; g 2").Tokenize()).ParseProgram();
    var (_, _, warnings) = new Evaluator().EvaluateProgramWithWarnings(program, Environment.Empty);
    Assert.Empty(warnings);
}
```

#### Impact on Existing Tests
- None break: existing tests use the warning-free overloads. The shadow path was already permitted (user functions shadow builtins); only a warning is now recorded.

---

### Step 5: Surface warnings on stderr in CLI and REPL

**Rationale:** Outermost boundary; depends on Steps 3–4. Adds stderr output without touching exit codes.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | In `RunSource`, after a successful run, write each warning to stderr; exit code unchanged. |
| `src/Calc.Repl/ReplEngine.cs` | modify | After `session.Evaluate`, write each warning to `_error`; loop continues. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Reserved-word rejection (exit 3) + shadow-warning-on-stderr (exit 0) integration tests. |
| `tests/Calc.Repl.Tests/ReplEngineTests.cs` | modify | REPL prints the shadow warning to the error writer and keeps going. |

#### Current Code (`Program.RunSource`, lines 69–84)
```csharp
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

#### New Code
```csharp
static int RunSource(string source)
{
    var result = Interpreter.TryRun(source);
    if (result.Error is { } error)
    {
        Console.Error.WriteLine(ErrorFormatter.Format(error));
        return error.Kind == ErrorKind.Parse ? 2 : 3;
    }

    // Non-fatal warnings (e.g. shadowing a built-in) go to stderr and do NOT
    // change the exit code (spec §"Reserved Words").
    foreach (var warning in result.SafeWarnings)
    {
        Console.Error.WriteLine(warning.ToString());
    }

    if (result.Output.Length > 0)
    {
        Console.Out.WriteLine(result.Output);
    }

    return 0;
}
```

REPL (`ReplEngine`, after line 99):
```csharp
else if (evalResult.Output.Length > 0)
{
    _output.WriteLine(evalResult.Output);
}

foreach (var warning in evalResult.SafeWarnings)
{
    _error.WriteLine(warning.ToString());
}
```
(Placed so warnings print on success regardless of whether there was visible output — a binding-only `let sin x = x` produces no stdout but should still warn.)

#### Tests to Write FIRST (RED phase)
```csharp
// Integration — reserved-word rejection (the observable)
[Theory]
[InlineData("let if = 5")]
[InlineData("let for = 5")]
[InlineData("let _ = 5")]
[InlineData("let f if = if")]
public void Cli_LetReservedWord_WritesStderrExit3(string expr)
{
    var result = RunCli("-e", expr);
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[reserved-word]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

// Integration — embedded underscore is fine (the observable)
[Fact]
public void Cli_LetUnderscoreInName_PrintsValueExit0()
{
    var result = RunCli("-e", "let my_var = 5; my_var");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("5", result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

// Integration — built-in shadow: result on stdout, warning on stderr, exit 0
[Fact]
public void Cli_ShadowBuiltin_PrintsResultAndWarnsExit0()
{
    var result = RunCli("-e", "let sin x = x + 1; sin 2");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("3", result.Stdout.Trim());
    Assert.Contains("Warning[shadow]", result.Stderr);
    Assert.Contains("sin", result.Stderr);
}
```
```csharp
// REPL — shadow warning to the error writer, session continues
[Fact]
public void Run_ShadowBuiltin_WritesWarningToError()
{
    var (output, error) = RunRepl("let sin x = x + 1", "sin 2");
    Assert.Contains("3", output.ToString());
    Assert.Contains("Warning[shadow]", error.ToString());
}
```
(Exact REPL test-helper shape follows `ReplEngineTests`/`TestHelpers` conventions.)

#### Impact on Existing Tests
- Existing CLI tests that assert `Stderr.Trim() == string.Empty` are only on **non-shadowing** inputs, so the new stderr writes don't affect them.
- `ReplEngineTests` existing cases use non-shadowing inputs → unaffected.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_LetNaN_ThrowsReservedWord` | none (asserts Kind) | none |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `EvaluateProgram_LetRebindingAns_…`, `…NestedLetAns…`, `…FunctionDefNamedAns…`, `…NestedFunctionDefAns…`, `Eval_LetNaN_…` | none (assert Kind only; now caught at parse, same kind) | none |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | `TryRun_LetRebindingAns_CapturesReservedWord` | none (TryRun catches any stage) | none |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_LetRebindingAns_WritesStderrExit3`, `Cli_LetNaN_WritesStderrExit3` | none (assert Contains + exit 3) | none |
| All `EvaluateProgram(...)` callers | — | none (overloads retained) | none |
| `RunResult` / `SessionResult` constructors | — | none (new param defaults) | none |

No existing test is expected to break. All changes are additive or kind-preserving.

## Risks and Edge Cases

- **Risk: changing `EvaluateProgram` signature breaks many callers.** → **Mitigation:** add `EvaluateProgramWithWarnings`; keep existing overloads delegating to it and discarding warnings.
- **Risk: `let if = 5` exit code regresses from the observable (2 vs 3).** → **Mitigation:** Step 2 routes reserved keyword tokens to `ReservedWord` (exit 3) explicitly; integration test `Cli_LetReservedWord_WritesStderrExit3` locks it.
- **Edge case: `_x` / `x_` / `my_var` (underscore not bare).** → **Handling:** only the exact lexeme `"_"` is in the reserved set; embedded/leading-with-char underscores pass. Test `Parse_LetNonReservedName_Succeeds` covers `_x`, `my_var`.
- **Edge case: soft keyword as a *reference*, not a binding** (e.g. bare `for` used as an expression). → **Handling:** out of scope — the policy targets *binding/parameter/function names* (where names are introduced), per the task scope. A bare `for` reference still resolves as an undefined identifier; this slice does not change that, and no behavior requires it.
- **Edge case: `ans` reference (reading the last result) must still work.** → **Handling:** `ReservedWords.Validate` is only called on binding/param names in `ParseLet`, never on identifier *references* in `ParsePrefix`, so `ans` as a value still resolves via the evaluator. Existing `ans` read tests unaffected.
- **Edge case: shadow warning fires once per shadowing statement, not per call.** → **Handling:** warning recorded at bind/define time in `EvaluateStatement`/`EvaluateBodyStatement`, not at application; `sin 2` afterward adds nothing.
- **Edge case: nested-body shadow** (`let f x = let sin y = y; sin x; f 1`). → **Handling:** `EvaluateBodyStatement` also calls `WarnIfShadowsBuiltin`, so nested shadows warn too. (Not in the observable; covered for completeness, low cost.)
- **Risk: `dotnet format` / analyzer warnings on new files.** → **Mitigation:** XML doc comments on all new public types/members; `ImmutableHashSet`/`ImmutableArray`; no null-forgiving; run `dotnet format --verify-no-changes` before commit.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (exact commands from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "let if = 5"            # Error[reserved-word] on stderr, exit 3
dotnet run --project src/Calc.Cli -- -e "let my_var = 5; my_var" # prints 5, exit 0
```

Additional spot checks for this slice:
```bash
dotnet run --project src/Calc.Cli -- -e "let for = 5; for"           # Error[reserved-word], exit 3
dotnet run --project src/Calc.Cli -- -e "let _ = 5"                  # Error[reserved-word], exit 3
dotnet run --project src/Calc.Cli -- -e "let f if = if"             # Error[reserved-word], exit 3
dotnet run --project src/Calc.Cli -- -e "let sin x = x + 1; sin 2"  # stdout 3; stderr Warning[shadow]; exit 0
```
