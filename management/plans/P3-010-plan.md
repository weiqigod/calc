# Implementation Plan: P3-010

## Overview
Implement `map` and `filter` as higher-order built-ins using the lambda-as-AST approach (engineering §5.4): they receive their function argument as an un-evaluated AST node (an `ArrowLambda`, an underscore-shorthand lambda, or an `Identifier` resolving to a `FunctionValue`) and apply it per element in a child environment. `map` works element-wise on vectors and matrices; `filter` keeps the vector elements whose predicate returns a boolean.

## Task Details
- **ID:** P3-010
- **Title:** Higher-order: map and filter (lambda + named function + underscore)
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-002 | Vector arithmetic | done |
| P3-008 | Arrow lambdas (+ underscore shorthand) | done |

## Key Architectural Decisions

1. **Higher-order names are a shared set, not `BuiltinFunctions` entries.** `map`/`filter` cannot live in `BuiltinFunctions` because that registry eagerly evaluates every argument (Evaluator.cs lines 488–492), and a lambda is not a value (it raises `LambdaNotValue` if evaluated — `ArrowLambda.cs`). A new `HigherOrderFunctions` set is the single source of truth shared by the parser and the evaluator. They stay **non-reserved / shadowable** (spec §1578) — `BuiltinFunctions.IsBuiltin("map")` remains `false`.

2. **The parser is the real blocker (confirmed empirically).** Today `map (x -> ...) [1,2,3]` parses `(x -> ...)` as the first argument, but the trailing `[1,2,3]` is NOT consumed as a second argument because `CanStartArgument`'s `LBracket` arm only accepts a bracket when the callee is a bare builtin `Identifier` — a `FunctionApplication` callee fails it, so the `[...]` falls into postfix indexing and the comma triggers `expected ']' after index`. All five observable inputs currently produce parse errors. Fix: extend the `LBracket` arm so a chain whose **head** identifier is a higher-order name accepts the bracket as an argument.

3. **The evaluator intercepts `map`/`filter` inside `EvaluateApplication`, after the head-identifier guard and after the user-`FunctionValue` shadow check.** There is no existing "special-form-before-builtin" pattern inside `EvaluateApplication` (`if`/`withUnit`/`unit` are separate AST nodes), so this is the first. Checking the user binding first preserves shadowing parity with builtins.

4. **A single `ApplyCallable` helper unifies the three callable forms.** ArrowLambda (incl. desugared underscore form) is applied by binding its one parameter and evaluating its body; a named `FunctionValue` is applied by inlining the existing user-function machinery (`fn.Closure.Bind` + `EvaluateBodyStatement` + `Evaluate(fn.Body.Return, …)` + `CallFrame` wrapping). Lambdas are NEVER routed through `Evaluate` (they are not values).

5. **Builtin-by-name as the function argument (`map sqrt [...]`) is OUT of scope.** The task wording is "named-function via `let`", and the existing design has no first-class builtins (`ResolveName`, Evaluator.cs). `ApplyCallable`'s `Identifier` arm resolves only `FunctionValue`; a bare builtin name falls through to a `Type` error. A code comment will mark this as intentional.

6. **Error spans anchor at `app.CalleeSpan`** (the `map`/`filter` callee), consistent with builtin error anchoring.

## Implementation Steps

### Step 1: Add the `HigherOrderFunctions` name set
**Rationale:** Single source of truth for the names shared by parser and evaluator; additive and inert until wired, so zero behavior change and smallest possible blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/HigherOrderFunctions.cs` | create | `IsHigherOrder(name)` + `Names` over `{ map, filter }` |
| `tests/Calc.Core.Tests/HigherOrderFunctionsTests.cs` | create | name-membership tests |

#### New Code
```csharp
namespace Calc.Core.Functions;

/// <summary>
/// The set of higher-order built-ins (map, filter, …) that receive their function
/// argument as an un-evaluated AST node (engineering §5.4). Unlike
/// <see cref="BuiltinFunctions"/>, these cannot pre-evaluate every argument: a lambda
/// is not a value (spec §8a). The evaluator special-cases these names before normal
/// builtin dispatch. Recognized but NOT reserved — shadowable (spec §1578). Zero I/O.
/// </summary>
public static class HigherOrderFunctions
{
    private static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal) { "map", "filter" };

    /// <summary>Whether <paramref name="name"/> is a higher-order built-in.</summary>
    public static bool IsHigherOrder(string name) => All.Contains(name);

    /// <summary>The higher-order built-in names (for did-you-mean and tests).</summary>
    public static IEnumerable<string> Names => All;
}
```

#### Tests to Write FIRST (RED phase)
```csharp
using Calc.Core.Functions;
using Xunit;

namespace Calc.Core.Tests;

public class HigherOrderFunctionsTests
{
    [Theory]
    [InlineData("map")]
    [InlineData("filter")]
    public void IsHigherOrder_KnownNames_ReturnsTrue(string name) =>
        Assert.True(HigherOrderFunctions.IsHigherOrder(name));

    [Theory]
    [InlineData("sqrt")]
    [InlineData("reduce")]
    [InlineData("Map")]
    public void IsHigherOrder_UnknownName_ReturnsFalse(string name) =>
        Assert.False(HigherOrderFunctions.IsHigherOrder(name));
}
```

#### Impact on Existing Tests
- None. New class, no call sites yet.

---

### Step 2: Parser — accept a bracket/lambda second argument for a higher-order head
**Rationale:** The AST must be a 2-argument application before the evaluator can do anything; this is the surgical change that unblocks all observable inputs, and it touches only the one `CanStartArgument` arm plus one private helper.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | extend `CanStartArgument` `LBracket` arm; add `HeadIsHigherOrder` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | AST-shape tests for the three callable forms |

#### Current Code (`Parser.cs` lines 641–642)
```csharp
        TokenKind.LBracket =>
            callee is Identifier bracketCallee && BuiltinFunctions.IsBuiltin(bracketCallee.Name),
```

#### New Code
```csharp
        // A bracket literal is an argument when the callee is a known builtin
        // identifier (e.g. `transpose [1,2;3,4]`) OR when we are mid-chain in a
        // higher-order call whose head is map/filter (`map (λ) [v]` — the vector is
        // arg 2). For an ordinary non-builtin callee the '[' stays a postfix index.
        TokenKind.LBracket =>
            (callee is Identifier bracketCallee && BuiltinFunctions.IsBuiltin(bracketCallee.Name))
            || HeadIsHigherOrder(callee),
```

Add the helper near `Flatten`/`CanStartArgument` (uses `Calc.Core.Functions`, already imported via `BuiltinFunctions`):
```csharp
    // True when `callee` is an application chain (or bare identifier) whose head
    // identifier is a higher-order built-in (map/filter). Lets `map (λ) [v]` take the
    // bracket literal as a second argument instead of treating it as postfix indexing.
    private static bool HeadIsHigherOrder(Expr callee)
    {
        var node = callee;
        while (node is FunctionApplication app)
        {
            node = app.Callee;
        }

        return node is Identifier id && HigherOrderFunctions.IsHigherOrder(id.Name);
    }
```

Notes on the three forms (all confirmed by static trace):
- `map (x -> x*2) [v]` / `map (_*2) [v]` / `filter (_>0) [v]`: the `(...)` first arg parses via the existing `LParen` arm (line 650) into an `ArrowLambda` (underscore desugared to `_` param); then the `[v]` is accepted because the chain head is `map`/`filter`.
- `map double [v]`: `map double` → `App(map, double)`, head is `map` → bracket accepted.
- `map (_*2) [1,2; 3,4]`: matrix literal also opens with `[` → accepted.

#### Tests to Write FIRST (RED phase) — follow existing `ParserTests` `Parse(...)` helper
```csharp
[Fact]
public void Parse_MapLambdaVector_ProducesTwoArgApplication()
{
    var program = Parse("map (x -> x * 2) [1, 2, 3]");
    var app = Assert.IsType<FunctionApplication>(program.Statements[0]); // App(App(map, λ), [v])
    var inner = Assert.IsType<FunctionApplication>(app.Callee);
    var head = Assert.IsType<Identifier>(inner.Callee);
    Assert.Equal("map", head.Name);
    Assert.IsType<ArrowLambda>(inner.Argument);
    Assert.IsType<VectorLiteral>(app.Argument);
}

[Fact]
public void Parse_FilterUnderscoreVector_DesugarsToArrowLambda()
{
    var program = Parse("filter (_ > 0) [-2, -1, 0, 1, 2]");
    var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
    var inner = Assert.IsType<FunctionApplication>(app.Callee);
    var lambda = Assert.IsType<ArrowLambda>(inner.Argument);
    Assert.Equal("_", Assert.Single(lambda.Params));
    Assert.IsType<VectorLiteral>(app.Argument);
}

[Fact]
public void Parse_MapNamedFunctionVector_ProducesTwoArgApplication()
{
    var program = Parse("map double [1, 2, 3]");
    var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
    var inner = Assert.IsType<FunctionApplication>(app.Callee);
    Assert.IsType<Identifier>(inner.Argument); // arg1 = double (Identifier)
    Assert.IsType<VectorLiteral>(app.Argument);
}

[Fact]
public void Parse_MapLambdaMatrix_ProducesTwoArgApplication()
{
    var program = Parse("map (_ * 2) [1, 2; 3, 4]");
    var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
    Assert.IsType<MatrixLiteral>(app.Argument);
}
```

#### Impact on Existing Tests
- None. `map`/`filter` previously produced parse/undefined errors, so no prior passing test exercised them. The change only *adds* acceptance and is gated on `HeadIsHigherOrder`, leaving `f v[0]` indexing untouched.

---

### Step 3: Evaluator — special-case `map`/`filter` and apply the callable per element
**Rationale:** The core behavior. Lands once the AST shape is correct (Step 2) and the name set exists (Step 1). All additions are `private` instance methods; no public Core API changes.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | intercept in `EvaluateApplication`; add `EvaluateHigherOrder`, `EvalMap`, `EvalFilter`, `ApplyCallable` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | behaviors 1–8 + edge cases |

#### Current Code (`Evaluator.cs` lines 469–481)
```csharp
        if (head is not Identifier callee)
        {
            throw new CalcError(
                ErrorKind.Type, app.CalleeSpan,
                "this value is not a function and cannot be applied");
        }

        // A user-defined function takes priority over (shadows) a builtin of the
        // same name, consistent with let-bindings shadowing constants elsewhere.
        if (env.TryLookup(callee.Name, out var bound) && bound is Types.FunctionValue fn)
        {
            return ApplyUserFunction(fn, args, app.CalleeSpan, env);
        }
```

#### New Code (insert the higher-order intercept between the shadow check and the builtin branch; reuse the already-fetched `bound`)
```csharp
        if (head is not Identifier callee)
        {
            throw new CalcError(
                ErrorKind.Type, app.CalleeSpan,
                "this value is not a function and cannot be applied");
        }

        // A user-defined function takes priority over (shadows) a builtin of the
        // same name, consistent with let-bindings shadowing constants elsewhere.
        if (env.TryLookup(callee.Name, out var bound) && bound is Types.FunctionValue fn)
        {
            return ApplyUserFunction(fn, args, app.CalleeSpan, env);
        }

        // Higher-order built-ins (map/filter) receive their FUNCTION argument as a raw
        // AST node — a lambda is not a value (spec §8a, engineering §5.4). A user
        // FunctionValue of the same name shadows them (handled above), matching builtin
        // shadowing semantics.
        if (HigherOrderFunctions.IsHigherOrder(callee.Name))
        {
            return EvaluateHigherOrder(callee.Name, args, app.CalleeSpan, env);
        }
```

Add the new private methods (placed after `ApplyUserFunction`/`EvaluateBodyStatement`):
```csharp
    // Dispatch a higher-order built-in. Both map and filter take exactly
    // (function, collection), where `function` is an un-evaluated Expr (an
    // ArrowLambda or an Identifier naming a FunctionValue) and `collection` is
    // evaluated normally.
    private CalcValue EvaluateHigherOrder(
        string name, ImmutableArray<Expr> args, SourceSpan span, Environment env)
    {
        if (args.Length != 2)
        {
            throw new CalcError(
                ErrorKind.Arity, span,
                $"'{name}' requires 2 arguments (a function and a collection), got {args.Length}");
        }

        var fnArg = args[0];
        var collection = Evaluate(args[1], env);

        return name switch
        {
            "map" => EvalMap(fnArg, collection, span, env),
            "filter" => EvalFilter(fnArg, collection, span, env),
            _ => throw new InvalidOperationException($"'{name}' is not a higher-order built-in"),
        };
    }

    // map f coll: apply f to each element. On a vector → vector; on a matrix →
    // element-wise, shape preserved (spec §7, engineering §14.2). A non-collection
    // second argument is a Type error.
    private CalcValue EvalMap(Expr fnArg, CalcValue collection, SourceSpan span, Environment env)
    {
        switch (collection)
        {
            case VectorValue v:
            {
                var builder = ImmutableArray.CreateBuilder<CalcValue>(v.Elements.Length);
                foreach (var element in v.Elements)
                {
                    builder.Add(ApplyCallable(fnArg, element, span, env));
                }

                return new VectorValue(builder.MoveToImmutable());
            }

            case MatrixValue m:
            {
                var builder = ImmutableArray.CreateBuilder<CalcValue>(m.Elements.Length);
                foreach (var element in m.Elements)
                {
                    builder.Add(ApplyCallable(fnArg, element, span, env));
                }

                return new MatrixValue(m.Rows, m.Cols, builder.MoveToImmutable());
            }

            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"map requires a vector or matrix, not a {TypeName.Of(collection)}",
                    hint: "map applies a function to each element, e.g. map (_ * 2) [1, 2, 3]");
        }
    }

    // filter pred coll: keep vector elements where pred returns a true BooleanValue.
    // A non-boolean predicate result is a Type error. Matrices have no defined filter
    // shape → Type.
    private CalcValue EvalFilter(Expr fnArg, CalcValue collection, SourceSpan span, Environment env)
    {
        if (collection is not VectorValue v)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"filter requires a vector, not a {TypeName.Of(collection)}",
                hint: "filter keeps the vector elements a predicate accepts, e.g. filter (_ > 0) [-1, 0, 1]");
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>();
        foreach (var element in v.Elements)
        {
            var verdict = ApplyCallable(fnArg, element, span, env);
            if (verdict is not BooleanValue boolean)
            {
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"filter's predicate must return a boolean, not a {TypeName.Of(verdict)}",
                    hint: "use a comparison, e.g. filter (_ > 0) [-1, 0, 1]");
            }

            if (boolean.Value)
            {
                builder.Add(element);
            }
        }

        return new VectorValue(builder.ToImmutable());
    }

    // Apply a 1-argument callable to one element value in a child environment. The
    // callable is one of: an inline ArrowLambda (incl. desugared underscore lambda),
    // or an Identifier resolving to a 1-parameter FunctionValue. Any other form (e.g.
    // a bare builtin name — builtins are not first-class, out of scope here) or arity
    // ≠ 1 raises Arity/Type. Lambdas are NEVER routed through Evaluate (not values).
    private CalcValue ApplyCallable(Expr fnArg, CalcValue element, SourceSpan span, Environment env)
    {
        switch (fnArg)
        {
            case ArrowLambda lambda:
                if (lambda.Params.Length != 1)
                {
                    throw new CalcError(
                        ErrorKind.Arity, span,
                        $"this lambda takes {lambda.Params.Length} arguments, but a 1-argument function is required here",
                        hint: "map and filter pass one element at a time; use a single-parameter lambda");
                }

                return Evaluate(lambda.Body, env.Bind(lambda.Params[0], element));

            case Identifier id when env.TryLookup(id.Name, out var bound) && bound is Types.FunctionValue fn:
                if (fn.Parameters.Length != 1)
                {
                    throw new CalcError(
                        ErrorKind.Arity, span,
                        $"'{fn.Name}' requires {fn.Parameters.Length} arguments, but a 1-argument function is required here");
                }

                // Mirror ApplyUserFunction exactly (closure scope, body statements,
                // call-frame wrapping) without synthesising a literal Expr.
                var scope = fn.Closure.Bind(fn.Parameters[0], element);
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
                    throw error.WithCallSite(new CallFrame(fn.Name, span.Line));
                }

            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    "the first argument to map/filter must be a function or lambda",
                    hint: "pass a lambda (x -> ...), an underscore form (_ * 2), or a named function");
        }
    }
```

#### Tests to Write FIRST (RED phase) — append to `EvaluatorTests.cs` (`Evaluate`/`EvaluateLast` helpers per file conventions)
```csharp
// P3-010: higher-order map/filter
[Theory]
[InlineData("map (x -> x * 2) [1, 2, 3]", "[2, 4, 6]")]    // behavior 1: arrow lambda
[InlineData("map (_ * 2) [1, 2, 3]", "[2, 4, 6]")]         // behavior 2: underscore
[InlineData("filter (_ > 0) [-2, -1, 0, 1, 2]", "[1, 2]")] // behavior 4
[InlineData("filter (_ > 100) [1, 2, 3]", "[]")]           // behavior 5: empty result
[InlineData("map (_ * 2) [1, 2; 3, 4]", "[2, 4; 6, 8]")]   // behavior 6: matrix element-wise
public void Evaluate_HigherOrder_ProducesExpected(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

[Fact] // behavior 3: named-function argument
public void Evaluate_MapNamedFunction_ProducesExpected() =>
    Assert.Equal("[2, 4, 6]",
        ValueFormatter.Format(EvaluateLast("let double x = x * 2; map double [1, 2, 3]")));

[Fact] // behavior 7: predicate returns a number → Type
public void Evaluate_FilterNonBooleanPredicate_RaisesType() =>
    Assert.Equal(ErrorKind.Type,
        Assert.Throws<CalcError>(() => Evaluate("filter (_ + 1) [1, 2, 3]")).Kind);

[Fact] // behavior 8: arity-2 lambda → Arity
public void Evaluate_MapArityTwoLambda_RaisesArity() =>
    Assert.Equal(ErrorKind.Arity,
        Assert.Throws<CalcError>(() => Evaluate("map (x y -> x + y) [1, 2, 3]")).Kind);

[Fact] // map over a non-collection → Type
public void Evaluate_MapOnScalar_RaisesType() =>
    Assert.Equal(ErrorKind.Type,
        Assert.Throws<CalcError>(() => Evaluate("map (_ * 2) 5")).Kind);

[Fact] // empty input maps to empty output
public void Evaluate_MapEmptyVector_ReturnsEmpty() =>
    Assert.Equal("[]", ValueFormatter.Format(Evaluate("map (_ * 2) []")));

[Fact] // filter on a non-vector → Type
public void Evaluate_FilterOnMatrix_RaisesType() =>
    Assert.Equal(ErrorKind.Type,
        Assert.Throws<CalcError>(() => Evaluate("filter (_ > 0) [1, 2; 3, 4]")).Kind);
```

#### Impact on Existing Tests
- None. The intercept fires only for `map`/`filter`, which had no passing tests before. `BuiltinFunctions.IsBuiltin("map")` stays `false`, so `:info`, did-you-mean, and the `let`-shadow warning are unchanged for these names (no shadow warning for higher-order names — consistent with spec §1578 referencing only built-in function names; deliberately left out of scope).

---

### Step 4: Help text (`:help` and `--help`)
**Rationale:** Doc-only, required by DoD ("`:help` lists map and filter"). Isolated, no behavior risk.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Repl/ReplCommands.cs` | modify | add map/filter to `HelpText()` prose (not a `:`-command) |
| `src/Calc.Cli/Program.cs` | modify | extend the vectors/matrices block in `HelpText()` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | assert `--help` mentions map/filter (added in Step 5) |

#### New Code (REPL `HelpText()` prose, appended after the command list)
```
Higher-order functions: map and filter take a lambda (x -> ...), an underscore
form (_ * 2), or a named function — e.g. map (_ * 2) [1, 2, 3], filter (_ > 0) v.
```

#### New Code (CLI `HelpText()` — extend the matrices block, around lines 195–196)
```
    Higher-order: map and filter apply a function to a collection. The function may
    be a lambda (map (x -> x * 2) [1, 2, 3]), an underscore form (map (_ * 2) v), or
    a named function (let double x = x * 2; map double v). filter keeps elements whose
    predicate is true (filter (_ > 0) [-1, 0, 1] is [1]); no matches gives [].
```

#### Impact on Existing Tests
- If a REPL/CLI help golden test asserts the exact help string, it must be updated to include the new lines. Check `ReplCommandsTests` / `CliTests` for an exact-help assertion during execution; update if present (substring assertions are unaffected).

---

### Step 5: Golden + integration tests
**Rationale:** DoD requires a golden test for the spec §7 forms and an integration test exercising the real binary. Isolated to docs + generated artifact + the integration project.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | add a ```` ```calc ```` block with map/filter `#=>` examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | run `python3 scripts/gen-golden.py` (NOT hand-edited) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | real-binary map/filter/empty-filter + error-path tests |

#### Golden examples (add to `docs/golden/examples.md`; expected strings must match the formatter's **spaced** matrix form exactly)
```calc
map (x -> x * 2) [1, 2, 3]                   #=> [2, 4, 6]
map (_ * 2) [1, 2, 3]                        #=> [2, 4, 6]
let double x = x * 2; map double [1, 2, 3]   #=> [2, 4, 6]
filter (_ > 0) [-2, -1, 0, 1, 2]             #=> [1, 2]
filter (_ > 100) [1, 2, 3]                   #=> []
map (_ * 2) [1, 2; 3, 4]                     #=> [2, 4; 6, 8]
```
After editing, regenerate the TSV and commit it (CI runs `gen-golden.py --check`):
```bash
python3 scripts/gen-golden.py
```

#### Integration tests (`CliTests.cs`, follow `RunCli` conventions, lines ~1612–1638)
```csharp
// ─── P3-010: higher-order map/filter ───
[Theory]
[InlineData("map (x -> x * 2) [1, 2, 3]", "[2, 4, 6]")]
[InlineData("map (_ * 2) [1, 2, 3]", "[2, 4, 6]")]
[InlineData("let double x = x * 2; map double [1, 2, 3]", "[2, 4, 6]")]
[InlineData("filter (_ > 0) [-2, -1, 0, 1, 2]", "[1, 2]")]
[InlineData("filter (_ > 100) [1, 2, 3]", "[]")]            // empty-filter via the real binary
[InlineData("map (_ * 2) [1, 2; 3, 4]", "[2, 4; 6, 8]")]
public void Cli_HigherOrder_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_FilterNonBooleanPredicate_WritesTypeErrorExit3()
{
    var result = RunCli("-e", "filter (_ + 1) [1, 2, 3]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[type]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_MapArityTwoLambda_WritesArityErrorExit3()
{
    var result = RunCli("-e", "map (x y -> x + y) [1, 2, 3]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[arity]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_Help_AdvertisesHigherOrder()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("map", result.Stdout);
    Assert.Contains("filter", result.Stdout);
}
```

#### Impact on Existing Tests
- None beyond the help-text note in Step 4. Verify the exact error exit code (3) against existing CLI error tests during execution and align if the convention differs.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/HigherOrderFunctionsTests.cs` | `IsHigherOrder_*` | new | add (Step 1) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_Map*/Parse_Filter*` | new | add (Step 2) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_HigherOrder_*`, error/edge cases | new | add (Step 3) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | spec map/filter rows | new (generated) | regenerate via `gen-golden.py` (Step 5) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_HigherOrder_*`, error + help | new | add (Steps 4–5) |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | exact `:help` assertion (if any) | maybe breaks | update help expectation if an exact-string assert exists |
| — (all other existing tests) | — | none | — |

## Risks and Edge Cases

- **Risk: parser does not consume the vector (the actual blocker, confirmed empirically).** → **Mitigation:** `HeadIsHigherOrder` extension to `CanStartArgument`'s `LBracket` arm; covered by dedicated parser AST-shape tests (Step 2).
- **Risk: `map`/`filter` shadowed by `let map x = …`.** → **Mitigation:** the user `FunctionValue` binding is checked before the higher-order intercept (Evaluator.cs line 478), so the user function wins, consistent with builtin shadowing. The parser still parses `map (…) [..]` as a 2-arg app; `ApplyUserFunction` then arity-errors if the user `map` is not 2-arg — acceptable and consistent.
- **Edge case: NaN elements (`map (_ * 2) [NaN, 1]`).** → **Handling:** per-element arithmetic flows through normal `Evaluate`; NaN dominance is automatic. No special code.
- **Edge case: unit-carrying scalars (`map (_ * 2) [5 m, …]`).** → **Handling:** elements pass through `Evaluate` unchanged; units flow naturally. Unit-propagation specifics are deferred to P3-019 — do NOT add unit logic and do NOT assert unit behavior in P3-010 tests.
- **Edge case: empty input (`map (_ * 2) []`, `filter (_ > 100) […]`).** → **Handling:** `VectorValue([])` round-trips; the formatter prints `[]` (ValueFormatter.cs line 84). Covered by tests.
- **Edge case: non-collection second argument (`map (_ * 2) 5`).** → **Handling:** `EvalMap` default arm → Type error. Tested.
- **Edge case: filter on a matrix (no defined shape).** → **Handling:** `EvalFilter` rejects non-`VectorValue` → Type error. Tested.
- **Edge case: predicate returns non-boolean (behavior 7).** → **Handling:** per-element `is BooleanValue` check → Type error. Tested.
- **Edge case: arity-2 lambda / arity-2 named function (behavior 8).** → **Handling:** `ApplyCallable` checks `Params.Length != 1` / `Parameters.Length != 1` → Arity error. Tested.
- **Risk: golden matrix string mismatch** (`[2,4; 6,8]` vs the formatter's `[2, 4; 6, 8]`). → **Mitigation:** use the spaced form in `examples.md`; verified against existing matrix output.
- **Risk: `gen-golden.py --check` fails in CI if the TSV is not regenerated.** → **Mitigation:** run `python3 scripts/gen-golden.py` after editing `examples.md` and commit the regenerated TSV.
- **Decision (documented): builtin-by-name function argument (`map sqrt [...]`) is out of scope** — `ApplyCallable`'s `Identifier` arm resolves only `FunctionValue`; a bare builtin name hits the Type-error default. Consistent with the existing no-first-class-builtins design and the task's "named-function via `let`" wording. Marked with a code comment.
- **Decision (documented): no shadow warning for shadowing `map`/`filter`** — they are not in `BuiltinFunctions`, and spec §1578 references only built-in function names. Kept out of scope to avoid creep.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
python3 scripts/gen-golden.py --check
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "map (x -> x * 2) [1, 2, 3]"      # [2, 4, 6]
dotnet run --project src/Calc.Cli -- -e "map (_ * 2) [1, 2, 3]"           # [2, 4, 6]
dotnet run --project src/Calc.Cli -- -e "let double x = x * 2; map double [1, 2, 3]"  # [2, 4, 6]
dotnet run --project src/Calc.Cli -- -e "filter (_ > 0) [-2, -1, 0, 1, 2]"  # [1, 2]
dotnet run --project src/Calc.Cli -- -e "filter (_ > 100) [1, 2, 3]"      # []
```
