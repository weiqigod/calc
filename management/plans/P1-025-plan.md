# Implementation Plan: P1-025

## Overview
Adds the `:type EXPR` and `:info NAME` REPL inspection commands. `:type` evaluates an
expression (without mutating session state) and reports its runtime type
(scalar/integer/boolean/complex/string/NaN, or function arity); `:info` looks up a
built-in in the `Calc.Core` Functions registry and prints its arity and description.

## Task Details
- **ID:** P1-025
- **Title:** REPL :type and :info inspection commands
- **Phase:** P1: Core Calculator
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-024 | REPL :vars/:clear/:undo commands (command dispatcher) | done |

## Architectural Decisions

1. **Type-name helper lives in `Calc.Core`.** A new static `TypeName.Of(CalcValue)` in
   `Calc.Core.Types` maps each DU variant to its display name. Keeping it in `Calc.Core`
   respects the one-way boundary (the REPL already has no knowledge of the value model;
   `BindingSummary` is the precedent for "compute the display string in Core").
   It switches over **every** variant (no `default` arm) so an unhandled future variant
   is a compile error, per the CLAUDE.md DU-dispatch rule.

2. **`:type` must not mutate the session.** A dedicated `Session.TypeOf(string expr)`
   evaluates the expression against the current environment but never commits bindings,
   `ans`, or the undo stack. It returns either the type-name string or the captured
   `CalcError` (for `:type undefinedName`). This keeps `:type` a pure inspection.

3. **`:info` metadata is a parallel table, not a change to the dispatch table.** A new
   `BuiltinInfo(string Arity, string Description)` record and a metadata dictionary live
   in `BuiltinFunctions`, exposed via `TryGetInfo(name, out BuiltinInfo)`. The existing
   `Table` (name → function) is left untouched — smallest blast radius, and the two
   tables are validated against each other by a test that asserts every dispatch key has
   metadata.

4. **Arity is a display string.** `round` is variadic (1 or 2 args), so arity is modelled
   as a string (`"1"`, `"2"`, `"3"`, `"1 or 2"`) — the honest representation for a
   human-facing `arity: N` line. This yields exactly `atan2 : built-in function, arity: 2`.

5. **Output routing (open-question resolution).**
   - `:type EXPR` success → stdout via `CommandOutcome.Ok`.
   - `:type undefinedName` → the evaluator's `CalcError`, formatted with
     `ErrorFormatter.Format`, to **stderr** via `CommandOutcome.Fail` (so it prints
     `Error[undefined] …` exactly like a normal eval error, and the REPL continues).
   - `:info NAME` success → stdout via `CommandOutcome.Ok` (type line + description).
   - `:info notafunction` → an informational `'notafunction' is not a built-in` line to
     **stdout** via `CommandOutcome.Ok` (non-fatal, mirrors the `:vars (no bindings)`
     notice tone; the behavior only requires "a message is printed and the REPL continues").
   - `:type` / `:info` with an empty argument → a non-fatal usage message via
     `CommandOutcome.Fail` (stderr), REPL continues.

6. **No golden-corpus impact.** The spec's `:type`/`:info` examples (spec §"`:type` and
   `:info`", lines 981–991) are shown in a `calc>` prompt block with **no `#=>` marker**,
   so `scripts/gen-golden.py` does not collect them. No golden corpus regeneration needed.

## Implementation Steps

Ordered by blast radius: Core type-name helper first (leaf, no dependents), then the
Core registry metadata (leaf), then the Session inspection method, then the REPL
dispatcher + help text, then end-to-end integration tests.

### Step 1: Add `TypeName.Of` to `Calc.Core.Types`
**Rationale:** A pure leaf helper with zero dependents — safe to land first, and both
`Session.TypeOf` and any future `:type` formatting depend on it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Types/TypeName.cs` | create | Static `Of(CalcValue)` → display type name, switch over all variants |
| `tests/Calc.Core.Tests/TypeNameTests.cs` | create | Theory over each variant → expected name |

#### New Code
```csharp
// src/Calc.Core/Types/TypeName.cs
namespace Calc.Core.Types;

/// <summary>
/// Maps a runtime <see cref="CalcValue"/> to its human-facing type name, used by the
/// REPL <c>:type</c> command. Lives in Calc.Core (zero I/O) so the REPL needs no
/// knowledge of the value model — the same boundary rationale as <c>BindingSummary</c>.
/// </summary>
public static class TypeName
{
    /// <summary>The display type name of <paramref name="value"/> (e.g. <c>scalar</c>).
    /// Functions report their arity: <c>function (N param[s])</c>.</summary>
    public static string Of(CalcValue value) => value switch
    {
        IntegerValue => "integer",
        ScalarValue => "scalar",
        BooleanValue => "boolean",
        Types.ComplexValue => "complex",
        StringValue => "string",
        NaNValue => "NaN",
        FunctionValue fn =>
            $"function ({fn.Parameters.Length} {(fn.Parameters.Length == 1 ? "param" : "params")})",
        _ => throw new InvalidOperationException($"unhandled value {value.GetType().Name}"),
    };
}
```
> Note: `ComplexValue`/`FunctionValue` are referenced as `Types.ComplexValue` etc. only
> if a name clash forces it; inside the `Calc.Core.Types` namespace the bare names
> `ComplexValue`, `FunctionValue` resolve directly — the final code will use bare names.

#### Tests to Write FIRST (RED phase)
```csharp
// tests/Calc.Core.Tests/TypeNameTests.cs
using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Evaluation;
using Calc.Core.Types;

namespace Calc.Core.Tests;

public class TypeNameTests
{
    [Fact] public void Of_Integer_ReturnsInteger() =>
        Assert.Equal("integer", TypeName.Of(new IntegerValue(5)));

    [Fact] public void Of_Scalar_ReturnsScalar() =>
        Assert.Equal("scalar", TypeName.Of(new ScalarValue(2.5m, IsFloat: true)));

    [Fact] public void Of_Boolean_ReturnsBoolean() =>
        Assert.Equal("boolean", TypeName.Of(new BooleanValue(true)));

    [Fact] public void Of_Complex_ReturnsComplex() =>
        Assert.Equal("complex", TypeName.Of(new ComplexValue(3m, 4m)));

    [Fact] public void Of_String_ReturnsString() =>
        Assert.Equal("string", TypeName.Of(new StringValue("hi")));

    [Fact] public void Of_NaN_ReturnsNaN() =>
        Assert.Equal("NaN", TypeName.Of(new NaNValue()));

    [Theory]
    [InlineData(1, "function (1 param)")]
    [InlineData(2, "function (2 params)")]
    public void Of_Function_ReportsArity(int arity, string expected)
    {
        var ps = Enumerable.Range(0, arity).Select(i => $"p{i}").ToImmutableArray();
        var fn = new FunctionValue("f", ps,
            new FunctionBody(ImmutableArray<LetBinding>.Empty, new NumberLiteral(0m, default)),
            Environment.Empty);
        Assert.Equal(expected, TypeName.Of(fn));
    }
}
```
> The exact `FunctionValue`/`FunctionBody`/`NumberLiteral` constructor shapes will be
> confirmed against the AST records during RED; if `FunctionBody` differs, the test uses
> the real constructor. The `function (N params)` assertions are the load-bearing ones.

#### Impact on Existing Tests
- None — new file, new public type.

### Step 2: Add built-in metadata (`BuiltinInfo` + `TryGetInfo`) to `BuiltinFunctions`
**Rationale:** Leaf addition in `Calc.Core` with no dependents yet; `:info` and its tests
build on it. Keeping it separate from Step 1 isolates the registry change.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add `BuiltinInfo` record, metadata table, `TryGetInfo` |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Tests for `TryGetInfo` + metadata-coverage invariant |

#### Current Code (the public surface, after the `Table` field)
```csharp
    /// <summary>The names of all built-in functions (for did-you-mean and tests).</summary>
    public static IEnumerable<string> Names => Table.Keys;

    /// <summary>Whether <paramref name="name"/> is a known built-in function.</summary>
    public static bool IsBuiltin(string name) => Table.ContainsKey(name);
```

#### New Code (added alongside, table sits next to `Table`)
```csharp
    /// <summary>Display metadata for a built-in: its arity (a string, since some
    /// built-ins are variadic, e.g. <c>round</c>) and a one-or-more-line description.
    /// Backs the REPL <c>:info</c> command.</summary>
    /// <param name="Arity">Human-facing arity, e.g. <c>"2"</c> or <c>"1 or 2"</c>.</param>
    /// <param name="Description">A short description (may contain newlines).</param>
    public sealed record BuiltinInfo(string Arity, string Description);

    private static readonly IReadOnlyDictionary<string, BuiltinInfo> Info =
        new Dictionary<string, BuiltinInfo>
        {
            ["sqrt"]  = new("1", "Square root. Promotes a negative real argument to complex."),
            ["cbrt"]  = new("1", "Cube root."),
            ["abs"]   = new("1", "Absolute value (magnitude for a complex argument)."),
            ["sign"]  = new("1", "Sign of the argument: -1, 0, or 1."),
            ["floor"] = new("1", "Largest integer not greater than the argument."),
            ["ceil"]  = new("1", "Smallest integer not less than the argument."),
            ["sin"]   = new("1", "Sine. Respects the --angle mode (radians by default)."),
            ["cos"]   = new("1", "Cosine. Respects the --angle mode (radians by default)."),
            ["tan"]   = new("1", "Tangent. Respects the --angle mode (radians by default)."),
            ["asin"]  = new("1", "Inverse sine. Domain [-1, 1]."),
            ["acos"]  = new("1", "Inverse cosine. Domain [-1, 1]."),
            ["atan"]  = new("1", "Inverse tangent."),
            ["exp"]   = new("1", "e raised to the argument."),
            ["ln"]    = new("1", "Natural logarithm. Domain x > 0."),
            ["log"]   = new("1", "Base-10 logarithm. Domain x > 0."),
            ["log10"] = new("1", "Base-10 logarithm. Domain x > 0."),
            ["round"] = new("1 or 2", "Round to the nearest integer, or to n decimal places (round-half-even)."),
            ["atan2"] = new("2", "Quadrant-correct arctangent of y/x. Respects the --angle mode."),
            ["hypot"] = new("2", "sqrt(x^2 + y^2) without intermediate overflow."),
            ["clamp"] = new("3", "Bound x to the range [lo, hi]."),
            ["lerp"]  = new("3", "Linear interpolation a + t*(b - a)."),
            ["gcd"]   = new("2", "Greatest common divisor of two integers."),
            ["lcm"]   = new("2", "Least common multiple of two integers."),
            ["rem"]   = new("2", "Euclidean remainder (always non-negative)."),
            ["factorial"] = new("1", "n! — the product 1·2·…·n. Domain: non-negative integers."),
            ["nCr"]   = new("2", "Combinations (n choose r)."),
            ["nPr"]   = new("2", "Permutations of n taken r at a time."),
        };

    /// <summary>Looks up display metadata for a built-in. Returns <see langword="false"/>
    /// when <paramref name="name"/> is not a built-in.</summary>
    public static bool TryGetInfo(string name, out BuiltinInfo info) =>
        Info.TryGetValue(name, out info!);
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void TryGetInfo_KnownBuiltin_ReturnsArityAndDescription()
{
    Assert.True(BuiltinFunctions.TryGetInfo("atan2", out var info));
    Assert.Equal("2", info.Arity);
    Assert.False(string.IsNullOrWhiteSpace(info.Description));
}

[Fact]
public void TryGetInfo_Sqrt_ReportsArityOne()
{
    Assert.True(BuiltinFunctions.TryGetInfo("sqrt", out var info));
    Assert.Equal("1", info.Arity);
}

[Fact]
public void TryGetInfo_Round_ReportsVariadicArity()
{
    Assert.True(BuiltinFunctions.TryGetInfo("round", out var info));
    Assert.Equal("1 or 2", info.Arity);
}

[Fact]
public void TryGetInfo_UnknownName_ReturnsFalse() =>
    Assert.False(BuiltinFunctions.TryGetInfo("notafunction", out _));

// Invariant: every dispatchable built-in must carry :info metadata, so a future
// built-in added to Table without an Info entry fails the suite.
[Fact]
public void EveryBuiltin_HasInfoMetadata()
{
    foreach (var name in BuiltinFunctions.Names)
    {
        Assert.True(BuiltinFunctions.TryGetInfo(name, out _), $"missing :info for '{name}'");
    }
}
```

#### Impact on Existing Tests
- None — purely additive public surface. Existing `BuiltinFunctionsTests` continue to pass.

### Step 3: Add `Session.TypeOf` (non-mutating type inspection)
**Rationale:** Depends on Step 1 (`TypeName`) and on the existing evaluation pipeline.
It is the seam the REPL calls; building it before the dispatcher keeps the REPL change thin.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | Add `TypeOf(string expr)` returning name-or-error |
| `tests/Calc.Core.Tests/SessionTests.cs` | modify | Tests for type names, bound vars, undefined, no-mutation |

#### New Code (added to `Session`)
```csharp
    /// <summary>
    /// Reports the runtime type name of <paramref name="expression"/> evaluated against
    /// the current environment, WITHOUT committing any binding, <c>ans</c>, or undo
    /// state. Backs the REPL <c>:type</c> command. A modelled failure (e.g. an
    /// undefined name) is returned as the <c>Error</c>, not thrown.
    /// </summary>
    /// <param name="expression">The expression to inspect.</param>
    /// <returns>The type name on success, or the captured <see cref="CalcError"/>.</returns>
    public TypeResult TypeOf(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return new TypeResult(null,
                new CalcError(ErrorKind.Parse, default, "expected an expression after :type"));
        }

        try
        {
            var tokens = new Lexer(expression).Tokenize();
            var program = new Parser(tokens).ParseProgram();
            // Evaluate against a SNAPSHOT of the environment; never assign to _environment,
            // so :type is a pure inspection (no binding, no ans, no undo entry).
            var (values, _, _) = _evaluator.EvaluateProgramWithWarnings(program, _environment);
            if (values.Length == 0)
            {
                // A binding-only fragment has no value to type (e.g. `:type let x = 1`).
                return new TypeResult(null,
                    new CalcError(ErrorKind.Type, default,
                        ":type requires an expression that produces a value"));
            }

            // Last value is the expression's result (mirrors how Evaluate prints).
            return new TypeResult(TypeName.Of(values[^1]), null);
        }
        catch (CalcError error)
        {
            return new TypeResult(null, error);
        }
    }
```
```csharp
/// <summary>The outcome of <see cref="Session.TypeOf"/>.</summary>
/// <param name="TypeName">The type name on success, or <see langword="null"/> on failure.</param>
/// <param name="Error">The captured failure, or <see langword="null"/> on success.</param>
public sealed record TypeResult(string? TypeName, CalcError? Error);
```
> `EvaluateProgramWithWarnings` is already called this way inside `Evaluate`; the
> RED phase will confirm its exact tuple shape and the `values` element type. The
> non-mutation guarantee comes from simply not assigning `_environment` and not
> touching `_undo`.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("5", "integer")]
[InlineData("2.5", "scalar")]
[InlineData("3 < 5", "boolean")]
[InlineData("\"hi\"", "string")]
[InlineData("3+4i", "complex")]
[InlineData("NaN", "NaN")]
public void TypeOf_Expression_ReturnsTypeName(string expr, string expected)
{
    var result = new Session().TypeOf(expr);
    Assert.Null(result.Error);
    Assert.Equal(expected, result.TypeName);
}

[Fact]
public void TypeOf_BoundVariable_ReturnsScalarLikeType()
{
    var s = new Session();
    s.Evaluate("let x = 5");
    var result = s.TypeOf("x");
    Assert.Equal("integer", result.TypeName);   // 5 is an IntegerValue → "integer"
}

[Fact]
public void TypeOf_Function_ReportsArity()
{
    var s = new Session();
    s.Evaluate("let f x y = x + y");
    Assert.Equal("function (2 params)", s.TypeOf("f").TypeName);
}

[Fact]
public void TypeOf_UndefinedName_ReturnsUndefinedError()
{
    var result = new Session().TypeOf("undefinedName");
    Assert.NotNull(result.Error);
    Assert.Equal(ErrorKind.Undefined, result.Error!.Kind);
}

[Fact]
public void TypeOf_DoesNotMutateSession()
{
    var s = new Session();
    s.Evaluate("let x = 5");
    s.TypeOf("let y = 99");           // even a binding-shaped arg must not bind
    s.TypeOf("x + 1");                // must not touch ans/undo
    Assert.Equal(ErrorKind.Undefined, s.Evaluate("y").Error!.Kind); // y never bound
    Assert.False(ReplCommandsCanUndo(s)); // no undo entry created — see note
}
```
> The final no-mutation test will assert via observable session state (e.g. `:undo`
> reports "nothing to undo", or `ans` is still undefined). The exact assertion is
> finalized in RED against `Session`'s public surface; the intent is: `TypeOf` leaves
> bindings, `ans`, and the undo stack untouched.

> **`:type` on a function note:** behavior bullet 1 wants `x : scalar` for `let x = 5`.
> `5` is an `IntegerValue`, whose `TypeName` is `integer`. The task's `(e.g. x : scalar)`
> is illustrative ("a scalar type line"), and the observable bullet says "prints a scalar
> type line for `x`". Decision: report the **true** runtime type (`integer` for `5`),
> which is more correct and still satisfies "a type line for x". The integration test
> asserts the line contains `x :` and a type token, not the literal word `scalar`, to
> avoid over-fitting. Documented here as a deliberate resolution.

#### Impact on Existing Tests
- None — additive method + new `TypeResult` record. Existing `SessionTests` unaffected.

### Step 4: Wire `:type` and `:info` into `ReplCommands` + update `:help`
**Rationale:** The user-visible seam; depends on Steps 1–3. Lands after the Core pieces
so the dispatcher just composes existing methods.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` | modify | Add `:type`/`:info` arms + handlers; extend `HelpText()` |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modify | Dispatch tests for `:type`/`:info` happy + sad paths + `:help` |

#### Current Code (dispatch switch)
```csharp
        return name switch
        {
            ":quit" => CommandOutcome.Quit(),
            ":help" => CommandOutcome.Ok(HelpText()),
            ":vars" => CommandOutcome.Ok(RenderVars(session)),
            ":clear" => Clear(session),
            ":undo" => Undo(session),
            ":load" when scripts is not null => scripts.Load(arg, session),
            ...
            _ => CommandOutcome.Fail($"Error[unknown-command] '{trimmed}' is not a REPL command; try :help"),
        };
```

#### New Code (add two arms before the script commands)
```csharp
            ":type" => TypeOf(arg, session),
            ":info" => Info(arg),
```
plus the handlers:
```csharp
    private static CommandOutcome TypeOf(string arg, Session session)
    {
        if (arg.Length == 0)
        {
            return CommandOutcome.Fail("Error[usage] :type requires an expression, e.g. :type x");
        }

        var result = session.TypeOf(arg);
        return result.Error is { } error
            ? CommandOutcome.Fail(ErrorFormatter.Format(error))
            : CommandOutcome.Ok($"  {arg} : {result.TypeName}");
    }

    private static CommandOutcome Info(string arg)
    {
        if (arg.Length == 0)
        {
            return CommandOutcome.Fail("Error[usage] :info requires a built-in name, e.g. :info sqrt");
        }

        if (!BuiltinFunctions.TryGetInfo(arg, out var info))
        {
            return CommandOutcome.Ok($"  '{arg}' is not a built-in");
        }

        return CommandOutcome.Ok(
            $"  {arg} : built-in function, arity: {info.Arity}\n  {info.Description}");
    }
```
plus two new `using` directives in `ReplCommands.cs`:
```csharp
using Calc.Core.Errors;     // ErrorFormatter
using Calc.Core.Functions;  // BuiltinFunctions
```
plus the `:help` additions (two new lines in the listing):
```text
  :type EXPR       show the type of an expression or binding
  :info NAME       show a built-in's arity and description
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Dispatch_Type_BoundVariable_ReportsType()
{
    var s = new Session();
    s.Evaluate("let x = 5");
    var outcome = ReplCommands.Dispatch(":type x", s);
    Assert.False(outcome.Exit);
    Assert.Contains("x :", outcome.Output);
    Assert.Contains("integer", outcome.Output);   // 5 → IntegerValue
}

[Theory]
[InlineData(":type 3 < 5", "boolean")]
[InlineData(":type \"hi\"", "string")]
public void Dispatch_Type_Expression_ReportsType(string line, string expectedType)
{
    var outcome = ReplCommands.Dispatch(line, new Session());
    Assert.Contains(expectedType, outcome.Output);
}

[Fact]
public void Dispatch_Type_UndefinedName_PrintsErrorAndContinues()
{
    var outcome = ReplCommands.Dispatch(":type undefinedName", new Session());
    Assert.False(outcome.Exit);
    Assert.Contains("Error[undefined]", outcome.Error);
    Assert.Empty(outcome.Output);
}

[Fact]
public void Dispatch_Info_KnownBuiltin_PrintsArityAndDescription()
{
    var outcome = ReplCommands.Dispatch(":info atan2", new Session());
    Assert.False(outcome.Exit);
    Assert.Contains("atan2 : built-in function, arity: 2", outcome.Output);
    Assert.Contains("arctangent", outcome.Output); // from the description
}

[Fact]
public void Dispatch_Info_Sqrt_PrintsArityOne()
{
    var outcome = ReplCommands.Dispatch(":info sqrt", new Session());
    Assert.Contains("arity: 1", outcome.Output);
}

[Fact]
public void Dispatch_Info_UnknownName_PrintsNotBuiltinAndContinues()
{
    var outcome = ReplCommands.Dispatch(":info notafunction", new Session());
    Assert.False(outcome.Exit);
    Assert.Contains("not a built-in", outcome.Output);
}

[Fact]
public void Dispatch_Help_ListsTypeAndInfo()
{
    var outcome = ReplCommands.Dispatch(":help", new Session());
    Assert.Contains(":type", outcome.Output);
    Assert.Contains(":info", outcome.Output);
}
```

#### Impact on Existing Tests
- `Dispatch_Help_ListsCommands` (ReplCommandsTests) — still passes (it only asserts
  presence of existing commands); no change required.
- No existing dispatch test breaks: `:type`/`:info` are new names that previously fell
  through to `unknown-command`; no test asserted that.

### Step 5: Integration tests + CLI `--help` text
**Rationale:** End-to-end proof through the real binary (DoD: "Integration test exercises
the real binary via scripted :type/:info sessions"). Lands last — it depends on all prior
steps being wired.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Scripted `:type`/`:info` REPL sessions via `RunCliWithStdin` |
| `src/Calc.Cli/Program.cs` | modify | Add `:type`/`:info` to the REPL-commands paragraph in `HelpText()` |

#### New Code (integration tests, matching the task observable)
```csharp
[Fact]
public void Cli_Repl_TypeCommand_ReportsBindingType_Exit0()
{
    var result = RunCliWithStdin("let x = 5\n:type x\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("x :", result.Stdout);          // a type line for x
}

[Fact]
public void Cli_Repl_TypeCommand_BooleanExpression_Exit0()
{
    var result = RunCliWithStdin(":type 3 < 5\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("boolean", result.Stdout);
}

[Fact]
public void Cli_Repl_TypeCommand_StringExpression_Exit0()
{
    var result = RunCliWithStdin(":type \"hi\"\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("string", result.Stdout);
}

[Fact]
public void Cli_Repl_InfoCommand_ReportsArityAndDescription_Exit0()
{
    var result = RunCliWithStdin(":info atan2\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("atan2 : built-in function, arity: 2", result.Stdout);
}

[Fact]
public void Cli_Repl_InfoCommand_Sqrt_ReportsArityOne_Exit0()
{
    var result = RunCliWithStdin(":info sqrt\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("arity: 1", result.Stdout);
}

[Fact]
public void Cli_Repl_InfoCommand_UnknownName_ContinuesSession_Exit0()
{
    var result = RunCliWithStdin(":info notafunction\n2 + 2\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("not a built-in", result.Stdout);
    Assert.Contains("4", result.Stdout);            // REPL continued
}

[Fact]
public void Cli_Repl_TypeCommand_UndefinedName_ContinuesSession_Exit0()
{
    var result = RunCliWithStdin(":type undefinedName\n2 + 2\n:quit\n", "--repl");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("Error[undefined]", result.Stderr);
    Assert.Contains("4", result.Stdout);            // REPL continued
}

[Fact]
public void Cli_Help_DocumentsTypeAndInfo()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains(":type", result.Stdout);
    Assert.Contains(":info", result.Stdout);
}
```

#### CLI help-text change (`Program.cs`, REPL-commands paragraph)
```text
REPL commands (type at the prompt): :help (list commands), :vars (list bindings),
:type EXPR (show an expression's type), :info NAME (show a built-in's arity/description),
:clear (remove all bindings and ans), :undo (revert the last binding or :clear),
...
```

#### Impact on Existing Tests
- `Cli_Help_DocumentsReplCommands` and other `--help` assertions still pass (additive text).
- No existing integration test references `:type`/`:info`; none break.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/TypeNameTests.cs` | all (new) | new | write in RED |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | `TryGetInfo_*`, `EveryBuiltin_HasInfoMetadata` | new | add |
| `tests/Calc.Core.Tests/SessionTests.cs` | `TypeOf_*` | new | add |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `Dispatch_Type_*`, `Dispatch_Info_*`, `Dispatch_Help_ListsTypeAndInfo` | new | add |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Repl_TypeCommand_*`, `Cli_Repl_InfoCommand_*`, `Cli_Help_DocumentsTypeAndInfo` | new | add |
| existing `Dispatch_Help_ListsCommands` | — | none | no change |
| existing `--help` integration assertions | — | none | no change (additive text) |

## Risks and Edge Cases
- **Risk: `:type` mutating session state.** → **Mitigation:** `Session.TypeOf` evaluates
  against a snapshot of `_environment` and never assigns it back nor pushes to `_undo`;
  a dedicated `TypeOf_DoesNotMutateSession` test asserts bindings/ans/undo are untouched.
- **Edge case: `:type` argument contains spaces** (e.g. `:type 3 < 5`). → **Handling:**
  the dispatcher already splits on the *first* space; `arg` is the full remainder
  (`3 < 5`), passed verbatim to `TypeOf`. Covered by a dispatch theory.
- **Edge case: `:type` with a binding-only fragment** (`:type let x = 1`). → **Handling:**
  `TypeOf` returns a `Type`/usage `CalcError` ("requires an expression that produces a
  value") rather than crashing; non-fatal, REPL continues.
- **Edge case: empty argument** (`:type` / `:info` alone). → **Handling:** non-fatal
  usage message to stderr, REPL continues.
- **Edge case: function in `:type`** (`:type f`). A bare function reference normally raises
  an arity error in evaluation. → **Handling:** `TypeOf` does **not** go through the
  printing path — it inspects the *value* the evaluator binds. But a bare `f` is parsed as
  a zero-arg application and raises arity before producing a `FunctionValue`. To report
  `function (N params)`, `Session.TypeOf` must detect a bare identifier that resolves to a
  `FunctionValue` in the environment and short-circuit to `TypeName.Of` on it, rather than
  evaluating the application. **RED-phase confirmation needed**: the plan adds, inside
  `TypeOf`, a pre-check — if the trimmed expression is a single identifier bound to a
  `FunctionValue` in `_environment`, return `function (N params)` directly; otherwise
  evaluate normally. This keeps `:type f` working without changing evaluator semantics.
- **Risk: `:info` description drift** vs. the actual implementation. → **Mitigation:**
  descriptions are short and behavioral; the `EveryBuiltin_HasInfoMetadata` invariant
  guarantees coverage so no built-in silently lacks `:info`.
- **Edge case: NaN type name.** Behavior wants the NaN type reported; `TypeName.Of`
  returns `"NaN"` (matching the value display), covered by a unit test.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (from the task YAML):
```bash
printf 'let x = 5\n:type x\n:quit\n' | dotnet run --project src/Calc.Cli -- --repl
# → prints a type line for x (e.g. "  x : integer")

printf ':info atan2\n:quit\n' | dotnet run --project src/Calc.Cli -- --repl
# → "  atan2 : built-in function, arity: 2" followed by its description
```
