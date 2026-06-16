# Implementation Plan: P1-020

## Overview
Complete the multi-line function-body capability: allow **nested local function
definitions** inside a body (currently rejected) and thread the **call site** into
runtime errors raised inside a body, so a failure reports both the in-function
location and the call line (spec §13). The contiguous-indented-body parsing,
local-`let` scoping, blank-line termination, and else-if chains already work
(delivered by P1-018/P1-019 and verified during planning — see "Already working"
below); this slice closes the remaining two gaps and finishes the functions
capability.

## Task Details
- **ID:** P1-020
- **Title:** Multi-line function bodies with local bindings and conditionals
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-019 | INDENT/DEDENT lexer + indented bodies | done |
| P1-018 | Function definitions + application (transitive) | done |

## Already working (verified at plan time, must not regress)

Probed via `dotnet run` during planning; these behaviors already pass and the plan
must keep them green:

- **Observable 1** `let classify x = / let t = x*2 / if t>10 then 1 else 0 / classify 6` → `1`
- **Observable 2** `let f x = / let y = x+1 / y*2 / f 4` → `10`
- **Behavior 1** contiguous deeper-indented lines form the body; last expr is the return.
- **Behavior 2** a body-local `let t = …` is scoped to the body; referencing `t`
  afterward raises `Error[undefined]` (verified: `… f 3 ⏎ t` → undefined).
- **Behavior 3** combining locals with an if/else-if chain returns the right branch.
- **Behavior 4** a blank line at the outer indentation level ends the body.

## The two gaps this slice closes

1. **Behavior 5 — nested local function definitions.** Today the parser throws
   `Error[parse] "nested function definitions are not supported in a multi-line body"`
   (Parser.cs:188-190) and the inline analog (Parser.cs:151-153). Spec §8 rule:
   *"Local functions (nested `let f x = ...`) are allowed."* The inner function must
   be callable within the body and not outside it.
2. **Behavior 6 — call-site in errors.** Today an in-body division by zero reports
   `Error[division-by-zero] at line 2, col 15: division by zero` + hint, but is
   **missing** the spec's middle line `in function 'f', called at line 4`
   (spec §13, lines 1784-1790).

## Design decisions (resolved during planning)

- **Body element type.** `FunctionBody.Locals` widens from
  `ImmutableArray<LetBinding>` to `ImmutableArray<Expr>` holding body statements
  (each a `LetBinding` or `FunctionDefinition`, in source order). This is the
  smallest change that admits nested defs while keeping the existing field name and
  the `Return` expression. The parser only ever inserts those two node types; the
  evaluator dispatches over exactly those two (an unhandled variant is a programmer
  bug, per CLAUDE.md).
- **Nested-function scoping = free, via the existing immutable Environment.** The
  evaluator binds each body statement onto a child `scope` derived from the
  function's closure; a nested `FunctionDefinition` becomes a `FunctionValue` whose
  closure is that growing body scope. Because `scope` is discarded after the return,
  the inner function cannot leak — identical mechanism to local `let`.
- **Recursion still unsupported.** A nested def's closure captures the body scope
  *before* the nested name is bound (mirroring top-level semantics), so a nested
  self-reference raises `Undefined`. No new recursion is introduced.
- **Call frame carried on `CalcError`.** Add an optional init-only
  `CallFrame? CallSite` to `CalcError` (a small `readonly record struct
  CallFrame(string FunctionName, int CallLine)`). `ApplyUserFunction` wraps **only
  body evaluation** (locals + return) in a try/catch; on a `CalcError` with no frame
  yet, it re-throws a copy stamped with `(fn.Name, calleeSpan.Line)`. The innermost
  frame wins (the deepest `ApplyUserFunction` catches first), matching the spec's
  single middle line. Argument evaluation stays **outside** the try (those errors
  belong to the caller, not the callee).
- **`ans` guard inside bodies.** Body-local `let ans = …` / `let ans … =` keeps
  raising `reserved-word`, consistent with top-level. A shared helper enforces it for
  both the top-level path and the body path.
- **Golden tests.** `scripts/gen-golden.py` is single-line-only by design
  (script docstring, line 19), and the spec carries no `#=>` markers. New coverage
  for this slice is added as **single-line** golden examples in
  `docs/golden/examples.md` (nested def via `;`, in-scope/out-of-scope), regenerated
  with `python3 scripts/gen-golden.py`. Multi-line behavior is locked by integration
  tests against the real binary (DoD requires this anyway).

---

## Implementation Steps

Ordered by blast radius: the AST shape change is the foundation (smallest, touches
one record), then the error model, then the two consumers (parser, evaluator), then
the formatter, then tests/docs.

### Step 1: Widen `FunctionBody.Locals` to a body-statement list

**Rationale:** Every later step depends on the body being able to hold a
`FunctionDefinition`, not only a `LetBinding`. This is a one-record change with a
known, small set of call sites (one in the evaluator, two constructions in the
parser, four assertions in tests).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/FunctionBody.cs` | modify | `Locals` element type `LetBinding` → `Expr`; update XML doc |

#### Current Code
```csharp
/// <param name="Locals">Local <c>let</c> bindings, in source order.</param>
/// <param name="Return">The return expression (the body's value).</param>
public sealed record FunctionBody(
    ImmutableArray<LetBinding> Locals,
    Expr Return);
```

#### New Code
```csharp
/// <summary>
/// The body of a function: zero or more body statements (local <c>let</c>
/// bindings and nested <see cref="FunctionDefinition"/>s, in source order)
/// followed by a single return expression (spec §8 "the last expression in the
/// body is the return value"). Body statements are scoped to the body and do not
/// leak — the evaluator binds them onto a child of the closure environment that is
/// discarded once the return is computed. Nested functions are therefore callable
/// only within the body.
/// </summary>
/// <param name="Statements">Body statements (each a <see cref="LetBinding"/> or a
/// <see cref="FunctionDefinition"/>), in source order.</param>
/// <param name="Return">The return expression (the body's value).</param>
public sealed record FunctionBody(
    ImmutableArray<Expr> Statements,
    Expr Return);
```

> Decision: also **rename** `Locals` → `Statements`, because the field now holds
> defs as well as lets and the old name is misleading. This is a deliberate, tiny
> rename that the compiler will flag at every call site, guaranteeing none are
> missed (four test asserts + one evaluator loop + two parser constructions).

#### Tests to Write FIRST (RED phase)
This step has no standalone test; it is the type change that the Step-4 parser
tests and Step-5 evaluator tests exercise. Its correctness is proven by the build
compiling and the updated existing parser tests (below) passing.

#### Impact on Existing Tests
- `ParserTests.ParseStatement_FunctionDef_ProducesFunctionDefinition` (line 473):
  `Assert.Empty(def.Body.Locals)` → `Assert.Empty(def.Body.Statements)`.
- `ParserTests.ParseStatement_FunctionBodyWithLocalLet_SplitsLocalsAndReturn`
  (line 493): `Assert.Single(def.Body.Locals)` then `local.Name` →
  `Assert.IsType<LetBinding>(Assert.Single(def.Body.Statements))` then `.Name`.
- `ParserTests.ParseStatement_IndentedBody_SplitsLocalsAndReturn` (line 567): same
  `Single` + cast-to-`LetBinding` update.
- `ParserTests.ParseStatement_IndentedBodyNoLocals_ParsesReturnOnly` (line 578):
  `Assert.Empty(def.Body.Locals)` → `Assert.Empty(def.Body.Statements)`.

### Step 2: Add a call-frame to `CalcError`

**Rationale:** The error model must carry the frame before the evaluator can stamp
it and the formatter can render it. Independent of the parser change; done early so
Step 5 can use it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/CallFrame.cs` | create | `readonly record struct CallFrame(string FunctionName, int CallLine)` |
| `src/Calc.Core/Errors/CalcError.cs` | modify | add optional init-only `CallFrame? CallSite`; add a `WithCallSite` helper |

#### New Code (CallFrame.cs)
```csharp
namespace Calc.Core.Errors;

/// <summary>
/// A single call-stack frame attached to a <see cref="CalcError"/> raised inside a
/// user function body: the function's name and the source line of the call site.
/// Rendered by <see cref="ErrorFormatter"/> as the middle line
/// <c>in function 'NAME', called at line N</c> (spec §13).
/// </summary>
/// <param name="FunctionName">The name of the function whose body raised the error.</param>
/// <param name="CallLine">The 1-based source line of the call site.</param>
public readonly record struct CallFrame(string FunctionName, int CallLine);
```

#### New Code (CalcError.cs — add property + helper; keep the existing ctor unchanged)
```csharp
    /// <summary>
    /// The call frame this error was raised in, when it surfaced inside a user
    /// function body, or <see langword="null"/> for a top-level error. Set once, by
    /// the innermost <c>ApplyUserFunction</c> frame, so the rendered message names a
    /// single function and call line (spec §13).
    /// </summary>
    public CallFrame? CallSite { get; init; }

    /// <summary>
    /// Returns a copy of this error stamped with <paramref name="frame"/> when it does
    /// not already carry one; otherwise returns this error unchanged (the innermost
    /// frame wins). Preserves kind, span, message, hint, and suggestion.
    /// </summary>
    /// <param name="frame">The call frame to attach.</param>
    /// <returns>The error with a call frame.</returns>
    public CalcError WithCallSite(CallFrame frame) =>
        CallSite is not null
            ? this
            : new CalcError(Kind, Span, Message, Hint, Suggestion) { CallSite = frame };
```

#### Tests to Write FIRST (RED phase)
```csharp
// CalcErrorTests.cs (new) or folded into ErrorFormatterTests
[Fact]
public void WithCallSite_OnFrameless_AttachesFrame()
{
    var e = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(2, 17, 1), "division by zero");
    var wrapped = e.WithCallSite(new CallFrame("f", 4));
    Assert.Equal(new CallFrame("f", 4), wrapped.CallSite);
    Assert.Equal(ErrorKind.DivisionByZero, wrapped.Kind);   // preserved
    Assert.Equal(2, wrapped.Span.Line);                      // preserved
}

[Fact]
public void WithCallSite_WhenAlreadyFramed_KeepsInnermost()
{
    var inner = new CalcError(ErrorKind.DivisionByZero, new SourceSpan(2, 17, 1), "division by zero")
        .WithCallSite(new CallFrame("g", 3));
    var outer = inner.WithCallSite(new CallFrame("f", 9));
    Assert.Equal(new CallFrame("g", 3), outer.CallSite);     // innermost wins
}
```

#### Impact on Existing Tests
- None. The new property is additive and optional; the existing constructor is
  untouched, so all current `new CalcError(...)` call sites compile unchanged.

### Step 3: Render the call frame in `ErrorFormatter`

**Rationale:** Pure output concern; depends only on Step 2's property. Slots the
middle line between the message and the hint, exactly as the spec shows.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorFormatter.cs` | modify | insert `  in function 'NAME', called at line N` before the hint line |

#### Current Code
```csharp
        var message = $"Error[{KindToken(error.Kind)}] {location}: {error.Message}";

        // A hint, when present, renders on an indented second line (spec section 13).
        return error.Hint is { } hint
            ? $"{message}{Environment.NewLine}  hint: {hint}"
            : message;
```

#### New Code
```csharp
        var message = $"Error[{KindToken(error.Kind)}] {location}: {error.Message}";

        var builder = new StringBuilder(message);

        // When the error surfaced inside a user function body, the call frame renders
        // on its own indented line between the message and the hint (spec §13):
        //   in function 'f', called at line 4
        if (error.CallSite is { } frame)
        {
            builder.Append(Environment.NewLine)
                   .Append($"  in function '{frame.FunctionName}', called at line {frame.CallLine}");
        }

        // A hint, when present, renders on the final indented line (spec §13).
        if (error.Hint is { } hint)
        {
            builder.Append(Environment.NewLine).Append($"  hint: {hint}");
        }

        return builder.ToString();
```
(`System.Text` is already imported.)

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Format_WithCallSite_RendersFrameBetweenMessageAndHint()
{
    var error = new CalcError(
        ErrorKind.DivisionByZero, new SourceSpan(2, 17, 1), "division by zero",
        hint: "check that the divisor is non-zero") { CallSite = new CallFrame("f", 4) };

    Assert.Equal(
        "Error[division-by-zero] at line 2, col 17: division by zero"
            + Environment.NewLine + "  in function 'f', called at line 4"
            + Environment.NewLine + "  hint: check that the divisor is non-zero",
        ErrorFormatter.Format(error));
}

[Fact]
public void Format_WithCallSiteNoHint_RendersFrameOnly()
{
    var error = new CalcError(ErrorKind.Undefined, new SourceSpan(2, 9, 1), "undefined name 'z'")
        { CallSite = new CallFrame("f", 4) };
    Assert.Equal(
        "Error[undefined] at line 2, col 9: undefined name 'z'"
            + Environment.NewLine + "  in function 'f', called at line 4",
        ErrorFormatter.Format(error));
}
```

#### Impact on Existing Tests
- `ErrorFormatterTests.Format_SingleLine_*`, `Format_FileLine_*`, `Format_WithHint_*`
  (lines 30-59): unaffected — `CallSite` is null for all, so output is byte-identical.

### Step 4: Accept nested function definitions in the parser body loops

**Rationale:** Enables behavior 5 at the syntax level. Depends on Step 1 (body must
hold `FunctionDefinition`). Touches both body parsers symmetrically.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | body loops accept `LetBinding` **or** `FunctionDefinition`; drop the "not supported" rejections; collect into `ImmutableArray<Expr>` |

#### Current Code (inline body, lines 139-162)
```csharp
    private FunctionBody ParseInlineBody()
    {
        var locals = ImmutableArray.CreateBuilder<LetBinding>();

        while (Current.Kind == TokenKind.Let)
        {
            var statement = ParseLet();
            if (statement is not LetBinding local)
            {
                throw new CalcError(
                    ErrorKind.Parse, statement.Span,
                    "nested function definitions are not supported on a single line");
            }

            locals.Add(local);
            ExpectSeparator("expected ';' between statements in a function body");
        }

        var returnExpr = ParseExpr(0);
        return new FunctionBody(locals.ToImmutable(), returnExpr);
    }
```

#### New Code (inline body)
```csharp
    private FunctionBody ParseInlineBody()
    {
        var statements = ImmutableArray.CreateBuilder<Expr>();

        // Body statements are local 'let' bindings and nested function definitions
        // (both produced by ParseLet, both starting with 'let'); the final
        // expression is the return value (spec §8).
        while (Current.Kind == TokenKind.Let)
        {
            statements.Add(ParseLet());
            ExpectSeparator("expected ';' between statements in a function body");
        }

        var returnExpr = ParseExpr(0);
        return new FunctionBody(statements.ToImmutable(), returnExpr);
    }
```

#### Current Code (indented body, lines 182-215)
```csharp
        var locals = ImmutableArray.CreateBuilder<LetBinding>();
        while (Current.Kind == TokenKind.Let)
        {
            var statement = ParseLet();
            if (statement is not LetBinding local)
            {
                throw new CalcError(
                    ErrorKind.Parse, statement.Span,
                    "nested function definitions are not supported in a multi-line body");
            }

            locals.Add(local);
            ExpectSeparator("expected a newline between statements in a function body");

            // Skip any blank lines between statements (behavior 3).
            SkipSeparators();
        }

        var returnExpr = ParseExpr(0);
        ...
        return new FunctionBody(locals.ToImmutable(), returnExpr);
```

#### New Code (indented body)
```csharp
        var statements = ImmutableArray.CreateBuilder<Expr>();
        while (Current.Kind == TokenKind.Let)
        {
            statements.Add(ParseLet());
            ExpectSeparator("expected a newline between statements in a function body");

            // Skip any blank lines between statements (behavior 3).
            SkipSeparators();
        }

        var returnExpr = ParseExpr(0);
        ...
        return new FunctionBody(statements.ToImmutable(), returnExpr);
```

> Note on the indented nested def: a nested `let g y = …` inside an indented body
> is parsed by `ParseLet` → `ParseFunctionBody`. When the nested return is a single
> line at the same depth (`    let g y = y + 1`), the nested body is the inline form
> (no deeper INDENT follows), so `ParseInlineBody` consumes `y + 1` up to the line's
> NEWLINE — exactly the desired one-line nested function. A *deeper*-indented nested
> body is out of scope for this slice and is not required by any behavior; the
> single-level nesting the spec example shows (`let g y = y + 1`) is covered.

#### Tests to Write FIRST (RED phase)
```csharp
// ParserTests.cs
[Fact]
public void ParseStatement_InlineNestedFunctionDef_IsBodyStatement()
{
    // let f x = let g y = y + 1; g x   → body has one nested def + return App(g, x)
    var program = ParseProgram("let f x = let g y = y + 1; g x");
    var def = Assert.IsType<FunctionDefinition>(Assert.Single(program.Statements));
    Assert.IsType<FunctionDefinition>(Assert.Single(def.Body.Statements));
    Assert.IsType<FunctionApplication>(def.Body.Return);
}

[Fact]
public void ParseStatement_IndentedNestedFunctionDef_IsBodyStatement()
{
    // let f x =⏎    let g y = y + 1⏎    g x⏎f 4
    var program = ParseProgram("let f x =\n    let g y = y + 1\n    g x\nf 4");
    var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
    var nested = Assert.IsType<FunctionDefinition>(Assert.Single(def.Body.Statements));
    Assert.Equal("g", nested.Name);
    Assert.IsType<FunctionApplication>(def.Body.Return);
}

[Fact]
public void ParseStatement_IndentedBodyMixedLetAndDef_PreservesOrder()
{
    // local let, then nested def, then return
    var program = ParseProgram("let f x =\n    let a = x + 1\n    let g y = y * 2\n    g a\nf 3");
    var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
    Assert.Equal(2, def.Body.Statements.Length);
    Assert.IsType<LetBinding>(def.Body.Statements[0]);
    Assert.IsType<FunctionDefinition>(def.Body.Statements[1]);
}
```

#### Impact on Existing Tests
- The two "nested function definitions are not supported" error paths are removed.
  No existing test asserts those messages (searched — none reference the strings),
  so nothing breaks; the updated `.Statements` asserts from Step 1 cover the rest.

### Step 5: Evaluate body statements (lets + nested defs) and stamp the call frame

**Rationale:** Behavior 5 (nested defs evaluate and scope correctly) and behavior 6
(call-frame). Depends on Steps 1, 2, 4. This is the heart of the slice.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | dispatch body statements; wrap body eval in a call-frame try/catch; share the `ans` guard |

#### Current Code (`ApplyUserFunction`, lines 234-259)
```csharp
    private CalcValue ApplyUserFunction(
        Types.FunctionValue fn, ImmutableArray<Expr> args, SourceSpan calleeSpan, Environment callerEnv)
    {
        if (args.Length != fn.Parameters.Length)
        {
            throw ArityError(fn, args.Length, calleeSpan);
        }

        var scope = fn.Closure;
        for (var i = 0; i < fn.Parameters.Length; i++)
        {
            var value = Evaluate(args[i], callerEnv);
            scope = scope.Bind(fn.Parameters[i], value);
        }

        // Local lets evaluate left-to-right in the growing body scope.
        foreach (var local in fn.Body.Locals)
        {
            var value = Evaluate(local.Value, scope);
            scope = scope.Bind(local.Name, value);
        }

        return Evaluate(fn.Body.Return, scope);
    }
```

#### New Code
```csharp
    private CalcValue ApplyUserFunction(
        Types.FunctionValue fn, ImmutableArray<Expr> args, SourceSpan calleeSpan, Environment callerEnv)
    {
        if (args.Length != fn.Parameters.Length)
        {
            throw ArityError(fn, args.Length, calleeSpan);
        }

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

    // Evaluate one body statement, returning the extended scope. A local 'let' binds
    // a value; a nested 'let f …' binds a FunctionValue whose closure is the current
    // body scope (so it is callable later in the body, never outside it, and — like
    // a top-level def — cannot see itself, so nested recursion is Undefined).
    private Environment EvaluateBodyStatement(Expr statement, Environment scope) => statement switch
    {
        FunctionDefinition def => scope.Bind(
            GuardName(def.Name, def.Span),
            new Types.FunctionValue(def.Name, def.Parameters, def.Body, scope)),
        LetBinding binding => scope.Bind(
            GuardName(binding.Name, binding.Span),
            Evaluate(binding.Value, scope)),
        _ => throw new InvalidOperationException(
            $"unexpected body statement node {statement.GetType().Name}"),
    };
```

Add a shared reserved-name guard (used by both the top-level `EvaluateStatement`
paths and `EvaluateBodyStatement`) and refactor the two existing inline `ans`
checks to call it:
```csharp
    // Throws reserved-word if name is 'ans'; otherwise returns it unchanged.
    private static string GuardName(string name, SourceSpan span)
    {
        if (name == AnsName)
        {
            throw new CalcError(
                ErrorKind.ReservedWord, span,
                $"'{AnsName}' is a reserved name and cannot be rebound",
                hint: $"'{AnsName}' holds the last result; choose a different name");
        }

        return name;
    }
```
(The `using Calc.Core.Errors;` import is already present; `CallFrame` lives in that
namespace.)

#### Tests to Write FIRST (RED phase)
```csharp
// EvaluatorTests.cs — P1-020
[Theory]
[InlineData("let f x =\n    let g y = y + 1\n    g x\nf 4", 5L)]          // nested def callable in body
[InlineData("let f x =\n    let y = x + 1\n    y * 2\nf 4", 10L)]         // observable 2
[InlineData("let classify x =\n    let t = x * 2\n    if t > 10 then 1 else 0\nclassify 6", 1L)] // observable 1
[InlineData("let f x = let g y = y + 1; g x; f 4", 5L)]                   // inline nested def
public void EvaluateProgram_MultiLineBody_ReturnsExpected(string src, long expected)
{
    var value = Assert.IsType<IntegerValue>(EvaluateLast(src));
    Assert.Equal(expected, value.Value);
}

[Fact]
public void EvaluateProgram_NestedFunctionDoesNotLeak()
{
    // `g` is local to f's body; calling it at top level is undefined.
    var error = Assert.Throws<CalcError>(
        () => EvaluateAll("let f x =\n    let g y = y + 1\n    g x\nf 4\ng 1"));
    Assert.Equal(ErrorKind.Undefined, error.Kind);
    Assert.Contains("g", error.Message);
}

[Fact]
public void EvaluateProgram_ErrorInBody_CarriesCallFrame()
{
    var error = Assert.Throws<CalcError>(
        () => EvaluateAll("let f x =\n    let y = x / 0\n    y + 1\nf 5"));
    Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
    Assert.NotNull(error.CallSite);
    Assert.Equal("f", error.CallSite!.Value.FunctionName);
    Assert.Equal(4, error.CallSite!.Value.CallLine);   // `f 5` is on line 4
    Assert.Equal(2, error.Span.Line);                  // `x / 0` is on line 2
}

[Fact]
public void EvaluateProgram_ErrorInArgument_HasNoCallFrame()
{
    // The error is in the argument (caller scope), so no in-function frame.
    var error = Assert.Throws<CalcError>(() => EvaluateAll("let f x = x + 1; f (1 / 0)"));
    Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
    Assert.Null(error.CallSite);
}

[Fact]
public void EvaluateProgram_NestedLetAns_ThrowsReservedWord()
{
    var error = Assert.Throws<CalcError>(
        () => EvaluateAll("let f x =\n    let ans = x\n    ans + 1\nf 2"));
    Assert.Equal(ErrorKind.ReservedWord, error.Kind);
}
```

#### Impact on Existing Tests
- `EvaluateProgram_LocalLetInBody_DoesNotLeak` (line 518) and the inline
  `let f x = let y = x * 2; y + 1; f 5` cases (lines 478, 375, 129) still pass:
  the new dispatch handles `LetBinding` identically (same bind order, same scope).
- `EvaluateProgram_RecursiveCall_ThrowsUndefined` (line 507) still passes — body
  evaluation now runs in a try/catch, but the inner `Undefined` is re-thrown
  (stamped with a frame, which the assertion does not inspect). `error.Message`
  still contains `fac`. ✓ The frame addition does not change `Kind` or `Message`.

### Step 6: Integration tests against the real binary

**Rationale:** DoD requires an integration test exercising the real binary
(multi-line body + scope isolation + the call-frame message). Last because it
depends on the full pipeline being wired.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | add P1-020 CLI cases |

#### Tests to Write
```csharp
// --- P1-020: multi-line bodies, nested defs, call-frame errors ---
[Theory]
[InlineData("let classify x =\n    let t = x * 2\n    if t > 10 then 1 else 0\nclassify 6", "1")]
[InlineData("let f x =\n    let y = x + 1\n    y * 2\nf 4", "10")]
[InlineData("let f x =\n    let g y = y + 1\n    g x\nf 4", "5")]   // nested def
public void Cli_MultiLineBody_PrintsResultExit0(string script, string expected)
{
    var result = RunCli("-e", script);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_NestedFunctionDoesNotLeak_WritesUndefinedExit3()
{
    var script = "let f x =\n    let g y = y + 1\n    g x\nf 4\ng 1";
    var result = RunCli("-e", script);
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[undefined]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_LocalLetInMultiLineBodyDoesNotLeak_WritesUndefinedExit3()
{
    var script = "let f x =\n    let t = x * 2\n    t + 1\nf 3\nt";
    var result = RunCli("-e", script);
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[undefined]", result.Stderr);
}

[Fact]
public void Cli_DivisionByZeroInBody_ReportsInFunctionAndCallSiteExit3()
{
    var script = "let f x =\n    let y = x / 0\n    y + 1\nf 5";
    var result = RunCli("-e", script);
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[division-by-zero]", result.Stderr);
    Assert.Contains("at line 2", result.Stderr);                       // in-function line
    Assert.Contains("in function 'f', called at line 4", result.Stderr); // call site (spec §13)
    Assert.Contains("hint: check that the divisor is non-zero", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- None. All additive. The P1-019 multi-line cases (lines 414-457) still pass
  unchanged (the body-eval path is behavior-preserving for let-only bodies).

### Step 7: Golden examples + docs + help text

**Rationale:** DoD requires a golden test for new spec examples and a CHANGELOG
entry; the completeness contract requires help text to stay truthful. Single-line
golden cases lock the nested-def scoping behavior in the unfakeable corpus.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | add single-line P1-020 nested-def examples (`#=>`) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `CHANGELOG.md` | modify | add the P1-020 "Added" entry under `[Unreleased]` |
| `src/Calc.Cli/Program.cs` | modify | one line in help: multi-line bodies may contain nested `let f …` defs |

#### Golden examples to add (single-line, in `docs/golden/examples.md`)
```calc
let f x = let g y = y + 1; g x; f 4            #=> 5
let outer x = let inner z = z * z; inner x + 1; outer 3   #=> 10
```
Then run `python3 scripts/gen-golden.py` and commit the regenerated `.tsv`
(CI runs `gen-golden.py --check`).

#### Impact on Existing Tests
- Golden corpus grows by 2 rows; freshness check passes after regeneration.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `ParserTests.cs` | `ParseStatement_FunctionDef_ProducesFunctionDefinition` | breaks (rename) | `def.Body.Locals` → `.Statements` |
| `ParserTests.cs` | `ParseStatement_FunctionBodyWithLocalLet_SplitsLocalsAndReturn` | breaks (rename + cast) | `.Statements`, cast `Single` to `LetBinding` for `.Name` |
| `ParserTests.cs` | `ParseStatement_IndentedBody_SplitsLocalsAndReturn` | breaks (rename + cast) | `.Statements`, cast `Single` to `LetBinding` for `.Name` |
| `ParserTests.cs` | `ParseStatement_IndentedBodyNoLocals_ParsesReturnOnly` | breaks (rename) | `def.Body.Locals` → `.Statements` |
| `EvaluatorTests.cs` | `EvaluateProgram_RecursiveCall_ThrowsUndefined` | none | re-throw preserves Kind+Message |
| `EvaluatorTests.cs` | `EvaluateProgram_LocalLetInBody_DoesNotLeak` | none | dispatch is behavior-preserving |
| `ErrorFormatterTests.cs` | `Format_*` (4 existing) | none | `CallSite` null → identical output |
| `CliTests.cs` | P1-019 multi-line cases | none | body-eval path unchanged for let-only |
| Golden corpus | freshness `--check` | regenerate | run `gen-golden.py`, commit `.tsv` |

New tests: 4 (CalcError/Formatter) + 3 (parser nested-def) + 6 (evaluator) +
5 (integration) = **18 new test methods**, plus 2 golden rows.

## Risks and Edge Cases

- **Risk: rename ripples wider than expected.** → Mitigation: the `Locals` →
  `Statements` rename is compiler-enforced; the search above found exactly 7 call
  sites (1 evaluator, 2 parser, 4 test). The build will catch any missed site.
- **Edge case: nested recursion.** A nested `let g y = if … g …` references itself.
  → Handling: the nested closure captures the body scope *before* `g` is bound
  (same as top-level), so it raises `Undefined` — consistent, no new recursion path.
- **Edge case: two-frames-deep error.** `f` calls `g`, `g` divides by zero.
  → Handling: the innermost `ApplyUserFunction` (for `g`) catches first and stamps
  `(g, callLine)`; the outer catch sees a framed error and leaves it. Spec shows a
  single middle line — matched. (Multi-frame stacks are out of scope; spec §13 shows
  one line.)
- **Edge case: error while evaluating arguments.** `f (1/0)` → the division is in the
  caller's scope, evaluated before the try block, so **no** frame is attached
  (test `EvaluateProgram_ErrorInArgument_HasNoCallFrame`). Correct per the spec's
  "in function 'f'" semantics (the body, not the call expression, is the frame).
- **Edge case: `ans` rebind inside a body.** → Handling: `GuardName` enforces
  reserved-word for body-local lets and nested defs, matching top-level.
- **Risk: golden generator can't express multi-line examples.** → Mitigation:
  by design (script docstring). Multi-line behavior is locked by integration tests;
  golden coverage uses the equivalent single-line `;` forms.
- **Edge case: inline nested def boundary.** `let f x = let g y = y + 1; g x` — the
  nested def's inline body greedily takes `y + 1` up to the `;`; `g x` is the outer
  return. → Handling: covered by the inline parser test and a golden row; the `;`
  acts as the statement separator the inline body loop expects.

## Verification

```bash
dotnet build                                  # 0 warnings, 0 errors
dotnet test                                   # all green (existing + 18 new)
python3 scripts/gen-golden.py                 # regenerate corpus
python3 scripts/gen-golden.py --check         # corpus fresh
dotnet format --verify-no-changes             # style clean
./smoke/run.sh                                # smoke the built binary
./scripts/ci-local.sh                         # authoritative gate
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e $'let classify x =\n    let t = x * 2\n    if t > 10 then 1 else 0\nclassify 6'   # prints 1
dotnet run --project src/Calc.Cli -- -e $'let f x =\n    let y = x + 1\n    y * 2\nf 4'                                  # prints 10
```

New-capability spot checks:
```bash
# nested local function, callable in body, not outside
dotnet run --project src/Calc.Cli -- -e $'let f x =\n    let g y = y + 1\n    g x\nf 4'   # prints 5
# call-frame on an in-body error (spec §13)
dotnet run --project src/Calc.Cli -- -e $'let f x =\n    let y = x / 0\n    y + 1\nf 5'
#  Error[division-by-zero] at line 2, col ...: division by zero
#    in function 'f', called at line 4
#    hint: check that the divisor is non-zero
```
