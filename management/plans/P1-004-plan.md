# Implementation Plan: P1-004

## Overview
Adds F#-inspired single-line `let` bindings with an immutable environment/scope to
`Calc.Core`: a binding is silent in output, later bindings shadow earlier ones, a
binding's RHS sees the prior environment, and referencing an unbound name produces
`Error[undefined]` (exit 3). This environment is the substrate that functions,
`ans`, the REPL, and `:undo` build on.

## Task Details
- **ID:** P1-004
- **Title:** let bindings (immutable, shadowing) with an environment/scope
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-003 | Statement separators (`;`, newline) and `#` comments | done |

## Architectural Decisions (resolved)

These are judgment calls made up front, with rationale, so `/execute` has no open
questions:

1. **Immutable `Environment` (sealed record over `ImmutableDictionary`), not the
   mutable `Dictionary` sketch in engineering §5.2.** CLAUDE.md mandates
   immutability everywhere and a snapshot-able environment for `:undo`; engineering
   §125 explicitly says immutability "makes the environment trivially safe to
   snapshot." The task scope says "shadowing modelled as a *new binding* rather than
   mutation." So `Bind` returns a **new** `Environment`; it never mutates. The §5.2
   `_parent` scope chain is deferred — this slice has a single flat top-level scope
   (function-body child scopes arrive with P1-018+). Modelling it as a record now
   keeps the door open for a `Parent` field later without a rewrite.

2. **Threading the environment through `EvaluateProgram`, not per-expression.**
   `let a = 2; let b = a + 3; b` requires earlier bindings to be visible to later
   statements. `EvaluateProgram` carries a local `env` reference that each `let`
   advances (`env = env.Bind(name, value)`); expression statements read from the
   current `env`. The public `Evaluate(Expr, Environment)` stays a pure function of
   (expr, env).

3. **`let` is silent — statements are evaluated, not expressions.** Today
   `EvaluateProgram` returns one `CalcValue` per statement and `Interpreter.Run`
   formats every one. A `let` must contribute **no** output line. Resolution: a
   private `EvaluateStatement` returns a nullable result — `null` for a binding,
   the value for a bare expression. `EvaluateProgram` skips the nulls, so a
   `let`-only program yields an empty result array and the CLI prints nothing
   (mirrors the existing comment-only contract). The public per-expression
   `Evaluate(Expr, Environment)` is unchanged in spirit (always returns a value for
   a real expression; a `LetBinding` passed to it directly is a programmer bug →
   `InvalidOperationException`, like `Program` already is).

4. **RHS sees the prior environment.** `let x = 1; let x = x + 1; x` → `2`. The RHS
   is evaluated in the current `env` *before* the new binding is added, then `Bind`
   produces the next `env`. Falls out of evaluate-RHS-then-bind ordering. No
   `let rec` (engineering §14, deferred post-v1).

5. **Lexer scope kept minimal.** Add identifier scanning
   (`[A-Za-z_][A-Za-z0-9_]*`) and recognise the single keyword `let`. **Out of
   scope for this slice** (later slices, kept invisible): the standalone
   `Underscore` lambda token (engineering §398), reserved-word *enforcement* for
   `if`/`then`/… (P1-027), and `ans` (P1-005). A user cannot bind `let` as a name
   because `let` lexes as the `Let` keyword, not an identifier — that is sufficient
   for this slice without a reserved-word table.

6. **Did-you-mean hint on undefined names (Levenshtein ≤ 2).** Engineering §7.3 and
   CLAUDE.md ("Compute did-you-mean suggestions for undefined names"). Now that user
   bindings exist, an undefined lookup compares the name against the bound names and
   attaches the closest (distance ≤ 2) as the error's `Suggestion`/`Hint`. Small,
   self-contained, I/O-free. Ships the sad path complete.

7. **`ErrorKind.Undefined` renders as `undefined`.** Single word, so the existing
   `ErrorFormatter.KindToken` camel→kebab pass leaves it as `undefined` (verified:
   no internal capitals). The CLI already maps any non-`Parse` `CalcError` to exit
   code 3, so the undefined-name → exit-3 requirement needs **no CLI change**.

## Implementation Steps

Steps are ordered by blast radius — smallest, most-isolated first (new leaf types
with no dependents), building up to the parser/evaluator wiring that everything
else depends on, then the I/O-free error and golden surfacing, then integration.

---

### Step 1: `ErrorKind.Undefined`
**Rationale:** A pure enum addition with zero dependents — the smallest possible
change, and a prerequisite for the evaluator's lookup failure. Renders correctly
through the existing formatter with no formatter change.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add `Undefined` member |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Assert `Undefined` → `undefined` token |

#### Current Code
```csharp
public enum ErrorKind
{
    /// <summary>Lexing or parsing failure (malformed input).</summary>
    Parse,

    /// <summary>An otherwise-unclassified evaluation failure.</summary>
    Runtime,

    /// <summary>Incompatible units in an operation or conversion.</summary>
    UnitMismatch,

    /// <summary>Division (or modulo) by zero.</summary>
    DivisionByZero,
}
```

#### New Code
```csharp
public enum ErrorKind
{
    /// <summary>Lexing or parsing failure (malformed input).</summary>
    Parse,

    /// <summary>An otherwise-unclassified evaluation failure.</summary>
    Runtime,

    /// <summary>Incompatible units in an operation or conversion.</summary>
    UnitMismatch,

    /// <summary>Division (or modulo) by zero.</summary>
    DivisionByZero,

    /// <summary>Reference to a name with no binding in scope.</summary>
    Undefined,
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void KindToken_Undefined_RendersAsSingleWord()
{
    Assert.Equal("undefined", ErrorFormatter.KindToken(ErrorKind.Undefined));
}
```

#### Impact on Existing Tests
- No existing tests affected (purely additive enum member).

---

### Step 2: `Identifier` and `LetBinding` AST nodes
**Rationale:** New leaf record types in `Calc.Core.Ast`, depended on only by the
parser and evaluator that come next. No existing code references them, so adding
them cannot break anything.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/Identifier.cs` | create | `record Identifier(string Name) : Expr` |
| `src/Calc.Core/Ast/LetBinding.cs` | create | `record LetBinding(string Name, Expr Value) : Expr` |

#### New Code
```csharp
// src/Calc.Core/Ast/Identifier.cs
namespace Calc.Core.Ast;

/// <summary>
/// A reference to a bound name. Resolved against the environment at evaluation;
/// an unbound name raises a <see cref="Errors.ErrorKind.Undefined"/> error.
/// </summary>
/// <param name="Name">The identifier's text.</param>
public sealed record Identifier(string Name) : Expr;
```
```csharp
// src/Calc.Core/Ast/LetBinding.cs
namespace Calc.Core.Ast;

/// <summary>
/// A single-line value binding (<c>let name = value</c>). Parameterised function
/// bindings (<c>let f x = ...</c>) arrive in a later slice, so this node carries
/// no parameter list yet. Evaluating a binding is silent — it adds the name to the
/// environment and produces no output.
/// </summary>
/// <param name="Name">The bound name.</param>
/// <param name="Value">The right-hand-side expression, evaluated in the
/// environment that exists <em>before</em> this binding is added.</param>
public sealed record LetBinding(string Name, Expr Value) : Expr;
```

> **Note:** engineering §229–230 shows `LetBinding(string Name,
> ImmutableArray<string> Params, Expr Body)`. The `Params` field is deliberately
> omitted in this slice (single-line value bindings only, per task scope); it is
> reintroduced when function defs land (P1-018). The field name `Value` (not
> `Body`) reads better for a value binding; rename to `Body` if/when params arrive.

#### Tests to Write FIRST (RED phase)
Covered by the parser tests in Step 4 (the AST nodes have no behaviour of their own
beyond construction). No standalone test file for these records.

#### Impact on Existing Tests
- No existing tests affected (new files).

---

### Step 3: Lexer — identifiers and the `let` keyword
**Rationale:** The lexer is upstream of the parser; the parser step needs `Let` and
`Identifier` tokens to exist. Adding token kinds + a scanning branch is additive —
no existing token's lexing changes. Comes before the parser so the parser tests can
tokenise real `let` input.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `Identifier`, `Let` |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Scan identifier runs; classify `let` |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | New cases for identifiers + keyword |

#### Current Code (`Lexer.Tokenize`, the dispatch after the digit branch)
```csharp
            if (char.IsAsciiDigit(c))
            {
                // ... existing integer scan ...
                continue;
            }

            var kind = SingleCharKind(c);
            if (kind is null)
            {
                throw new CalcError(
                    ErrorKind.Parse,
                    new SourceSpan(line, column, 1),
                    $"unexpected character '{c}'");
            }
```

#### New Code (insert an identifier branch before the `SingleCharKind` fallback)
```csharp
            if (char.IsAsciiDigit(c))
            {
                // ... existing integer scan, unchanged ...
                continue;
            }

            // An identifier starts with an ASCII letter or underscore and continues
            // with letters, digits, or underscores. The keyword 'let' is recognised
            // by lexeme; every other run is a user identifier.
            if (char.IsAsciiLetter(c) || c == '_')
            {
                var start = i;
                var startColumn = column;
                while (i < _source.Length &&
                       (char.IsAsciiLetterOrDigit(_source[i]) || _source[i] == '_'))
                {
                    i++;
                    column++;
                }

                var lexeme = _source[start..i];
                var span = new SourceSpan(line, startColumn, lexeme.Length);
                var kind = lexeme == "let" ? TokenKind.Let : TokenKind.Identifier;
                tokens.Add(new Token(kind, lexeme, span, null));
                continue;
            }

            var singleKind = SingleCharKind(c);
            if (singleKind is null)
            {
                throw new CalcError(
                    ErrorKind.Parse,
                    new SourceSpan(line, column, 1),
                    $"unexpected character '{c}'");
            }

            tokens.Add(new Token(singleKind.Value, c.ToString(), new SourceSpan(line, column, 1), null));
```
*(the local `kind` was renamed to `singleKind` to avoid shadowing the identifier-branch `kind`).*

`TokenKind` gains, with XML docs:
```csharp
    /// <summary>An identifier (variable/function/unit name), e.g. <c>x</c>.</summary>
    Identifier,

    /// <summary>The <c>let</c> binding keyword.</summary>
    Let,
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Tokenize_Identifier_ProducesIdentifierToken()
{
    var tokens = new Lexer("x").Tokenize();
    Assert.Equal(TokenKind.Identifier, tokens[0].Kind);
    Assert.Equal("x", tokens[0].Lexeme);
    Assert.Equal(TokenKind.Eof, tokens[1].Kind);
}

[Theory]
[InlineData("foo")]
[InlineData("my_var")]
[InlineData("_x")]
[InlineData("x1")]
[InlineData("temp_c")]
public void Tokenize_IdentifierForms_AreSingleIdentifierToken(string src)
{
    var tokens = new Lexer(src).Tokenize();
    Assert.Equal(TokenKind.Identifier, tokens[0].Kind);
    Assert.Equal(src, tokens[0].Lexeme);
}

[Fact]
public void Tokenize_Let_ProducesLetKeyword()
{
    var tokens = new Lexer("let").Tokenize();
    Assert.Equal(TokenKind.Let, tokens[0].Kind);
}

[Fact]
public void Tokenize_LetBinding_ProducesLetIdentEqExpr()
{
    var tokens = new Lexer("let x = 5").Tokenize();
    Assert.Equal(TokenKind.Let, tokens[0].Kind);
    Assert.Equal(TokenKind.Identifier, tokens[1].Kind);
    // '=' is not yet a token — see Step 3 note below.
}

[Fact]
public void Tokenize_IdentifierAdjacentToDigitRun_LexesIdentifierThenStops()
{
    // "x2" is one identifier; "2x" is integer '2' then identifier 'x'.
    var two = new Lexer("2x").Tokenize();
    Assert.Equal(TokenKind.Integer, two[0].Kind);
    Assert.Equal(TokenKind.Identifier, two[1].Kind);
}
```

> **`=` token (Equals):** `let x = 5` needs an `=` token. The lexer currently has no
> `=`. **This step also adds `TokenKind.Equals` and an `'='` case to
> `SingleCharKind`** (single-char, additive — no existing test asserts `=` is
> rejected, but `Tokenize_UnexpectedChar` uses `@`, which is unaffected). Add a
> lexer test `Tokenize_Equals_ProducesEqualsToken`. (Comparison `==` is a later
> slice; a bare `=` is unambiguous here.)

#### Impact on Existing Tests
- No existing lexer test breaks: all current inputs are digits/operators/parens/
  separators/comments, none of which hit the new identifier or `=` branches.

---

### Step 4: Parser — `let` statement and identifier prefix
**Rationale:** Depends on Steps 2–3 (AST nodes + tokens). The parser is the next
ring out; the evaluator (Step 5) depends on the `LetBinding`/`Identifier` nodes it
produces. Parsing is validated in isolation before evaluation is wired.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Statement dispatch on `Let`; `ParseLet`; identifier prefix |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | `let` parse + identifier-ref cases |

#### Current Code (`ParseProgram` loop body, and `ParsePrefix` switch)
```csharp
        SkipSeparators();
        while (Current.Kind != TokenKind.Eof)
        {
            statements.Add(ParseExpr(0));

            if (Current.Kind is not (TokenKind.Semicolon or TokenKind.Newline or TokenKind.Eof))
            {
                throw new CalcError(ErrorKind.Parse, Current.Span, $"unexpected token '{Current.Lexeme}'");
            }

            SkipSeparators();
        }
```
```csharp
    private Expr ParsePrefix()
    {
        var token = Current;
        switch (token.Kind)
        {
            case TokenKind.Integer:
                // ...
            case TokenKind.Minus:
                // ...
            case TokenKind.LParen:
                // ...
            default:
                // unexpected token
        }
    }
```

#### New Code
```csharp
        SkipSeparators();
        while (Current.Kind != TokenKind.Eof)
        {
            statements.Add(ParseStatement());

            if (Current.Kind is not (TokenKind.Semicolon or TokenKind.Newline or TokenKind.Eof))
            {
                throw new CalcError(ErrorKind.Parse, Current.Span, $"unexpected token '{Current.Lexeme}'");
            }

            SkipSeparators();
        }
```
```csharp
    // A statement is either a 'let' binding or a bare expression. (Other statement
    // forms — function defs, REPL commands, unit/load — arrive in later slices.)
    private Expr ParseStatement() =>
        Current.Kind == TokenKind.Let ? ParseLet() : ParseExpr(0);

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
And in `ParsePrefix`, a new case before `default`:
```csharp
            case TokenKind.Identifier:
                Advance();
                return new Identifier(token.Lexeme) { Span = token.Span };
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void ParseStatement_Let_ProducesLetBinding()
{
    var program = ParseProgram("let x = 5");
    var let = Assert.IsType<LetBinding>(Assert.Single(program.Statements));
    Assert.Equal("x", let.Name);
    var lit = Assert.IsType<NumberLiteral>(let.Value);
    Assert.Equal(5m, lit.Value);
}

[Fact]
public void ParseStatement_LetWithExpressionRhs_ParsesFullExpr()
{
    var program = ParseProgram("let y = 2 + 3 * 4");
    var let = Assert.IsType<LetBinding>(Assert.Single(program.Statements));
    Assert.IsType<BinaryOp>(let.Value); // RHS is a full expression
}

[Fact]
public void ParseStatement_LetNegativeRhs_IsUnaryNotSubtraction()
{
    // engineering §566: "let x = -5" is LetBinding(x, Negate(5)), not subtraction.
    var program = ParseProgram("let x = -5");
    var let = Assert.IsType<LetBinding>(Assert.Single(program.Statements));
    Assert.IsType<UnaryOp>(let.Value);
}

[Fact]
public void ParsePrefix_Identifier_ProducesIdentifierNode()
{
    var program = ParseProgram("x");
    var id = Assert.IsType<Identifier>(Assert.Single(program.Statements));
    Assert.Equal("x", id.Name);
}

[Fact]
public void ParseStatement_LetMissingName_ThrowsParse()
{
    var error = Assert.Throws<CalcError>(() => ParseProgram("let = 5"));
    Assert.Equal(ErrorKind.Parse, error.Kind);
}

[Fact]
public void ParseStatement_LetMissingEquals_ThrowsParse()
{
    var error = Assert.Throws<CalcError>(() => ParseProgram("let x 5"));
    Assert.Equal(ErrorKind.Parse, error.Kind);
}

[Fact]
public void ParseProgram_LetThenExpression_ProducesTwoStatements()
{
    var program = ParseProgram("let x = 5; x ^ 2");
    Assert.Equal(2, program.Statements.Length);
    Assert.IsType<LetBinding>(program.Statements[0]);
}
```

#### Impact on Existing Tests
- `ParserTests` private `Parse`/`ParseProgram` helpers are unchanged and keep
  working (bare-expression statements still route through `ParseExpr`).
- No existing parser test breaks: all current inputs start with a digit, `-`, or
  `(`, never `let` or an identifier, so the new dispatch is inert for them.

---

### Step 5: `Environment` + evaluator threading + silent bindings
**Rationale:** The behavioural core. Depends on the AST nodes (Step 2) and is the
node the CLI/golden/integration layers observe. Largest blast radius among
`Calc.Core` changes, so it comes after the leaf types are settled.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Environment.cs` | create | Immutable scope (record over `ImmutableDictionary`) + `DidYouMean` |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Thread env; eval `Identifier`/`LetBinding`; silent bindings |
| `src/Calc.Core/Interpreter.cs` | modify | (No change needed — see note) |
| `tests/Calc.Core.Tests/EnvironmentTests.cs` | create | Bind/lookup/shadow/undefined unit tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | `let`/identifier/undefined eval cases |

#### New Code — `Environment`
```csharp
using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Evaluation;

/// <summary>
/// An immutable, snapshot-able mapping of bound names to values. Binding returns a
/// <em>new</em> environment rather than mutating, so shadowing is a new binding and
/// any prior environment stays valid (the substrate <c>:undo</c> will build on).
/// This type has zero I/O dependencies (Calc.Core boundary).
/// </summary>
public sealed record Environment
{
    private readonly ImmutableDictionary<string, CalcValue> _bindings;

    /// <summary>An environment with no bindings.</summary>
    public static readonly Environment Empty = new(ImmutableDictionary<string, CalcValue>.Empty);

    private Environment(ImmutableDictionary<string, CalcValue> bindings) => _bindings = bindings;

    /// <summary>
    /// Returns a new environment with <paramref name="name"/> bound to
    /// <paramref name="value"/>, shadowing any existing binding of that name.
    /// </summary>
    public Environment Bind(string name, CalcValue value) =>
        new(_bindings.SetItem(name, value));

    /// <summary>Resolves a name to its value.</summary>
    /// <exception cref="CalcError"><see cref="ErrorKind.Undefined"/> when unbound.</exception>
    public CalcValue Lookup(string name, SourceSpan span)
    {
        if (_bindings.TryGetValue(name, out var value))
        {
            return value;
        }

        var suggestion = DidYouMean(name);
        throw new CalcError(
            ErrorKind.Undefined,
            span,
            $"undefined variable '{name}'",
            hint: suggestion is null ? null : $"did you mean '{suggestion}'?",
            suggestion: suggestion);
    }

    // Closest bound name within Levenshtein distance 2 (engineering §7.3), or null.
    private string? DidYouMean(string name)
    {
        string? best = null;
        var bestDist = int.MaxValue;
        foreach (var candidate in _bindings.Keys)
        {
            var dist = Levenshtein(name, candidate);
            if (dist <= 2 && dist < bestDist)
            {
                best = candidate;
                bestDist = dist;
            }
        }

        return best;
    }

    private static int Levenshtein(string a, string b) { /* standard DP, iterative two-row */ }
}
```

#### New Code — `Evaluator` (signature + dispatch changes)
```csharp
    public ImmutableArray<CalcValue> EvaluateProgram(Ast.Program program)
    {
        var results = ImmutableArray.CreateBuilder<CalcValue>(program.Statements.Length);
        var env = Environment.Empty;
        foreach (var statement in program.Statements)
        {
            // A binding advances the environment and produces no output; a bare
            // expression yields a value carried into the result array.
            var value = EvaluateStatement(statement, ref env);
            if (value is not null)
            {
                results.Add(value);
            }
        }

        return results.ToImmutable();
    }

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

    public CalcValue Evaluate(Expr expr, Environment env) => expr switch
    {
        NumberLiteral n => n.IsInteger ? new IntegerValue((long)n.Value) : new ScalarValue(n.Value),
        Identifier id => env.Lookup(id.Name, id.Span),
        UnaryOp u => EvaluateUnary(u, env),
        BinaryOp b => EvaluateBinary(b, env),
        // A LetBinding reaching Evaluate directly is a programmer bug: bindings flow
        // through EvaluateStatement, never the expression path.
        LetBinding => throw new InvalidOperationException(
            "LetBinding must be evaluated via EvaluateStatement, not Evaluate"),
        Ast.Program => throw new InvalidOperationException(
            "Program node must be evaluated via EvaluateProgram, not Evaluate"),
        _ => throw new InvalidOperationException($"unhandled expression node {expr.GetType().Name}"),
    };
```
`EvaluateUnary` and `EvaluateBinary` gain an `Environment env` parameter and thread
it through their recursive `Evaluate(...)` calls. The private numeric helpers
(`IntegerArithmetic`, `DecimalArithmetic`, `Power`, `Modulo`, `NegateInteger`,
`IntegerPow`, `ToDecimal`) are pure and **unchanged**.

> **`Interpreter.Run` note:** it calls `new Evaluator().EvaluateProgram(program)`,
> whose public signature is unchanged — so `Interpreter.cs` needs **no edit**. The
> only public-API break is `Evaluate(Expr)` → `Evaluate(Expr, Environment)`, whose
> sole callers are the tests (see Test Impact Summary).

#### Tests to Write FIRST (RED phase) — `EnvironmentTests`
```csharp
[Fact]
public void Bind_ThenLookup_ReturnsValue()
{
    var env = Environment.Empty.Bind("x", new IntegerValue(5));
    Assert.Equal(5L, Assert.IsType<IntegerValue>(env.Lookup("x", default)).Value);
}

[Fact]
public void Bind_IsImmutable_OriginalUnchanged()
{
    var original = Environment.Empty.Bind("x", new IntegerValue(1));
    var shadowed = original.Bind("x", new IntegerValue(100));
    Assert.Equal(1L, Assert.IsType<IntegerValue>(original.Lookup("x", default)).Value);
    Assert.Equal(100L, Assert.IsType<IntegerValue>(shadowed.Lookup("x", default)).Value);
}

[Fact]
public void Lookup_Unbound_ThrowsUndefined()
{
    var error = Assert.Throws<CalcError>(() => Environment.Empty.Lookup("y", default));
    Assert.Equal(ErrorKind.Undefined, error.Kind);
    Assert.Contains("y", error.Message);
}

[Fact]
public void Lookup_NearMiss_SuggestsClosestName()
{
    var env = Environment.Empty.Bind("xs", new IntegerValue(1));
    var error = Assert.Throws<CalcError>(() => env.Lookup("x", default));
    Assert.Equal("xs", error.Suggestion);
}
```

#### Tests to Write FIRST (RED phase) — `EvaluatorTests` (additions)
```csharp
[Theory]
[InlineData("let x = 5; x ^ 2", 25L)]
[InlineData("let a = 2; let b = a + 3; b", 5L)]   // binding references earlier binding
[InlineData("let x = 1; let x = 100; x", 100L)]   // shadowing
[InlineData("let x = 1; let x = x + 1; x", 2L)]   // RHS sees prior binding
[InlineData("let m = 3; m", 3L)]
public void EvaluateProgram_LetBindings_ResolveThroughEnvironment(string src, long expected)
{
    var values = EvaluateAll(src);
    Assert.Equal(expected, Assert.IsType<IntegerValue>(Assert.Single(values)).Value);
}

[Fact]
public void EvaluateProgram_LetIsSilent_ProducesNoValue()
{
    Assert.Empty(EvaluateAll("let x = 5"));
}

[Fact]
public void EvaluateProgram_UndefinedName_ThrowsUndefined()
{
    var error = Assert.Throws<CalcError>(() => EvaluateAll("y"));
    Assert.Equal(ErrorKind.Undefined, error.Kind);
}
// EvaluateAll = lex→parse→EvaluateProgram, returning the full ImmutableArray.
// The existing single-statement `Evaluate(string)` helper must now pass
// Environment.Empty to the per-expression Evaluate, OR route through EvaluateProgram.
```

#### Impact on Existing Tests
- `EvaluatorTests.Evaluate(string)` private helper calls
  `new Evaluator().EvaluateProgram(program).Single()` — **unchanged**, still valid
  (public `EvaluateProgram` signature unchanged). All ~30 existing evaluator
  `[InlineData]` cases keep passing.
- **Any** test calling the per-expression `Evaluate(Expr)` directly must add
  `Environment.Empty`. Searched: no test calls `Evaluate(Expr)` directly — they all
  go through `EvaluateProgram`. So **zero** call-site edits for the signature
  change. (Confirmed by reading `EvaluatorTests.cs`.)

---

### Step 6: Golden examples + CHANGELOG
**Rationale:** Documentation/oracle surfacing. Depends on the behaviour existing
(Steps 1–5). The golden corpus locks happy-path stdout; regenerated by the script,
checked by CI. No source-logic risk.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `let`/bindings `calc` fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `CHANGELOG.md` | modify | `[Unreleased] → Added` entry for P1-004 |

#### New Code — `docs/golden/examples.md` (new section before "Not yet evaluable")
```markdown
## let bindings (spec §6) — P1-004

```calc
let x = 5; x ^ 2              #=> 25
let x = 1; let x = 100; x     #=> 100
let a = 2; let b = a + 3; b   #=> 5
let x = 1; let x = x + 1; x   #=> 2
let m = 3; m                  #=> 3
```
```
Then run `python3 scripts/gen-golden.py` to refresh the TSV (CI's
`gen-golden.py --check` gate enforces freshness).

> **Undefined-name path is NOT a golden case.** The corpus only locks happy-path
> stdout; error/exit-code behaviour (`y` → `Error[undefined]`, exit 3) is covered
> by the integration test in Step 7, matching how P1-002/P1-003 handle their error
> paths.

#### Impact on Existing Tests
- Golden corpus grows by 5 cases; all are newly-supported, so they pass once
  Steps 1–5 land. No existing golden case changes.

---

### Step 7: CLI integration tests + help text
**Rationale:** The observable end-to-end contract — exercises the real binary
(binding output + undefined-name exit 3). Outermost ring; depends on everything.
The CLI evaluation/exit-code logic needs **no change** (existing non-`Parse` → exit
3 path already covers `Undefined`); only the integration tests and a help-text line
are added.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | `let`/undefined real-binary cases |
| `src/Calc.Cli/Program.cs` | modify | One help-text example line for `let` |

#### New Code — `CliTests` additions
```csharp
[Theory]
[InlineData("let x = 5; x ^ 2", "25")]
[InlineData("let x = 1; let x = 100; x", "100")]
[InlineData("let a = 2; let b = a + 3; b", "5")]
[InlineData("let x = 1; let x = x + 1; x", "2")]
public void Cli_LetBinding_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_LetOnly_PrintsNothingExit0()
{
    var result = RunCli("-e", "let x = 5");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(string.Empty, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_UndefinedName_WritesStderrExit3()
{
    var result = RunCli("-e", "y");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[undefined]", result.Stderr);
    Assert.Contains("y", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### New Code — `Program.HelpText()` (add one example + a separator note)
```
  calc -e "let x = 5; x ^ 2"   # prints 25 (let bindings are silent)
```

#### Impact on Existing Tests
- No existing CLI test breaks: the help-text test asserts `Contains("-e")`, still
  true; all error/exit-code tests are unaffected (the `Undefined` path reuses the
  existing exit-3 branch).

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | (new) `KindToken_Undefined_…` | add | new assertion |
| `tests/Calc.Core.Tests/LexerTests.cs` | (new) identifier/`let`/`=` cases | add | new tests |
| `tests/Calc.Core.Tests/ParserTests.cs` | (new) `let`/identifier cases | add | new tests |
| `tests/Calc.Core.Tests/EnvironmentTests.cs` | (new file) bind/lookup/shadow/undefined | create | new tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | (new) `let`/identifier/undefined eval | add | new tests; existing helpers/cases unchanged |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | existing ~30 arithmetic cases | none | no change (route via `EvaluateProgram`) |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | existing cases | none | no change (`Run` signature stable) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | `SpecExample_…` (MemberData) | grows +5 | regenerate via gen-golden.py |
| `tests/Calc.Integration.Tests/CliTests.cs` | (new) `let`/undefined | add | new tests; existing unaffected |

**Public-API break:** `Evaluator.Evaluate(Expr)` → `Evaluator.Evaluate(Expr,
Environment)`. Call-site search across `src/` and `tests/`: the only callers are
inside `Evaluator` itself (now threading `env`) and `EvaluateProgram`. No external
caller, no test calls it directly → no breakage beyond the Evaluator file.

## Risks and Edge Cases
- **Risk: `let` silent-output breaks the "one value per statement" assumption in
  `EvaluateProgram`.** → Mitigation: `EvaluateStatement` returns `CalcValue?`;
  `EvaluateProgram` filters nulls, exactly mirroring the existing comment-only
  empty-output path. Integration test `Cli_LetOnly_PrintsNothingExit0` locks it.
- **Edge case: RHS references the name being bound (`let x = x + 1`).** → Handling:
  evaluate RHS in the pre-binding env, then `Bind`. With no prior `x` this raises
  `Undefined` (correct: `let x = x + 1` alone is an error); with a prior `x` it sees
  the old value (→ `2`). Both covered by tests.
- **Edge case: undefined name with a near-miss binding.** → Handling: `DidYouMean`
  (Levenshtein ≤ 2) attaches a `Suggestion`; tested via `let xs = 1; x`.
- **Edge case: undefined name with NO bindings at all (`y`).** → Handling:
  `DidYouMean` returns null over an empty key set; error carries no hint. Tested.
- **Edge case: identifier adjacent to digits (`x2`, `2x`).** → Handling: identifier
  scan starts only on letter/`_`; `2x` lexes as `2` then `x`. Tested.
- **Risk: `=` token collides with a future `==`.** → Mitigation: `==` is a later
  slice (P1-007 comparisons); a bare `=` is unambiguous now. The lexer scans a
  single `=`; when `==` lands it will extend the scan. No conflict in this slice.
- **Risk: `ErrorKind.Undefined` mis-renders.** → Mitigation: single word, no
  internal capitals, so `KindToken` yields `undefined`. Asserted in Step 1.
- **Risk: golden corpus staleness fails CI.** → Mitigation: Step 6 regenerates the
  TSV with `gen-golden.py` and commits it; `ci-local.sh` runs `--check`.
- **Boundary check:** `Environment` lives in `Calc.Core.Evaluation`, references only
  `System.Collections.Immutable`, `Calc.Core.Ast`, `Calc.Core.Errors`,
  `Calc.Core.Types` — **zero I/O**. Boundary preserved.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "let x = 5; x ^ 2"        # prints 25
dotnet run --project src/Calc.Cli -- -e "let x = 1; let x = 100; x"  # prints 100
dotnet run --project src/Calc.Cli -- -e "y"; echo "exit=$?"       # Error[undefined] on stderr, exit=3
```
