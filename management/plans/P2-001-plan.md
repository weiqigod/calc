# Implementation Plan: P2-001

## Overview
The foundational Phase-2 slice: a `decimal`-exact SI dimension model (`UnitDimension`), a small `UnitRegistry`, a postfix unit-attachment grammar at binding power 24, and trailing-unit display — so `5 m`, `9.8 m/s^2`, and `30 km/h` round-trip through the binary and `5 zorp` raises `Error[unknown-unit]` (exit 3). No unit arithmetic (P2-002) and no `=>` conversion (P2-004).

## Task Details
- **ID:** P2-001
- **Title:** Unit foundation: dimension model, registry, and unit attachment parsing
- **Phase:** P2: Units and Conversion
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-027 | stdin piping / exit codes | done |

## Key Architectural Decisions

These resolve the open questions surfaced during exploration (recorded here per pipeline rules):

1. **`Unit` lives on the `CalcValue` base record** (engineering §2.1). It is an `init`-only `UnitDimension?` property; every derived record (positional syntax) inherits it and it is set via `with { Unit = … }`. `null` means dimensionless. This avoids a wrapper type and keeps operator dispatch unchanged.

2. **The lexer is NOT changed to emit a single fused UNIT_IDENT token.** Behavior 7 requires the number/unit boundary be *recognized, not merged*: `5 m` lexes as `Integer(5)` then `Identifier(m)` — two tokens. Compound units like `m/s^2` and `km/h` reuse the **existing** `Slash`/`Star`/`Caret`/`Integer` operator tokens; the *parser* assembles them into a `UnitExpr` only in unit position. This is the smallest-blast-radius reading of engineering §6.3 (`UnitExpr ← UnitAtom (('*'|'/') UnitAtom)*`, `UnitAtom ← UNIT_IDENT ('^' INTEGER)?`) and means **no lexer file changes are required**. The broader UNIT_IDENT charset (`°`, `µ`, embedded `/`) noted in engineering §4.6 is deferred to P2-006 with the full catalog; the observables need only ASCII names.

3. **Unit attachment is a postfix on a number literal, handled inside `ParsePrefix`** (not a new infix rung in the Pratt loop and not competing with the application loop). A number can never be a function callee, so attaching the unit immediately after the `NumberLiteral` atom is produced cannot disturb `f 5 m` (which stays `(f 5) m`, deferred to P2-003 as the task note states). Binding power 24 is recorded as a constant `BindingPower.UnitAttachment = 24` for documentation and for P2-003, but in this slice the placement (right after the number atom, before the infix loop and before `^`) is what realises "tighter than power, looser than application". This makes `2 m^2` attach the whole `m^2` *unit* (the `^2` is a unit-exponent inside `UnitAtom`), while `(5 m)^2` is `BinaryOp(Pow, UnitAttachment(5,m), 2)` — distinct ASTs, exactly as behavior 4 requires. (Evaluated unit arithmetic for `(5 m)^2` is P2-002; this slice asserts only the parse-tree distinction.)

4. **`DisplayName` is the verbatim unit source string.** For `9.8 m/s^2` the attached `UnitDimension.DisplayName` is `"m/s^2"`; the formatter prints `<value> <DisplayName>`. This honours spec §6 ("the display name tracks the user's original unit choices") and sidesteps canonical normalization (engineering §6.2), which is P2-006. The dimension vector is still computed (so `m/s^2` → `{Length:1, Time:-2}`) for behavior 2 and for future arithmetic, but display uses the original text.

5. **The registry is seeded with exactly `m`, `km`, `s`, `h`** (scope: "only the few base/SI units the observables need"). `km` and `h` are explicit entries (scale 1000, scale 3600); full SI-prefix decomposition is P2-006.

6. **Compound-unit resolution computes the dimension vector but only the names in the observables resolve.** `m/s^2` requires `m` and `s` (seeded). `km/h` requires `km` and `h` (seeded). Any unseeded atom in a compound (e.g. `5 m/zorp`) raises `UnknownUnit` at that atom's column.

## Implementation Steps

Steps are ordered by blast radius: the leaf value-model and registry types first (no dependents), then the AST node, then the parser, then evaluator wiring, then formatter, then CLI help, then integration/golden tests.

---

### Step 1: `UnitDimension` value type and `Unit` on `CalcValue`

**Rationale:** The leaf of the dependency graph. Everything else (registry, evaluator, formatter) references `UnitDimension`. Adding the `init`-only `Unit` property to the base record is backward-compatible — existing values default to `null` (dimensionless), so no existing test changes behaviour.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitDimension.cs` | create | Readonly record struct: SI exponent vector + Scale/Offset/DisplayName |
| `src/Calc.Core/Types/CalcValue.cs` | modify | Add `UnitDimension? Unit { get; init; }` to the base record |
| `tests/Calc.Core.Tests/Units/UnitDimensionTests.cs` | create | Dimension-vector equality, dimensionless default, display-name carry |

#### Current Code (`CalcValue.cs`)
```csharp
public abstract record CalcValue;
```

#### New Code (`CalcValue.cs`)
```csharp
using Calc.Core.Units;

namespace Calc.Core.Types;

/// <summary>… (existing summary) …
/// Every value optionally carries a <see cref="UnitDimension"/>; <see langword="null"/>
/// means dimensionless (engineering §2.1).</summary>
public abstract record CalcValue
{
    /// <summary>The unit dimension this value carries, or <see langword="null"/> when dimensionless.</summary>
    public UnitDimension? Unit { get; init; }
}
```

#### New Code (`Units/UnitDimension.cs`)
```csharp
namespace Calc.Core.Units;

/// <summary>
/// A unit as a dimension vector over the SI base dimensions plus a scale factor,
/// offset, and display name (engineering §2.2). Dimensionally-equal units share the
/// same exponent vector; <see cref="Scale"/> distinguishes m from km, and
/// <see cref="DisplayName"/> preserves the user's original spelling for output.
/// </summary>
public readonly record struct UnitDimension(
    int Length,
    int Mass,
    int Time,
    int Current,
    int Temperature,
    int Amount,
    int Luminosity,
    int Angle,
    int Data,
    decimal Scale,
    decimal Offset,
    string? DisplayName)
{
    /// <summary>Multiply two dimensions (add exponent vectors, multiply scales). Used by
    /// compound-unit assembly (m/s → m * s^-1). DisplayName is the caller's concern.</summary>
    public UnitDimension Combine(UnitDimension other, int sign) => this with
    {
        Length = Length + sign * other.Length,
        Mass = Mass + sign * other.Mass,
        Time = Time + sign * other.Time,
        Current = Current + sign * other.Current,
        Temperature = Temperature + sign * other.Temperature,
        Amount = Amount + sign * other.Amount,
        Luminosity = Luminosity + sign * other.Luminosity,
        Angle = Angle + sign * other.Angle,
        Data = Data + sign * other.Data,
        Scale = sign > 0 ? Scale * other.Scale : Scale / other.Scale,
    };

    /// <summary>Raise this dimension to an integer power (multiply each exponent, raise scale).</summary>
    public UnitDimension Pow(int exponent) { /* multiply each exponent by `exponent`, Scale = Scale^exponent */ }
}
```

> Note: a `Base` factory helper (e.g. `UnitDimension.Length1`) may be added to keep the registry seed terse; decided during GREEN if it reduces noise. `Combine`/`Pow` are included now because compound-unit assembly (Step 3) needs them; they carry zero I/O and are pure.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Default_CalcValue_IsDimensionless() =>
    Assert.Null(new IntegerValue(5).Unit);

[Fact]
public void WithUnit_AttachesDimension()
{
    var m = new UnitDimension(Length: 1, 0,0,0,0,0,0,0,0, Scale: 1m, Offset: 0m, DisplayName: "m");
    var v = new IntegerValue(5) { Unit = m };
    Assert.Equal("m", v.Unit!.Value.DisplayName);
    Assert.Equal(1, v.Unit!.Value.Length);
}

[Fact]
public void Combine_Division_SubtractsExponents()
{
    var m = Length1("m"); var s = Time1("s");
    var acc = m.Combine(s.Pow(2), sign: -1);  // m / s^2
    Assert.Equal(1, acc.Length);
    Assert.Equal(-2, acc.Time);
}
```

#### Impact on Existing Tests
- None. `Unit` defaults to `null`; record equality now includes `Unit`, but every existing value has `Unit == null`, so all equality assertions still hold.

---

### Step 2: `UnitRegistry` with `m`, `km`, `s`, `h`

**Rationale:** Depends only on `UnitDimension` (Step 1). The parser (Step 3) calls `Resolve`. Seeding is deliberately tiny per scope.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitRegistry.cs` | create | `Resolve`, `AreDimensionsCompatible`, `ConversionFactor`, `RegisterUnit`, seeded with m/km/s/h |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | create | resolve known, unknown → null, compatibility, conversion factor |

#### New Code (`Units/UnitRegistry.cs`)
```csharp
using System.Collections.Generic;

namespace Calc.Core.Units;

/// <summary>
/// Resolves unit names to <see cref="UnitDimension"/> and answers compatibility /
/// conversion questions (engineering §2.3). Seeded with the minimal m/km/s/h set the
/// Phase-2 foundation needs; the full catalog and SI-prefix decomposition land in P2-006.
/// Pure (no I/O) — lives in Calc.Core.
/// </summary>
public sealed class UnitRegistry
{
    private readonly Dictionary<string, UnitDimension> _builtins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UnitDimension> _userDefined = new(StringComparer.Ordinal);

    /// <summary>Creates a registry seeded with the base/SI units this slice needs.</summary>
    public UnitRegistry()
    {
        Seed("m",  new(1,0,0,0,0,0,0,0,0, Scale: 1m,    Offset: 0m, DisplayName: "m"));
        Seed("km", new(1,0,0,0,0,0,0,0,0, Scale: 1000m, Offset: 0m, DisplayName: "km"));
        Seed("s",  new(0,0,1,0,0,0,0,0,0, Scale: 1m,    Offset: 0m, DisplayName: "s"));
        Seed("h",  new(0,0,1,0,0,0,0,0,0, Scale: 3600m, Offset: 0m, DisplayName: "h"));
    }

    /// <summary>Resolves a unit name to its dimension, or <see langword="null"/> if unknown.</summary>
    public UnitDimension? Resolve(string name) =>
        _userDefined.TryGetValue(name, out var u) ? u
        : _builtins.TryGetValue(name, out var b) ? b
        : null;

    /// <summary>True when two dimensions share the same exponent vector (ignoring scale/offset).</summary>
    public bool AreDimensionsCompatible(UnitDimension a, UnitDimension b) => /* compare 9 exponents */;

    /// <summary>The factor that converts a value in <paramref name="from"/> to <paramref name="to"/>
    /// (scale ratio). Caller must check compatibility first. Offset handling is P2 temperature work.</summary>
    public decimal ConversionFactor(UnitDimension from, UnitDimension to) => from.Scale / to.Scale;

    /// <summary>Registers a user-defined unit (used by `unit N = …` in a later slice).</summary>
    public void RegisterUnit(string name, UnitDimension dimension) => _userDefined[name] = dimension;

    /// <summary>The known unit names, for did-you-mean suggestions on UnknownUnit.</summary>
    public IEnumerable<string> Names => _builtins.Keys.Concat(_userDefined.Keys);

    private void Seed(string name, UnitDimension dim) => _builtins[name] = dim;
}
```

> `AreDimensionsCompatible` and `ConversionFactor` are required by the scope's named surface even though no conversion happens this slice; they are unit-tested directly (so coverage holds) and consumed by P2-002/P2-004.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("m")] [InlineData("km")] [InlineData("s")] [InlineData("h")]
public void Resolve_KnownUnit_ReturnsDimension(string name) =>
    Assert.NotNull(new UnitRegistry().Resolve(name));

[Fact]
public void Resolve_UnknownUnit_ReturnsNull() =>
    Assert.Null(new UnitRegistry().Resolve("zorp"));

[Fact]
public void AreDimensionsCompatible_MetersAndKilometers_True()
{
    var r = new UnitRegistry();
    Assert.True(r.AreDimensionsCompatible(r.Resolve("m")!.Value, r.Resolve("km")!.Value));
}

[Fact]
public void ConversionFactor_KmToM_Is1000()
{
    var r = new UnitRegistry();
    Assert.Equal(1000m, r.ConversionFactor(r.Resolve("km")!.Value, r.Resolve("m")!.Value));
}
```

#### Impact on Existing Tests
- None (new types).

---

### Step 3: `UnitAttachment` / `UnitExpr` / `UnitFactor` AST nodes + `BindingPower.UnitAttachment`

**Rationale:** Pure data nodes the parser will emit; depends on nothing but `Expr`. Adding the binding-power constant here keeps the precedence table the single source of truth.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/UnitAttachment.cs` | create | `UnitAttachment(Expr Value, UnitExpr Unit) : Expr` |
| `src/Calc.Core/Ast/UnitExpr.cs` | create | `UnitExpr(ImmutableArray<UnitFactor> Factors) : Expr` |
| `src/Calc.Core/Ast/UnitFactor.cs` | create | `UnitFactor(string Name, int Exponent)` (sign folded into Exponent) |
| `src/Calc.Core/Parsing/BindingPower.cs` | modify | Add `public const int UnitAttachment = 24;` |

#### New Code (AST nodes)
```csharp
// Ast/UnitFactor.cs
namespace Calc.Core.Ast;
/// <summary>One atom of a unit expression: a name and a signed integer exponent
/// (a denominator factor like the `s^2` in `m/s^2` is stored as Exponent = -2).</summary>
public sealed record UnitFactor(string Name, int Exponent, SourceSpan Span);

// Ast/UnitExpr.cs
namespace Calc.Core.Ast;
/// <summary>A compound unit expression `UnitAtom (('*'|'/') UnitAtom)*`
/// (engineering §6.3). Carries the verbatim source text in <see cref="DisplayName"/>
/// for output and the factor list for dimension computation.</summary>
public sealed record UnitExpr(ImmutableArray<UnitFactor> Factors, string DisplayName) : Expr;

// Ast/UnitAttachment.cs
namespace Calc.Core.Ast;
/// <summary>A value with a postfix unit (`5 m`). Distinct from BinaryOp/Mul:
/// different precedence (bp 24) and semantics (engineering §2.4 decision 1).</summary>
public sealed record UnitAttachment(Expr Value, UnitExpr Unit) : Expr;
```

#### New Code (`BindingPower.cs`)
```csharp
/// <summary>
/// Postfix unit attachment (`5 m`), spec §5 precedence level 3. Binds tighter than
/// power (L=22) so `2 m^2` attaches the unit `m^2`, and looser than function
/// application (30) so `f 5 m` is `(f 5) m` (the application-vs-unit disambiguation
/// itself lands in P2-003; this constant fixes the rung). In this slice unit
/// attachment is realised as a postfix on a number atom in ParsePrefix, so the
/// constant is documentary + forward-looking.
/// </summary>
public const int UnitAttachment = 24;
```

#### Tests to Write FIRST (RED phase)
Covered via the parser tests in Step 4 (the nodes have no behaviour of their own beyond construction).

#### Impact on Existing Tests
- None (new nodes; `BindingPower` gains a constant, no existing rung renumbered).

---

### Step 4: Parse postfix unit attachment + compound `UnitExpr`

**Rationale:** Depends on Steps 1–3 (registry for resolution at parse time, the new AST nodes). This is the behavioural core: it must emit `UnitAttachment` for a number followed by a unit and raise `UnknownUnit` for an unresolved name. Placing the check inside `ParsePrefix`'s number arms keeps `f 5 m` and all existing expressions untouched (smallest blast radius).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add `UnknownUnit` enum member |
| `src/Calc.Core/Parsing/Parser.cs` | modify | New `TryAttachUnit` postfix; `ParseUnitExpr` / `ParseUnitAtom`; registry field |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | AST-shape tests for `5 m`, `9.8 m/s^2`, `30 km/h`, `2 m^2`, `(5 m)^2`, `5 zorp` |

#### Current Code (`Parser.cs` — constructor and number arms)
```csharp
public Parser(IReadOnlyList<Token> tokens) => _tokens = tokens;
…
case TokenKind.Integer:
    Advance();
    return token.Value switch { … };

case TokenKind.Float:
    Advance();
    return token.Value switch { … };
```

#### New Code (`Parser.cs`)
```csharp
private readonly UnitRegistry _units;

public Parser(IReadOnlyList<Token> tokens) : this(tokens, new UnitRegistry()) { }

/// <summary>Creates a parser with an explicit unit registry (test seam).</summary>
public Parser(IReadOnlyList<Token> tokens, UnitRegistry units)
{
    _tokens = tokens;
    _units = units;
}

// In ParsePrefix, both number arms wrap their result:
case TokenKind.Integer:
    Advance();
    Expr intLit = token.Value switch { … };  // existing NumberLiteral construction
    return TryAttachUnit(intLit);

case TokenKind.Float:
    Advance();
    Expr floatLit = token.Value switch { … };
    return TryAttachUnit(floatLit);
```

```csharp
// A number atom may be followed by a postfix unit. We only enter unit parsing when
// the very next token is an Identifier (a unit name must lead a UnitExpr). This keeps
// `5 + 3` (Plus follows) and bare numbers (`5`, behavior 6) dimensionless, and never
// fires for function callees (numbers are not callable). bp 24 is realised positionally.
private Expr TryAttachUnit(Expr value)
{
    if (Current.Kind != TokenKind.Identifier)
    {
        return value;  // dimensionless
    }

    var unit = ParseUnitExpr();
    return new UnitAttachment(value, unit) { Span = SpanOf(value, unit) };
}

// UnitExpr ← UnitAtom (('*' | '/') UnitAtom)*   (engineering §6.3)
// The verbatim source span text becomes the DisplayName so output echoes the input.
private UnitExpr ParseUnitExpr()
{
    var factors = ImmutableArray.CreateBuilder<UnitFactor>();
    var startSpan = Current.Span;

    factors.Add(ParseUnitAtom(sign: 1));
    while (Current.Kind is TokenKind.Star or TokenKind.Slash)
    {
        var sign = Current.Kind == TokenKind.Slash ? -1 : 1;
        Advance();
        factors.Add(ParseUnitAtom(sign));
    }

    var endSpan = factors[^1].Span;
    var display = SliceSource(startSpan, endSpan);   // verbatim "m/s^2", "km/h", "m"
    return new UnitExpr(factors.ToImmutable(), display) { Span = … };
}

// UnitAtom ← UNIT_IDENT ('^' INTEGER)?    Resolves the name against the registry NOW,
// so an unknown unit fails at parse time with the atom's column (behavior 5).
private UnitFactor ParseUnitAtom(int sign)
{
    if (Current.Kind != TokenKind.Identifier)
    {
        throw new CalcError(ErrorKind.Parse, Current.Span, "expected a unit name");
    }

    var nameToken = Advance();
    var name = nameToken.Lexeme;

    if (_units.Resolve(name) is null)
    {
        var best = StringDistance.ClosestMatch(name, _units.Names);
        throw new CalcError(
            ErrorKind.UnknownUnit, nameToken.Span,
            $"unknown unit '{name}'",
            hint: best is null ? null : $"did you mean '{best}'?",
            suggestion: best);
    }

    var exponent = sign;
    if (Current.Kind == TokenKind.Caret)
    {
        Advance();
        if (Current.Kind != TokenKind.Integer || Current.Value is not long e)
        {
            throw new CalcError(ErrorKind.Parse, Current.Span, "expected an integer unit exponent");
        }
        Advance();
        exponent = sign * (int)e;
    }

    return new UnitFactor(name, exponent, nameToken.Span);
}
```

> `SliceSource(start, end)` reconstructs the verbatim unit text from spans. Because the lexer discards inter-token whitespace, and unit expressions contain no spaces (`m/s^2`, `km/h`), the DisplayName can equivalently be rebuilt by concatenating factor lexemes/operators. Decided in GREEN: rebuild from factors (`name` + `^exp` joined by `*`/`/`) to avoid threading the raw source into the parser — this yields exactly `m`, `m/s^2`, `km/h` for the observables. (A raw-source slice is the fallback if reconstruction ever diverges from input.)

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Parse_NumberWithUnit_ProducesUnitAttachment()
{
    var ua = Assert.IsType<UnitAttachment>(Parse("5 m"));
    AssertInteger(5, ua.Value);
    Assert.Equal("m", ua.Unit.DisplayName);
    var f = Assert.Single(ua.Unit.Factors);
    Assert.Equal("m", f.Name);
    Assert.Equal(1, f.Exponent);
}

[Fact]
public void Parse_CompoundUnit_DivisionAndPower()
{
    var ua = Assert.IsType<UnitAttachment>(Parse("9.8 m/s^2"));
    Assert.Equal("m/s^2", ua.Unit.DisplayName);
    Assert.Collection(ua.Unit.Factors,
        f => { Assert.Equal("m", f.Name); Assert.Equal(1, f.Exponent); },
        f => { Assert.Equal("s", f.Name); Assert.Equal(-2, f.Exponent); });  // /s^2 → -2
}

[Fact]
public void Parse_KmPerHour() =>
    Assert.Equal("km/h", Assert.IsType<UnitAttachment>(Parse("30 km/h")).Unit.DisplayName);

[Fact]
public void Parse_UnitExponentBindsToUnit_NotPower()
{
    // 2 m^2 → UnitAttachment(2, m^2), NOT BinaryOp(Pow, ...).
    var ua = Assert.IsType<UnitAttachment>(Parse("2 m^2"));
    Assert.Equal(2, Assert.Single(ua.Unit.Factors).Exponent);
}

[Fact]
public void Parse_ParenthesizedValueThenPower_IsArithmeticPower()
{
    // (5 m)^2 → BinaryOp(Pow, UnitAttachment(5, m), 2) — distinct from 5 m^2.
    var bin = Assert.IsType<BinaryOp>(Parse("(5 m)^2"));
    Assert.Equal(BinaryOperator.Pow, bin.Op);
    Assert.IsType<UnitAttachment>(bin.Left);
}

[Fact]
public void Parse_DimensionlessNumber_NoUnitAttachment() =>
    Assert.IsType<NumberLiteral>(Parse("5"));     // behavior 6

[Fact]
public void Parse_UnknownUnit_RaisesUnknownUnitAtColumn()
{
    var err = Assert.Throws<CalcError>(() => Parse("5 zorp"));
    Assert.Equal(ErrorKind.UnknownUnit, err.Kind);
    Assert.Equal(3, err.Span.Column);   // 'zorp' starts at column 3
}
```

#### Impact on Existing Tests
- `ParserTests` helper `Parse(...)` uses `new Parser(tokens)`; the new default ctor preserves that signature, so existing call sites compile unchanged.
- No existing expression gains a unit: every current test input either has no trailing identifier after a number (`2 + 3`, `5 / 2`) or the identifier is a function callee reached via a different path (`sqrt 49`: `49` is followed by EOF). **One risk to verify:** inputs where a number is immediately followed by an identifier that is *not* a unit — e.g. a hypothetical `5 x`. Searching the corpus and tests: no existing test has `<number> <identifier>` where the identifier is a bound variable (such forms are not valid today — they already parse-error). So `TryAttachUnit` converts a former parse-error into an `UnknownUnit` error for `5 x`; this is acceptable (still exit 3 vs the old exit 2 for that never-tested shape) and is the intended new behaviour. No existing green test exercises `5 x`.

---

### Step 5: Evaluate `UnitAttachment` → attach `Unit` to the value

**Rationale:** Depends on the AST node (Step 3) and the value model (Step 1). Minimal: evaluate the inner value, resolve the compound dimension from the registry, attach it via `with { Unit = … }`. No arithmetic on units (P2-002).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | New `UnitAttachment` switch arm + `BuildUnitDimension` helper; registry field |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | `5 m` → value carries `{Length:1}` & DisplayName; `9.8 m/s^2` dimension; dimensionless |

#### Current Code (`Evaluator.cs` — Evaluate switch)
```csharp
NumberLiteral n => new ScalarValue(n.Value, IsFloat: n.IsFloat),
ComplexLiteral c => new ComplexValue(c.Real, c.Imaginary),
…
```

#### New Code (`Evaluator.cs`)
```csharp
private readonly UnitRegistry _units = new();   // default-seeded; same instance the CLI uses

…
UnitAttachment ua => EvaluateUnitAttachment(ua, env),
…

// Attach the resolved compound dimension to the inner value. The dimension's
// DisplayName comes from the parsed UnitExpr so output echoes the source spelling.
private CalcValue EvaluateUnitAttachment(UnitAttachment node, Environment env)
{
    var value = Evaluate(node.Value, env);
    var dimension = BuildUnitDimension(node.Unit);   // never null: parser already resolved every atom
    return value with { Unit = dimension };
}

// Fold the factor list into one dimension vector. Each atom resolves through the
// registry (guaranteed to succeed — the parser rejected unknown units), then is
// raised to its exponent and combined. DisplayName is taken verbatim from the UnitExpr.
private UnitDimension BuildUnitDimension(UnitExpr unitExpr)
{
    UnitDimension? acc = null;
    foreach (var factor in unitExpr.Factors)
    {
        var resolved = _units.Resolve(factor.Name)!.Value.Pow(Math.Abs(factor.Exponent));
        acc = acc is null
            ? (factor.Exponent < 0 ? Dimensionless().Combine(resolved, -1) : resolved)
            : acc.Value.Combine(resolved, factor.Exponent < 0 ? -1 : 1);
    }

    return acc!.Value with { DisplayName = unitExpr.DisplayName };
}
```

> The exponent-sign folding (`Pow(|exp|)` then `Combine(..., sign)`) keeps `m/s^2` → `{Length:1, Time:-2}`. The exact helper shape is finalised in GREEN; the contract under test is the resulting exponent vector + DisplayName.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Evaluate_FiveMeters_CarriesLengthDimensionAndDisplayName()
{
    var v = Eval("5 m");
    Assert.Equal(1, v.Unit!.Value.Length);
    Assert.Equal("m", v.Unit!.Value.DisplayName);
}

[Fact]
public void Evaluate_Acceleration_HasLengthOverTimeSquared()
{
    var v = Eval("9.8 m/s^2");
    Assert.Equal(1, v.Unit!.Value.Length);
    Assert.Equal(-2, v.Unit!.Value.Time);
    Assert.Equal("m/s^2", v.Unit!.Value.DisplayName);
}

[Fact]
public void Evaluate_BareNumber_IsDimensionless() =>
    Assert.Null(Eval("5").Unit);
```

#### Impact on Existing Tests
- `Evaluate` gains one switch arm; the existing `_ => throw` default is unaffected. No existing test produces a `UnitAttachment` node, so no behaviour changes.

---

### Step 6: Render the trailing unit in `ValueFormatter`

**Rationale:** Depends on the value carrying a `Unit` (Step 5). The formatter must print `<number> <DisplayName>` and leave dimensionless values exactly as today.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | Append ` <DisplayName>` when `value.Unit` is non-null |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | `5 m`, `9.8 m/s^2`, `30 km/h`, dimensionless unchanged |

#### Current Code (`ValueFormatter.cs` — Format entry)
```csharp
public static string Format(CalcValue value, int precision = DefaultPrecision) => value switch
{
    IntegerValue i => i.Value.ToString(CultureInfo.InvariantCulture),
    …
};
```

#### New Code (`ValueFormatter.cs`)
```csharp
public static string Format(CalcValue value, int precision = DefaultPrecision)
{
    var text = FormatMagnitude(value, precision);   // the existing switch, renamed
    return value.Unit is { DisplayName: { } unit } ? $"{text} {unit}" : text;
}

// The existing switch body moves verbatim into FormatMagnitude (no logic change).
private static string FormatMagnitude(CalcValue value, int precision) => value switch { … };
```

> Renaming the switch to `FormatMagnitude` and wrapping it keeps the magnitude logic identical (no risk to the 50+ existing formatter assertions) while threading the unit suffix in one place — also covering complex/NaN values that may carry a unit in later slices.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Format_ValueWithUnit_AppendsDisplayName()
{
    var m = new UnitDimension(1,0,0,0,0,0,0,0,0, 1m, 0m, "m");
    Assert.Equal("5 m", ValueFormatter.Format(new IntegerValue(5) { Unit = m }));
}

[Fact]
public void Format_CompoundUnit_EchoesSource()
{
    var acc = new UnitDimension(1,0,-2,0,0,0,0,0,0, 1m, 0m, "m/s^2");
    Assert.Equal("9.8 m/s^2",
        ValueFormatter.Format(new ScalarValue(9.8m, IsFloat: true) { Unit = acc }));
}

[Fact]
public void Format_NoUnit_Unchanged() =>
    Assert.Equal("5", ValueFormatter.Format(new IntegerValue(5)));
```

#### Impact on Existing Tests
- All existing `ValueFormatter` tests pass values with `Unit == null`, so they route through the unchanged `FormatMagnitude` and the suffix is skipped. No assertions change.

---

### Step 7: CLI help text + golden corpus + integration test

**Rationale:** Wires the slice into the observable surface. Depends on all prior steps. The CLI already routes `-e` through `Interpreter` → `Evaluator`/`ValueFormatter`, so **no CLI dispatch change is needed** — only help text. Golden + integration tests are DoD items.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add a unit-attachment line to `HelpText()` |
| `docs/golden/examples.md` | modify | New ```calc fence: `5 m`, `9.8 m/s^2`, `30 km/h` |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` (CI runs `--check`) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Real-binary: unit attachment (exit 0) + `5 zorp` (exit 3) |
| `CHANGELOG.md` | modify | Add P2-001 entry under `[Unreleased] / Added` |

#### New Code (`Program.cs` HelpText — add near the Constants/Functions block)
```text
Units: attach a unit to a number with a space — `<number> <unit>` (e.g. 5 m,
9.8 m/s^2, 30 km/h). Compound units use * / and ^. Unknown units error (exit 3).
```

#### New Code (`docs/golden/examples.md`)
```calc
5 m            #=> 5 m
9.8 m/s^2      #=> 9.8 m/s^2
30 km/h        #=> 30 km/h
```
> Heading: `## Unit attachment (spec §6) — P2-001`. After editing, run `python3 scripts/gen-golden.py` so the TSV is regenerated; the pre-push/CI `--check` gate then passes.

#### Tests to Write FIRST (RED phase — `CliTests.cs`)
```csharp
[Theory]
[InlineData("5 m", "5 m")]
[InlineData("9.8 m/s^2", "9.8 m/s^2")]
[InlineData("30 km/h", "30 km/h")]
public void Cli_UnitAttachment_PrintsValueWithUnitExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_UnknownUnit_WritesStderrExit3()
{
    var result = RunCli("-e", "5 zorp");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unknown-unit]", result.Stderr);   // kebab-case of UnknownUnit
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_Help_DocumentsUnitAttachment()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("m/s^2", result.Stdout);   // DoD: help mentions unit attachment syntax
}
```

> **Exit-code check:** `UnknownUnit` is a non-`Parse` `ErrorKind`, and `RunSource` in `Program.cs` maps any non-`Parse` error to exit 3 (`error.Kind == ErrorKind.Parse ? 2 : 3`). So `5 zorp` exits 3 *without any CLI change*, matching the observable. The error must surface through `Interpreter.TryRun`'s `catch (CalcError)` — it does, because the parser throws `CalcError(UnknownUnit)` during `ParseProgram`. Confirmed.
>
> **ErrorFormatter check:** `ErrorFormatter.Format` renders `ErrorKind` in kebab-case (`UnknownUnit` → `unknown-unit`). Verify the existing kebab-case converter handles the new member (it splits on capitals). One RED test asserts `Error[unknown-unit]` to lock this.

#### Impact on Existing Tests
- `golden-examples.tsv` regeneration adds three rows; the generator is deterministic and CI `--check` validates freshness. No existing golden row changes.
- Help-text additions are additive; existing `Cli_Help_*` assertions (`-e`, `:vars`, `....>`, `Exit codes`) still match.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/Units/UnitDimensionTests.cs` | (new) | new | create |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | (new) | new | create |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_*Unit*` (new) | add | new unit-attachment AST tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_*Unit*` / dimensionless (new) | add | new dimension tests |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | `Format_*Unit*` (new) | add | new suffix tests; existing pass unchanged |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_UnitAttachment_*`, `Cli_UnknownUnit_*`, `Cli_Help_DocumentsUnitAttachment` | add | new integration tests |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (member data) | regenerate | run `gen-golden.py` |
| ALL existing tests | — | none | `Unit` defaults to `null`; record equality unaffected; switch defaults intact |

## Risks and Edge Cases
- **Risk: `5 x` (number + non-unit identifier) changes from parse-error to `UnknownUnit`.** → **Mitigation:** This shape is not valid today and has no green test; the new behaviour (exit 3, `unknown-unit` with a did-you-mean) is the intended Phase-2 semantics. Documented; no regression.
- **Risk: function-application-vs-unit ambiguity (`f 5 m`).** → **Mitigation:** Out of scope per the task note (P2-003). Unit attachment fires only on a *number* atom in `ParsePrefix`, so `f 5 m` is unaffected by this slice. No test asserts `f 5 m` here.
- **Risk: record-equality regression from adding `Unit` to the base.** → **Mitigation:** All existing values default `Unit = null`; equality and hash are unchanged for dimensionless values. Confirmed by leaving every existing test green.
- **Edge case: `9.8 m/s^2` — the `^2` must bind to the unit, not arithmetic.** → **Handling:** `^INTEGER` is consumed *inside* `ParseUnitAtom`, so it never reaches the Pratt power loop. Tested by `Parse_UnitExponentBindsToUnit_NotPower`.
- **Edge case: DisplayName must echo the source exactly (`m`, `m/s^2`, `km/h`).** → **Handling:** Reconstructed from factors (name + `^exp` joined by `*`/`/`); golden tests lock the exact strings. Raw-source slice is the fallback if reconstruction ever diverges.
- **Edge case: dimensionless `5` and `5 + 3`.** → **Handling:** `TryAttachUnit` returns the value untouched unless the next token is an `Identifier`; `+` is `Plus`, so no unit is attached. Tested.
- **Edge case: `km`/`h` not derivable by SI-prefix this slice.** → **Handling:** Seeded as explicit registry entries (scale 1000 / 3600); SI-prefix decomposition is P2-006.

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
dotnet run --project src/Calc.Cli -- -e "5 m"        # prints: 5 m
dotnet run --project src/Calc.Cli -- -e "9.8 m/s^2"  # prints: 9.8 m/s^2
dotnet run --project src/Calc.Cli -- -e "30 km/h"    # prints: 30 km/h
dotnet run --project src/Calc.Cli -- -e "5 zorp"     # prints: Error[unknown-unit] ... ; exits 3
```
