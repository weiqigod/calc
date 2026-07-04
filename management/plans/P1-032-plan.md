# Implementation Plan: P1-032

## Overview
Make `Parser.CanStartArgument`'s `Identifier` arm binding-aware: an identifier that is
currently a bound name (from an enclosing `let`, function parameter, or lambda parameter)
is accepted as a function argument even if it also happens to resolve as a unit symbol
(e.g. `A` = Ampere), so `let A = [1,2;3,4]; det A` parses as `App(det, A)` instead of being
misread as bare `det` followed by a postfix Ampere attachment.

## Task Details
- **ID:** P1-032
- **Title:** Fix bound variables that share a name with a unit symbol breaking
  function-argument parsing
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-018 | (parser/application groundwork) | done |
| P2-001 | (unit registry / unit attachment) | done |
| P1-028 | Bound arity: stop bare-identifier arguments from swallowing the outer call's remaining arguments | done (touches the same `CanStartArgument`/`ParseApplication` family; confirmed orthogonal — see "Relationship to P1-028" below) |

## Relationship to P1-028 (planning note)

The task's `scope` text cites a stale line number ("line 693"); P1-028 already landed and
renumbered the file. The actual current predicate is:

`src/Calc.Core/Parsing/Parser.cs:702`
```csharp
TokenKind.Identifier => _units.Resolve(Current.Lexeme) is null,
```

P1-028's own plan (`management/plans/P1-028-plan.md`, "P1-032 compatibility" note) and
verification report (`management/plans/P1-028-verified.md:70`, "`CanStartArgument`
untouched (confirmed orthogonal to P1-032's separate bug)") explicitly left this predicate
alone: P1-028 changed argument **granularity** (`ParseArgument() => ParsePrefix()`, a new
seam bounding each juxtaposition argument to a single atom so `f a b` doesn't swallow `b`
into `a`'s own application chain); P1-032 changes argument **admissibility** (whether an
identifier is accepted as an argument-starter at all). The two fixes touch different lines
of the same method family (`ParseApplication` / `CanStartArgument`) and compose cleanly —
verified by reading both the current source and the P1-028 planning/verification docs.

## Root cause (traced against current source)

For `let A = [1,2;3,4]; det A`:
1. `ParseApplication` for the second statement has `callee = Identifier("det")`.
2. The loop at line 641 calls `CanStartArgument(det)`. `Current` is `Identifier("A")`.
   `_units.Resolve("A")` returns the Ampere dimension (non-null, `units.tsv` row
   `A  0 0 0 1 0 0 0 0 0 1 0`) — the arm returns `false` regardless of whether `A` is bound.
3. The loop never runs; `ParseApplication` returns bare `Identifier("det")`.
4. Back in `ParseExpr`, the postfix unit-attachment path (`BindingPower.UnitAttachment`)
   sees `Current` is `Identifier("A")` and consumes it as a unit →
   `UnitAttachment(Identifier("det"), Ampere)`.
5. Evaluating `Identifier("det")` as a bare value fails: `det` is a builtin function, not a
   bound value → `Error[undefined] undefined name 'det'; did you mean 'det'?` (the
   self-referential DYM suggestion in the task's observable — matches exactly).

`det (A)` (behavior 4) already works today because `(` falls into the `_ =>` default arm
of `CanStartArgument` (`TokenKind.LParen` is listed there), so `(A)` is consumed as an
argument via `ParsePrefix`'s `LParen` case → `App(det, A)`. This path is unchanged by this
plan and is used as a regression guard.

## Output-format note (verified against the golden corpus)

The task YAML's observable says `det A` prints `-2`, but the existing authoritative golden
row is `det [1, 2; 3, 4] #=> -2.0` (`docs/golden/examples.md:455`,
`tests/Calc.Golden.Tests/golden-examples.tsv`). `det A` is the identical computation, so it
prints `-2.0`. All tests in this plan assert `-2.0`; treat the YAML's `-2` as a
documentation imprecision, reconfirmed against the real binary in Step 7's verification.

## Spec basis for "bound name wins" (authoritative for behavior)

- `calc-unified-spec.md:910` — unit attachment applies to a bare identifier following a
  **number literal or unit expression**, not a function callee.
- `calc-unified-spec.md:920` (decisive) — *"Gotcha: if a variable named `km` or `h` is in
  scope, it shadows the unit within the lambda body. Avoid naming variables after units."*
  This is the spec's own statement of "in-scope name shadows same-named unit," which this
  plan implements for the function-argument position (and, per Step 2, for lambda/function
  parameter scopes specifically called out by that same spec sentence).

## Chosen approach

Track a parse-time-only `HashSet<string> _boundNames` of names currently in scope
(seeded from an optional caller-supplied set for cross-parse/REPL continuity, and
accumulated as the parser walks top-level `let`/function statements, function parameters +
local lets, and lambda parameters). `CanStartArgument`'s `Identifier` arm consults
`_boundNames` **before** falling back to the existing unit-symbol rejection. The postfix
unit-attachment path in `ParseExpr` is untouched, so `5 A` (unbound) still attaches Ampere
(behavior 5) and `f 5 m` (unbound) still parses as `(f 5) m` (existing regression tests).

This is the smallest change that satisfies all 5 behaviors and directly implements spec
§920. Two alternatives were considered and rejected:
- **Key the fix on "callee is a known builtin/function name" instead of "argument is
  bound":** would fix `det A` but contradicts the spec, which conditions on the *name being
  in scope*, not on what the callee is; would not generalize to a user-defined callee, and
  would not correctly distinguish `f 5 A` (A bound → `f(5, A)`) from `f 5 m` (m unbound →
  `(f 5) m`).
- **Also make the postfix `5 A` path binding-aware:** out of scope — behavior 5 only pins
  the *unbound* case; calc has no implicit multiplication, so `5 A` with `A` bound has no
  alternative valid reading. Widens blast radius for no behavior in this task. Documented
  as a known, spec-sanctioned limitation ("avoid naming variables after units").

## Implementation Steps

### Step 1: Core parser fix — intra-parse binding tracking + binding-aware `CanStartArgument`
**Rationale:** this one change satisfies the observable and all 5 behaviors for every
single-parse entry point (`-e`, golden tests, file scripts, integration tests). Smallest
possible blast radius: one changed predicate line plus additive state: no AST, token,
evaluator, or public-API-shape changes.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Add `_boundNames` field, new 3-arg constructor overload, `RecordBinding` helper, binding-aware `CanStartArgument` Identifier arm, record bindings in `ParseProgram`'s loop |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add AST-shape tests for all 5 behaviors + a discriminator test |

#### Current Code
`src/Calc.Core/Parsing/Parser.cs:18-41` (fields + constructors):
```csharp
    private readonly IReadOnlyList<Token> _tokens;
    private readonly UnitRegistry _units;
    private int _pos;
    // Tracks whether the parser is currently inside an underscore-lambda body. When
    // true, TokenKind.Underscore in ParsePrefix becomes Identifier("_"); when false,
    // a bare `_` outside a lambda context is a parse error.
    private bool _inUnderscoreLambdaBody;
    // Tracks whether the parser is currently parsing a comprehension source expression.
    // When true, 'if' is NOT treated as a function argument so that the comprehension
    // filter clause 'if pred' is not accidentally consumed as part of the source.
    private bool _inComprehensionSource;

    /// <summary>Initializes a parser over a tokenized source.</summary>
    /// <param name="tokens">The tokens to parse, terminated by <see cref="TokenKind.Eof"/>.</param>
    public Parser(IReadOnlyList<Token> tokens) : this(tokens, new UnitRegistry()) { }

    /// <summary>Creates a parser with an explicit unit registry (test seam).</summary>
    /// <param name="tokens">The tokens to parse, terminated by <see cref="TokenKind.Eof"/>.</param>
    /// <param name="units">The unit registry for resolving unit names in unit expressions.</param>
    public Parser(IReadOnlyList<Token> tokens, UnitRegistry units)
    {
        _tokens = tokens;
        _units = units;
    }
```

`src/Calc.Core/Parsing/Parser.cs:52-71` (`ParseProgram`):
```csharp
    public Ast.Program ParseProgram()
    {
        var statements = ImmutableArray.CreateBuilder<Expr>();

        SkipSeparators();
        while (Current.Kind != TokenKind.Eof)
        {
            statements.Add(ParseStatement());

            // After a statement, the next token must be a separator or end-of-input.
            if (Current.Kind is not (TokenKind.Semicolon or TokenKind.Newline or TokenKind.Eof))
            {
                throw new CalcError(ErrorKind.Parse, Current.Span, $"unexpected token '{Current.Lexeme}'");
            }

            SkipSeparators();
        }

        return new Ast.Program(statements.ToImmutable());
    }
```

`src/Calc.Core/Parsing/Parser.cs:679-702` (`CanStartArgument`'s doc comment + Identifier arm):
```csharp
    // Unit names (Identifiers that resolve to a known unit in the registry) are NOT
    // treated as argument starters: they are postfix unit attachments handled in
    // ParseExpr, not expressions passed as arguments. This is what makes `f 5 m`
    // parse as `(f 5) m` — after consuming `5`, the loop sees `m` (a unit) and exits,
    // leaving `m` for the ParseExpr postfix to attach to the accumulated application.
    // A bare unit identifier (`f m` where `m` is meant as a unit) is not a valid
    // argument form; use `f (1 m)` to pass a unit-bearing value.
    private bool CanStartArgument(Expr callee) => Current.Kind switch
    {
        TokenKind.Minus =>
            (callee is Identifier id && BuiltinFunctions.IsBuiltin(id.Name))
            || callee is FunctionApplication,
        TokenKind.LBracket =>
            (callee is Identifier bracketCallee && BuiltinFunctions.IsBuiltin(bracketCallee.Name))
            || HeadIsHigherOrder(callee)
            || HeadIsBuiltin(callee),
        TokenKind.Identifier => _units.Resolve(Current.Lexeme) is null,
```

#### New Code
Fields + constructors:
```csharp
    private readonly IReadOnlyList<Token> _tokens;
    private readonly UnitRegistry _units;
    private int _pos;
    // Tracks whether the parser is currently inside an underscore-lambda body. When
    // true, TokenKind.Underscore in ParsePrefix becomes Identifier("_"); when false,
    // a bare `_` outside a lambda context is a parse error.
    private bool _inUnderscoreLambdaBody;
    // Tracks whether the parser is currently parsing a comprehension source expression.
    // When true, 'if' is NOT treated as a function argument so that the comprehension
    // filter clause 'if pred' is not accidentally consumed as part of the source.
    private bool _inComprehensionSource;
    // Names currently in lexical scope: caller-seeded known bindings (e.g. a REPL
    // session's already-bound names, for cross-line continuity) plus top-level
    // let/function names, function parameters, local lets, and lambda parameters
    // accumulated as parsing proceeds. Consulted by CanStartArgument so a bound name
    // that collides with a unit symbol (e.g. `A` = Ampere) is still accepted as a
    // function argument — `det A` — per spec §920 ("a variable in scope shadows the
    // same-named unit"). P1-032. Mutable: nested scopes swap in a copy and restore it
    // on exit (PushScope/PopScope), mirroring the _inUnderscoreLambdaBody save/restore
    // idiom already used in this class.
    private HashSet<string> _boundNames;

    /// <summary>Initializes a parser over a tokenized source.</summary>
    /// <param name="tokens">The tokens to parse, terminated by <see cref="TokenKind.Eof"/>.</param>
    public Parser(IReadOnlyList<Token> tokens) : this(tokens, new UnitRegistry()) { }

    /// <summary>Creates a parser with an explicit unit registry (test seam).</summary>
    /// <param name="tokens">The tokens to parse, terminated by <see cref="TokenKind.Eof"/>.</param>
    /// <param name="units">The unit registry for resolving unit names in unit expressions.</param>
    public Parser(IReadOnlyList<Token> tokens, UnitRegistry units) : this(tokens, units, null) { }

    /// <summary>
    /// Creates a parser seeded with names already bound in an outer scope (e.g. a REPL
    /// session's environment), so a bound name that collides with a unit symbol is
    /// treated as a function argument rather than a postfix unit attachment (spec §920,
    /// P1-032).
    /// </summary>
    /// <param name="tokens">The tokens to parse, terminated by <see cref="TokenKind.Eof"/>.</param>
    /// <param name="units">The unit registry for resolving unit names in unit expressions.</param>
    /// <param name="knownBindings">Names already in scope, or <see langword="null"/> for none.</param>
    public Parser(IReadOnlyList<Token> tokens, UnitRegistry units, IEnumerable<string>? knownBindings)
    {
        _tokens = tokens;
        _units = units;
        _boundNames = knownBindings is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(knownBindings, StringComparer.Ordinal);
    }
```

`ParseProgram` (record each statement's bound name so later sibling statements see it):
```csharp
    public Ast.Program ParseProgram()
    {
        var statements = ImmutableArray.CreateBuilder<Expr>();

        SkipSeparators();
        while (Current.Kind != TokenKind.Eof)
        {
            var statement = ParseStatement();
            statements.Add(statement);
            RecordBinding(statement); // later statements may reference this name (P1-032)

            // After a statement, the next token must be a separator or end-of-input.
            if (Current.Kind is not (TokenKind.Semicolon or TokenKind.Newline or TokenKind.Eof))
            {
                throw new CalcError(ErrorKind.Parse, Current.Span, $"unexpected token '{Current.Lexeme}'");
            }

            SkipSeparators();
        }

        return new Ast.Program(statements.ToImmutable());
    }

    // Adds a let-binding or function-definition statement's bound name to the current
    // scope so later sibling statements (and, inside a body, the return expression) can
    // reference it as an argument even when it collides with a unit symbol (P1-032). A
    // no-op for non-binding statements (e.g. a bare expression statement).
    private void RecordBinding(Expr statement)
    {
        switch (statement)
        {
            case LetBinding lb: _boundNames.Add(lb.Name); break;
            case FunctionDefinition fd: _boundNames.Add(fd.Name); break;
        }
    }

    // Enters a nested lexical scope that additionally binds `names` (function
    // parameters, lambda parameters). Returns the outer set so the caller can restore
    // it via PopScope. Copying on enter and restoring on exit makes shadowing correct
    // (a parameter shadowing an outer bound name is dropped when the scope exits,
    // leaving the outer binding intact) and confines local-let additions made during
    // the scope to that scope only.
    private HashSet<string> PushScope(IEnumerable<string> names)
    {
        var outer = _boundNames;
        _boundNames = new HashSet<string>(outer, StringComparer.Ordinal);
        foreach (var name in names)
        {
            _boundNames.Add(name);
        }

        return outer;
    }

    private void PopScope(HashSet<string> outer) => _boundNames = outer;
```

`CanStartArgument`'s doc comment + Identifier arm (the one behavioral change):
```csharp
    // Unit names (Identifiers that resolve to a known unit in the registry) are NOT
    // treated as argument starters UNLESS the name is currently bound in scope: a bound
    // name shadows a same-named unit (spec §920), so `let A = [...]; det A` treats `A`
    // as the matrix argument, not a postfix Ampere attachment (P1-032). An unbound unit
    // symbol is still left for the postfix unit-attachment path in ParseExpr, so
    // `f 5 m` parses as `(f 5) m` — after consuming `5`, the loop sees `m` (a unit, not
    // bound) and exits, leaving `m` for the ParseExpr postfix to attach to the
    // accumulated application. A bare unit identifier (`f m`, `m` unbound) is still not
    // a valid argument form; use `f (1 m)` to pass a unit-bearing value.
    private bool CanStartArgument(Expr callee) => Current.Kind switch
    {
        TokenKind.Minus =>
            (callee is Identifier id && BuiltinFunctions.IsBuiltin(id.Name))
            || callee is FunctionApplication,
        TokenKind.LBracket =>
            (callee is Identifier bracketCallee && BuiltinFunctions.IsBuiltin(bracketCallee.Name))
            || HeadIsHigherOrder(callee)
            || HeadIsBuiltin(callee),
        TokenKind.Identifier =>
            _boundNames.Contains(Current.Lexeme) || _units.Resolve(Current.Lexeme) is null,
```

(`System.Collections.Generic` for `HashSet<T>`/`IEnumerable<T>` is already reachable via
existing usings in the file — `System.Collections.Immutable` is used today and pulls in
the same root namespace tree; confirm at build time and add an explicit `using
System.Collections.Generic;` if the compiler flags it.)

#### Tests to Write FIRST (RED phase)
`tests/Calc.Core.Tests/ParserTests.cs` (new section near the existing "P2-003:
Application-vs-unit precedence" tests, ~line 1193):
```csharp
// P1-032: bound variables that share a name with a unit symbol are valid arguments

[Fact] // behavior 1: bound unit-named var is an argument, not a unit attachment
public void Parse_BoundUnitNamedVar_IsApplicationNotUnitAttachment()
{
    var program = ParseProgram("let A = [1,2;3,4]; det A");
    var app = Assert.IsType<FunctionApplication>(program.Statements[1]);
    Assert.Equal("det", Assert.IsType<Identifier>(app.Callee).Name);
    Assert.Equal("A", Assert.IsType<Identifier>(app.Argument).Name);
}

[Fact] // behavior 2
public void Parse_BoundUnitNamedVar_Transpose_IsApplication()
{
    var program = ParseProgram("let A = [1,2;3,4]; transpose A");
    var app = Assert.IsType<FunctionApplication>(program.Statements[1]);
    Assert.Equal("transpose", Assert.IsType<Identifier>(app.Callee).Name);
    Assert.Equal("A", Assert.IsType<Identifier>(app.Argument).Name);
}

[Fact] // behavior 3: non-colliding bound name, unchanged
public void Parse_NonCollidingBoundVar_IsApplication()
{
    var program = ParseProgram("let Z = [1,2;3,4]; det Z");
    Assert.IsType<FunctionApplication>(program.Statements[1]);
}

[Fact] // behavior 4: parenthesized workaround, unchanged
public void Parse_ParenthesizedBoundVar_IsApplication()
{
    var program = ParseProgram("let A = [1,2;3,4]; det (A)");
    var app = Assert.IsType<FunctionApplication>(program.Statements[1]);
    Assert.Equal("A", Assert.IsType<Identifier>(app.Argument).Name);
}

[Fact] // behavior 5: UNBOUND unit symbol still attaches as a unit
public void Parse_UnboundUnitSymbol_StillUnitAttachment() =>
    Assert.IsType<UnitAttachment>(Parse("5 A"));

[Fact] // regression: unbound unit after a call still attaches postfix (P1-028-era shape)
public void Parse_UnboundUnitAfterCall_StillPostfixAttachment()
{
    var program = ParseProgram("let f x = x * 2\nf 5 m");
    Assert.IsType<UnitAttachment>(program.Statements[1]);
}

[Fact] // discriminator: a BOUND unit-named trailing arg becomes an argument, not a unit
public void Parse_BoundUnitNamedTrailingArg_BecomesArgument()
{
    var program = ParseProgram("let f x y = x + y\nlet A = 5\nf 2 A");
    var outer = Assert.IsType<FunctionApplication>(program.Statements[2]);
    Assert.Equal("A", Assert.IsType<Identifier>(outer.Argument).Name);
}
```

#### Impact on Existing Tests
- No existing test asserts a bound-name-that-is-also-a-unit-symbol in argument position
  (grep-verified across `ParserTests.cs`, `EvaluatorTests.cs`, `CliTests.cs`,
  `SessionTests.cs`) — no regressions expected. Full reasoning in "Test Impact Summary"
  below.

---

### Step 2: Function-body and lambda-parameter scope
**Rationale:** spec §920's own wording is "shadows the unit **within the lambda body**" —
this step is not scope creep, it directly implements the spec sentence that motivates
Step 1, extending binding-awareness from top-level statements to function/lambda
parameter scopes. Small, additive, using the `PushScope`/`PopScope` seam from Step 1; no
behavior in the task's 5 items strictly requires it (they are all top-level), so it is
ordered after Step 1 as a separable, lower-priority layer.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Scope function parameters + name over the function body; scope lambda parameters over the lambda body; record local-let bindings inside bodies |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add a lambda-param-shadowing test |

#### Current Code
`src/Calc.Core/Parsing/Parser.cs:357-362` (`ParseLet`, function-definition branch):
```csharp
        // One or more parameters: a function definition with a body block.
        var body = ParseFunctionBody();
        return new FunctionDefinition(nameToken.Lexeme, parameters.ToImmutable(), body)
        {
            Span = SpanOf(letToken.Span, body.Return),
        };
```

`src/Calc.Core/Parsing/Parser.cs:440-444` (`ParseInlineBody` local-let loop):
```csharp
        while (Current.Kind == TokenKind.Let)
        {
            statements.Add(ParseLet());
            ExpectSeparator("expected ';' between statements in a function body");
        }
```

`src/Calc.Core/Parsing/Parser.cs:476-486` (`ParseIndentedBody` local-let loop):
```csharp
        var statements = ImmutableArray.CreateBuilder<Expr>();
        while (Current.Kind == TokenKind.Let)
        {
            // Body statements: local 'let' bindings and nested function definitions
            // (both produced by ParseLet). Both types are scoped to the body and do
            // not leak (spec §8).
            statements.Add(ParseLet());
            ExpectSeparator("expected a newline between statements in a function body");

            // Skip any blank lines between statements (behavior 3).
            SkipSeparators();
        }
```

`src/Calc.Core/Parsing/Parser.cs:1167-1185` (`ParseArrowLambda`):
```csharp
    private Expr ParseArrowLambda(Token lparen)
    {
        var paramNames = ImmutableArray.CreateBuilder<string>();
        while (Current.Kind == TokenKind.Identifier)
        {
            var p = Advance();
            ReservedWords.Validate(p.Lexeme, p.Span);
            paramNames.Add(p.Lexeme);
        }

        Expect(TokenKind.Arrow, "expected '->' in lambda");
        var body = ParseExpr(0);   // arrow binds the entire body
        var close = Current;
        Expect(TokenKind.RParen, "expected ')' to close the lambda");
        return new ArrowLambda(paramNames.ToImmutable(), body)
        {
            Span = BracketSpan(lparen, close),
        };
    }
```

#### New Code
`ParseLet`, function-definition branch — parameters (and the function's own name, for
possible self-reference) are in scope while the body is parsed:
```csharp
        // One or more parameters: a function definition with a body block. Parameters
        // (and the function's own name) are in scope while the body is parsed, so a
        // param/name that collides with a unit symbol is treated as a bound value, not
        // a unit, inside the body (spec §920, P1-032).
        var savedScope = PushScope(parameters);
        _boundNames.Add(nameToken.Lexeme);
        FunctionBody body;
        try
        {
            body = ParseFunctionBody();
        }
        finally
        {
            PopScope(savedScope);
        }

        return new FunctionDefinition(nameToken.Lexeme, parameters.ToImmutable(), body)
        {
            Span = SpanOf(letToken.Span, body.Return),
        };
```

`ParseInlineBody` local-let loop — record each local binding so later local lets / the
return expression can see it:
```csharp
        while (Current.Kind == TokenKind.Let)
        {
            var local = ParseLet();
            statements.Add(local);
            RecordBinding(local); // visible to later body statements / the return expr (P1-032)
            ExpectSeparator("expected ';' between statements in a function body");
        }
```

`ParseIndentedBody` local-let loop — identical addition:
```csharp
        var statements = ImmutableArray.CreateBuilder<Expr>();
        while (Current.Kind == TokenKind.Let)
        {
            // Body statements: local 'let' bindings and nested function definitions
            // (both produced by ParseLet). Both types are scoped to the body and do
            // not leak (spec §8).
            var local = ParseLet();
            statements.Add(local);
            RecordBinding(local); // visible to later body statements / the return expr (P1-032)
            ExpectSeparator("expected a newline between statements in a function body");

            // Skip any blank lines between statements (behavior 3).
            SkipSeparators();
        }
```

`ParseArrowLambda` — lambda parameters are in scope for the lambda body:
```csharp
    private Expr ParseArrowLambda(Token lparen)
    {
        var paramNames = ImmutableArray.CreateBuilder<string>();
        while (Current.Kind == TokenKind.Identifier)
        {
            var p = Advance();
            ReservedWords.Validate(p.Lexeme, p.Span);
            paramNames.Add(p.Lexeme);
        }

        Expect(TokenKind.Arrow, "expected '->' in lambda");
        var savedScope = PushScope(paramNames); // params shadow same-named units (spec §920)
        Expr body;
        try
        {
            body = ParseExpr(0);   // arrow binds the entire body
        }
        finally
        {
            PopScope(savedScope);
        }

        var close = Current;
        Expect(TokenKind.RParen, "expected ')' to close the lambda");
        return new ArrowLambda(paramNames.ToImmutable(), body)
        {
            Span = BracketSpan(lparen, close),
        };
    }
```

`ParseUnderscoreLambda` needs **no** change: its synthetic `_` parameter is handled by the
separate `TokenKind.Underscore` arm in `CanStartArgument` (guarded by
`_inUnderscoreLambdaBody`) and never collides with a unit symbol.

**Known, documented limitation (out of scope for this task):** a comprehension's loop
variable does not scope its own body expression, because `ParseVectorLiteral` parses the
comprehension body expression *before* it parses the `for` clause that introduces the loop
variable. `[det A for A in matrices]` is therefore not covered by this fix. No behavior in
the task requires it. Note this in the CHANGELOG entry (Step 7) so it is not mistaken for
an oversight.

#### Tests to Write FIRST (RED phase)
`tests/Calc.Core.Tests/ParserTests.cs` (same new P1-032 section as Step 1):
```csharp
[Fact] // edge case: lambda param shadowing a unit symbol, used as an argument in the body
public void Parse_LambdaParamShadowingUnit_BodyUsesArgument()
{
    // A is the lambda parameter; `det A` in the body is an application, not a unit attach.
    var program = ParseProgram("map (A -> det A) [[1,2;3,4]]");
    var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
    var lambdaArg = Assert.IsType<FunctionApplication>(app.Argument); // arg2: the lambda... 
```
(Note: exact AST shape for `map (A -> det A) [...]` should be confirmed against
`Parse_TwoBareIdentifierArgs_ProducesTwoArgApplication`-style shape assertions already in
the file before finalizing this assertion body in the RED phase — assert only that the
lambda's body, once located via `ArrowLambda.Body`, is a `FunctionApplication` whose
`Argument` is `Identifier("A")`, mirroring behavior-1's assertion style.)

#### Impact on Existing Tests
- No existing test defines a function/lambda parameter that collides with a unit symbol
  — no regressions expected.

---

### Step 3: REPL / cross-parse binding continuity
**Rationale:** makes `let A = [1,2;3,4]` on one REPL line and `det A` on a **separate**
line (or a two-line `--continue` script) work, by seeding each fresh per-line `Parser`
with the session's already-bound names. Not required for the task's 5 behaviors (all are
single-parse `-e` expressions), but the REPL is a core, documented calc capability and the
Definition of Done requires "no regression to legitimate unit-attachment parsing" broadly
— seeding is a small, isolated, additive change (one new constructor argument, already
built in Step 1) at exactly the sites that need it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Session.cs` | modify | Pass `_environment.BoundNames` into each per-line `new Parser(...)` call |
| `tests/Calc.Core.Tests/SessionTests.cs` | modify | Add a cross-line binding test |

#### Current Code
`src/Calc.Core/Evaluation/Session.cs:184` (inside `Evaluate`):
```csharp
            var program = new Parser(tokens, _units).ParseProgram();
```
`src/Calc.Core/Evaluation/Session.cs:251` (inside `TypeOf`):
```csharp
            var program = new Parser(tokens, _units).ParseProgram();
```
`src/Calc.Core/Evaluation/Session.cs:530` (inside `EvaluateJson`):
```csharp
            var program = new Parser(tokens, _units).ParseProgram();
```

#### New Code
All three sites become:
```csharp
            var program = new Parser(tokens, _units, _environment.BoundNames).ParseProgram();
```
(`Environment.BoundNames` already exists — `Environment.cs:45`,
`public IEnumerable<string> BoundNames => _bindings.Keys;` — no change needed there.
Seeding `ans` and any imported column names is harmless: they only matter when they
appear in argument position, and they are not unit symbols in the common case; if a
column name happens to collide with a unit symbol, "bound wins" is the same, spec-§920-
sanctioned behavior as everywhere else in this plan.)

#### Tests to Write FIRST (RED phase)
`tests/Calc.Core.Tests/SessionTests.cs`:
```csharp
[Fact] // P1-032 edge case: a binding on a prior line lets `det A` resolve on a later line
public void Evaluate_UnitNamedBindingFromPriorLine_UsedAsArgument()
{
    var session = new Session();
    session.Evaluate("let A = [1,2;3,4]");
    var result = session.Evaluate("det A");
    Assert.Equal("-2.0", result.Output); // confirm exact Session.Evaluate result-accessor
                                          // name/shape against the real API before finalizing
}
```
(Confirm `Session.Evaluate`'s return type/shape — e.g. a result record's `Output`
property vs. a raw string — against the existing `SessionTests.cs` usage patterns at
RED-phase time; adjust the assertion accordingly without changing the test's intent.)

#### Impact on Existing Tests
- No existing `SessionTests` test relies on a unit-symbol-named binding across lines — no
  regressions expected.

---

### Step 4: End-to-end evaluator tests (behaviors 1-5 + edge cases)
**Rationale:** locks in the actual computed values (not just AST shape) for every
behavior in the task, plus the two unit-collision edge cases identified during planning
(non-matrix bound values, nested calls). This is the layer closest to the task's
`observable` and `behaviors` fields.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add end-to-end value tests for all 5 behaviors + edge cases |

#### Tests to Write FIRST (RED phase)
Insert after the existing `// P1-028: bound-arity bare-identifier argument tests` section
(`EvaluatorTests.cs:1997`), following that section's own `ValueFormatter.Format(EvaluateLast(...))`
convention:
```csharp
// P1-032: unit-symbol-shadowing bound variables as function arguments

[Fact] // behavior 1 — the task's observable
public void Evaluate_DetOfBoundUnitNamedMatrix_ReturnsDeterminant() =>
    Assert.Equal("-2.0", ValueFormatter.Format(EvaluateLast("let A = [1,2;3,4]; det A")));

[Fact] // behavior 2
public void Evaluate_TransposeOfBoundUnitNamedMatrix_ReturnsTranspose() =>
    Assert.Equal("[1, 3; 2, 4]", ValueFormatter.Format(EvaluateLast("let A = [1,2;3,4]; transpose A")));

[Fact] // behavior 3: non-colliding bound name, unchanged
public void Evaluate_NonCollidingBoundVar_Unchanged() =>
    Assert.Equal("-2.0", ValueFormatter.Format(EvaluateLast("let Z = [1,2;3,4]; det Z")));

[Fact] // behavior 4: parenthesized workaround, unchanged
public void Evaluate_ParenthesizedBoundVar_Unchanged() =>
    Assert.Equal("-2.0", ValueFormatter.Format(EvaluateLast("let A = [1,2;3,4]; det (A)")));

[Fact] // behavior 5: 5 A with A UNBOUND stays an ampere attachment
public void Evaluate_UnboundUnitAttachment_Unchanged() =>
    Assert.Equal("5 A", ValueFormatter.Format(EvaluateLast("5 A")));

[Theory] // edge case: non-matrix values bound to unit-colliding names, used as arguments
[InlineData("let N = [1,2,3]; sum N", "6")]      // N = newton
[InlineData("let V = [3,4]; norm V", "5.0")]      // V = volt
public void Evaluate_BoundUnitNamedCollection_AsArgument(string src, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(EvaluateLast(src)));

[Fact] // edge case: nested call with the bound unit-colliding var inside the parens
public void Evaluate_NestedCallWithBoundUnitNamedVar() =>
    Assert.Equal("-2.0", ValueFormatter.Format(EvaluateLast("let A = [1,2;3,4]; det (transpose A)")));
```

#### Impact on Existing Tests
- None — purely additive.

---

### Step 5: Golden corpus
**Rationale:** the Definition of Done explicitly requires "Golden test added for a
unit-symbol-shadowing variable name used as a function argument." The golden corpus is
the spec's unfakeable test oracle (`scripts/gen-golden.py --check` gates CI/pre-push).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add two `#=>` rows to the existing "Linear algebra" fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `scripts/gen-golden.py` to append the new rows (do not hand-edit) |

#### Current Code
`docs/golden/examples.md:461-462` (end of the "Linear algebra" fence):
```
let v1 = [1,0,0]; let v2 = [0,1,0]; dot v1 v2     #=> 0
let v1 = [1,0,0]; let v2 = [0,1,0]; cross v1 v2   #=> [0, 0, 1]
```

#### New Code
```
let v1 = [1,0,0]; let v2 = [0,1,0]; dot v1 v2     #=> 0
let v1 = [1,0,0]; let v2 = [0,1,0]; cross v1 v2   #=> [0, 0, 1]
let A = [1,2;3,4]; det A                          #=> -2.0
let A = [1,2;3,4]; transpose A                    #=> [1, 3; 2, 4]
```

Then run:
```bash
python3 scripts/gen-golden.py
```
which appends the corresponding rows to `tests/Calc.Golden.Tests/golden-examples.tsv`.
`SpecGoldenTests.cs` is `[MemberData]`-driven from that TSV, so no hand-written test code
is needed — the new rows are picked up automatically. Verify freshness with
`python3 scripts/gen-golden.py --check` before committing (Step 7).

#### Impact on Existing Tests
- None — purely additive rows in an existing fence.

---

### Step 6: Integration test (real binary)
**Rationale:** Definition of Done requires an integration test exercising the real
binary; this is also the task's literal `observable` command.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a `[Theory]` exercising the CLI for all 5 behaviors + one edge case |

#### Current Code
`tests/Calc.Integration.Tests/CliTests.cs:449-462` (existing P1-028 integration block, for
placement/style reference):
```csharp
    // --- P1-028: bound-arity bare-identifier argument integration tests ---

    [Theory]
    ...
    public void Cli_BareIdentifierArgs_PrintsResultExit0(string expr, string expected)
    {
        var result = RunCli("-e", expr);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected, result.Stdout.Trim());
        Assert.Equal(string.Empty, result.Stderr.Trim());
    }
```

#### New Code
Insert immediately after that block:
```csharp
    // --- P1-032: unit-symbol-shadowing bound variable as a function argument ---

    [Theory]
    [InlineData("let A = [1,2;3,4]; det A", "-2.0")]               // observable / behavior 1
    [InlineData("let A = [1,2;3,4]; transpose A", "[1, 3; 2, 4]")]  // behavior 2
    [InlineData("let Z = [1,2;3,4]; det Z", "-2.0")]                // behavior 3
    [InlineData("let A = [1,2;3,4]; det (A)", "-2.0")]              // behavior 4
    [InlineData("let N = [1,2,3]; sum N", "6")]                     // edge case: newton-named vector
    public void Cli_UnitShadowingVar_PrintsResultExit0(string expr, string expected)
    {
        var result = RunCli("-e", expr);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected, result.Stdout.Trim());
        Assert.Equal(string.Empty, result.Stderr.Trim());
    }

    [Fact] // behavior 5: unbound unit symbol is unaffected — no regression
    public void Cli_UnboundUnitSymbol_StillAttachesUnit()
    {
        var result = RunCli("-e", "5 A");
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("5 A", result.Stdout.Trim());
        Assert.Equal(string.Empty, result.Stderr.Trim());
    }
```

#### Impact on Existing Tests
- None — purely additive.

---

### Step 7: CHANGELOG + full regression gate
**Rationale:** project convention (see the `P1-028`/`P5-011`/etc. entries in
`CHANGELOG.md`) requires an `### Fixed` bullet under `## [Unreleased]` for every
user-visible bug fix, and the quality gate requires the full local CI script to pass
before the task can be verified.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `CHANGELOG.md` | modify | Add a `### Fixed` bullet describing the bug, root cause, fix, and the "5 A stays a unit" non-change, tagged `(P1-032)` |

#### New Code (CHANGELOG bullet, matching the existing style)
```markdown
- **A `let`-bound variable that shares a name with a unit symbol (e.g. `A` = ampere) no
  longer breaks function-argument parsing (P1-032).** `let A = [1,2;3,4]; det A` raised
  `Error[undefined] undefined name 'det'; did you mean 'det'?` — a self-referential,
  useless suggestion — because `CanStartArgument`'s `Identifier` arm rejected *any*
  identifier that resolves as a known unit symbol as an argument start, regardless of
  whether it was currently bound. `A` was therefore left for the postfix
  unit-attachment path, producing `UnitAttachment(Identifier("det"), Ampere)` instead of
  `App(det, A)`. The parser now tracks a lightweight, parse-time set of names currently in
  scope (`let`/function bindings, function parameters, lambda parameters) and consults it
  before falling back to unit-symbol rejection — implementing the spec's own §920 rule
  ("a variable in scope shadows the same-named unit"). An **unbound** unit symbol is
  unaffected: `5 A` still attaches the ampere unit exactly as before. Orthogonal to
  P1-028's argument-granularity fix in the same method family (confirmed by both plans).
  Known limitation: a comprehension's own loop variable does not shadow a unit within its
  body (`[det A for A in mats]`) — the body is parsed before the loop variable is known;
  no task behavior requires it. Covered by AST-shape tests in `ParserTests`, end-to-end
  value tests in `EvaluatorTests`, a cross-line REPL/session test in `SessionTests`, new
  golden `#=>` rows, and a CLI integration test. (P1-032)
```

#### Verification (run in order; this is the authoritative local gate)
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
dotnet run --project src/Calc.Cli -- -e "let A = [1,2;3,4]; det A"
```
Expected: `-2.0` (confirmed against the existing `det [1, 2; 3, 4]` golden row; the task
YAML's `-2` is treated as a documentation imprecision per the note above — reconfirm the
exact string against the real binary at execute time and adjust test literals if this
plan's assumption is wrong).

## Test Impact Summary

The only behavioral change is: an identifier that is **simultaneously** (a) bound in
`_boundNames`, (b) a resolvable unit symbol, and (c) in argument-start position
immediately after an `Identifier`/`FunctionApplication` callee now becomes an argument
instead of being left for postfix unit attachment. No existing test hits all three
conditions (verified by grep across `ParserTests.cs`, `EvaluatorTests.cs`, `CliTests.cs`,
`SessionTests.cs`, `ScriptLoaderTests.cs`, `docs/golden/examples.md`):

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `ParserTests.cs` | `Parse_FunctionAppThenUnit_AppliesUnitToResult` (`f 5 m`) | none | `m` unbound → falls through to unchanged `_units.Resolve` branch |
| `ParserTests.cs` | `Parse_BuiltinAppThenUnit_AppliesUnitToResult` (`sqrt 4 m`) | none | same reasoning |
| `ParserTests.cs` | `Parse_MultiArgAppThenUnit_AttachesToWholeCall` (`f 2 3 m`) | none | same reasoning |
| `ParserTests.cs` | `Parse_NumberWithUnit_*`, `Parse_VariableWithUnit_*`, `Parse_UnitThenArithmetic*` | none | postfix path never consults `_boundNames` |
| `ParserTests.cs` | map/filter/reduce/zipWith/sortBy shape tests | none | args are lambdas/bracket literals, not bare identifiers |
| `EvaluatorTests.cs` / `CliTests.cs` | `let m = 3; m` → `3` | none | `m` is the entire final statement (no following token); `CanStartArgument` never consulted for it |
| `SessionTests.cs` / `ScriptLoaderTests.cs` | `let g = 9.80665\nlet h t = g * t` | none | `g`/`h`/`t` never appear in argument-start position; body is infix `g * t` |
| Golden `examples.md` | `let m = 3; m`, `dot v1 v2`, `cross v1 v2`, all existing unit rows | none | same reasoning as above; new rows are purely additive |
| — | — | — | — |

## Risks and Edge Cases
- **Risk: `CanStartArgument` underlies every application/index/unit expression, so any
  regression has wide reach.** → **Mitigation:** the behavioral change is a single
  predicate line; all other changes are additive state (new field, new constructor
  overload, two small helpers). Step 7 runs the full test suite, format check, golden
  freshness check, smoke test, and `ci-local.sh` before sign-off.
- **Edge case: non-scalar bound values collide with unit symbols** (`sum N` where `N` =
  newton, `norm V` where `V` = volt). → **Handling:** the parser only tracks name
  membership, not type; the evaluator is unaffected. Covered by Step 4/6 theories.
- **Edge case: function/lambda parameters shadowing a unit symbol**
  (`let f A = det A`, `map (A -> det A) [...]`). → **Handling:** Step 2's
  `PushScope`/`PopScope` with copy-on-enter/restore-on-exit semantics; outer bindings
  survive the nested scope's exit, so shadowing composes correctly with siblings.
- **Edge case: nested parenthesized calls** (`det (transpose A)`). → **Handling:** `(...)`
  re-enters `ParseExpr(0)`/`ParseApplication`, which consults the same `_boundNames`
  instance; covered by a Step 4 test.
- **Edge case: a name that is both a builtin function and a unit symbol** (`min` is both
  the builtin `min` and the minute unit, per `BuiltinFunctions.cs:90` and `units.tsv`).
  → **Handling:** unaffected unless the user actually binds `min` as a variable name
  (`let min = [...]; sum min`), in which case bound-wins applies consistently with every
  other case in this plan (spec §920). No task behavior requires a test here; not adding
  one to avoid scope creep, but noting it as understood.
- **Edge case: REPL / `--continue` cross-line bindings** (`let A = [...]` on one line,
  `det A` on the next). → **Handling:** Step 3 seeds each per-line `Parser` from
  `_environment.BoundNames`. Without Step 3, only single-parse cases work — but that
  covers the task's observable and all 5 behaviors, so Step 3 is a robustness
  enhancement, not a correctness requirement for the Definition of Done. If Step 3
  introduces unexpected friction (e.g. an existing `SessionTests` assertion about parser
  construction), it may be descoped to a follow-up without blocking the rest of this plan
  — but no such friction is expected based on the call-site trace above.
- **Edge case: `-2` (task YAML) vs. `-2.0` (existing golden format).** → **Handling:** all
  new tests assert `-2.0`, matching the existing `det [1, 2; 3, 4] #=> -2.0` golden row;
  reconfirm against the real binary during Step 7's observable check before finalizing.
- **Known limitation, explicitly out of scope: comprehension loop variables do not shadow
  a unit within their own body** (`[det A for A in mats]`), because the comprehension body
  expression is parsed before its `for` clause. → **Handling:** documented in the
  CHANGELOG bullet (Step 7) and in code comments (Step 2) so it reads as a deliberate,
  understood boundary rather than an oversight. No task behavior requires it.
- **Analyzer/style:** `_boundNames` is a mutable field, consistent with the existing
  `_pos`/`_inUnderscoreLambdaBody`/`_inComprehensionSource` fields in the same class; use
  `StringComparer.Ordinal` throughout, matching `Environment`, `HigherOrderFunctions`, and
  `UnitRegistry`'s existing comparer choice.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "let A = [1,2;3,4]; det A"
```
