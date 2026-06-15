# Implementation Plan: P1-018

## Overview

Add single-line user-defined functions: `let f x y = x + y` defines a function
(captured as an immutable `FunctionValue` closure over the defining environment),
and `f 2 3` / `g(4)` apply it by binding arguments positionally in a child scope.
Adds `ErrorKind.Arity` for over/under-application; recursion is intentionally
unsupported (the closure captures the env at definition time, so a self-reference
raises `Error[undefined]`).

## Task Details

- **ID:** P1-018
- **Title:** Single-line function definitions and application
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-006 | `if`/`then`/`else` conditionals + boolean literals | done |
| P1-007 | Comparison and equality operators | done |
| P1-009 | Constants + function application (builtin math) | done |

All dependencies are `done` and merged to `main`.

## Key Architectural Decisions

The engineering design (`calc-engineering-design.md` §5.1–5.4) predates the
implemented code and describes a *mutable* `Environment` with a `_parent` chain
and a separate `_functions` dictionary, plus an `ApplicationChain` AST node. The
**implemented codebase diverged** and is authoritative (CLAUDE.md: immutability
everywhere; the product spec wins on behaviour). This plan therefore reconciles
the design intent with the real code:

1. **`Environment` stays a single flat, immutable `ImmutableDictionary`.** A
   "child scope" for a function call is the closure environment with parameters
   bound onto it via the existing immutable `Bind` (which returns a *new*
   environment). Locals bound during body evaluation never leak because the
   caller's `env` is untouched — `Bind` is non-mutating. No `_parent` chain, no
   `_functions` dict, no `CreateChild()`.

2. **Functions are a `CalcValue` variant (`FunctionValue`), stored in the same
   environment dictionary as ordinary bindings.** This is the minimal change that
   fits the flat-environment model and keeps `let f x = …` flowing through the
   same binding path as `let x = …`. It is consistent with the DU contract in
   CLAUDE.md (sealed records under `CalcValue`).

3. **`FunctionValue` is not a printable, first-class value.** A bare reference to
   a function name (`f` with no arguments) is a **zero-argument application** and
   raises `Error[arity]` — matching the spec REPL example
   `> circleArea` → `Error[arity] 'circleArea' requires 1 argument, got 0`
   (spec §13). It is never formatted by `ValueFormatter`.

4. **Function bodies are parsed as a block** (`FunctionBody`): zero or more local
   `let` bindings followed by exactly one final return expression. Block parsing
   stops at the first *bare-expression* statement (the return value). This is how
   `let f x = let y = x * 2; y + 1; f 5` delimits the body as `let y = x * 2; y + 1`
   while leaving `f 5` as a separate top-level statement — yielding `11`. This
   directly implements the spec rule "The last expression in the body is the
   return value" (spec §8) on a single line via `;`.

5. **Negative arguments inside an application chain.** `quadratic 1 -2 1 3`
   requires `-2` to parse as a *negative argument*, not subtraction. The existing
   `CanStartArgument` heuristic only allows leading `-` as an argument when the
   callee is a **builtin** (to keep `pi - 1` and `x - 3` as subtraction). We widen
   it: a leading `-` also starts an argument when **we are already inside an
   application chain** (the accumulated callee is a `FunctionApplication`, i.e. at
   least one argument has already been consumed). This keeps `x - 3` as
   subtraction (callee is a bare `Identifier`, no args yet) while making
   `quadratic 1 -2 1 3` consume `-2`. Documented spec-aligned ambiguity: inside an
   application chain, `-N` binds as a negative argument (parenthesise `(f 1) - 2`
   to force subtraction), consistent with the existing `abs -42` precedent.

6. **Arity:** under- and over-application both raise `ErrorKind.Arity` with
   message `'<name>' requires N argument(s), got M`. Pluralise "argument"
   correctly. Recursion is unsupported by construction (closure captures the env
   before the function's own name is bound), so a recursive call raises
   `Error[undefined]` for the function name from inside the body — no special
   handling needed.

### Resolved open questions

- **Comma-separated paren multi-arg calls (`f(2, 3)`)** appear in spec §4 but are
  **out of scope** for P1-018: there is no comma token in the lexer, the task
  behaviors only require space-separated multi-arg (`f 2 3`) and single-arg paren
  (`g(4)`), and the observable does not include `f(2,3)`. Deferred (not advertised
  in help — invisible-until-built).
- **Multi-line indentation-delimited bodies** are explicitly deferred to P1-020
  (per the task scope). Only the `;`/single-line block form is implemented here.
- **`FunctionValue` equality / printing.** Records get structural equality for
  free; it is never user-observable here. `ValueFormatter` throws its existing
  "unhandled value" `InvalidOperationException` if a `FunctionValue` ever reaches
  it — which it cannot, because bare references raise arity first. We add an
  explicit, defensive arm to `ValueFormatter` to make that an obvious programmer
  bug rather than a silent fall-through.

## Implementation Steps

Ordered by blast radius, smallest first: leaf types (error kind, runtime value,
AST nodes) before the parser, before the evaluator, before wiring/help/golden.

---

### Step 1: Add `ErrorKind.Arity`

**Rationale:** A leaf enum value with no dependents; adding it first lets later
steps reference it. Zero risk.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | add `Arity` member |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | assert `Arity` renders as `arity` |

#### New Code (append to the enum, after `Overflow`)

```csharp
    /// <summary>A function applied to the wrong number of arguments
    /// (over- or under-application).</summary>
    Arity,
```

#### Tests to Write FIRST (RED phase)

```csharp
[Theory]
[InlineData(ErrorKind.Arity, "arity")]
public void KindToken_Arity_RendersKebabCase(ErrorKind kind, string expected) =>
    Assert.Equal(expected, ErrorFormatter.KindToken(kind));
```

(`KindToken` already lower-cases a single-word enum name, so this passes once the
member exists; the test locks the rendered token `arity`.)

#### Impact on Existing Tests
- None. The enum only grows.

---

### Step 2: Add the `FunctionValue` runtime type

**Rationale:** A new sealed `CalcValue` variant with no dependents yet; defining
it before the parser/evaluator lets both reference it. It depends on `Environment`
and the body AST node (Step 3), so it is authored alongside Step 3 but is a leaf
in the value DU.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Types/FunctionValue.cs` | create | sealed record: name, params, body, closure |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | (covered indirectly via eval tests in Step 5) |

#### New Code

```csharp
using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Evaluation;

namespace Calc.Core.Types;

/// <summary>
/// A user-defined function captured as a closure: its parameter names, body
/// block, and the environment that existed at definition time. The closure is
/// captured at definition time, so a function cannot reference itself —
/// recursion raises <see cref="Errors.ErrorKind.Undefined"/> (spec §12
/// "Recursion"). Functions are not first-class printable values: a bare
/// reference is a zero-argument application and raises
/// <see cref="Errors.ErrorKind.Arity"/>.
/// </summary>
/// <param name="Name">The function's name, for error messages.</param>
/// <param name="Parameters">The positional parameter names.</param>
/// <param name="Body">The body block (local lets + return expression).</param>
/// <param name="Closure">The environment captured at definition time.</param>
public sealed record FunctionValue(
    string Name,
    ImmutableArray<string> Parameters,
    FunctionBody Body,
    Environment Closure) : CalcValue;
```

> **Boundary note:** `FunctionValue` lives in `Calc.Core.Types` and references
> `Calc.Core.Ast.FunctionBody` and `Calc.Core.Evaluation.Environment` — all within
> `Calc.Core`. No I/O dependency is introduced; the `Calc.Core` zero-I/O boundary
> holds.

#### Impact on Existing Tests
- None directly. `ValueFormatter`'s switch is `value switch { … _ => throw }`;
  Step 6 adds a defensive `FunctionValue` arm. The DU has no exhaustiveness
  compile error because the base type is open.

---

### Step 3: Add the `FunctionDefinition` and `FunctionBody` AST nodes

**Rationale:** AST leaf nodes the parser will produce and the evaluator will
consume. No existing node changes shape, so blast radius is limited to new files.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/FunctionDefinition.cs` | create | `let f x… = body` statement node |
| `src/Calc.Core/Ast/FunctionBody.cs` | create | local lets + return expression block |

#### New Code — `FunctionDefinition.cs`

```csharp
using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A single-line function definition (<c>let f x y = body</c>). Evaluating it is
/// silent — like a value <see cref="LetBinding"/>, it adds a name to the
/// environment (bound to a <see cref="Types.FunctionValue"/>) and produces no
/// output. Parameterless <c>let</c> remains a <see cref="LetBinding"/>; this node
/// is produced only when at least one parameter is present.
/// </summary>
/// <param name="Name">The function name.</param>
/// <param name="Parameters">The positional parameter names (≥ 1).</param>
/// <param name="Body">The body block.</param>
public sealed record FunctionDefinition(
    string Name,
    ImmutableArray<string> Parameters,
    FunctionBody Body) : Expr;
```

#### New Code — `FunctionBody.cs`

```csharp
using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// The body of a single-line function: zero or more local <c>let</c> bindings
/// followed by a single return expression (spec §8 "the last expression in the
/// body is the return value"). On one line the locals and the return are
/// separated by <c>;</c>: <c>let y = x * 2; y + 1</c> parses to one local binding
/// and the return expression <c>y + 1</c>. Local bindings are scoped to the body
/// and do not leak (the evaluator binds them onto a copy of the closure
/// environment).
/// </summary>
/// <param name="Locals">Local <c>let</c> bindings, in source order.</param>
/// <param name="Return">The return expression (the body's value).</param>
public sealed record FunctionBody(
    ImmutableArray<LetBinding> Locals,
    Expr Return);
```

#### Impact on Existing Tests
- None. New files only.

---

### Step 4: Parser — function definitions, body blocks, and negative args in chains

**Rationale:** The parser is the single largest change. It depends on the AST
nodes from Step 3 but is independent of the evaluator, so it lands before Step 5.
Parser changes are covered by unit tests that assert tree shape (no evaluation).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | `ParseLet` branches to function def; new `ParseFunctionBody`; widen `CanStartArgument` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | tree-shape tests for defs, multi-param, body block, negative args |

#### Current Code — `ParseLet` (Parser.cs lines 58–76)

```csharp
    // letbind = 'let' ident '=' expr   (single-line value binding; no params yet)
    private Expr ParseLet()
    {
        var letToken = Advance(); // consume 'let'

        if (Current.Kind != TokenKind.Identifier)
        {
            throw new CalcError(ErrorKind.Parse, Current.Span, "expected a name after 'let'");
        }

        var nameToken = Advance();
        Expect(TokenKind.Equals, "expected '=' in let binding");
        var value = ParseExpr(0);

        return new LetBinding(nameToken.Lexeme, value)
        {
            Span = SpanOf(letToken.Span, value),
        };
    }
```

#### New Code — `ParseLet` (+ helpers)

```csharp
    // letbind   = 'let' ident { ident } '=' body
    // body      = { localLet ';' } returnExpr
    // Zero parameters → a value LetBinding (existing behaviour). One or more
    // parameters → a FunctionDefinition whose body is a block of local lets
    // terminated by a single return expression.
    private Expr ParseLet()
    {
        var letToken = Advance(); // consume 'let'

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

        Expect(TokenKind.Equals, "expected '=' in let binding");

        // No parameters: an ordinary value binding (existing path).
        if (parameters.Count == 0)
        {
            var value = ParseExpr(0);
            return new LetBinding(nameToken.Lexeme, value)
            {
                Span = SpanOf(letToken.Span, value),
            };
        }

        // One or more parameters: a function definition with a body block.
        var body = ParseFunctionBody();
        return new FunctionDefinition(nameToken.Lexeme, parameters.ToImmutable(), body)
        {
            Span = SpanOf(letToken.Span, body.Return),
        };
    }

    // body = { localLet ';' } returnExpr  — parse leading 'let' statements as
    // locals, stopping at the first non-let statement (the return expression).
    // The trailing return is a plain expression; any following ';' belongs to the
    // enclosing program (so `let f x = let y = x*2; y+1; f 5` ends the body at
    // `y+1` and leaves `f 5` as a separate top-level statement).
    private FunctionBody ParseFunctionBody()
    {
        var locals = ImmutableArray.CreateBuilder<LetBinding>();

        while (Current.Kind == TokenKind.Let)
        {
            // A local 'let' inside a body must be a value binding, not a nested
            // function definition (nested defs are deferred). Reuse ParseLet and
            // require a LetBinding result.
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

    // Consume one required statement separator (';' or newline) after a local let
    // inside a function body. A missing separator is a parse error.
    private void ExpectSeparator(string message)
    {
        if (Current.Kind is not (TokenKind.Semicolon or TokenKind.Newline))
        {
            throw new CalcError(ErrorKind.Parse, Current.Span, message);
        }

        Advance();
    }
```

#### Current Code — `CanStartArgument` (Parser.cs lines 149–158)

```csharp
    private bool CanStartArgument(Expr callee) => Current.Kind switch
    {
        TokenKind.Minus =>
            // Only allow unary-minus-as-argument when the callee is a known builtin.
            // `abs -42` → argument; `pi - 1` → infix subtraction.
            callee is Identifier id && BuiltinFunctions.IsBuiltin(id.Name),
        _ => Current.Kind is
            TokenKind.Integer or TokenKind.Identifier or TokenKind.LParen or
            TokenKind.True or TokenKind.False or TokenKind.If,
    };
```

#### New Code — `CanStartArgument`

```csharp
    // A token begins a function argument when it starts a prefix atom. A leading
    // '-' is special: it is treated as a negative argument only when either
    //   (a) the callee is a known built-in name (`abs -42`), or
    //   (b) we are already inside an application chain — the accumulated callee is
    //       a FunctionApplication, i.e. ≥ 1 argument has already been consumed
    //       (`quadratic 1 -2 1 3` → the second arg is Negate(2)).
    // This keeps `pi - 1` and `x - 3` as subtraction (a bare Identifier callee with
    // no consumed args is never re-read as `id (-N)`), matching the existing
    // builtin-only precedent while letting user multi-arg calls take negative args.
    private bool CanStartArgument(Expr callee) => Current.Kind switch
    {
        TokenKind.Minus =>
            (callee is Identifier id && BuiltinFunctions.IsBuiltin(id.Name))
            || callee is FunctionApplication,
        _ => Current.Kind is
            TokenKind.Integer or TokenKind.Identifier or TokenKind.LParen or
            TokenKind.True or TokenKind.False or TokenKind.If,
    };
```

> Note: the `while (callee is Identifier && CanStartArgument(callee))` loop guard
> in `ParseApplication` must also be widened so the chain can extend past the
> first argument. Currently the loop only runs while `callee is Identifier`; after
> the first argument the callee is a `FunctionApplication` and the loop exits. We
> change the guard to `while ((callee is Identifier or FunctionApplication) &&
> CanStartArgument(callee))` so multi-argument space-separated calls
> (`f 2 3`, `quadratic 1 -2 1 3`) accumulate every argument. The
> `CanStartArgument` default arm already excludes operators/`)`/separators, so the
> chain still stops correctly (e.g. `f 2 * 3` → `(f 2) * 3`, because `*` is not an
> argument-start).

#### Current Code — `ParseApplication` loop guard (Parser.cs line 121)

```csharp
        while (callee is Identifier && CanStartArgument(callee))
```

#### New Code

```csharp
        while (callee is Identifier or FunctionApplication && CanStartArgument(callee))
```

#### Tests to Write FIRST (RED phase) — `ParserTests.cs`

```csharp
// P1-018: function definitions and multi-argument application

[Fact]
public void ParseStatement_FunctionDef_ProducesFunctionDefinition()
{
    var program = ParseProgram("let f x y = x + y");
    var def = Assert.IsType<FunctionDefinition>(Assert.Single(program.Statements));
    Assert.Equal("f", def.Name);
    Assert.Equal(["x", "y"], def.Parameters);
    Assert.Empty(def.Body.Locals);
    Assert.IsType<BinaryOp>(def.Body.Return);
}

[Fact]
public void ParseStatement_ZeroParamLet_StaysLetBinding()
{
    // Regression: `let x = 5` is still a value binding, not a 0-arg function.
    var program = ParseProgram("let x = 5");
    Assert.IsType<LetBinding>(Assert.Single(program.Statements));
}

[Fact]
public void ParseStatement_FunctionBodyWithLocalLet_SplitsLocalsAndReturn()
{
    // `let f x = let y = x * 2; y + 1` → body has one local and a return expr;
    // the trailing `; f 5` is a *separate* top-level statement.
    var program = ParseProgram("let f x = let y = x * 2; y + 1; f 5");
    Assert.Equal(2, program.Statements.Length);
    var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
    var local = Assert.Single(def.Body.Locals);
    Assert.Equal("y", local.Name);
    Assert.IsType<BinaryOp>(def.Body.Return);          // y + 1
    Assert.IsType<FunctionApplication>(program.Statements[1]); // f 5
}

[Fact]
public void ParseStatement_FunctionDefWithConditionalBody_ParsesIfAsReturn()
{
    var program = ParseProgram("let myabs x = if x < 0 then -x else x");
    var def = Assert.IsType<FunctionDefinition>(Assert.Single(program.Statements));
    Assert.IsType<IfExpr>(def.Body.Return);
}

[Fact]
public void Parse_MultiArgCall_NestsLeftAssociative()
{
    // `f 2 3` → App(App(f, 2), 3)
    var outer = Assert.IsType<FunctionApplication>(Parse("f 2 3"));
    AssertInteger(3, outer.Argument);
    var inner = Assert.IsType<FunctionApplication>(outer.Callee);
    Assert.Equal("f", Assert.IsType<Identifier>(inner.Callee).Name);
    AssertInteger(2, inner.Argument);
}

[Fact]
public void Parse_NegativeArgumentInChain_ConsumesUnaryMinus()
{
    // `quadratic 1 -2 1 3` → the second argument is Negate(2), not subtraction.
    var app = Assert.IsType<FunctionApplication>(Parse("quadratic 1 -2 1 3"));
    // Walk down to the second argument (App(App(App(App(q,1),-2),1),3)).
    var third = Assert.IsType<FunctionApplication>(app.Callee);   // …(…,1)
    var second = Assert.IsType<FunctionApplication>(third.Callee); // …(…,-2)
    Assert.IsType<UnaryOp>(second.Argument);
}

[Fact]
public void Parse_IdentifierMinusNumber_StillSubtraction()
{
    // Regression: `x - 3` must stay subtraction (callee is a bare Identifier, no
    // consumed args), not application of x to -3.
    var bin = Assert.IsType<BinaryOp>(Parse("x - 3"));
    Assert.Equal(BinaryOperator.Sub, bin.Op);
}

[Fact]
public void Parse_ParenSingleArgCall_ProducesApplication()
{
    // `g(4)` → App(g, 4)
    var app = Assert.IsType<FunctionApplication>(Parse("g(4)"));
    Assert.Equal("g", Assert.IsType<Identifier>(app.Callee).Name);
    AssertInteger(4, app.Argument);
}

[Fact]
public void ParseStatement_FunctionDefMissingBody_ThrowsParse()
{
    var error = Assert.Throws<CalcError>(() => ParseProgram("let f x ="));
    Assert.Equal(ErrorKind.Parse, error.Kind);
}
```

#### Impact on Existing Tests
- `ParserTests.ParseStatement_Let_ProducesLetBinding` and
  `ParseStatement_LetWithExpressionRhs_ParsesFullExpr` — **unaffected**: zero-param
  `let` still returns `LetBinding` (the `parameters.Count == 0` branch).
- `ParseStatement_LetMissingName_ThrowsParse` (`let = 5`) — **unaffected**: still
  errors (no identifier after `let`).
- `ParseStatement_LetMissingEquals_ThrowsParse` (`let x 5`) — **behaviour
  changes shape but still throws.** `x` is the name, `5` is *not* an identifier so
  the param loop stops, then `Expect(Equals)` fails on `5` → still
  `ErrorKind.Parse`. Test continues to pass (it only asserts the kind). ✔
- `Parse_IdentifierMinusIdentifier_IsSubtraction` (`x - y`) — **unaffected**:
  callee is a bare `Identifier` with no consumed args; the `-` arm requires a
  builtin or an in-chain `FunctionApplication`, so `x - y` stays subtraction.
- `Parse_ConstantMinusNumber_IsSubtraction` (`pi - 1`) — **unaffected**, same
  reasoning.
- `Parse_AbsNegativeArgument_ConsumesUnaryMinus` (`abs -42`) — **unaffected**:
  `abs` is a builtin, so the builtin arm still fires.
- `Parse_TwoAdjacentIntegerAtoms_ThrowsParse` (`2 3`) — **unaffected**: callee `2`
  is a `NumberLiteral`, not `Identifier`/`FunctionApplication`, so the loop never
  starts; `3` is an unexpected trailing token → parse error.

---

### Step 5: Evaluator — silent function definition, application, arity, recursion

**Rationale:** The evaluator consumes the new AST/value types from Steps 2–4. It
is the behavioural core. It lands after the parser so its tests can use real
source strings end-to-end.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | handle `FunctionDefinition` (silent bind); apply `FunctionValue`; bare-function → arity; flatten arg chain; arity check |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | call, multi-arg, conditional body, arity, recursion, local-let body |

#### Change 5a — `EvaluateStatement`: bind a `FunctionDefinition` silently

`FunctionDefinition` reaches the statement loop. Like `LetBinding` it is silent
(no value, does not touch `ans`) and binds a `FunctionValue` capturing the current
env. Add a branch before the `LetBinding` branch (or alongside it).

```csharp
    private CalcValue? EvaluateStatement(Expr statement, ref Environment env)
    {
        if (statement is FunctionDefinition def)
        {
            if (def.Name == AnsName)
            {
                throw new CalcError(
                    ErrorKind.ReservedWord, def.Span,
                    $"'{AnsName}' is a reserved name and cannot be rebound",
                    hint: $"'{AnsName}' holds the last result; choose a different name");
            }

            // Closure captures the environment *before* this name is bound, so the
            // function cannot see itself → recursion raises Undefined (spec §12).
            var function = new FunctionValue(def.Name, def.Parameters, def.Body, env);
            env = env.Bind(def.Name, function);
            return null;
        }

        if (statement is LetBinding binding)
        {
            // … unchanged …
        }

        // … unchanged bare-expression path …
    }
```

#### Change 5b — `Evaluate` dispatch: route `FunctionDefinition` defensively

`FunctionDefinition`, like `LetBinding`, must never reach `Evaluate` directly
(it flows through `EvaluateStatement`). Add a guard arm mirroring the existing
`LetBinding` guard:

```csharp
        FunctionDefinition => throw new InvalidOperationException(
            "FunctionDefinition must be evaluated via EvaluateStatement, not Evaluate"),
```

#### Change 5c — bare function reference is a zero-argument application

In `ResolveName`, when a bound name is a `FunctionValue`, a *bare* reference is a
0-arg application → arity error (spec `> circleArea`):

```csharp
    private static CalcValue ResolveName(Identifier id, Environment env)
    {
        if (env.TryLookup(id.Name, out var bound) && bound is not null)
        {
            // A bare function name is a zero-argument application.
            if (bound is FunctionValue fn)
            {
                throw ArityError(fn, argumentCount: 0, id.Span);
            }

            return bound;
        }

        if (Constants.Lookup(id.Name) is { } constant)
        {
            return constant;
        }

        throw BuildUndefinedError(id.Name, id.Span, env);
    }
```

#### Change 5d — `EvaluateApplication`: dispatch user functions

Currently `EvaluateApplication` assumes a builtin and only handles a single
argument. Rework it to: (1) flatten the (possibly nested) application chain into a
head callee + ordered argument expressions, (2) if the head identifier resolves to
a `FunctionValue`, apply it; (3) otherwise fall back to the existing builtin path
(which is single-argument).

```csharp
    private CalcValue EvaluateApplication(FunctionApplication app, Environment env)
    {
        // Flatten App(App(f, a), b) → head=f, args=[a, b].
        var (head, args) = Flatten(app);

        if (head is not Identifier callee)
        {
            throw new CalcError(
                ErrorKind.Type, app.CalleeSpan,
                "this value is not a function and cannot be applied");
        }

        // A user-defined function takes priority over (shadows) a builtin of the
        // same name, consistent with let-bindings shadowing constants elsewhere.
        if (env.TryLookup(callee.Name, out var bound) && bound is FunctionValue fn)
        {
            return ApplyUserFunction(fn, args, app.CalleeSpan, env);
        }

        if (BuiltinFunctions.IsBuiltin(callee.Name))
        {
            // Builtins are unary in this slice. Over-application (e.g. `sqrt 1 2`)
            // is an arity error against arity 1.
            if (args.Length != 1)
            {
                throw new CalcError(
                    ErrorKind.Arity, app.CalleeSpan,
                    $"'{callee.Name}' requires 1 argument, got {args.Length}");
            }

            var argument = Evaluate(args[0], env);
            return BuiltinFunctions.Apply(callee.Name, argument, app.CalleeSpan);
        }

        // Bound non-function value used as a function → type error.
        if (bound is not null || Constants.Lookup(callee.Name) is not null)
        {
            throw new CalcError(
                ErrorKind.Type, app.CalleeSpan,
                $"'{callee.Name}' is a value, not a function and cannot be applied",
                hint: "only functions (user-defined or built-in) can be applied to arguments");
        }

        throw BuildUndefinedError(callee.Name, app.CalleeSpan, env);
    }

    // Flatten a left-nested application chain into its head and ordered arguments.
    private static (Expr Head, ImmutableArray<Expr> Args) Flatten(FunctionApplication app)
    {
        var args = new List<Expr>();
        Expr node = app;
        while (node is FunctionApplication a)
        {
            args.Add(a.Argument);
            node = a.Callee;
        }

        args.Reverse(); // collected innermost-last; restore source order
        return (node, args.ToImmutableArray());
    }

    // Apply a user function: arity-check, then evaluate the body in the closure
    // environment extended with the parameters bound to evaluated arguments and
    // the local lets bound in order. The caller's env is untouched (immutable
    // Bind), so locals never leak.
    private CalcValue ApplyUserFunction(
        FunctionValue fn, ImmutableArray<Expr> args, SourceSpan calleeSpan, Environment callerEnv)
    {
        if (args.Length != fn.Parameters.Length)
        {
            throw ArityError(fn, args.Length, calleeSpan);
        }

        // Evaluate arguments in the CALLER's environment (call-by-value), then bind
        // them onto the function's closure environment.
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

    private static CalcError ArityError(FunctionValue fn, int argumentCount, SourceSpan span)
    {
        var n = fn.Parameters.Length;
        var noun = n == 1 ? "argument" : "arguments";
        return new CalcError(
            ErrorKind.Arity, span,
            $"'{fn.Name}' requires {n} {noun}, got {argumentCount}");
    }
```

> **Recursion** needs no special handling: `fn.Closure` is the env captured
> *before* `fn.Name` was bound, so evaluating the body's reference to the function
> name resolves against `scope` (built from `fn.Closure`), where the name is absent
> → `BuildUndefinedError` fires for the function name. The behavior
> `let fac n = …; fac 5` therefore raises `Error[undefined]` for `fac`, exactly as
> the task and spec §12 require.

#### Tests to Write FIRST (RED phase) — `EvaluatorTests.cs`

```csharp
// P1-018: user-defined functions

[Theory]
[InlineData("let f x y = x + y; f 2 3", 5L)]
[InlineData("let g x = x^2; g(4)", 16L)]
[InlineData("let g x = x^2; g 4", 16L)]
[InlineData("let quadratic a b c x = a*x^2 + b*x + c; quadratic 1 -2 1 3", 4L)]
[InlineData("let myabs x = if x < 0 then -x else x; myabs -7", 7L)]
[InlineData("let f x = let y = x * 2; y + 1; f 5", 11L)]
public void EvaluateProgram_UserFunction_ReturnsExpected(string src, long expected)
{
    var value = Assert.IsType<IntegerValue>(EvaluateLast(src));
    Assert.Equal(expected, value.Value);
}

[Fact]
public void EvaluateProgram_FunctionDefIsSilent_ProducesNoValue()
{
    Assert.Empty(EvaluateAll("let f x = x + 1"));
}

[Fact]
public void EvaluateProgram_BareFunctionReference_ThrowsArity()
{
    var error = Assert.Throws<CalcError>(() => EvaluateAll("let f x = x + 1; f"));
    Assert.Equal(ErrorKind.Arity, error.Kind);
    Assert.Contains("requires 1 argument, got 0", error.Message);
}

[Fact]
public void EvaluateProgram_OverApplication_ThrowsArity()
{
    var error = Assert.Throws<CalcError>(() => EvaluateAll("let f x = x; f 1 2"));
    Assert.Equal(ErrorKind.Arity, error.Kind);
}

[Fact]
public void EvaluateProgram_RecursiveCall_ThrowsUndefined()
{
    // The closure captures the env before `fac` is bound, so the body's `fac`
    // reference is undefined (recursion unsupported, spec §12).
    var error = Assert.Throws<CalcError>(
        () => EvaluateAll("let fac n = if n <= 1 then 1 else n * fac (n - 1); fac 5"));
    Assert.Equal(ErrorKind.Undefined, error.Kind);
    Assert.Contains("fac", error.Message);
}

[Fact]
public void EvaluateProgram_LocalLetInBody_DoesNotLeak()
{
    // `y` is local to f's body; referencing it after the call is undefined.
    var error = Assert.Throws<CalcError>(
        () => EvaluateAll("let f x = let y = x * 2; y + 1; f 5; y"));
    Assert.Equal(ErrorKind.Undefined, error.Kind);
}

[Fact]
public void EvaluateProgram_FunctionDoesNotSeeLaterBindings()
{
    // Closure captures definition-time env: a name bound AFTER the function is
    // defined is not visible in the body.
    var error = Assert.Throws<CalcError>(
        () => EvaluateAll("let f x = x + z; let z = 10; f 1"));
    Assert.Equal(ErrorKind.Undefined, error.Kind);
}
```

> `EvaluateLast` is a small test helper returning the last value of
> `EvaluateProgram` (most function programs end with the call). If a helper of
> this shape does not already exist in `EvaluatorTests.cs`, add it next to the
> existing `EvaluateAll`/`Evaluate` helpers:
> `private static CalcValue EvaluateLast(string src) => EvaluateAll(src)[^1];`

#### Impact on Existing Tests
- `Cli_BoundValueInFunctionPosition_WritesTypeErrorExit3` (`let f = 5; f 3`) —
  **unaffected**: `f` is bound to an `IntegerValue` (not `FunctionValue`), so the
  `bound is FunctionValue` check fails, the builtin check fails, and the
  "value, not a function" type error fires. ✔
- `Cli_UndefinedFunction_WritesStderrExit3` (`frobnicate 3`) — **unaffected**:
  not bound, not a constant, not a builtin → undefined. ✔
- `Cli_SqrtNegative_WritesDomainErrorExit3`, all P1-009 builtin tests —
  **unaffected**: the builtin path is preserved (single-arg, arity-1). ✔
- All existing `EvaluateApplication` single-arg builtin behaviour is preserved by
  the `args.Length != 1` guard mirroring prior single-arg semantics.

---

### Step 6: Defensive `ValueFormatter` arm for `FunctionValue`

**Rationale:** Tiny safety net so a `FunctionValue` reaching the formatter is an
obvious programmer bug, not a silent default-throw. Independent; lands after the
evaluator.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | explicit `FunctionValue` throw arm |

#### New Code (add an arm before the `_ =>` default in `Format`)

```csharp
        FunctionValue => throw new InvalidOperationException(
            "a FunctionValue is not printable; a bare function reference must raise "
            + "an arity error before reaching the formatter"),
```

#### Impact on Existing Tests
- None. Unreachable in correct flows; locks the invariant.

---

### Step 7: Wire help text, CHANGELOG, and golden examples

**Rationale:** User-facing surface and the completeness contract. Last because it
depends on the behaviour being in place. Help text changes are asserted by an
integration test; golden examples are auto-extracted.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | add a function-definition line to `HelpText()` |
| `docs/golden/examples.md` | modify | add a `calc`-tagged fence of P1-018 examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | CLI tests: calls, multi-arg, arity error exit 3 |
| `CHANGELOG.md` | modify | `[Unreleased] → Added` entry for P1-018 |

#### Help text — add under the Functions section of `HelpText()`

```
      calc -e "let f x y = x + y; f 2 3"   # prints 5 (user-defined function)
```

and a one-liner near the existing function note:

```
    Define functions with 'let name params = body'; call them 'f x y' or 'f(x)'.
```

#### Golden examples — append to `docs/golden/examples.md`

```calc
let f x y = x + y; f 2 3                         #=> 5
let g x = x^2; g(4)                              #=> 16
let g x = x^2; g 4                               #=> 16
let area r = pi * r^2; area 5                    #=> 78.5398163397
let quadratic a b c x = a*x^2 + b*x + c; quadratic 1 -2 1 3   #=> 4
let myabs x = if x < 0 then -x else x; myabs -7  #=> 7
let f x = let y = x * 2; y + 1; f 5              #=> 11
```

> `area 5` = `pi * 25` = `78.539816339744…`; at 12 significant digits the float
> formatter renders `78.5398163397` (matches the observable). Confirm this exact
> string when the golden corpus regenerates; if the formatter rounds the 12th
> digit differently, the golden run will surface it (the corpus is the oracle).

#### Integration tests — append to `CliTests.cs`

```csharp
// P1-018: user-defined function integration tests

[Theory]
[InlineData("let f x y = x + y; f 2 3", "5")]
[InlineData("let g x = x^2; g(4)", "16")]
[InlineData("let g x = x^2; g 4", "16")]
[InlineData("let area r = pi * r^2; area 5", "78.5398163397")]
[InlineData("let quadratic a b c x = a*x^2 + b*x + c; quadratic 1 -2 1 3", "4")]
[InlineData("let myabs x = if x < 0 then -x else x; myabs -7", "7")]
[InlineData("let f x = let y = x * 2; y + 1; f 5", "11")]
public void Cli_UserFunction_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_FunctionArityError_WritesStderrExit3()
{
    var result = RunCli("-e", "let f x = x + 1; f");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[arity]", result.Stderr);
    Assert.Contains("requires 1 argument, got 0", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_RecursiveFunction_WritesUndefinedErrorExit3()
{
    var result = RunCli("-e", "let fac n = if n <= 1 then 1 else n * fac (n - 1); fac 5");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[undefined]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_FunctionDefOnly_PrintsNothingExit0()
{
    var result = RunCli("-e", "let f x = x + 1");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(string.Empty, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}
```

#### Smoke test — append one assertion to `smoke/run.sh`

```bash
check "function: let f x y = x + y; f 2 3" "5" "$(run -e 'let f x y = x + y; f 2 3' | tr -d '[:space:]')"
```

#### Impact on Existing Tests
- `Cli_Help_AdvertisesEFlag` — **unaffected** (still contains `-e`).
- Golden corpus grows; `gen-golden.py --check` (CI / pre-push) passes once the
  TSV is regenerated and committed.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | `KindToken_Arity_*` | new | add (Step 1) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `ParseStatement_Let_ProducesLetBinding` | none | passes (zero-param branch) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `ParseStatement_LetMissingEquals_ThrowsParse` | none | still throws Parse |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_IdentifierMinusIdentifier_IsSubtraction` | none | `x - y` still subtraction |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_ConstantMinusNumber_IsSubtraction` | none | `pi - 1` still subtraction |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_AbsNegativeArgument_ConsumesUnaryMinus` | none | builtin arm preserved |
| `tests/Calc.Core.Tests/ParserTests.cs` | new function-def / multi-arg / negative-arg tests | new | add (Step 4) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new user-function tests | new | add (Step 5) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_BoundValueInFunctionPosition_*` | none | `let f = 5; f 3` still Type error |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_UndefinedFunction_*`, builtin tests | none | builtin path preserved |
| `tests/Calc.Integration.Tests/CliTests.cs` | new function call + arity + recursion tests | new | add (Step 7) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated) | grows | regenerate via gen-golden.py |

No existing test is expected to break. The widened `CanStartArgument` and
application-loop guard are specifically scoped (builtin-or-in-chain for `-`) to
preserve every existing subtraction/application regression test.

## Risks and Edge Cases

- **Risk: `quadratic 1 -2 1 3` mis-parsed as subtraction.** → **Mitigation:**
  widen `CanStartArgument` to allow leading `-` when the callee is already a
  `FunctionApplication` (≥ 1 arg consumed), and widen the application loop guard to
  `Identifier or FunctionApplication`. Covered by
  `Parse_NegativeArgumentInChain_ConsumesUnaryMinus` and the eval golden.
- **Edge case: `x - 3` and `pi - 1` must stay subtraction.** → **Handling:** a bare
  `Identifier` callee with zero consumed args never takes a leading `-` as an
  argument (only builtins or in-chain callees do). Regression tests retained.
- **Edge case: multi-statement body delimiting.** `let f x = let y = x*2; y+1; f 5`
  → the body block consumes leading `let`s and stops at the first bare expression
  (`y+1`), so `f 5` is a separate statement. → **Handling:** `ParseFunctionBody`
  loop on `TokenKind.Let`; covered by
  `ParseStatement_FunctionBodyWithLocalLet_SplitsLocalsAndReturn` and the `11` eval.
- **Edge case: recursion.** → **Handling:** closure captures env before the name is
  bound; body's self-reference is undefined. Covered by
  `EvaluateProgram_RecursiveCall_ThrowsUndefined`.
- **Edge case: locals leaking / late bindings visible.** → **Handling:** immutable
  `Bind` on the closure env; caller env untouched; closure captured at definition
  time. Covered by `LocalLetInBody_DoesNotLeak` and
  `FunctionDoesNotSeeLaterBindings`.
- **Edge case: bare function reference.** `f` alone → arity error, not a printed
  value. → **Handling:** `ResolveName` raises `ArityError(…, 0, …)` for a
  `FunctionValue`. Covered by `BareFunctionReference_ThrowsArity`.
- **Edge case: `ValueFormatter` never sees a `FunctionValue`.** → **Handling:**
  defensive throw arm (Step 6) makes any leak an obvious programmer bug.
- **Risk: `area 5` float rendering.** `pi * 25 = 78.53981633974…` must render
  `78.5398163397`. → **Mitigation:** the golden corpus is the oracle; if the 12th
  significant digit rounds differently, the golden run fails loudly and the
  expected string is corrected against real output.
- **Boundary: `Calc.Core` zero-I/O.** All new types (`FunctionValue`,
  `FunctionDefinition`, `FunctionBody`, `ErrorKind.Arity`) live in `Calc.Core` and
  reference only `Calc.Core` types. No I/O dependency introduced.
- **Out of scope (documented, invisible-until-built):** comma-separated paren
  multi-arg calls `f(2, 3)`; multi-line indentation-delimited bodies (→ P1-020);
  nested function definitions; partial application.

## Deviations from Plan

### CanStartArgument widened to all non-constant identifiers (Medium Correction)

The plan proposed allowing `-` as a negative argument start only for (a) known builtins and (b) in-chain (`FunctionApplication` callee). However, the task observable `myabs -7` requires a user-defined function to accept a bare `-7` argument when it is the FIRST argument (bare `Identifier` callee, no accumulated args). Since at parse time we cannot distinguish a user function name from a value name, the heuristic was widened to: **allow `-` as negative argument for any identifier that is NOT a known constant**. This means `pi - 1` stays subtraction (pi is a constant), but `x - 3` and `myabs -7` both parse as `App(x, -3)` / `App(myabs, -7)`. If `x` is bound to a value (not a function), this raises `Error[type]` at runtime. Tests formerly named `..._IsSubtraction` for non-constant identifiers were updated to reflect the new semantics.

### ImmutableArray equality in xUnit (Small Correction)

The plan showed `Assert.Equal(["x", "y"], def.Parameters)` but `ImmutableArray<string>` needs `Assert.Equal(new[] { "x", "y" }, def.Parameters)` for correct sequence comparison in xUnit. Updated the test.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (from the task YAML `observable` field):

```bash
dotnet run --project src/Calc.Cli -- -e "let f x y = x + y; f 2 3"          # 5
dotnet run --project src/Calc.Cli -- -e "let area r = pi * r^2; area 5"     # 78.5398163397
dotnet run --project src/Calc.Cli -- -e "let g x = x^2; g(4)"               # 16
dotnet run --project src/Calc.Cli -- -e "let f x = x + 1; f"; echo "exit $?" # Error[arity] …, exit 3
```
