# Implementation Plan: P2-004

## Overview
Add the `=>` conversion operator: a value with a source unit is converted to a
compatible target unit by the multiplicative scale ratio, stamping the target's
display name. Incompatible dimensions raise `Error[unit-mismatch]` (exit 3).

## Task Details
- **ID:** P2-004
- **Title:** Conversion operator `=>` with dimension checking
- **Phase:** P2: Units and Conversion
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-002 | Unit arithmetic with dimensional checking | done |

(P2-001 unit foundation and P2-003 variables-with-units are also `done` and are
the transitive base this slice builds on.)

## Key Architectural Decisions (resolved during planning)

1. **New token `FatArrow` (`=>`).** Added to `TokenKind` and matched in the
   lexer's `TwoCharKind` (before single-char `=`/`>`). The existing `=` (Equals)
   and `>` (Greater) single-char paths are unaffected because two-char matches are
   probed first.

2. **Binding power `Conversion = (4, 5)`** — left-associative, looser than every
   existing operator (loosest is `Or` at L=8) and looser than `if/then/else`
   (recursion floor `Conditional = 6`). This realises spec §5 level 11: in
   `10 ft => m` the *whole* left expression (parsed at the Conversion right
   binding power, R=5) is the conversion source, and
   `if c then a else b => km` parses as `(if c then a else b) => km` because the
   `if` parser's branches recurse at floor 6 > 5, so `=>` (L=4) does not bind
   inside a branch — it folds the whole conditional as its left operand.
   - The task YAML says "binding power 4"; the engineering §4.2 table lists
     `Conversion = (4, 4)`. Both encode left-associativity. This parser's loop is
     `if (L < minBp) break;` and recurses on `R`, so a left-associative operator
     needs `R = L + 1` (see every existing rung, e.g. `Additive = (16, 17)`). I
     therefore use **(4, 5)** to match the codebase convention precisely; the
     absolute numbers are irrelevant, only the ordering (engineering note §4.2).

3. **AST node `UnitConversion(Expr Value, UnitExpr TargetUnit)`** (engineering
   §2.4 / §4.1). The right operand is parsed as a **`UnitExpr`** via the existing
   `ParseUnitExpr` (reusing P2-001's unit-expression parser), NOT as a value
   expression. This means `10 m => zorp` raises `UnknownUnit` at parse time (the
   existing `ParseUnitAtom` registry check), and `(10 m/s) => km/h` resolves a
   compound target.

4. **`=>` is parsed as an infix operator in the `ParseExpr` precedence loop**,
   not as a postfix or a prefix. When `PeekInfix()` sees `FatArrow` it returns the
   Conversion binding power; the loop then advances past `=>` and calls
   `ParseUnitExpr()` (NOT `ParseExpr(R)`) to read the target, building a
   `UnitConversion` node. This keeps the unit-expression-vs-value distinction in
   one place.

5. **Evaluation per engineering §5.5.** `EvaluateUnitConversion`:
   resolve the target `UnitDimension` via the existing `BuildUnitDimension`;
   require the source value to carry a unit (a dimensionless left side →
   `UnitMismatch`); require equal dimension vectors
   (`AreDimensionsCompatible`); compute
   `magnitude * (source.Scale / target.Scale)`; return a `ScalarValue`
   (`IsFloat: true`, like division/conversion results) stamped with the target's
   `DisplayName`. Step 3 of §5.5 (offset/temperature blocking) is **explicitly
   deferred to P2-008** per the task scope — this slice handles pure
   multiplicative conversions only.

6. **Mismatch message `cannot convert <dimA> to <dimB>`.** The existing
   per-dimension category name ("length", "mass", …) lives in a *private*
   `DimensionCategory` inside `UnitArithmetic`. Extract it into `UnitNaming` as a
   public `CategoryName(in UnitDimension)` (returns "length"/"mass"/… or a
   bracket summary like `[L*T]` for compound/uncategorised dimensions) and have
   `UnitArithmetic` delegate to it. This shares one source of truth and gives
   `10 m => kg` the message **"cannot convert length to mass"**.

7. **Display-precision reality check.** `10 ft => m` is exactly `3.048` → renders
   `3.048 m` (matches the observable). `1.8 m => ft` is
   `1.8 / 0.3048 = 5.90551181102362…` → the engine's 12-significant-digit float
   formatter renders **`5.90551181102 ft`**, NOT `5.9055 ft`. The task YAML
   observable (`5.9055 ft`) and the spec §6 examples (`5.9055`, `96.5606`) are
   spec-style abbreviations; the actual engine output at 12 sig digits is the
   full value — exactly as P2-002 produced `21.6049382716 kg/m^2` where the spec
   wrote `21.6049`. **All golden/integration/unit tests assert the real 12-sig
   output `5.90551181102 ft`.** The observable command still "works" (it prints a
   correct conversion); only the trailing digits differ from the YAML's
   illustrative value. This is documented so `/verify` does not flag it.

8. **`ScalarValue(IsFloat: true)` for the result.** A conversion is a scaling,
   semantically like division — the result should always carry a decimal point
   (`10 ft => m` → `3.048 m`, and an exact-integer-valued conversion such as a
   future `1000 m => km` → `1.0 km`). This matches the `=>`-as-multiplicative-
   scale model and the existing float-display contract.

9. **`ft` added to the seed `UnitRegistry`** (Length:1, Scale:0.3048m,
   DisplayName "ft"), per engineering §6.1 and the task scope.

## Implementation Steps

Ordered smallest-blast-radius first: lexer token (additive, no existing path
changes) → binding power constant (additive) → AST node (additive) → registry
seed (additive) → shared category helper (refactor, behaviour-preserving) →
parser wiring → evaluator wiring → CLI help + golden + integration.

---

### Step 1: Add the `=>` token (`FatArrow`)
**Rationale:** Purely additive — a new enum member and one `TwoCharKind` arm.
No existing token path changes, so nothing can break first.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `FatArrow` member with XML doc. |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Add `('=', '>') => TokenKind.FatArrow` to `TwoCharKind`. |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | Add cases asserting `=>` lexes to one `FatArrow` token. |

#### Current Code (`Lexer.TwoCharKind`)
```csharp
private static TokenKind? TwoCharKind(char c, char next) => (c, next) switch
{
    ('=', '=') => TokenKind.EqualEqual,
    ('!', '=') => TokenKind.BangEqual,
    ('<', '=') => TokenKind.LessEqual,
    ('>', '=') => TokenKind.GreaterEqual,
    ('&', '&') => TokenKind.AmpAmp,
    ('|', '|') => TokenKind.PipePipe,
    _ => null,
};
```

#### New Code
```csharp
private static TokenKind? TwoCharKind(char c, char next) => (c, next) switch
{
    ('=', '=') => TokenKind.EqualEqual,
    ('=', '>') => TokenKind.FatArrow,    // unit conversion (spec §6)
    ('!', '=') => TokenKind.BangEqual,
    ('<', '=') => TokenKind.LessEqual,
    ('>', '=') => TokenKind.GreaterEqual,
    ('&', '&') => TokenKind.AmpAmp,
    ('|', '|') => TokenKind.PipePipe,
    _ => null,
};
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Tokenize_FatArrow_ProducesSingleToken()
{
    var tokens = new Lexer("10 m => m").Tokenize();
    Assert.Contains(tokens, t => t.Kind == TokenKind.FatArrow && t.Lexeme == "=>");
}

[Theory]
[InlineData("=>", TokenKind.FatArrow)]
[InlineData("==", TokenKind.EqualEqual)]   // regression: '==' still wins
[InlineData("=",  TokenKind.Equals)]       // regression: bare '=' unaffected
public void Tokenize_EqualsFamily_DisambiguatesCorrectly(string src, TokenKind expected)
{
    var tokens = new Lexer(src).Tokenize();
    Assert.Equal(expected, tokens[0].Kind);
}
```

#### Impact on Existing Tests
- None. `=` and `==` already match before any `=>` could; adding `=>` ahead of
  the single-char fallthrough does not change their behaviour (the lexeme `=>`
  was previously lexed as `=` then an unexpected `>`-as-Greater, never a valid
  program, so no golden/integration test exercises it today).

---

### Step 2: Add the `Conversion` binding power
**Rationale:** A single additive constant in `BindingPower`; consumed in Step 6.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/BindingPower.cs` | modify | Add `Conversion = (4, 5)`. |

#### New Code
```csharp
/// <summary>
/// <c>=&gt;</c> (unit conversion, left-associative, spec §5 level 11). The
/// loosest binary operator — looser than every arithmetic/logical operator and
/// looser than <c>if/then/else</c> (recursion floor <see cref="Conditional"/> = 6),
/// so <c>if c then a else b =&gt; km</c> parses as <c>(if c then a else b) =&gt; km</c>.
/// Left-associative (<c>R = L + 1</c>). The right operand is NOT parsed as a value
/// at <c>R</c>; it is read as a <see cref="Ast.UnitExpr"/> by the parser.
/// </summary>
public static readonly (int L, int R) Conversion = (4, 5);
```

#### Impact on Existing Tests
- None.

---

### Step 3: Add the `UnitConversion` AST node
**Rationale:** Additive new record; the evaluator and parser reference it next.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/UnitConversion.cs` | create | New sealed record. |

#### New Code
```csharp
namespace Calc.Core.Ast;

/// <summary>
/// A unit conversion (<c>10 ft =&gt; m</c>, spec §6): the value of
/// <see cref="Value"/> is re-expressed in <see cref="TargetUnit"/> by the
/// multiplicative scale ratio. Distinct from <see cref="UnitAttachment"/>: the
/// right side is a <em>target</em> unit, not an attached unit on a bare literal.
/// The target is parsed as a <see cref="UnitExpr"/> (the RHS of <c>=&gt;</c> is a
/// unit expression, not a value expression — engineering §4.1/§5.5).
/// </summary>
/// <param name="Value">The expression whose value is converted (the source).</param>
/// <param name="TargetUnit">The parsed target unit expression.</param>
public sealed record UnitConversion(Expr Value, UnitExpr TargetUnit) : Expr;
```

#### Impact on Existing Tests
- None until wired.

---

### Step 4: Seed `ft` in the unit registry
**Rationale:** Additive registry entry needed by the observable; isolated.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitRegistry.cs` | modify | Seed `ft` (Length 1, Scale 0.3048). |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modify | Assert `ft` resolves with Length=1, Scale=0.3048. |

#### New Code (inside the `UnitRegistry()` constructor, after `km`)
```csharp
// ft: imperial foot (1 ft = 0.3048 m exactly), needed by the => conversion slice.
// The full imperial length family (inch, mile, yd) lands with the catalog in P2-006.
Seed("ft", new(Length: 1, Mass: 0, Time: 0, Current: 0, Temperature: 0,
    Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 0.3048m, Offset: 0m, DisplayName: "ft"));
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Resolve_Foot_IsLengthScale0_3048()
{
    var ft = new UnitRegistry().Resolve("ft");
    Assert.NotNull(ft);
    Assert.Equal(1, ft!.Value.Length);
    Assert.Equal(0.3048m, ft!.Value.Scale);
    Assert.Equal("ft", ft!.Value.DisplayName);
}
```

#### Impact on Existing Tests
- `UnitRegistryTests` may assert an exact `Names`/count — check and update if a
  count assertion exists (grep shows none today; if present, bump expected count
  from 5 to 6).

---

### Step 5: Extract a shared `CategoryName` into `UnitNaming`
**Rationale:** Behaviour-preserving refactor that gives the conversion error its
`length`/`mass` wording without duplicating the category logic. Done before the
evaluator step so the evaluator can call the shared helper.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitNaming.cs` | modify | Add public `CategoryName(in UnitDimension)` returning "length"/"mass"/… or the bracket `DimensionSummary` for compound. |
| `src/Calc.Core/Units/UnitArithmetic.cs` | modify | Replace the private `DimensionCategory` body with a delegation to `UnitNaming.CategoryName` (or keep `CategoryPrefix` calling the shared name). Behaviour unchanged. |
| `tests/Calc.Core.Tests/Units/UnitNamingTests.cs` | modify | Add cases: length→"length", mass→"mass", time→"time", compound→`[L/T]`. |

#### New Code (`UnitNaming`)
```csharp
/// <summary>
/// A human-readable category name for a single-base dimension
/// (<c>length</c>, <c>mass</c>, <c>time</c>, <c>electric current</c>,
/// <c>temperature</c>, <c>amount</c>, <c>luminosity</c>), or the bracket
/// <see cref="DimensionSummary"/> (e.g. <c>[L/T]</c>) for a compound or
/// dimensionless dimension. Used in unit-mismatch and conversion messages.
/// </summary>
public static string CategoryName(in UnitDimension dim)
{
    if (dim.Length == 1 && IsOnly(dim, nameof(dim.Length))) return "length";
    if (dim.Mass == 1 && IsOnly(dim, nameof(dim.Mass))) return "mass";
    // … time / current / temperature / amount / luminosity …
    return DimensionSummary(dim);
}
```
(Implementation may keep the existing per-field `IsOnlyX` predicates inlined
rather than a reflection-based `IsOnly`; the snippet shows intent.)

#### Impact on Existing Tests
- The existing `UnitArithmetic` mismatch messages must remain byte-identical
  (e.g. `cannot add length [L] and time [T]` style from P2-002). Verify by
  running `UnitArithmeticTests` after the refactor — these are the regression
  guard. If any wording shifts, the refactor is wrong; restore exact strings.

---

### Step 6: Parse `=>` into a `UnitConversion` node
**Rationale:** Wires the token + binding power + AST together. Higher blast
radius (touches the core `ParseExpr` loop), so it comes after the additive steps.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Handle `FatArrow` in the infix loop: read the target as a `UnitExpr`, build `UnitConversion`. |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Assert AST shape and precedence. |

#### Current Code (`ParseExpr` infix loop)
```csharp
while (PeekInfix() is { } infix && infix.L >= minBp)
{
    var operatorSpan = Current.Span;
    Advance();
    var right = ParseExpr(infix.R);
    left = new BinaryOp(left, infix.Op, right, operatorSpan) { Span = SpanOf(left, right) };
}

return left;
```

#### New Code
The cleanest seam: special-case `FatArrow` *before* the generic infix loop binds,
since its right side is a `UnitExpr`, not an `Expr`. Add a dedicated arm in the
loop guarded by binding power so associativity/precedence stay table-driven:

```csharp
while (true)
{
    // Conversion '=>' : infix at Conversion.L, but its right operand is a UNIT
    // expression, not a value expression. Handled separately because PeekInfix
    // only models value-producing binary operators.
    if (Current.Kind == TokenKind.FatArrow && BindingPower.Conversion.L >= minBp)
    {
        Advance(); // consume '=>'
        var target = ParseUnitExpr();          // reuse the P2-001 unit parser
        left = new UnitConversion(left, target) { Span = SpanOf(left, target) };
        continue;
    }

    if (PeekInfix() is { } infix && infix.L >= minBp)
    {
        var operatorSpan = Current.Span;
        Advance();
        var right = ParseExpr(infix.R);
        left = new BinaryOp(left, infix.Op, right, operatorSpan) { Span = SpanOf(left, right) };
        continue;
    }

    break;
}

return left;
```
(`SpanOf(Expr, Expr)` already exists and accepts `left` and the `UnitExpr`
`target` since `UnitExpr : Expr` carries a `Span`.)

Left-associativity falls out naturally: after folding one `UnitConversion`, the
loop re-checks `Current` and would fold a second `=> unit` onto the result (a
chained `a => m => km` parses left-assoc as `(a => m) => km`), matching spec §5.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Parse_Conversion_BuildsUnitConversionNode()
{
    // "10 ft => m" => UnitConversion(UnitAttachment(10, ft), UnitExpr[m])
    var expr = Parse("10 ft => m");
    var conv = Assert.IsType<UnitConversion>(expr);
    Assert.IsType<UnitAttachment>(conv.Value);
    Assert.Single(conv.TargetUnit.Factors);
    Assert.Equal("m", conv.TargetUnit.Factors[0].Name);
}

[Fact]
public void Parse_CompoundConversionTarget_ParsesUnitExpr()
{
    // "(10 m) => m/s" — target is a compound unit expr (m/s), not a value
    var conv = Assert.IsType<UnitConversion>(Parse("(10 m) => m/s"));
    Assert.Equal("m/s", conv.TargetUnit.DisplayName);
}

[Fact]
public void Parse_Conversion_IsLooserThanArithmetic()
{
    // "10 m + 5 m => m" => UnitConversion(BinaryOp(Add, ...), [m])
    var conv = Assert.IsType<UnitConversion>(Parse("10 m + 5 m => m"));
    Assert.IsType<BinaryOp>(conv.Value);
}

[Fact]
public void Parse_UnknownTargetUnit_RaisesUnknownUnit()
{
    var error = Assert.Throws<CalcError>(() => Parse("10 m => zorp"));
    Assert.Equal(ErrorKind.UnknownUnit, error.Kind);
}
```

#### Impact on Existing Tests
- The infix loop is restructured from a `while (PeekInfix…)` into a
  `while (true) { … }`; behaviour for all existing operators is identical. Run
  the full `ParserTests` suite as the regression guard.

---

### Step 7: Evaluate `UnitConversion`
**Rationale:** Final core wiring; depends on the parser node and shared helper.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `UnitConversion` arm to the `Evaluate` switch + `EvaluateUnitConversion`. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Conversion happy/sad path tests. |

#### Current Code (`Evaluate` switch — relevant arms)
```csharp
UnitAttachment ua => EvaluateUnitAttachment(ua, env),
UnitExpr => throw new InvalidOperationException(
    "UnitExpr is an internal AST node ..."),
```

#### New Code (switch arm)
```csharp
UnitAttachment ua => EvaluateUnitAttachment(ua, env),
UnitConversion uc => EvaluateUnitConversion(uc, env),
UnitExpr => throw new InvalidOperationException(
    "UnitExpr is an internal AST node ..."),
```

#### New Code (method, engineering §5.5)
```csharp
// Convert a unit-bearing value to a compatible target unit (engineering §5.5).
// 1. Evaluate the source value.
// 2. Build the target dimension from the parsed UnitExpr (never null: the parser
//    resolved every atom).
// 3. Require the source to carry a unit; a dimensionless source cannot be
//    converted to a dimensioned target (UnitMismatch).
// 4. Require equal dimension vectors (UnitMismatch otherwise), with a
//    "cannot convert <src-category> to <tgt-category>" message.
// 5. magnitude * (source.Scale / target.Scale); stamp the target display name.
// Offset/temperature blocking (degC/degF) lands in P2-008; this slice does pure
// multiplicative conversion only.
private CalcValue EvaluateUnitConversion(UnitConversion node, Environment env)
{
    var value = Evaluate(node.Value, env);
    var target = BuildUnitDimension(node.TargetUnit);

    if (value.Unit is not { } source)
    {
        throw new CalcError(
            ErrorKind.UnitMismatch,
            node.TargetUnit.Span,
            $"cannot convert dimensionless [1] to {UnitNaming.CategoryName(target)}",
            hint: "the left side of '=>' must carry a unit to convert");
    }

    if (!_units.AreDimensionsCompatible(source, target))
    {
        throw new CalcError(
            ErrorKind.UnitMismatch,
            node.TargetUnit.Span,
            $"cannot convert {UnitNaming.CategoryName(source)} to {UnitNaming.CategoryName(target)}",
            hint: "convert only between units of the same dimension");
    }

    var magnitude = ToDecimal(value) * (source.Scale / target.Scale);
    return new ScalarValue(magnitude, IsFloat: true) { Unit = target };
}
```
Notes:
- `ToDecimal` already handles `IntegerValue`/`ScalarValue`. A `ComplexValue`,
  `BooleanValue`, `StringValue`, or `NaNValue` source reaches `ToDecimal`'s
  `default` arm (programmer-bug `InvalidOperationException`) — but a complex/NaN
  *with a unit* is currently unreachable (units only attach to numeric literals).
  To be safe and user-facing, guard non-real source values with a `Type` error
  before `ToDecimal` (a boolean/string/complex/NaN left of `=>` → `Error[type]`).
  This guard is added in the method (see test `Convert_BooleanSource_TypeError`).
- `BuildUnitDimension` already stamps `DisplayName = unitExpr.DisplayName`, so the
  target dimension carries the user's spelling (`m`, `ft`, `m/s`) for output.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("10 ft => m", "3.048 m")]
[InlineData("1.8 m => ft", "5.90551181102 ft")]   // 12 sig digits, see decision 7
[InlineData("1 km => m", "1000.0 m")]              // scale-up, exact
[InlineData("1000 m => km", "1.0 km")]             // scale-down, exact
public void Convert_Compatible_ProducesScaledValue(string src, string expected)
{
    Assert.Equal(expected, Format(Evaluate(src)));   // Format = ValueFormatter.Format
}

[Fact]
public void Convert_LengthToMass_UnitMismatch()
{
    var error = Assert.Throws<CalcError>(() => Evaluate("10 m => kg"));
    Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    Assert.Equal("cannot convert length to mass", error.Message);
}

[Fact]
public void Convert_DimensionlessSource_UnitMismatch()
{
    var error = Assert.Throws<CalcError>(() => Evaluate("5 => m"));
    Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    Assert.Contains("dimensionless", error.Message);
}

[Fact]
public void Convert_UnknownTargetUnit_UnknownUnit()
{
    // Raised at PARSE time by ParseUnitAtom; asserted here via the full pipeline.
    var error = Assert.Throws<CalcError>(() => Evaluate("10 m => zorp"));
    Assert.Equal(ErrorKind.UnknownUnit, error.Kind);
}

[Fact]
public void Convert_BooleanSource_TypeError()
{
    var error = Assert.Throws<CalcError>(() => Evaluate("true => m"));
    Assert.Equal(ErrorKind.Type, error.Kind);
}
```

#### Impact on Existing Tests
- None — `UnitConversion` is a new switch arm; no existing arm changes.

---

### Step 8: CLI help text, golden corpus, integration test
**Rationale:** Surfaces the feature to users and locks the spec examples. Last,
because it depends on every prior step working end-to-end.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Document `=>` in the Units help block; add an example line; add `ft` to the supported-units list. |
| `docs/golden/examples.md` | modify | New `## Unit conversion (spec §6) — P2-004` ```calc fence with `#=>` cases. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regen | Run `python3 scripts/gen-golden.py` (do NOT hand-edit). |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Real-binary conversion + unit-mismatch exit-3 tests. |
| `CHANGELOG.md` | modify | Add a P2-004 bullet under `[Unreleased] / Added`. |

#### Golden cases (in `docs/golden/examples.md`)
```calc
10 ft => m     #=> 3.048 m
1.8 m => ft    #=> 5.90551181102 ft
1 km => m      #=> 1000.0 m
```
(Note: `5.90551181102`, the real 12-sig output — decision 7. The `10 m => kg`
error is NOT a golden case — the corpus only captures value outputs, not error
strings; it is covered by the unit + integration tests instead.)

#### Help text additions (`Program.cs`)
- Add to the supported-units line: `m  km  s  h  ft  kg`.
- Add a Units paragraph: `Unit conversion: <value> => <unit> converts to a
  compatible unit (10 ft => m → 3.048 m). Converting incompatible dimensions
  (10 m => kg) is an error (exit 3).`
- Add an example: `calc -e "10 ft => m"   # prints 3.048 m`.

#### Integration tests
```csharp
[Theory]
[InlineData("10 ft => m", "3.048 m")]
[InlineData("1.8 m => ft", "5.90551181102 ft")]
public void Cli_Conversion_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_IncompatibleConversion_WritesStderrExit3()
{
    var result = RunCli("-e", "10 m => kg");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unit-mismatch]", result.Stderr);
    Assert.Contains("cannot convert length to mass", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_Help_AdvertisesConversion()
{
    var result = RunCli("--help");
    Assert.Equal(0, result.ExitCode);
    Assert.Contains("=>", result.Stdout);
}
```

#### Impact on Existing Tests
- `gen-golden.py --check` (pre-push/CI) will fail until `golden-examples.tsv` is
  regenerated — regenerate and commit it alongside the doc change.
- The help-text integration test that asserts the exact units line (if any)
  must be updated to include `ft`. Grep `CliTests` for a brittle help assertion
  before committing.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `LexerTests` | new `Tokenize_FatArrow_*` | new | add |
| `ParserTests` | new `Parse_Conversion_*` (4) | new | add; rerun suite as infix-loop regression guard |
| `EvaluatorTests` | new `Convert_*` (6) | new | add |
| `Units/UnitRegistryTests` | new `Resolve_Foot_*`; possible count assertion | new/update | add; bump `Names` count 5→6 if asserted |
| `Units/UnitNamingTests` | new `CategoryName_*` | new | add |
| `Units/UnitArithmeticTests` | existing mismatch-message tests | regression | rerun — messages must stay byte-identical after the `CategoryName` extraction |
| `Calc.Golden.Tests` (TSV) | 3 generated `=>` cases | new | regen via `gen-golden.py` |
| `Integration/CliTests` | conversion + mismatch + help | new/update | add; update help-line assertion for `ft` |

## Risks and Edge Cases
- **Risk: `=>` mis-lexed vs `=`/`==`/`>=`.** → Two-char `TwoCharKind` is probed
  before single-char; explicit regression test in Step 1 (`=`, `==`, `>=` still
  lex correctly).
- **Risk: `CategoryName` extraction changes existing mismatch wording.** →
  Behaviour-preserving refactor with `UnitArithmeticTests` as the guard; restore
  exact strings if any test reddens.
- **Edge case: dimensionless source (`5 => m`).** → Explicit `UnitMismatch`
  with a "dimensionless [1]" message (behavior 6).
- **Edge case: unknown target unit (`10 m => zorp`).** → Already handled by
  `ParseUnitAtom`'s registry check at parse time → `UnknownUnit` (behavior 5).
- **Edge case: compound target (`(10 m/s) => km/h`).** → Target parsed by
  `ParseUnitExpr` supports compounds; `km/h` is not yet seeded (lands P2-006), so
  this slice exercises it only with seed units (e.g. `(10 m) => m/s` shape-tests
  the parser; full km/h round-trips arrive with the catalog). Documented per task
  scope.
- **Edge case: chained `a => m => km`.** → Left-associative folding yields
  `(a => m) => km`; harmless and correct.
- **Edge case: non-real source (`true => m`, `"x" => m`).** → `Type` error guard
  before `ToDecimal` (Step 7), never an `InvalidOperationException`.
- **Edge case: NaN source with unit.** → Currently unreachable (units attach only
  to numeric literals); the `Type`/`ToDecimal` path is defensive. No NaN-specific
  behaviour is promised by the spec for `=>` in this slice.
- **Precision: `1.8 m => ft` ≠ spec's `5.9055`.** → Engine renders 12 sig digits
  (`5.90551181102`); tests assert the real value (decision 7), consistent with
  P2-002's `21.6049382716`.
- **Offset/temperature (`degC => K`).** → Out of scope; blocked in P2-008. No
  temperature units are seeded here, so this cannot arise yet.

## Verification

```bash
dotnet build                                   # no warnings
dotnet test                                     # all suites green
python3 scripts/gen-golden.py                   # regenerate the corpus
python3 scripts/gen-golden.py --check           # confirm fresh
dotnet format --verify-no-changes               # lint
./smoke/run.sh                                  # built-binary smoke
./scripts/ci-local.sh                           # authoritative gate
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "10 ft => m"     # 3.048 m
dotnet run --project src/Calc.Cli -- -e "1.8 m => ft"    # 5.90551181102 ft  (engine 12-sig; YAML's 5.9055 is spec-abbreviated)
dotnet run --project src/Calc.Cli -- -e "10 m => kg"     # Error[unit-mismatch] ... cannot convert length to mass ; exit 3
echo "exit: $?"
```
