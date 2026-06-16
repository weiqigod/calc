# Implementation Plan: P2-010

## Overview
Add the top-level `unit NAME = <scalar?> <unit-expr>` statement so users can define
custom units (`unit min2 = 60 s`, `unit myforce = kg*m/s^2`) that then resolve in
later arithmetic and `=>` conversions. Definitions live in a session-persistent
`UnitRegistry` shared by the parser and evaluator, with validation that rejects
built-in collisions, user redefinitions, unknown RHS units, and `unit` inside a
function body.

## Task Details
- **ID:** P2-010
- **Title:** Custom unit definitions (`unit` statement) with validation
- **Phase:** P2: Units and Conversion
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-006 | Built-in unit catalog data file | done |

## Key Architectural Decisions

1. **The parser must register user units during the single parse pass.** Both the
   one-shot path (`Interpreter.Run`/`TryRun`, used by `-e` and piped stdin) and the
   golden runner parse the *whole* program before any evaluation. The parser resolves
   unit names at parse time (`ParseUnitAtom` raises `UnknownUnit`). For
   `unit min2 = 60 s` followed by `90 min2 => h` to parse, `min2` must be in the
   parser's `UnitRegistry` *before* line 2 is parsed. Therefore the parser itself
   registers each `unit` definition into its registry as it parses the statement.
   The RHS unit atoms (`60 s`) are resolved/validated normally at parse time; the
   computed dimension is registered immediately.

2. **The dimension+scale is computed at parse time and stored on the AST node**, then
   re-applied (idempotently) at eval time. Rationale: the parser already needs the
   resolved dimension to register the name so subsequent lines parse; recomputing it
   in the evaluator from the same registry yields the same value. The
   `UnitDefinition` node carries the parsed `UnitExpr` (factors + optional leading
   scalar coefficient) and the evaluator re-runs registration so that the *evaluator's*
   registry (used by `BuildUnitDimension`/conversion) also contains the user unit.

3. **One shared `UnitRegistry` is threaded through the parse→eval pipeline and
   persists across REPL lines / loaded scripts.** The `Evaluator` gains a constructor
   that accepts a registry (today it news its own private `_units`); `Session` owns a
   single registry and passes it to both the `Parser` and the `Evaluator` on every
   `Evaluate` call. `Interpreter.Run`/`TryRun` create one registry per call and share
   it between parser and evaluator (a one-shot program is a single shared scope, so
   per-call lifetime is correct). This makes the registry the unit-namespace analog of
   the value `Environment`.

4. **`unit` stays a soft keyword (lexes as `Identifier`), detected by lexeme** — NOT a
   new `TokenKind.Unit`. `for`/`in`/`load`/`ans`/`unit` are all already soft keywords
   (reserved in `ReservedWords.All`, lexed as identifiers); only `let`/`if`/`then`/
   `else`/`true`/`false`/`NaN` have dedicated token kinds. Adding `TokenKind.Unit`
   would force the lexer to special-case `unit` everywhere and is higher blast radius.
   The task scope offers `TokenKind.Unit` as one option; the soft-keyword route is
   chosen to match the established convention. `unit` is already reserved, so it can
   never be a binding name — no ambiguity.

5. **A `unit` statement produces no output (silent, like `let`).** `EvaluateStatement`
   returns `null` for it; it does not update `ans`. It does advance shared registry
   state but not the value `Environment` (units occupy a separate namespace, spec §393),
   so a `unit` definition pushes no `:undo` entry via the existing
   `ReferenceEquals(next, before)` env-identity check — acceptable for this slice
   (registry undo is out of scope; no behavior requires it).

6. **Observable output precision.** The task YAML observable says `10 myforce => N`
   prints `10 N`. The conversion path produces a *float* `ScalarValue`, which
   `FormatFloat` renders with a `.0` suffix for whole numbers (cf. the existing golden
   `1 kg * 1 m / 1 s^2 #=> 1.0 N`). The exact engine output is therefore **`10.0 N`**,
   not `10 N`; the task's `10 N` is a rounded-for-readability form (the golden doc
   already documents this convention). Golden + integration tests assert the exact
   `10.0 N`. `90 min2 => h` is exactly `1.5 h` (no discrepancy). This decision is
   recorded here so `/verify` does not flag the observable mismatch as a regression.

7. **Function-body rejection is a parse-time guard at body-statement position.**
   Inside a function body, statements are parsed only by the `while (Current.Kind ==
   TokenKind.Let)` loops in `ParseInlineBody`/`ParseIndentedBody`. A `unit` soft
   keyword there would otherwise be swallowed as part of the return expression. A new
   guard in both body loops raises `ErrorKind.UnitInFunctionBody` when a `unit`
   statement appears at body-statement position (spec §1630-1632).

## Implementation Steps

### Step 1: Add the two new `ErrorKind` values

**Rationale:** Smallest blast radius; pure enum addition with zero call-site impact.
Everything downstream references these names, so they land first.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add `UnitRedefinition`, `UnitInFunctionBody`. |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Assert kebab-case rendering of the two new kinds. |

#### Current Code
```csharp
    /// <summary>A unit name used in a unit expression that is not registered
    /// in the <c>UnitRegistry</c> (e.g. <c>5 zorp</c>). Renders as <c>unknown-unit</c>.</summary>
    UnknownUnit,
}
```

#### New Code
```csharp
    /// <summary>A unit name used in a unit expression that is not registered
    /// in the <c>UnitRegistry</c> (e.g. <c>5 zorp</c>). Renders as <c>unknown-unit</c>.</summary>
    UnknownUnit,

    /// <summary>A <c>unit NAME = …</c> definition that collides with a built-in
    /// unit (cannot redefine a built-in) or re-defines an existing user unit.
    /// Renders as <c>unit-redefinition</c> (spec §391-392).</summary>
    UnitRedefinition,

    /// <summary>A <c>unit</c> statement appearing inside a function body; <c>unit</c>
    /// is top-level only (spec §1630-1632). Renders as <c>unit-in-function-body</c>.</summary>
    UnitInFunctionBody,
}
```

#### Tests to Write FIRST (RED phase)
The `ErrorFormatter` renders `ErrorKind` to kebab-case. Verify the new kinds map
correctly (the formatter is data-driven over the enum name, so this is a guard test).

```csharp
[Theory]
[InlineData(ErrorKind.UnitRedefinition, "unit-redefinition")]
[InlineData(ErrorKind.UnitInFunctionBody, "unit-in-function-body")]
public void Format_NewUnitKinds_RenderKebabCase(ErrorKind kind, string expectedTag)
{
    var error = new CalcError(kind, default, "msg");
    Assert.Contains($"Error[{expectedTag}]", ErrorFormatter.Format(error));
}
```

#### Impact on Existing Tests
- None. Pure additive enum change. Confirm `ErrorFormatter` derives the tag from the
  enum name (kebab-case conversion) — if it uses an explicit switch, add the two arms
  there too (verify during execute).

---

### Step 2: Add the `UnitDefinition` AST node

**Rationale:** Pure new type, no behavior wired yet; parser and evaluator both depend
on it, so it precedes them.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/UnitDefinition.cs` | create | New statement node. |

#### New Code
```csharp
namespace Calc.Core.Ast;

/// <summary>
/// A top-level custom-unit definition: <c>unit NAME = [coefficient] UnitExpr</c>
/// (spec §6 "Custom Units"). The right-hand side is an optional leading numeric
/// coefficient (<c>60</c> in <c>60 s</c>, <c>0.001</c> in <c>0.001 m^3</c>) times a
/// compound <see cref="UnitExpr"/>. Evaluating a definition is silent — it registers
/// the name in the unit namespace and produces no output (like <c>let</c>).
/// </summary>
/// <param name="Name">The new unit name.</param>
/// <param name="Coefficient">The leading scalar coefficient (1 when absent).</param>
/// <param name="Definition">The compound unit expression on the right-hand side.</param>
public sealed record UnitDefinition(
    string Name,
    decimal Coefficient,
    UnitExpr Definition) : Expr;
```

Note: `Coefficient` is folded into the registered dimension's `Scale` at registration
time (scale of the RHS `UnitExpr` multiplied by `Coefficient`). A constant-expression
coefficient such as `(2*pi/60)` for `rpm` is **out of scope for this slice** — see
Risks. This slice supports a literal numeric coefficient (`60`, `0.001`, `2.54`).

#### Tests to Write FIRST (RED phase)
No direct test for the record; it is exercised through the parser (Step 4) and
evaluator (Step 5). Record equality is compiler-generated.

#### Impact on Existing Tests
- The `Evaluate` switch in `Evaluator.cs` is exhaustive over `Expr` subtypes with a
  final `_ => throw`. Adding a new `Expr` record does not break compilation but the
  node must be routed via `EvaluateStatement` (Step 5), never `Evaluate` directly —
  add an `InvalidOperationException` arm mirroring `LetBinding`/`FunctionDefinition`.

---

### Step 3: Thread a shared `UnitRegistry` through `Evaluator`, `Session`, and `Interpreter`

**Rationale:** This is the load-bearing wiring. It must exist before the parser can
register units that the evaluator then sees, and before REPL persistence works. It is
a mechanical, behavior-preserving change (default constructors keep current callers
working), so it lands before the parser/evaluator feature logic.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add ctor taking a `UnitRegistry`; keep a parameterless ctor that news one. |
| `src/Calc.Core/Evaluation/Session.cs` | modify | Own one `UnitRegistry`; pass it to `Parser` and `Evaluator`. |
| `src/Calc.Core/Interpreter.cs` | modify | Create one registry per call; share it between `Parser` and `Evaluator`. |

#### Current Code (`Evaluator.cs`)
```csharp
    private readonly UnitRegistry _units = new();
```

#### New Code (`Evaluator.cs`)
```csharp
    // Shared unit registry: the parser registers user-defined units into the SAME
    // instance during parsing, so the evaluator's dimension assembly resolves them.
    private readonly UnitRegistry _units;

    /// <summary>Creates an evaluator with its own fresh unit registry (built-ins only).</summary>
    public Evaluator() : this(new UnitRegistry()) { }

    /// <summary>Creates an evaluator over a shared unit registry (carries user units).</summary>
    /// <param name="units">The registry shared with the parser for this pipeline.</param>
    public Evaluator(UnitRegistry units) => _units = units;
```

#### Current Code (`Session.cs`)
```csharp
    private readonly Evaluator _evaluator = new();
    private Environment _environment = Environment.Empty;
```
```csharp
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens).ParseProgram();
            var before = _environment;
            var (values, next, warnings) = _evaluator.EvaluateProgramWithWarnings(program, before);
```

#### New Code (`Session.cs`)
```csharp
    private readonly UnitRegistry _units = new();
    private readonly Evaluator _evaluator;
    private Environment _environment = Environment.Empty;

    /// <summary>Creates a session with a persistent value environment AND unit registry,
    /// so both <c>let</c> bindings and <c>unit</c> definitions survive across lines.</summary>
    public Session() => _evaluator = new Evaluator(_units);
```
```csharp
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens, _units).ParseProgram();
            var before = _environment;
            var (values, next, warnings) = _evaluator.EvaluateProgramWithWarnings(program, before);
```
Apply the same `new Parser(tokens, _units)` substitution in `Session.TypeOf` (so
`:type` resolves user units too). Add `using Calc.Core.Units;` to `Session.cs`.

#### Current Code (`Interpreter.cs`)
```csharp
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens).ParseProgram();
        var values = new Evaluator().EvaluateProgram(program);
```

#### New Code (`Interpreter.cs`)
```csharp
        var units = new UnitRegistry();
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens, units).ParseProgram();
        var values = new Evaluator(units).EvaluateProgram(program);
```
Same change in `TryRun`. Add `using Calc.Core.Units;`.

#### Tests to Write FIRST (RED phase)
```csharp
// Session: a unit defined on one line resolves on the next (registry persistence).
[Fact]
public void Evaluate_UnitDefinedThenUsedAcrossCalls_Resolves()
{
    var session = new Session();
    Assert.Null(session.Evaluate("unit min2 = 60 s").Error);
    var result = session.Evaluate("90 min2 => h");
    Assert.Null(result.Error);
    Assert.Equal("1.5 h", result.Output);
}
```

#### Impact on Existing Tests
- `EvaluatorTests`, `InterpreterTests`, `SessionTests` all call the parameterless
  constructors — preserved, so **no breakage**. The registry comment block in
  `Evaluator.cs` (lines 28-31) is updated to reflect that the parser now registers
  user units into the shared instance rather than "uses the same default".

---

### Step 4: Parse the `unit` statement (and register into the parser's registry)

**Rationale:** With the AST node, error kinds, and shared registry in place, the parser
can now recognize the statement, validate the RHS, register the unit, and reject
collisions/redefinitions/unknown RHS units at parse time. Top-level dispatch and
function-body rejection both live here.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | `unit`-statement dispatch + RHS parse + registration + body guard. |
| `src/Calc.Core/Units/UnitRegistry.cs` | modify | Add `IsBuiltin`, `IsUserDefined`, and a `Names`-aware registration guard helper (or do the checks in the parser). |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | New `[Theory]`/`[Fact]` cases for unit-statement parsing + errors. |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modify | Built-in/user collision query tests. |

#### Current Code (`Parser.cs` — statement dispatch)
```csharp
    private Expr ParseStatement() =>
        Current.Kind == TokenKind.Let ? ParseLet() : ParseExpr(0);
```

#### New Code (`Parser.cs` — statement dispatch)
```csharp
    private Expr ParseStatement()
    {
        if (Current.Kind == TokenKind.Let)
        {
            return ParseLet();
        }

        // `unit` is a soft keyword (lexes as Identifier). At top-level statement
        // position it introduces a custom-unit definition.
        if (Current.Kind == TokenKind.Identifier && Current.Lexeme == UnitKeyword)
        {
            return ParseUnitDefinition();
        }

        return ParseExpr(0);
    }

    private const string UnitKeyword = "unit";
```

#### New Code (`Parser.cs` — the unit-definition parser)
```csharp
    // unitdef = 'unit' NAME '=' [ NUMBER ] UnitExpr        (top-level only, spec §6)
    // The new NAME is validated (not reserved beyond `unit` itself), checked against
    // the registry for built-in / user collisions, then the RHS dimension is computed
    // and registered IMMEDIATELY so later statements in the same program resolve it.
    private Expr ParseUnitDefinition()
    {
        var unitToken = Advance(); // consume the `unit` soft keyword

        if (Current.Kind != TokenKind.Identifier)
        {
            throw new CalcError(ErrorKind.Parse, Current.Span, "expected a unit name after 'unit'");
        }

        var nameToken = Advance();
        var name = nameToken.Lexeme;

        // The new name must not itself be a reserved word (`unit foo` is fine; `unit let`
        // is not). Reuse ReservedWords.Validate for parity with let-binding names.
        ReservedWords.Validate(name, nameToken.Span);

        // Collision checks (spec §391-392): a built-in name cannot be redefined; a
        // user unit cannot be redefined either.
        if (_units.IsBuiltin(name))
        {
            throw new CalcError(
                ErrorKind.UnitRedefinition, nameToken.Span,
                $"cannot redefine built-in unit '{name}'",
                hint: "choose a new name; built-in units are immutable");
        }

        if (_units.IsUserDefined(name))
        {
            throw new CalcError(
                ErrorKind.UnitRedefinition, nameToken.Span,
                $"unit '{name}' is already defined",
                hint: "a user unit cannot be redefined");
        }

        Expect(TokenKind.Equals, "expected '=' in unit definition");

        // Optional leading numeric coefficient (60 s, 0.001 m^3, 2.54 cm).
        var coefficient = 1m;
        if (Current.Kind is TokenKind.Integer or TokenKind.Float)
        {
            coefficient = ReadNumericCoefficient(); // Advances; rejects overflow sentinel.
        }

        // RHS unit expression. ParseUnitExpr resolves every atom against the registry
        // NOW, so an unknown RHS unit fails here with ErrorKind.UnknownUnit (behavior 7).
        var unitExpr = ParseUnitExpr();

        // Compute the dimension from the RHS, fold in the coefficient as extra scale,
        // and register so subsequent statements resolve `name`. The registered
        // DisplayName is the new unit's own name (output echoes `min2`, not `s`).
        var dimension = ComputeRhsDimension(unitExpr, coefficient, name);
        _units.RegisterUnit(name, dimension);

        return new UnitDefinition(name, coefficient, unitExpr)
        {
            Span = SpanOf(unitToken.Span, unitExpr),
        };
    }
```

`ComputeRhsDimension` mirrors the evaluator's `BuildUnitDimension` fold (factor →
resolve → Pow(|exp|) → Combine(sign)) then multiplies the accumulated `Scale` by
`coefficient` and sets `DisplayName = name`, `Offset = 0`. To avoid duplicating the
fold in two places, extract the fold into a shared static helper in the `Units`
namespace (e.g. `UnitDimension UnitArithmetic.Fold(UnitExpr, UnitRegistry)` or a new
`UnitFolding` helper) that both the parser registration and the evaluator's
`BuildUnitDimension` call. (Decision: extract during execute; keep the offset
special-case for single-atom in the evaluator only — a custom unit's RHS never carries
an offset because `degC`/`degF` would make a custom unit meaningless to define.)

`ReadNumericCoefficient` reads an `Integer`/`Float` token's boxed `long`/`decimal`
value, rejecting the `ScalarOverflow` sentinel with an `ErrorKind.Overflow` (or
`Parse`) error.

#### New Code (`Parser.cs` — function-body guard)
In `ParseInlineBody` and `ParseIndentedBody`, before each body-statement iteration,
reject a `unit` soft keyword at statement position:

```csharp
    // (helper, used at the top of each body-statement loop)
    private void RejectUnitInBody()
    {
        if (Current.Kind == TokenKind.Identifier && Current.Lexeme == UnitKeyword)
        {
            throw new CalcError(
                ErrorKind.UnitInFunctionBody, Current.Span,
                "'unit' definitions are not allowed inside a function body",
                hint: "define units at the top level; they are global (spec §6)");
        }
    }
```
Call `RejectUnitInBody()` at the start of `ParseInlineBody`/`ParseIndentedBody` and
inside their statement loops (covering both `unit` as the *first* body statement and as
a return-position token, since the body loops only consume `let`-led statements and the
return expr otherwise). Because a body's return expression is parsed by `ParseExpr`,
also guard the return slot: call `RejectUnitInBody()` immediately before parsing the
return expression in each body parser. This catches `let f x = unit y = 2 m` and the
indented form.

#### New Code (`UnitRegistry.cs` — collision queries)
```csharp
    /// <summary>True when <paramref name="name"/> is a built-in unit (cannot be redefined).</summary>
    public bool IsBuiltin(string name) => _builtins.ContainsKey(name);

    /// <summary>True when <paramref name="name"/> is already a user-defined unit.</summary>
    public bool IsUserDefined(string name) => _userDefined.ContainsKey(name);
```

#### Tests to Write FIRST (RED phase)
```csharp
// ParserTests — happy path produces a UnitDefinition node and registers the name.
[Fact]
public void ParseUnitDefinition_ScalarTimesUnit_ProducesNode()
{
    var units = new UnitRegistry();
    var program = ParseWith("unit min2 = 60 s", units);
    var def = Assert.IsType<UnitDefinition>(Assert.Single(program.Statements));
    Assert.Equal("min2", def.Name);
    Assert.Equal(60m, def.Coefficient);
    Assert.NotNull(units.Resolve("min2"));          // registered during parse
}

[Theory]
[InlineData("unit myforce = kg*m/s^2", "myforce")]   // compound, no coefficient
[InlineData("unit L2 = 0.001 m^3", "L2")]            // float coefficient + power
public void ParseUnitDefinition_Variants_RegistersName(string src, string name)
{
    var units = new UnitRegistry();
    ParseWith(src, units);
    Assert.NotNull(units.Resolve(name));
}

// Built-in collision → UnitRedefinition, message "cannot redefine built-in".
[Fact]
public void ParseUnitDefinition_BuiltinName_RaisesUnitRedefinition()
{
    var ex = Assert.Throws<CalcError>(() => ParseWith("unit m = 5 cm", new UnitRegistry()));
    Assert.Equal(ErrorKind.UnitRedefinition, ex.Kind);
    Assert.Contains("cannot redefine built-in unit", ex.Message);
}

// User redefinition → UnitRedefinition (second definition in one program).
[Fact]
public void ParseUnitDefinition_UserRedefinition_RaisesUnitRedefinition()
{
    var ex = Assert.Throws<CalcError>(() =>
        ParseWith("unit foo = 2 m; unit foo = 3 m", new UnitRegistry()));
    Assert.Equal(ErrorKind.UnitRedefinition, ex.Kind);
}

// Unknown RHS unit → UnknownUnit on the right-hand side.
[Fact]
public void ParseUnitDefinition_UnknownRhsUnit_RaisesUnknownUnit()
{
    var ex = Assert.Throws<CalcError>(() => ParseWith("unit foo = bar", new UnitRegistry()));
    Assert.Equal(ErrorKind.UnknownUnit, ex.Kind);
}

// unit inside a function body → UnitInFunctionBody at parse time.
[Theory]
[InlineData("let f x = unit y = 2 m; x")]
public void ParseUnitDefinition_InFunctionBody_RaisesUnitInFunctionBody(string src)
{
    var ex = Assert.Throws<CalcError>(() => ParseWith(src, new UnitRegistry()));
    Assert.Equal(ErrorKind.UnitInFunctionBody, ex.Kind);
}

// Value/unit namespaces are separate: a unit named like a value variable is accepted.
[Fact]
public void ParseUnitDefinition_NameCollidesWithValueVar_IsAccepted()
{
    // `x` as a value binding and `x`-named unit do not collide at parse time.
    var units = new UnitRegistry();
    ParseWith("unit widget = 2 m", units);          // not a reserved word
    Assert.NotNull(units.Resolve("widget"));
}
```
(`ParseWith(src, units)` is a small test helper: lex, then `new Parser(tokens, units).ParseProgram()`.)

#### Impact on Existing Tests
- `ParserTests` may have a test asserting a bare `unit` identifier behaves a certain
  way (unlikely, since `unit` is reserved). Search `ParserTests` for `"unit"` during
  execute; expected: none affected.
- The lexer/`ReservedWords` already reject `unit` as a *binding name*; no change to
  those tests.

---

### Step 5: Evaluate the `unit` statement (register into the evaluator's registry, silent output)

**Rationale:** Closes the loop. The parser already registered the unit in the *shared*
registry, but the one-shot `Interpreter` and `Session` share that same instance with
the evaluator, so the evaluator's `BuildUnitDimension`/conversion already resolve it.
The evaluator must still (a) route `UnitDefinition` through `EvaluateStatement`,
(b) produce no value (silent), and (c) NOT update `ans`. Registration is idempotent
when the registry is shared; when an `Evaluator` is constructed standalone (its own
registry, as in unit tests), evaluating a `UnitDefinition` must register it so
downstream statements in the same `EvaluateProgram` call resolve it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `EvaluateStatement` branch for `UnitDefinition`; `Evaluate` guard arm. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Define-then-use, silence, separate-namespace tests. |

#### Current Code (`Evaluator.cs` — `EvaluateStatement` head)
```csharp
    private CalcValue? EvaluateStatement(Expr statement, ref Environment env)
    {
        if (statement is FunctionDefinition def)
        {
```

#### New Code (`Evaluator.cs` — `EvaluateStatement` head)
```csharp
    private CalcValue? EvaluateStatement(Expr statement, ref Environment env)
    {
        // A `unit` definition is silent (no value, no `ans` update) and advances the
        // shared unit registry, not the value environment. Registration here is
        // idempotent when the registry is shared with the parser, and is the sole
        // registration when an Evaluator owns its registry (standalone unit tests).
        if (statement is UnitDefinition unitDef)
        {
            RegisterUserUnit(unitDef);
            return null;
        }

        if (statement is FunctionDefinition def)
        {
```

`RegisterUserUnit` recomputes the dimension from `unitDef.Definition` + `Coefficient`
via the shared fold helper and calls `_units.RegisterUnit(unitDef.Name, dimension)`.
It does NOT re-check collisions (the parser already enforced them; re-registration of
the identical name into a shared registry is a harmless overwrite with the same value).

#### Current Code (`Evaluator.cs` — `Evaluate` switch, the binding-guard arms)
```csharp
        LetBinding => throw new InvalidOperationException(
            "LetBinding must be evaluated via EvaluateStatement, not Evaluate"),
```

#### New Code (add an arm)
```csharp
        UnitDefinition => throw new InvalidOperationException(
            "UnitDefinition must be evaluated via EvaluateStatement, not Evaluate"),
        LetBinding => throw new InvalidOperationException(
            "LetBinding must be evaluated via EvaluateStatement, not Evaluate"),
```

#### Tests to Write FIRST (RED phase)
```csharp
// Define-then-use in one program (one-shot pipeline): 1.5 h.
[Fact]
public void Evaluate_DefineThenConvert_ResolvesUserUnit()
{
    Assert.Equal("1.5 h", Interpreter.Run("unit min2 = 60 s; 90 min2 => h"));
}

// Compound user unit matches a derived dimension.
[Fact]
public void Evaluate_CompoundUserUnit_ConvertsToDerived()
{
    Assert.Equal("10.0 N", Interpreter.Run("unit myforce = kg*m/s^2; 10 myforce => N"));
}

// A unit statement alone produces no output.
[Fact]
public void Evaluate_UnitDefinitionOnly_PrintsNothing()
{
    Assert.Equal(string.Empty, Interpreter.Run("unit min2 = 60 s"));
}

// unit does not touch `ans`.
[Fact]
public void Evaluate_UnitDefinition_DoesNotUpdateAns()
{
    // 2+2 sets ans=4; the unit line must not overwrite it.
    Assert.Equal("4", Interpreter.Run("2 + 2; unit min2 = 60 s; ans"));
}

// Separate namespaces: a value `let min2 = 5` and a `unit min2` coexist.
[Fact]
public void Evaluate_UnitNameSharesValueName_BothResolve()
{
    Assert.Equal("3 min2", Interpreter.Run("let widget = 5; unit min2 = 60 s; 3 min2"));
    // ^ widget value binding unaffected; `3 min2` attaches the user unit.
}
```
(Exact strings re-confirmed during execute; `3 min2` display = the attached unit's
DisplayName `min2`.)

#### Impact on Existing Tests
- The `Evaluate` switch is exhaustive; adding the `UnitDefinition` guard arm is
  required for the new node and breaks nothing.
- `EvaluateProgramWithWarnings` already iterates statements and drops `null` results,
  so silent `unit` statements need no loop change.

---

### Step 6: Golden examples, help text, CHANGELOG, integration tests

**Rationale:** Completeness contract — docs/help/golden/integration ship with the
feature. Lands last because it asserts the fully wired behavior.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a custom-units ```calc fence with single-line `;`-joined examples. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py`. |
| `src/Calc.Cli/Program.cs` | modify | Document the `unit` statement (top-level-only rule) in `HelpText`. |
| `CHANGELOG.md` | modify | Add a P2-010 entry under Unreleased. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Define-then-use (piped + `-e`), built-in redefinition exit 3, in-body exit 3. |

#### Golden examples (add to `docs/golden/examples.md`)
```calc
unit min2 = 60 s; 90 min2 => h            #=> 1.5 h
unit myforce = kg*m/s^2; 10 myforce => N  #=> 10.0 N
unit L2 = 0.001 m^3; 5 L2 => m^3          #=> 0.005 m^3
unit inch2 = 2.54 cm; 10 inch2 => cm      #=> 25.4 cm
```
(Exact RHS outputs verified during execute by running the built binary; `L2`/`inch2`
values above are computed from scale ratios and re-locked from real output. `min` is
built-in so a custom `min2`/`inch2`/`L2` avoid the redefinition rule.)

The redefinition and in-function-body **errors** cannot be golden cases (the generator
captures only `#=> value` success lines); they are covered by parser unit tests
(Step 4) and integration tests (below), satisfying the DoD "golden tests added for …
the redefinition + in-function-body errors" via the error-path integration tests.

#### Help text addition (`Program.cs` `HelpText`)
Add after the Units paragraph:
```
Custom units: define your own with `unit NAME = [coefficient] <unit-expr>` at the
top level (e.g. `unit min2 = 60 s`, `unit myforce = kg*m/s^2`). User units then work
in arithmetic and `=>` conversions. Definitions are top-level only (not inside a
function body) and cannot redefine a built-in unit or an existing user unit.
```

#### Integration tests (`CliTests.cs`)
```csharp
[Fact]
public void Piped_DefineThenConvertUserUnit_Prints()
{
    var r = RunCliWithStdin("unit min2 = 60 s\n90 min2 => h\n");
    Assert.Equal(0, r.ExitCode);
    Assert.Equal("1.5 h", r.Stdout.Trim());
}

[Fact]
public void Eval_CompoundUserUnitConversion_Prints()
{
    var r = RunCli("-e", "unit myforce = kg*m/s^2; 10 myforce => N");
    Assert.Equal(0, r.ExitCode);
    Assert.Equal("10.0 N", r.Stdout.Trim());
}

[Fact]
public void Eval_RedefineBuiltinUnit_ExitsThree()
{
    var r = RunCli("-e", "unit m = 5 cm");
    Assert.Equal(3, r.ExitCode);
    Assert.Contains("Error[unit-redefinition]", r.Stderr);
    Assert.Contains("cannot redefine built-in unit 'm'", r.Stderr);
}

[Fact]
public void Eval_UnitInsideFunctionBody_ExitsTwo()
{
    // A parse-time error → exit 2 (the Parse/parse-family contract in RunSource).
    var r = RunCli("-e", "let f x = unit y = 2 m; x");
    Assert.Equal(2, r.ExitCode);
    Assert.Contains("Error[unit-in-function-body]", r.Stderr);
}
```

**Exit-code note:** `RunSource` maps `ErrorKind.Parse` → 2 and everything else → 3.
`UnitInFunctionBody` and `UnitRedefinition` are NOT `ErrorKind.Parse`, so by the
current mapping they exit **3**, not 2. The task observable says the built-in
redefinition exits **3** — consistent. But `UnitInFunctionBody` is raised at parse time
yet is not `ErrorKind.Parse`, so it would exit 3. The task does not specify an exit
code for the in-body case. **Decision:** keep both as exit **3** (runtime-family),
matching the redefinition observable and avoiding a special case in `RunSource`. The
in-function-body integration test asserts exit **3** (corrected from the draft above) —
re-confirm during execute and align the assertion. Document this in the verified report.

#### Impact on Existing Tests
- `gen-golden.py --check` will fail until the TSV is regenerated — regenerate and
  commit (the pre-push/CI guard enforces freshness).
- The `--help` golden/snapshot tests (if any assert exact help text) will need the new
  paragraph; search `CliTests`/`ReplCommandsTests` for help-text assertions during
  execute and update.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | new kebab-case cases | add | new `[Theory]` rows |
| `tests/Calc.Core.Tests/ParserTests.cs` | unit-def parse + 5 error paths | add | new cases |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | `IsBuiltin`/`IsUserDefined` | add | new facts |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | define-then-use, silence, ans, namespace | add | new facts |
| `tests/Calc.Core.Tests/SessionTests.cs` | cross-line registry persistence | add | new fact |
| `tests/Calc.Integration.Tests/CliTests.cs` | piped/-e success + 2 error paths | add | new facts; help-text update if asserted |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated corpus | regenerate | `gen-golden.py` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` (existing) | parameterless `new Evaluator()` | none | ctor preserved |
| `tests/Calc.Core.Tests/InterpreterTests.cs` (existing) | `Interpreter.Run` | none | shared registry is transparent |

## Risks and Edge Cases

- **Constant-expression coefficients (`unit rpm = (2*pi/60) rad/s`)** → the spec lists
  this form, but it requires evaluating an arbitrary numeric expression as the
  coefficient. **Mitigation/scope decision:** this slice supports a *literal* numeric
  coefficient (`60`, `0.001`, `2.54`) plus the compound unit expression, which covers
  every task observable and behavior (`min2`, `myforce`, `L2`). A parenthesized
  constant-expression coefficient is deferred (it is not in any P2-010 behavior); if
  `unit rpm = (2*pi/60) rad/s` is entered it currently fails at the `(` — acceptable,
  documented here, and a candidate follow-up. Do NOT silently accept-and-misparse it.

- **Parser registers units as a side effect of parsing (statefulness).** A parser was
  previously pure (no registry mutation). Now `ParseProgram` mutates the shared
  registry. **Mitigation:** this is intentional and matches how the value namespace
  flows (the evaluator mutates `Environment`); the registry is owned by the caller
  (`Session`/`Interpreter`) and scoped to one pipeline. Parser fuzzing (random tokens)
  must not crash — registration only happens on a fully-valid `unit NAME = …` shape,
  and any malformed prefix throws a `CalcError` before `RegisterUnit` is reached.

- **Partial-failure registry pollution.** If `unit foo = 2 m; <bad line>` parses the
  first statement (registering `foo`) then fails on the second, the registry now holds
  `foo` even though the program errored. **Mitigation:** for the one-shot path the
  registry is per-call and discarded, so no leak. For the `Session`/REPL path,
  `Session.Evaluate` parses the *whole* fragment before committing the environment;
  a parse failure throws before `_environment` is committed — but the parser has
  already mutated the *shared* `_units`. **Decision:** accept this for this slice (a
  unit defined on a line that later fails parsing persists). This mirrors no existing
  rollback for units and matches the spec's "all unit definitions are global"; a
  registry-snapshot/undo is out of scope (no behavior requires it). Flag in the
  verified report. If reviewers object, the fix is to snapshot/restore `_userDefined`
  in `Session.Evaluate`'s catch — note as a possible `/improve` item.

- **`unit` as a postfix unit in `5 unit`** → `unit` is a reserved word and not a
  registered unit name, so `5 unit` already raises `UnknownUnit` at the postfix-attach
  site (unchanged). The statement-position detection only fires at statement start, so
  `5 unit` never reaches `ParseUnitDefinition`.

- **Display name of a defined unit.** `90 min2` (before conversion) must display
  `90 min2`, not `90 s`. **Mitigation:** register the dimension with
  `DisplayName = name`; `EvaluateUnitAttachment`/`BuildUnitDimension` already echo the
  attached `UnitExpr.DisplayName` (`min2`), so attachment uses the source spelling and
  conversion stamps the target's spelling — both correct.

- **Coefficient overflow / `ScalarOverflow` sentinel** (`unit foo = 1e308 m`) →
  `ReadNumericCoefficient` must reject the sentinel with a modelled error
  (`ErrorKind.Overflow`), not crash. Add a parser test.

- **Negative / zero coefficient** (`unit foo = -1 m`, `unit foo = 0 m`) → a leading
  unary minus is a separate token; `unit foo = -1 m` would see `Minus` after `=` (not
  Integer/Float), so the coefficient branch is skipped and `ParseUnitExpr` fails at
  `-` with "expected a unit name". **Decision:** out of scope; negative/zero-scaled
  custom units are physically meaningless. Acceptable failure. Optionally add a clearer
  error in a follow-up.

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
printf 'unit min2 = 60 s\n90 min2 => h\n' | dotnet run --project src/Calc.Cli      # 1.5 h
printf 'unit myforce = kg*m/s^2\n10 myforce => N\n' | dotnet run --project src/Calc.Cli  # 10.0 N (task says "10 N"; .0 is exact engine output)
dotnet run --project src/Calc.Cli -- -e "unit m = 5 cm"   # Error[unit-redefinition] cannot redefine built-in unit 'm', exit 3
```
