# Implementation Plan: P1-009

## Overview
Add constants (`pi` `tau` `e` `phi`) and space-/parenthesis-separated function
application, with a built-in registry seeding the unary real-domain math builtins
`sqrt cbrt abs sign floor ceil`. Function application binds tightest (left-assoc),
and out-of-domain inputs (e.g. `sqrt -1`) raise a new `ErrorKind.Domain`.

## Task Details
- **ID:** P1-009
- **Title:** Constants (pi/tau/e/phi) + function application with core unary math builtins
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-006 | if/then/else expressions | done |

## Architectural Decisions

These resolve the open design questions up front (pipeline mode — no user
confirmation; decisions documented here):

1. **Constants are evaluation-time built-in names, not lexer keywords.** `pi`
   `tau` `e` `phi` stay plain `Identifier` tokens. Resolution order in the
   evaluator's `Identifier` case is: **environment first, then the constant
   table, else undefined**. This lets a user `let pi = 3` shadow the constant
   (consistent with the existing identifier model) and avoids touching the lexer.
   They evaluate to `ScalarValue` with `IsFloat: true`, stored at ~28-digit
   decimal precision so a future `--precision` flag renders more digits. At the
   default precision 12 the existing `FormatFloat` renders them exactly as the
   task requires (`pi` → `3.14159265359`, verified).

2. **`FunctionApplication(Expr Callee, Expr Argument)` — a single-argument,
   left-associative (curried) AST node.** Every builtin in this slice is unary,
   so a one-arg node is the minimal correct model; `f x y` would parse as
   `App(App(f, x), y)`, matching the engineering design's curried intent without
   the `ApplicationChain` flattening that multi-arg builtins (P1-010+: `atan2`,
   `clamp`) will introduce. The node carries an `OperatorSpan`-style callee span
   for anchoring undefined/domain errors at the function name.

3. **Application parselet sits at a new tightest binding-power rung
   (`Application = 30`).** It is implemented as a *prefix-tail loop*: after
   parsing a prefix atom, if the next token can *begin an argument* (a number,
   identifier, `(`, `true`/`false`, or a prefix `-`), fold it in as an argument.
   This is how `sqrt 49`, `sqrt(49)`, `sqrt (49)`, and `abs -42` all parse to the
   same shape. Because application is folded in the prefix position (tighter than
   any infix), `sqrt 49 * 2` parses as `(sqrt 49) * 2` automatically.

4. **`sqrt`/`cbrt` compute via `double` then re-tighten to exact integers when
   integral.** `decimal` has no built-in root; `Math.Sqrt`/`Math.Cbrt` are the
   pragmatic path (the spec's transcendental functions are inherently
   double-backed). The result is converted to `decimal`; if it is integral and in
   `long` range it returns `IntegerValue` (so `sqrt 49` → `7`, `cbrt 27` → `3`),
   otherwise `ScalarValue { IsFloat = true }` (so `sqrt 2` → `1.41421356237`).

5. **`abs`/`floor`/`ceil`/`sign` are exact on `decimal`.** `abs` preserves the
   argument's type (`IntegerValue`→`IntegerValue`, `ScalarValue`→`ScalarValue`).
   `floor`/`ceil`/`sign` always return `IntegerValue` (whole results), matching
   `floor 3.7` → `3`, `sign 0` → `0`.

6. **New `ErrorKind.Domain`** for out-of-domain inputs (`sqrt -1`). Renders as
   `domain` (single word, no hyphen) through the existing kebab-case formatter,
   matching the task's `Error[domain]`. Exit code 3 (any non-parse error).

7. **Undefined function** (`frobnicate 3`): the evaluator resolves the callee; an
   `Identifier` that is neither bound nor a constant nor a builtin raises
   `ErrorKind.Undefined` naming the function, anchored at the callee span. Exit 3.
   A did-you-mean over the builtin/constant names is included (Levenshtein ≤ 2).

8. **`Calc.Core` boundary preserved.** All new code (parselet, AST node, constants
   table, builtin registry) lives in `Calc.Core` with zero I/O. No new packages.

## Implementation Steps

Ordered by blast radius: the new `ErrorKind` value and AST node first (additive,
nothing breaks), then the constant/builtin tables (pure, isolated), then the
parser (one new prefix-tail loop), then the evaluator wiring, then CLI help and
the golden/integration tests.

### Step 1: Add `ErrorKind.Domain`
**Rationale:** Purely additive enum value with no call sites yet; smallest
possible change, unblocks the evaluator's domain error.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | add `Domain` member with XML doc |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | assert `Domain` → `domain` |

#### New Code (append to the enum, before the closing brace)
```csharp
    /// <summary>An argument outside a function's mathematical domain (e.g.
    /// <c>sqrt</c> of a negative number in real mode).</summary>
    Domain,
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData(ErrorKind.Domain, "domain")]
public void KindToken_Domain_RendersSingleWord(ErrorKind kind, string expected)
{
    Assert.Equal(expected, ErrorFormatter.KindToken(kind));
}
```
(If `ErrorFormatterTests.cs` already has a `[Theory]` over kinds, add the
`[InlineData(ErrorKind.Domain, "domain")]` row instead of a new method.)

#### Impact on Existing Tests
- No existing tests affected (additive enum value; the formatter handles any kind
  generically).

### Step 2: Add the `FunctionApplication` AST node
**Rationale:** A new leaf record the parser will produce and the evaluator will
consume; additive, no existing node changes.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/FunctionApplication.cs` | create | new sealed record |

#### New Code
```csharp
namespace Calc.Core.Ast;

/// <summary>
/// A function applied to a single argument, e.g. <c>sqrt 49</c> or <c>abs(-42)</c>.
/// Application is left-associative and binds tighter than every operator, so a
/// multi-argument call <c>f x y</c> nests as <c>App(App(f, x), y)</c>. Both the
/// space-separated and parenthesised argument forms produce this same node.
/// </summary>
/// <param name="Callee">The function expression (an <see cref="Identifier"/> in
/// this slice; resolved to a builtin at evaluation).</param>
/// <param name="Argument">The single argument expression.</param>
/// <param name="CalleeSpan">The source span of the callee, for anchoring
/// undefined-function and domain errors at the function name.</param>
public sealed record FunctionApplication(Expr Callee, Expr Argument, SourceSpan CalleeSpan) : Expr;
```

#### Impact on Existing Tests
- None (new type).

### Step 3: Add the constants table and the builtin-function registry
**Rationale:** Pure, dependency-free data + dispatch that the evaluator will call;
isolated and fully unit-testable before any wiring.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/Constants.cs` | create | name → high-precision `ScalarValue` |
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | create | name → unary implementation + dispatch |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | create | unit tests for each builtin + domain |

#### New Code — `Constants.cs`
```csharp
using Calc.Core.Types;

namespace Calc.Core.Functions;

/// <summary>
/// The built-in mathematical constants (spec §4). Stored at ~28-digit decimal
/// precision so higher <c>--precision</c> settings render more digits; at the
/// default precision 12 they format to the documented values (e.g. <c>pi</c> →
/// <c>3.14159265359</c>). Each is an <see cref="ScalarValue"/> with
/// <c>IsFloat = true</c> so it renders with a decimal point.
/// </summary>
public static class Constants
{
    // 28-29 significant digits (decimal's full range). Values are exact decimal
    // truncations of the irrationals; FormatFloat rounds to the active precision.
    private static readonly IReadOnlyDictionary<string, ScalarValue> Table =
        new Dictionary<string, ScalarValue>
        {
            ["pi"]  = new(3.1415926535897932384626433833m, IsFloat: true),
            ["tau"] = new(6.2831853071795864769252867666m, IsFloat: true),
            ["e"]   = new(2.7182818284590452353602874714m, IsFloat: true),
            ["phi"] = new(1.6180339887498948482045868344m, IsFloat: true),
        };

    /// <summary>The names of all built-in constants (for did-you-mean and tests).</summary>
    public static IEnumerable<string> Names => Table.Keys;

    /// <summary>Resolves a constant by name, or returns <see langword="null"/>.</summary>
    public static ScalarValue? Lookup(string name) =>
        Table.TryGetValue(name, out var value) ? value : null;
}
```

#### New Code — `BuiltinFunctions.cs`
```csharp
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Functions;

/// <summary>
/// The registry of built-in unary functions (spec §8 "Core Math Functions").
/// Keyed by name; each entry takes the evaluated argument and the callee span
/// (for error anchoring) and returns a <see cref="CalcValue"/>. This type has
/// zero I/O dependencies (Calc.Core boundary).
/// </summary>
public static class BuiltinFunctions
{
    private static readonly IReadOnlyDictionary<string, Func<CalcValue, SourceSpan, CalcValue>> Table =
        new Dictionary<string, Func<CalcValue, SourceSpan, CalcValue>>
        {
            ["sqrt"]  = Sqrt,
            ["cbrt"]  = Cbrt,
            ["abs"]   = Abs,
            ["sign"]  = Sign,
            ["floor"] = Floor,
            ["ceil"]  = Ceil,
        };

    /// <summary>The names of all built-in functions (for did-you-mean and tests).</summary>
    public static IEnumerable<string> Names => Table.Keys;

    /// <summary>Whether <paramref name="name"/> is a known built-in function.</summary>
    public static bool IsBuiltin(string name) => Table.ContainsKey(name);

    /// <summary>Applies a built-in to one argument.</summary>
    /// <exception cref="InvalidOperationException">The name is not a builtin
    /// (callers must check <see cref="IsBuiltin"/> first).</exception>
    public static CalcValue Apply(string name, CalcValue argument, SourceSpan calleeSpan) =>
        Table.TryGetValue(name, out var fn)
            ? fn(argument, calleeSpan)
            : throw new InvalidOperationException($"'{name}' is not a built-in function");

    // sqrt/cbrt: double-backed root; re-tighten to an exact integer when integral.
    private static CalcValue Sqrt(CalcValue arg, SourceSpan span)
    {
        var x = ToDecimal(arg, span);
        if (x < 0m)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                "sqrt of a negative number is not real",
                hint: "complex results arrive in a later release");
        }

        return FromRoot(Math.Sqrt((double)x));
    }

    private static CalcValue Cbrt(CalcValue arg, SourceSpan span) =>
        FromRoot(Math.Cbrt((double)ToDecimal(arg, span)));

    private static CalcValue Abs(CalcValue arg, SourceSpan span) => arg switch
    {
        IntegerValue i => new IntegerValue(Math.Abs(i.Value)),
        ScalarValue s => new ScalarValue(Math.Abs(s.Value), s.IsFloat),
        _ => throw DomainOrType(arg, span),
    };

    private static CalcValue Sign(CalcValue arg, SourceSpan span) =>
        new IntegerValue(Math.Sign(ToDecimal(arg, span)));

    private static CalcValue Floor(CalcValue arg, SourceSpan span) =>
        new IntegerValue((long)Math.Floor(ToDecimal(arg, span)));

    private static CalcValue Ceil(CalcValue arg, SourceSpan span) =>
        new IntegerValue((long)Math.Ceiling(ToDecimal(arg, span)));

    // A root result that is integral and in long range stays an exact integer
    // (sqrt 49 -> 7); otherwise it is a float scalar (sqrt 2 -> 1.41421356237).
    private static CalcValue FromRoot(double result)
    {
        var asDecimal = (decimal)result;
        var rounded = Math.Round(asDecimal);
        return rounded == asDecimal && asDecimal >= long.MinValue && asDecimal <= long.MaxValue
            ? new IntegerValue((long)asDecimal)
            : new ScalarValue(asDecimal, IsFloat: true);
    }

    private static decimal ToDecimal(CalcValue value, SourceSpan span) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        _ => throw DomainOrType(value, span),
    };

    // A non-numeric argument (e.g. a boolean) is a type error anchored at the callee.
    private static CalcError DomainOrType(CalcValue value, SourceSpan span) => new(
        ErrorKind.Type, span,
        $"this function expects a number, not a {value.GetType().Name}");
}
```

#### Tests to Write FIRST (RED phase) — `BuiltinFunctionsTests.cs`
```csharp
[Theory]
[InlineData("sqrt", 49L, "7")]
[InlineData("cbrt", 27L, "3")]
[InlineData("abs", -42L, "42")]
[InlineData("sign", -5L, "-1")]
[InlineData("sign", 0L, "0")]
[InlineData("floor", 3L, "3")]   // integer input is a no-op
[InlineData("ceil", 4L, "4")]
public void Apply_UnaryBuiltin_OnInteger_ReturnsExpected(string name, long input, string expected)
{
    var result = BuiltinFunctions.Apply(name, new IntegerValue(input), Span());
    Assert.Equal(expected, ValueFormatter.Format(result));
}

[Theory]
[InlineData("floor", "3.7", "3")]
[InlineData("floor", "-2.3", "-3")]
[InlineData("ceil", "3.2", "4")]
[InlineData("ceil", "-2.7", "-2")]
[InlineData("abs", "-2.5", "2.5")]
public void Apply_RoundingBuiltin_OnScalar_ReturnsExpected(string name, string input, string expected)
{
    var arg = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);
    var result = BuiltinFunctions.Apply(name, arg, Span());
    Assert.Equal(expected, ValueFormatter.Format(result));
}

[Fact]
public void Apply_SqrtNegative_ThrowsDomain()
{
    var error = Assert.Throws<CalcError>(
        () => BuiltinFunctions.Apply("sqrt", new IntegerValue(-1), Span()));
    Assert.Equal(ErrorKind.Domain, error.Kind);
}

[Fact]
public void Apply_SqrtNonPerfectSquare_ReturnsFloatScalar()
{
    var result = BuiltinFunctions.Apply("sqrt", new IntegerValue(2), Span());
    var scalar = Assert.IsType<ScalarValue>(result);
    Assert.True(scalar.IsFloat);
    Assert.Equal("1.41421356237", ValueFormatter.Format(scalar));
}

[Theory]
[InlineData("pi", "3.14159265359")]
[InlineData("tau", "6.28318530718")]
[InlineData("e", "2.71828182846")]
[InlineData("phi", "1.61803398875")]
public void Constants_Lookup_FormatsAtPrecision12(string name, string expected)
{
    var value = Constants.Lookup(name);
    Assert.NotNull(value);
    Assert.Equal(expected, ValueFormatter.Format(value!));
}
```
(Helper: `private static SourceSpan Span() => new(1, 1, 1);`)

#### Impact on Existing Tests
- None (new files).

### Step 4: Parse function application (prefix-tail loop)
**Rationale:** The single parser change; it adds a tail loop after the prefix atom
and a constant for the new binding rung. It must not disturb existing precedence.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/BindingPower.cs` | modify | add `Application = 30` rung (doc) |
| `src/Calc.Core/Parsing/Parser.cs` | modify | fold arguments after a prefix atom |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | application shape + precedence tests |

#### Current Code (`Parser.ParsePrefix`, the body after the `switch`)
The prefix currently returns each atom directly. Application is folded by wrapping
the atom-returning logic so the *result* of `ParsePrefix` can grow an argument
tail. Introduce a small helper and call it from `ParseExpr`:

```csharp
private Expr ParseExpr(int minBp)
{
    var left = ParsePrefix();
    // ... existing infix loop ...
}
```

#### New Code
Add an application-folding step between `ParsePrefix()` and the infix loop:

```csharp
private Expr ParseExpr(int minBp)
{
    var left = ParseApplication();   // was: ParsePrefix()

    while (PeekInfix() is { } infix && infix.L >= minBp)
    {
        // ... unchanged ...
    }

    return left;
}

// Parse a prefix atom, then greedily fold space-/paren-separated arguments while
// the next token can begin one. Left-associative: `f x y` => App(App(f, x), y).
// Each argument is parsed at the Application floor so an argument never swallows a
// trailing infix operator: `sqrt 49 * 2` is `(sqrt 49) * 2`, and `abs -42` takes
// the whole `-42` because unary minus (a valid argument start) is parsed as the
// argument's own prefix.
private Expr ParseApplication()
{
    var callee = ParsePrefix();
    var calleeSpan = callee.Span;

    while (CanStartArgument())
    {
        var argument = ParsePrefix();
        callee = new FunctionApplication(callee, argument, calleeSpan)
        {
            Span = SpanOf(callee, argument),
        };
    }

    return callee;
}

// A token begins a function argument when it starts a prefix atom: a number,
// identifier, '(', a boolean literal, an 'if', or a prefix '-'. Operators,
// ')', separators, 'then'/'else', and EOF do not.
private bool CanStartArgument() => Current.Kind is
    TokenKind.Integer or TokenKind.Identifier or TokenKind.LParen or
    TokenKind.True or TokenKind.False or TokenKind.If or TokenKind.Minus;
```

**Note on `abs -42`:** with `Minus` in `CanStartArgument`, the argument is parsed
via `ParsePrefix`, whose `Minus` case calls `ParseExpr(UnaryPrefix)` and consumes
`42` as the operand — so `abs -42` becomes `App(abs, Negate(42))`. A binary
context like `7 - 42` is unaffected because `7` is not a function being applied;
the `-` is reached by the infix loop, not the argument loop. The argument loop
only runs when a prefix atom is immediately followed by an argument-starting token.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Parse_SpaceApplication_ProducesFunctionApplication()
{
    var app = Assert.IsType<FunctionApplication>(Parse("sqrt 49"));
    Assert.Equal("sqrt", Assert.IsType<Identifier>(app.Callee).Name);
    AssertInteger(49, app.Argument);
}

[Fact]
public void Parse_ParenApplication_SameShapeAsSpace()
{
    Assert.IsType<FunctionApplication>(Parse("sqrt(49)"));
    Assert.IsType<FunctionApplication>(Parse("sqrt (49)"));
}

[Fact]
public void Parse_Application_BindsTighterThanMul()
{
    // "sqrt 49 * 2" => (sqrt 49) Mul 2
    var bin = Assert.IsType<BinaryOp>(Parse("sqrt 49 * 2"));
    Assert.Equal(BinaryOperator.Mul, bin.Op);
    Assert.IsType<FunctionApplication>(bin.Left);
    AssertInteger(2, bin.Right);
}

[Fact]
public void Parse_AbsNegativeArgument_ConsumesUnaryMinus()
{
    // "abs -42" => App(abs, Negate(42)), not (abs) - (42)
    var app = Assert.IsType<FunctionApplication>(Parse("abs -42"));
    Assert.IsType<UnaryOp>(app.Argument);
}
```

#### Impact on Existing Tests
- `ParserTests.Parse_TrailingTokens_ThrowsParse` (`"2 3"`) — **must still throw.**
  `2` is a prefix atom and `3` is an argument-starting token, so the loop would
  fold `App(2, 3)`. To preserve the error, **application only applies when the
  callee position is a function-capable expression is NOT enforced at parse time**
  — instead, `App(2, 3)` parses and the *evaluator* rejects a non-function callee
  with a clear error. **Decision:** keep the parse permissive (`2 3` →
  `App(2,3)`) and update `Parse_TrailingTokens_ThrowsParse` /
  `ParseProgram_TrailingTokensWithinStatement_StillThrows` to assert the new
  behaviour: `2 3` now parses (no separator needed) but **evaluates** to an error
  (`a number is not a function`). The two affected parser tests are rewritten to
  assert evaluation-time rejection (moved to evaluator/integration coverage), and
  a new parser test asserts `2 3` yields `App`. See Test Impact Summary.
- `CliTests` has no `2 3` case; integration adds one asserting exit 3.

### Step 5: Evaluate constants and function application
**Rationale:** Wires the tables and the new node into the evaluator; depends on all
prior steps.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | constant fallback + `FunctionApplication` case |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | constants, application, undefined-fn, domain |

#### Current Code (`Evaluate` switch, `Identifier` case)
```csharp
Identifier id => env.Lookup(id.Name, id.Span),
```

#### New Code
```csharp
Identifier id => ResolveName(id, env),
FunctionApplication app => EvaluateApplication(app, env),
```

```csharp
// Resolve a bare name: a user binding wins, then a built-in constant, else
// undefined. (Builtins are not values here — they are only callable via
// FunctionApplication — so a bare `sqrt` is undefined, matching the spec where
// functions are applied, not first-class in this slice.)
private static CalcValue ResolveName(Identifier id, Environment env)
{
    if (env.TryLookup(id.Name, out var bound))
    {
        return bound;
    }

    if (Functions.Constants.Lookup(id.Name) is { } constant)
    {
        return constant;
    }

    // Reuse the environment's undefined error (with did-you-mean over bindings);
    // constants/builtins are also offered as suggestions via the names below.
    throw Undefined(id.Name, id.Span, env);
}

private CalcValue EvaluateApplication(FunctionApplication app, Environment env)
{
    // The callee must be a built-in function name in this slice. A non-identifier
    // callee (e.g. `2 3` => App(2,3)) or an unknown name is an error.
    if (app.Callee is not Identifier callee)
    {
        throw new CalcError(
            ErrorKind.Type, app.CalleeSpan,
            "this value is not a function and cannot be applied");
    }

    if (!Functions.BuiltinFunctions.IsBuiltin(callee.Name))
    {
        // A bound value applied like a function, or an unknown name.
        throw Undefined(callee.Name, app.CalleeSpan, env);
    }

    var argument = Evaluate(app.Argument, env);
    return Functions.BuiltinFunctions.Apply(callee.Name, argument, app.CalleeSpan);
}
```

**`Environment.TryLookup` + `Undefined` helper:** the current `Environment.Lookup`
throws on miss. Add a non-throwing `bool TryLookup(string, out CalcValue)` to
`Environment` and a private `Undefined(...)` helper in the evaluator that builds
the `CalcError` with a did-you-mean spanning bindings + constants + builtin names.
(Alternatively, keep `Environment.Lookup` for the pure-binding path and let the
evaluator add constant/builtin suggestions — see Risks.) **Decision:** add
`TryLookup`; keep `Lookup` for existing call sites (the `ResolveName` path now owns
the undefined error so it can suggest constants/builtins too).

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("sqrt 49", 7L)]
[InlineData("cbrt 27", 3L)]
[InlineData("abs -42", 42L)]
[InlineData("floor 3", 3L)]
public void Eval_UnaryBuiltin_IntegerResult(string src, long expected)
{
    Assert.Equal(expected, Assert.IsType<IntegerValue>(Evaluate(src)).Value);
}

[Fact]
public void Eval_Constant_Pi_IsFloatScalar()
{
    var s = Assert.IsType<ScalarValue>(Evaluate("pi"));
    Assert.True(s.IsFloat);
}

[Fact]
public void Eval_LetShadowsConstant()
{
    // a user binding wins over the built-in constant
    Assert.Equal(3L, Assert.IsType<IntegerValue>(EvaluateAll("let pi = 3; pi").Single()).Value);
}

[Fact]
public void Eval_UndefinedFunction_ThrowsUndefined()
{
    var error = Assert.Throws<CalcError>(() => Evaluate("frobnicate 3"));
    Assert.Equal(ErrorKind.Undefined, error.Kind);
    Assert.Contains("frobnicate", error.Message);
}

[Fact]
public void Eval_SqrtNegative_ThrowsDomain()
{
    var error = Assert.Throws<CalcError>(() => Evaluate("sqrt -1"));
    Assert.Equal(ErrorKind.Domain, error.Kind);
}

[Fact]
public void Eval_NumberAppliedAsFunction_ThrowsType()
{
    // "2 3" parses as App(2,3); applying a number is a type error.
    var error = Assert.Throws<CalcError>(() => Evaluate("2 3"));
    Assert.Equal(ErrorKind.Type, error.Kind);
}
```

#### Impact on Existing Tests
- `EvaluateProgram_UndefinedName_ThrowsUndefined` (`"y"`) — still passes
  (`ResolveName` raises `Undefined` for a non-constant unbound name).
- All `ans`/`let` tests — unchanged (`TryLookup` is additive; `Lookup` retained).

### Step 6: Update CLI help, golden corpus, and integration tests
**Rationale:** User-facing surface + the unfakeable golden oracle + a real-binary
exit-code test. Last because it depends on the whole pipeline working.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | add a constants/functions line + example to help |
| `docs/golden/examples.md` | modify | new `calc` fence (constants + builtins); move the two `abs`/`sqrt` rows up from the "not yet evaluable" block |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | builtin application + undefined-function exit 3 |
| `CHANGELOG.md` | modify | note constants + function application + builtins |

#### New Code — `docs/golden/examples.md` (new scanned fence)
```calc
pi             #=> 3.14159265359
tau            #=> 6.28318530718
e              #=> 2.71828182846
phi            #=> 1.61803398875
sqrt 49        #=> 7
sqrt(49)       #=> 7
cbrt 27        #=> 3
abs -42        #=> 42
floor 3.7      #=> 3
floor -2.3     #=> -3
ceil 3.2       #=> 4
ceil -2.7      #=> -2
sign -5        #=> -1
sign 0         #=> 0
sqrt 49 * 2    #=> 14
```
Remove the two stale `abs(-5)` / `sqrt(144)` rows from the "Not yet evaluable"
plain fence (they are now evaluable; replace with the spec's own examples above).
Regenerate the TSV with `scripts/gen-golden.py` (do **not** hand-edit the TSV).

#### Tests to Write FIRST (RED phase) — `CliTests.cs`
```csharp
[Theory]
[InlineData("pi", "3.14159265359")]
[InlineData("sqrt 49", "7")]
[InlineData("abs -42", "42")]
[InlineData("sqrt 49 * 2", "14")]
public void Cli_BuiltinAndConstant_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_UndefinedFunction_WritesStderrExit3()
{
    var result = RunCli("-e", "frobnicate 3");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[undefined]", result.Stderr);
    Assert.Contains("frobnicate", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_SqrtNegative_WritesDomainErrorExit3()
{
    var result = RunCli("-e", "sqrt -1");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[domain]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- Golden `SpecExample_ProducesDocumentedOutput` gains the new `[MemberData]` rows
  automatically; all must pass (verified by hand-computation in this plan).
- `gen-golden.py --check` (pre-push/CI) passes once the TSV is regenerated.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_TrailingTokens_ThrowsParse` | breaks (`2 3` now parses as `App`) | rewrite: assert `2 3` parses to `FunctionApplication`; move the error assertion to the evaluator (`Eval_NumberAppliedAsFunction_ThrowsType`) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `ParseProgram_TrailingTokensWithinStatement_StillThrows` | breaks (same reason) | rewrite/remove: the "no separator between statements" guard no longer holds for two atoms; replace with a genuinely-malformed case (e.g. `2 +`) that still throws |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `EvaluateProgram_UndefinedName_ThrowsUndefined` | none | passes unchanged |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | kind→token theory | extend | add `Domain` → `domain` row |
| `tests/Calc.Golden.Tests` | `SpecExample_…` | extend | new rows via regenerated TSV; all pass |
| `tests/Calc.Integration.Tests/CliTests.cs` | — | extend | new builtin/constant/undefined/domain cases |

## Risks and Edge Cases
- **Risk: `2 3` regression.** Making application permissive at parse time changes
  the meaning of two adjacent atoms. **Mitigation:** the evaluator rejects a
  non-function callee with a clear `Type` error; two existing parser tests are
  rewritten (Test Impact Summary). Net behaviour for the user (`2 3` is an error)
  is preserved, only the error *phase* moves from parse to evaluate. This matches
  the engineering design, where application is a first-class parse construct.
- **Edge case: `abs -42` vs `7 - 42`.** Handled by the prefix-tail loop — the
  argument loop only fires immediately after a prefix atom, and `-42` is parsed as
  the argument's own unary prefix. A binary `-` is reached only via the infix loop.
  Covered by `Parse_AbsNegativeArgument_ConsumesUnaryMinus` and an eval test.
- **Edge case: `sqrt 49 * 2` = 14, not `sqrt(98)`.** Application binds tighter
  than `*` because it folds in the prefix position; the `* 2` is reached by the
  infix loop after the application is complete. Covered by parser + golden tests.
- **Edge case: nested/chained application `floor sqrt 2`.** Parses as
  `App(floor, App(sqrt, 2))`? No — left-assoc folding gives `App(App(floor, sqrt), 2)`.
  In this slice `sqrt` is not a value, so `App(floor, sqrt)` would fail at
  evaluation (sqrt not bound). **Mitigation:** this is acceptable for the slice
  (parenthesise: `floor (sqrt 2)`); document it. Multi-stage application without
  parens is out of scope until higher-order functions (P3). Not in the task's
  behaviours, so no test asserts the unparenthesised form works.
- **Edge case: `sqrt 2` precision.** Double→decimal conversion yields ~15-17
  significant digits; `FormatFloat` at precision 12 renders `1.41421356237`
  (verified). The stored constant precision (≥28 digits) is unaffected.
- **Risk: `floor`/`ceil` of an out-of-`long`-range scalar.** `(long)` cast would
  overflow. Inputs in this slice are small; a huge literal floored is an unlikely
  path. **Mitigation:** acceptable for the slice (no behaviour requires it); a
  `checked` cast promoting to a scalar can be added in P1-013 (overflow slice).
  Documented, not gold-plated here.
- **Edge case: `sqrt` of `0`** → `0` (integer). `FromRoot(0.0)` → `IntegerValue(0)`.
  Covered implicitly; an explicit test row can be added.

## Deviations from Plan

### Medium Correction: Application loop restricted to Identifier callees only

**Plan said:** `CanStartArgument()` includes `Minus`, and `2 3` would parse as `App(2,3)` (permissive parse, evaluator rejects).

**What happened:** Restricting the `while` loop to `callee is Identifier` was necessary to prevent `10 - 2 - 3` from becoming `App(10, Negate(2))`. The `-` token in `CanStartArgument` would incorrectly consume binary subtraction as an argument start when the callee was a number.

**Result:** `2 3` still throws `Parse` (not evaluation error) because a number is not a valid callee. `abs -42`, `floor 3.7`, `sqrt 49 * 2` all work correctly. The test `Parse_TrailingTokens_ThrowsParse` was renamed to `Parse_TwoAdjacentIntegerAtoms_ThrowsParse` and still asserts `Parse` error for `2 3`.

### Medium Correction: Decimal literals (3.7, -2.3) required lexer extension

**Plan said:** Decimal inputs to `floor 3.7` etc. would be passed via unit tests using `ScalarValue` directly.

**What happened:** Integration and golden tests need to evaluate expressions like `floor 3.7` via the full pipeline, which requires the lexer to parse decimal literals. Added decimal literal parsing to the Lexer (`d.d` form), added `ParseDecimalLiteral` helper, added `IsFloat` parameter to `NumberLiteral`, and updated the Parser to detect `.` in the lexeme and the Evaluator to propagate `IsFloat` from `NumberLiteral` to `ScalarValue`.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "pi"        # prints 3.14159265359
dotnet run --project src/Calc.Cli -- -e "sqrt 49"   # prints 7
dotnet run --project src/Calc.Cli -- -e "abs -42"   # prints 42
```
