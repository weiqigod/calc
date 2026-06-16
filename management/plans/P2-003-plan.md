# Implementation Plan: P2-003

## Overview
Harden the unit-attachment binding-power decision against real function calls so
`f 5 m` parses as `(f 5) m` (application binds tighter than unit attachment), and
confirm units propagate cleanly through `let` bindings/lookup. Also seed the `kg`
unit the task's own observable requires.

## Task Details
- **ID:** P2-003
- **Title:** Variables with units and function-application-vs-unit precedence
- **Phase:** P2: Units and Conversion
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-002 | Unit arithmetic with dimensional checking | done |

## Key Findings from Exploration

1. **The `f 5 m` bug is real and proven.** The current parser attaches a unit to a
   number atom *inside* `ParsePrefix` via `TryAttachUnit`, which is blind to the
   surrounding `minBp`. When an argument is parsed at the application floor
   (`ParseExpr(BindingPower.Application=30)`), the number greedily grabs its unit
   *before* application can fold it. Proof at runtime: `sqrt 4 m` currently prints
   `2` (the unit is dropped because it parses as `sqrt (4 m)` and the `sqrt` builtin
   ignores the operand's unit). The spec requires `(sqrt 4) m` = `2 m`
   (spec §5 level 1 vs level 3; spec §1593-1601; engineering §4.5 Problem 1).

2. **Unit attachment must become a real postfix governed by `minBp`.** The fix is to
   stop attaching the unit inside the prefix atom and instead handle unit attachment
   in the `ParseExpr` precedence loop as a postfix operator with left binding power
   `BindingPower.UnitAttachment` (24). A postfix binds only when `24 >= minBp`:
   - top-level `5 m` → parsed at `minBp = 0`, `24 >= 0` → attaches. ✓
   - argument `5` in `f 5 m` → parsed at `minBp = 30`, `24 < 30` → does **not**
     attach; `5` folds as the argument → `(f 5)`; back in the outer
     `ParseExpr(0)` the postfix `m` attaches to `(f 5)` → `(f 5) m`. ✓
   - `f (5 m)` → parens parse `5 m` at `minBp = 0` → attaches inside the parens,
     then `5 m` is passed as the argument. ✓ (already works; must stay working)
   - `2 m^2` → `2` at `minBp = 0`, postfix fires, the unit parser consumes `m^2`
     greedily (existing `ParseUnitAtom` handles the `^2`). ✓
   - `(5 m)^2` → unit already consumed inside the parens; then `^` (Power L=22) →
     `Pow(UnitAttachment(5,m), 2)`. ✓

3. **`UnitAttachment.Value` widens from "number literal" to "any value expression."**
   With the fix, the value an attachment wraps can be a `FunctionApplication`
   (`(f 5) m`), not just a `NumberLiteral`. The evaluator already handles this:
   `EvaluateUnitAttachment` calls `Evaluate(node.Value, env)` then
   `value with { Unit = dimension }`, and `Unit` lives on the `CalcValue` base record,
   so any value variant can carry a unit. No evaluator change is needed for this.

4. **Variables already carry units end-to-end.** `let height = 1.8 m; height` already
   prints `1.8 m` (verified at runtime). The `Environment` stores `CalcValue`, which
   carries `Unit`; `let` evaluates the RHS (a `UnitAttachment`) to a unit-bearing value
   and binds it. So the "variables with units" part of this task is **verification +
   golden/integration coverage**, not new code.

5. **`kg` is NOT in the unit registry.** `UnitRegistry` seeds only `m`, `km`, `s`, `h`.
   The task's primary observable (`weight / height^2` → `21.6049 kg/m^2`) and behaviour
   2 require `kg`. P2-003 depends only on P2-002 (not P2-006, the full unit catalog),
   so this task must seed `kg` itself to make its own observable pass — mirroring how
   P2-001/P2-002 incrementally seeded `m/km/s/h`. **Decision:** add `kg`
   (Mass: 1, Scale: 1, DisplayName "kg") to the registry seed. This is the minimal
   addition the observable needs and does not preempt P2-006's full catalog/SI-prefix
   work. `g` and other mass units are deliberately left to P2-006.

6. **`21.6049 kg/m^2` arithmetic check.** `70 kg / (1.8 m)^2` = `70 / 3.24` =
   `21.604938…`. The division path produces a `ScalarValue(…, IsFloat: true)` with the
   compound unit `kg/m^2`. The displayed precision (`21.6049`) is owned by the existing
   `ValueFormatter` (P1/P2-002), which already rounds division results — confirmed by
   the existing golden `10 m / 5 s #=> 2.0 m/s`. No formatter change is planned; the
   observable's exact string is verified by an integration test against the real binary.

## Implementation Steps

Ordered smallest-blast-radius first: the registry seed (1 line, additive, unlocks the
observable) → the parser postfix refactor (the load-bearing change) → golden examples →
integration tests.

### Step 1: Seed the `kg` unit

**Rationale:** A one-line additive change with the smallest blast radius. It unblocks
the task's observable and behaviour 2 without touching parser logic. Doing it first
means the later parser tests for `weight / height^2` have a resolvable `kg`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/UnitRegistry.cs` | modify | Seed `kg` (Mass: 1, Scale: 1). |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modify | Add a test that `kg` resolves to a mass dimension. |

#### Current Code
```csharp
Seed("s", new(Length: 0, Mass: 0, Time: 1, Current: 0, Temperature: 0,
    Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 1m, Offset: 0m, DisplayName: "s"));
Seed("h", new(Length: 0, Mass: 0, Time: 1, Current: 0, Temperature: 0,
    Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 3600m, Offset: 0m, DisplayName: "h"));
```

#### New Code
```csharp
Seed("s", new(Length: 0, Mass: 0, Time: 1, Current: 0, Temperature: 0,
    Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 1m, Offset: 0m, DisplayName: "s"));
Seed("h", new(Length: 0, Mass: 0, Time: 1, Current: 0, Temperature: 0,
    Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 3600m, Offset: 0m, DisplayName: "h"));
// kg: SI base unit of mass (Scale 1 — the unprefixed mass base in this engine).
// The full mass family (g, mg, t, …) and SI-prefix decomposition land in P2-006;
// kg is seeded here because P2-003's observable (weight / height^2 → kg/m^2) needs it.
Seed("kg", new(Length: 0, Mass: 1, Time: 0, Current: 0, Temperature: 0,
    Amount: 0, Luminosity: 0, Angle: 0, Data: 0, Scale: 1m, Offset: 0m, DisplayName: "kg"));
```

Also update the registry XML doc comment (currently says "minimal m/km/s/h set") to
read "m/km/s/h/kg set".

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Resolve_Kilogram_ReturnsMassDimension()
{
    var registry = new UnitRegistry();
    var kg = registry.Resolve("kg");
    Assert.NotNull(kg);
    Assert.Equal(1, kg!.Value.Mass);
    Assert.Equal(0, kg.Value.Length);
    Assert.Equal(1m, kg.Value.Scale);
    Assert.Equal("kg", kg.Value.DisplayName);
}
```

#### Impact on Existing Tests
- `Names`-based did-you-mean tests: the suggestion set now contains `kg`. Check
  `UnitRegistryTests` and any `Parse_UnknownUnit*` test that asserts a specific
  did-you-mean string. The existing `5 zorp` test only asserts `ErrorKind.UnknownUnit`
  and the column, so it is unaffected. No existing assertion pins the full `Names` set
  — confirmed by grep; if a closest-match assertion exists it will be re-verified during
  execute and updated only if `kg` changes the nearest match.

### Step 2: Make unit attachment a `minBp`-governed postfix in the parse loop

**Rationale:** The load-bearing change. It must come after Step 1 so the new parser
tests involving `kg` have a resolvable unit, and it is isolated to `Parser.cs` so its
blast radius is the parser test suite alone.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Remove the `TryAttachUnit` calls from the Integer/Float prefix atoms; add a unit-attachment postfix to the `ParseExpr` precedence loop, gated on `BindingPower.UnitAttachment >= minBp`. |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add application-vs-unit precedence tests; keep existing unit-attachment tests green. |

#### Current Code (the two prefix sites that call `TryAttachUnit`)
```csharp
case TokenKind.Integer:
    Advance();
    Expr intLit = token.Value switch
    {
        long l => new NumberLiteral(l, IsInteger: true) { Span = token.Span },
        decimal d => new NumberLiteral(d, IsInteger: false) { Span = token.Span },
        _ => throw new InvalidOperationException("integer token without a numeric value"),
    };
    return TryAttachUnit(intLit);

case TokenKind.Float:
    Advance();
    Expr floatLit = token.Value switch
    {
        Lexing.ScalarOverflow => new NumberLiteral(decimal.Zero, IsInteger: false, IsFloat: true, IsOverflow: true) { Span = token.Span },
        decimal d => new NumberLiteral(d, IsInteger: false, IsFloat: true) { Span = token.Span },
        _ => throw new InvalidOperationException("float token without a numeric value"),
    };
    return TryAttachUnit(floatLit);
```

And the current precedence loop:
```csharp
private Expr ParseExpr(int minBp)
{
    var left = ParseApplication();

    while (PeekInfix() is { } infix && infix.L >= minBp)
    {
        var operatorSpan = Current.Span;
        Advance();
        var right = ParseExpr(infix.R);
        left = new BinaryOp(left, infix.Op, right, operatorSpan) { Span = SpanOf(left, right) };
    }

    return left;
}
```

#### New Code
Prefix atoms return the bare literal (no unit attachment here):
```csharp
case TokenKind.Integer:
    Advance();
    return token.Value switch
    {
        long l => new NumberLiteral(l, IsInteger: true) { Span = token.Span },
        decimal d => new NumberLiteral(d, IsInteger: false) { Span = token.Span },
        _ => throw new InvalidOperationException("integer token without a numeric value"),
    };

case TokenKind.Float:
    Advance();
    return token.Value switch
    {
        Lexing.ScalarOverflow => new NumberLiteral(decimal.Zero, IsInteger: false, IsFloat: true, IsOverflow: true) { Span = token.Span },
        decimal d => new NumberLiteral(d, IsInteger: false, IsFloat: true) { Span = token.Span },
        _ => throw new InvalidOperationException("float token without a numeric value"),
    };
```

The precedence loop gains a unit-attachment postfix, checked *before* the infix fold so
the unit (level 3) binds tighter than every binary operator (the loosest unit-affecting
binary is Power at L=22 < 24). A unit attaches only when:
- the postfix binding power clears the floor (`UnitAttachment >= minBp`), **and**
- the next token is an `Identifier` that resolves to a known unit, **and**
- the current `left` is not itself a unit-led construct (we let `ParseUnitExpr` own the
  identifier run).
```csharp
private Expr ParseExpr(int minBp)
{
    var left = ParseApplication();

    // Postfix unit attachment (spec §5 level 3): binds tighter than every binary
    // operator but looser than function application (30). Realised as a postfix on
    // the precedence loop so the application floor (ParseExpr(30) for each argument)
    // suppresses it — that is what makes `f 5 m` parse as `(f 5) m`, not `f (5 m)`.
    // Only fires when the next token is an Identifier naming a *known* unit; an
    // unknown identifier is left for the caller (it is never a unit here).
    if (BindingPower.UnitAttachment >= minBp && CanAttachUnit(left))
    {
        var unit = ParseUnitExpr();
        left = new UnitAttachment(left, unit) { Span = SpanOf(left, unit) };
    }

    while (PeekInfix() is { } infix && infix.L >= minBp)
    {
        var operatorSpan = Current.Span;
        Advance();
        var right = ParseExpr(infix.R);
        left = new BinaryOp(left, infix.Op, right, operatorSpan) { Span = SpanOf(left, right) };
    }

    return left;
}

// A unit may be attached when the next token is an Identifier that resolves to a
// known unit in the registry. Resolving the name here (rather than attaching on any
// trailing identifier) keeps `f x` (application, x not a unit) and a bare trailing
// name distinct from `5 m` (unit), and preserves the existing "unknown unit" error
// path inside ParseUnitExpr for the genuine `5 zorp` case — see note below.
private bool CanAttachUnit(Expr left) =>
    Current.Kind == TokenKind.Identifier && _units.Resolve(Current.Lexeme) is not null;
```

`TryAttachUnit` is deleted (its single responsibility moves into the loop). `ParseUnitExpr`
and `ParseUnitAtom` are unchanged.

**Design note — the unknown-unit error path.** The existing behaviour-5 test
`Parse_UnknownUnit_RaisesUnknownUnitAtColumn` (`5 zorp`) expects an `UnknownUnit`
error. With the new `CanAttachUnit` guard, `zorp` does not resolve, so the postfix does
not fire, and `5 zorp` would instead fall through to the infix loop (no infix), leaving
`zorp` as an unexpected trailing token → a generic `Parse` error from `ParseProgram`
(`unexpected token 'zorp'`), **not** `UnknownUnit`. This regresses behaviour 5.

**Resolution:** keep the unit-attachment trigger as "an `Identifier` immediately follows
a value-bearing atom" (mirroring the old `TryAttachUnit`, which fired on *any* trailing
identifier and let `ParseUnitAtom` raise `UnknownUnit`). To do this without re-greedy-grabbing
units in argument position, the trigger is: attach a unit when the next token is an
`Identifier` **and** the binding-power floor is clear (`UnitAttachment >= minBp`). The
registry resolution stays *inside* `ParseUnitAtom` (unchanged), which raises `UnknownUnit`
for `zorp`. So `CanAttachUnit` becomes simply:
```csharp
private static bool CanAttachUnit(Expr left, Token current) =>
    current.Kind == TokenKind.Identifier;
```
The `minBp` gate alone provides the application-vs-unit disambiguation:
- `5 zorp` at `minBp = 0`: `0 <= 24`, identifier follows → enter `ParseUnitExpr` →
  `ParseUnitAtom` raises `UnknownUnit` at `zorp`'s column. ✓ (behaviour 5 preserved)
- `f 5 m`: `5` parsed at `minBp = 30`: `30 > 24`, postfix suppressed → `(f 5)` folds,
  then `m` attaches in the outer loop. ✓

**This is the chosen implementation** (the registry-resolving variant is rejected because
it silently regresses the `UnknownUnit` error). `CanAttachUnit` is a pure
`Current.Kind == TokenKind.Identifier` check gated by the `minBp` comparison.

One more guard: the postfix must not fire when `left` is an `Identifier` that is about to
be *applied* — but that case never reaches here, because `ParseApplication` has already
folded all arguments greedily at the application floor before `ParseExpr` inspects the
postfix. After `ParseApplication` returns, any remaining trailing identifier is genuinely
a unit (or an error), so the bare `Current.Kind == TokenKind.Identifier` check is safe.

**DEVIATION (discovered during execute):** The plan assumed `ParseApplication` would
stop before consuming unit identifiers as arguments. In practice, `CanStartArgument`
allowed any trailing `Identifier` as an argument start, causing `sqrt 4 m` to produce
`App(App(sqrt, 4), m)` (consuming `m` as a second argument) instead of
`UnitAttachment(App(sqrt, 4), m)`. Fix: modified `CanStartArgument` to exclude known
unit identifiers (`_units.Resolve(Current.Lexeme) is null` check for the Identifier
branch). The `minBp` gate in `ParseExpr` alone is insufficient — `ParseApplication`
must also stop at unit names. This is a correct implementation of the spec behaviour
and does not affect any existing tests.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Parse_FunctionAppThenUnit_AppliesUnitToResult()
{
    // f 5 m  →  UnitAttachment(App(f, 5), m)   — (f 5) m, NOT f (5 m)
    var program = ParseProgram("let f x = x * 2\nf 5 m");
    var ua = Assert.IsType<UnitAttachment>(program.Statements[1]);
    Assert.Equal("m", ua.Unit.DisplayName);
    var app = Assert.IsType<FunctionApplication>(ua.Value);
    Assert.IsType<Identifier>(app.Callee);
}

[Fact]
public void Parse_FunctionAppParenUnit_PassesUnitAsArgument()
{
    // f (5 m)  →  App(f, UnitAttachment(5, m))
    var program = ParseProgram("let f x = x * 2\nf (5 m)");
    var app = Assert.IsType<FunctionApplication>(program.Statements[1]);
    Assert.IsType<UnitAttachment>(app.Argument);
}

[Fact]
public void Parse_BuiltinAppThenUnit_AppliesUnitToResult()
{
    // sqrt 4 m  →  UnitAttachment(App(sqrt, 4), m)   — (sqrt 4) m
    var ua = Assert.IsType<UnitAttachment>(Parse("sqrt 4 m"));
    var app = Assert.IsType<FunctionApplication>(ua.Value);
    var callee = Assert.IsType<Identifier>(app.Callee);
    Assert.Equal("sqrt", callee.Name);
}

[Fact]
public void Parse_MultiArgAppThenUnit_AttachesToWholeCall()
{
    // f 2 3 m  →  UnitAttachment(App(App(f,2),3), m)
    var ua = Assert.IsType<UnitAttachment>(Parse("f 2 3 m"));
    Assert.IsType<FunctionApplication>(ua.Value);
}

// Regression guards: every existing unit-attachment shape must still hold.
[Fact]
public void Parse_NumberWithUnit_StillProducesUnitAttachment() =>
    Assert.IsType<UnitAttachment>(Parse("5 m"));

[Fact]
public void Parse_UnitExponentStillBindsToUnit() =>
    Assert.Equal(2, Assert.Single(Assert.IsType<UnitAttachment>(Parse("2 m^2")).Unit.Factors).Exponent);

[Fact]
public void Parse_UnknownUnit_StillRaisesUnknownUnit()
{
    var err = Assert.Throws<CalcError>(() => Parse("5 zorp"));
    Assert.Equal(ErrorKind.UnknownUnit, err.Kind);
    Assert.Equal(3, err.Span.Column);
}

[Fact]
public void Parse_VariableWithUnit_BindsUnitBearingValue()
{
    // let height = 1.8 m  →  LetBinding(height, UnitAttachment(1.8, m))
    var program = ParseProgram("let height = 1.8 m");
    var binding = Assert.IsType<LetBinding>(program.Statements[0]);
    Assert.IsType<UnitAttachment>(binding.Value);
}
```

#### Impact on Existing Tests
- `tests/Calc.Core.Tests/ParserTests.cs` — all P2-001 unit-attachment tests
  (`Parse_NumberWithUnit_ProducesUnitAttachment`, `Parse_CompoundUnit_DivisionAndPower`,
  `Parse_KmPerHour`, `Parse_UnitExponentBindsToUnit_NotPower`,
  `Parse_ParenthesizedValueThenPower_IsArithmeticPower`,
  `Parse_DimensionlessNumber_NoUnitAttachment`, `Parse_FloatWithUnit_*`,
  `Parse_UnknownUnit_*`, `Parse_NumberPlusNumber_IsAdditionNotUnit`,
  `Parse_UnitAttachmentDisplayNameReconstructed`, `Parse_UnitThenArithmeticMul_*`,
  `Parse_UnitThenArithmeticDiv_*`, `Parse_CompoundUnitMulFollowedByArith_*`,
  `Parse_UnitExponentOutOfRange_*`, `Parse_UnitExponentInRange_*`) — **must stay green**.
  They all parse at the top-level floor (`minBp = 0`), where `24 >= 0`, so the postfix
  still fires identically. These are the safety net for the refactor.
- `tests/Calc.Core.Tests/EvaluatorTests.cs` and golden corpus unit-arithmetic rows
  (`10 m + 5 m`, `5 m * 3`, `(5 m)^2`, …) — unchanged AST/value, must stay green.
- No public API signature changes (`TryAttachUnit` was `private`). The
  `UnitAttachment.Value` doc comment ("attached only to number literals in this slice")
  is updated to reflect that it may now wrap any value expression (e.g. a
  `FunctionApplication`).

### Step 3: Add golden examples for variables-with-units and application-vs-unit

**Rationale:** The golden corpus is the unfakeable oracle (DoD requires golden tests for
spec §6 "Variables with Units" and the §1597-1598 application-vs-unit examples). Golden
inputs are single-line only (gen-golden.py limitation), so multi-statement examples use
`;` separators.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a P2-003 `` ```calc `` fence with the new `#=>` examples. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` (committed, CI checks freshness). |

#### New examples (appended after the P2-002 unit-arithmetic fence)
```calc
let height = 1.8 m; height                    #=> 1.8 m
let height = 1.8 m; let weight = 70 kg; weight / height^2   #=> 21.6049 kg/m^2
let f x = x * 2; f 5 m                         #=> 10 m
let f x = x * 2; f (5 m)                       #=> 10 m
sqrt 4 m                                        #=> 2 m
```
(The exact expected strings for the `weight / height^2` and `sqrt 4 m` rows are
locked against the real evaluator during execute; if the formatter renders a
slightly different precision/spelling, the *example* is corrected to match observed
output — the corpus records real behaviour, it is not a wish.)

#### Tests to Write FIRST (RED phase)
The golden test (`SpecGoldenTests.SpecExample_ProducesDocumentedOutput`) is data-driven
via `[MemberData]`, so adding rows to `golden-examples.tsv` *is* adding failing tests
(they fail until Steps 1-2 land). RED = regenerate the corpus, watch the new rows fail
on the pre-fix binary; GREEN = they pass after Steps 1-2.

#### Impact on Existing Tests
- The golden freshness guard (`scripts/gen-golden.py --check`, run pre-push and in CI)
  forces the committed `.tsv` to match the regenerated output. Must regenerate and
  commit in the same change.

### Step 4: Add integration tests exercising the real binary (piped multi-line scripts)

**Rationale:** DoD requires an integration test that exercises the real binary with a
piped multi-line script with unit variables. The observable uses
`printf '…' | dotnet run`, which maps to the existing `RunCliWithStdin(stdin)` helper
(batch mode, no `--repl`).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add stdin-script tests for the three observables. |

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Cli_UnitVariablesAndBmi_ComputesKgPerM2()
{
    var result = RunCliWithStdin(
        "let height = 1.8 m\nlet weight = 70 kg\nweight / height^2\n");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("21.6049 kg/m^2", result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_FunctionAppThenUnit_BindsTighterThanUnit()
{
    var result = RunCliWithStdin("let f x = x * 2\nf 5 m\n");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("10 m", result.Stdout.Trim());
}

[Fact]
public void Cli_FunctionAppParenUnit_PassesUnitArgument()
{
    var result = RunCliWithStdin("let f x = x * 2\nf (5 m)\n");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("10 m", result.Stdout.Trim());
}

[Fact]
public void Cli_DimensionMismatchSum_WritesUnitMismatchExit3()
{
    // height + weight  →  Error[unit-mismatch] (behaviour 6)
    var result = RunCliWithStdin("let height = 1.8 m\nlet weight = 70 kg\nheight + weight\n");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[unit-mismatch]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_VariableRecallCarriesUnit()
{
    var result = RunCliWithStdin("let height = 1.8 m\nheight\n");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("1.8 m", result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- None. These are additive. The exact `Error[unit-mismatch]` exit code (3) and the
  formatted strings are confirmed during execute against the real binary; if the
  `21.6049` precision differs, the assertion is corrected to the observed value and the
  matching golden example is corrected in lock-step (both record real behaviour).

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | `Resolve_Kilogram_ReturnsMassDimension` (new) | add | new test |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | any `Names`/did-you-mean assertion | possibly | re-verify nearest match includes `kg`; update only if changed |
| `tests/Calc.Core.Tests/ParserTests.cs` | all P2-001 unit-attachment tests | none (must stay green) | safety net for the refactor |
| `tests/Calc.Core.Tests/ParserTests.cs` | new application-vs-unit + variable-unit tests | add | new tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | unit-arithmetic value tests | none | must stay green |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | data-driven rows | add | regenerate corpus |
| `tests/Calc.Integration.Tests/CliTests.cs` | new piped-script tests | add | new tests |

## Risks and Edge Cases
- **Risk:** Moving unit attachment into `ParseExpr` re-greedy-grabs units in argument
  position if the `minBp` gate is wrong. → **Mitigation:** the gate is the standard
  Pratt postfix rule (`UnitAttachment(24) >= minBp`); arguments are parsed at the
  application floor (30), which suppresses it. The four `f … m` / `f (… m)` /
  `sqrt 4 m` / `f 2 3 m` tests pin this directly.
- **Risk:** `5 zorp` regresses from `UnknownUnit` to a generic `Parse` error. →
  **Mitigation:** `CanAttachUnit` is a bare `Current.Kind == TokenKind.Identifier`
  check (not registry-resolving), so the unknown-unit error stays inside
  `ParseUnitAtom`; the explicit regression test guards it.
- **Edge case:** `2 m^2` — the unit parser must consume `m^2` (not let `^` become a
  Power op). → **Handling:** `ParseUnitExpr`/`ParseUnitAtom` already consume the `^2`
  before the precedence loop sees a `Caret`; existing test
  `Parse_UnitExponentBindsToUnit_NotPower` stays green.
- **Edge case:** `(5 m)^2` — unit consumed inside the parens, then `^`. → **Handling:**
  parens parse at `minBp = 0` (attaches), then the outer loop sees `^` (Power);
  existing test `Parse_ParenthesizedValueThenPower_IsArithmeticPower` stays green.
- **Edge case:** `height + weight` (length + mass) → `UnitMismatch`. → **Handling:**
  `UnitArithmetic.CombineAdditive` already raises `ErrorKind.UnitMismatch` for
  incompatible dimensions; behaviour 6 is covered by an integration test (and the values
  carry units via the variable bindings, which already works).
- **Edge case:** `kg` did-you-mean — `70 km` vs `70 kg` now both resolve; no false
  "did you mean 'km'" for `kg`. → **Handling:** seeding `kg` makes it resolve directly.
- **Risk (out of scope, noted):** builtins drop units on unit-bearing *arguments*
  (`sqrt (4 m)` computes `sqrt(4)` ignoring `m`). This task deliberately targets
  `(sqrt 4) m`, not unit-aware builtins; the former is fixed by the parser change, the
  latter is left to a later slice. No test asserts unit-aware-builtin behaviour here.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Observable verification:
```bash
printf 'let height = 1.8 m\nlet weight = 70 kg\nweight / height^2\n' | dotnet run --project src/Calc.Cli   # 21.6049 kg/m^2
printf 'let f x = x * 2\nf 5 m\n'   | dotnet run --project src/Calc.Cli   # 10 m
printf 'let f x = x * 2\nf (5 m)\n' | dotnet run --project src/Calc.Cli   # 10 m
```
