# Implementation Plan: P2-011

## Overview
Add `withUnit UNIT VALUE` as a syntactically special prefix form that stamps a unit
onto a dimensionless scalar without converting its magnitude, raising
`already-has-unit` when the value already carries a unit and `unknown-unit` on a bad
unit argument. This closes the `custom_units` capability for Phase 2.

## Task Details
- **ID:** P2-011
- **Title:** withUnit for dimensionless values
- **Phase:** P2: Units and Conversion
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-010 | Custom unit definitions (`unit NAME = …`) | done |

All dependencies are `done`; planning may proceed.

## Key Architectural Decisions

1. **`withUnit` is a soft keyword, NOT a reserved word.** The spec's reserved-words
   list (§1576) does not include `withUnit`, and §2392-2397 explicitly frames
   `withUnit` "as a function (not annotation syntax)". So I will NOT add it to
   `ReservedWords.All`. It is recognized by lexeme (`Current.Lexeme == "withUnit"`)
   at the prefix position in the parser — exactly mirroring how the `unit` soft
   keyword is recognized by lexeme at statement position (`Parser.ParseStatement`).
   This keeps the value namespace open (a user could still bind another name) while
   giving `withUnit` its special parse, since the special form is detected before the
   bare-identifier fallthrough.

2. **First argument parses as a `UnitExpr`, reusing `ParseUnitExpr()`** — the same
   parser used for the RHS of `=>` and `unit NAME = …`. This resolves every atom
   against the registry at parse time, so an unknown unit (`withUnit zorp 5`) raises
   `ErrorKind.UnknownUnit` from `ParseUnitAtom` for free (behavior 5), with the same
   did-you-mean hint the rest of the unit surface gives.

3. **Second argument parses as a normal value expression at the Application floor.**
   `withUnit K 20.1` → arg2 is `20.1`; `withUnit m (5 kg)` → arg2 is the
   parenthesised `(5 kg)`. Parsing arg2 with `ParseExpr(BindingPower.Application)`
   stops it before any trailing infix operator, matching the function-application
   binding the spec grammar implies (`withunit_expr = 'withUnit' unit_expr expr`).

4. **New AST node `WithUnit(UnitExpr Unit, Expr Value)`** in `Calc.Core/Ast`. A
   dedicated node (not a `FunctionApplication`) is required because arg1 is a
   `UnitExpr`, which is not a value-producing expression. This matches the existing
   pattern where `UnitConversion` and `UnitAttachment` carry a `UnitExpr` child.

5. **Evaluation reuses `BuildUnitDimension` + `NormalizeDisplayName`.** The dimension
   is folded from the `UnitExpr` exactly as unit attachment does, then
   `_units.NormalizeDisplayName(dim)` is consulted so that `kg*m/s^2` (dimension
   {L:1,M:1,T:-2,Scale:1}) displays as the canonical `N` (observable bullet 2). This
   is the same normalization the arithmetic path already applies
   (`UnitArithmetic.CombineMultiplicative`, line 154). For `K` the dimension already
   has DisplayName `K` and `NormalizeDisplayName` returns null (no derived match), so
   it stays `K`.

6. **`already-has-unit` is a new `ErrorKind` (`AlreadyHasUnit`).** It kebab-cases to
   `already-has-unit` automatically via `ErrorFormatter.KindToken`, and maps to exit
   3 via the existing `Program.cs` rule (any non-`Parse` kind → 3) — no CLI change
   needed. The message is built verbatim from the spec: `value already has unit
   '{existing}'; cannot attach '{attaching}'`.

7. **Magnitude is unchanged (assert, not convert).** Evaluation does `value with {
   Unit = dimension }` — identical to `UnitAttachment`, which already preserves the
   magnitude. No scale arithmetic is applied (spec §1670, behavior 4).

8. **Scalar-only this slice.** Vectors (`withUnit kPa [101.3, 101.2]`) are out of
   scope (deferred to P3 collections, per task scope). The value may be any
   `CalcValue`; the guard only rejects already-united values. Non-numeric values
   (boolean/string/complex/NaN) are out of the task's enumerated behaviors; they
   carry no unit, so `withUnit K true` would currently attach a unit to a boolean.
   To avoid an ill-typed value I add a type guard rejecting non-numeric targets with
   `ErrorKind.Type` (decision documented under Risks); this keeps the value model
   sound without expanding scope.

## Implementation Steps

Steps are ordered smallest-blast-radius first: the error kind and AST node are pure
additions with no behavior change, then the parser gains recognition, then the
evaluator gains the dispatch arm, then surface (help) and the test corpus.

### Step 1: Add the `AlreadyHasUnit` error kind

**Rationale:** A leaf enum addition with zero call-site impact; everything downstream
(formatter kebab-casing, CLI exit-code mapping) already handles any new kind
generically. Doing it first lets later steps reference the kind.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add `AlreadyHasUnit` member with XML doc |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Assert `AlreadyHasUnit` → `already-has-unit` |

#### Current Code
```csharp
    /// <summary>A <c>unit</c> statement appearing inside a function body; <c>unit</c>
    /// is top-level only (spec §1630-1632). Renders as <c>unit-in-function-body</c>.</summary>
    UnitInFunctionBody,
}
```

#### New Code
```csharp
    /// <summary>A <c>unit</c> statement appearing inside a function body; <c>unit</c>
    /// is top-level only (spec §1630-1632). Renders as <c>unit-in-function-body</c>.</summary>
    UnitInFunctionBody,

    /// <summary>A <c>withUnit</c> applied to a value that already carries a unit
    /// (spec §417-422, §1668). Renders as <c>already-has-unit</c>.</summary>
    AlreadyHasUnit,
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData(ErrorKind.AlreadyHasUnit, "already-has-unit")]
public void KindToken_AlreadyHasUnit_RendersKebabCase(ErrorKind kind, string expected) =>
    Assert.Equal(expected, ErrorFormatter.KindToken(kind));
```
(Add the InlineData row to the existing `KindToken` theory if one exists; otherwise
add this theory. Verify against `ErrorFormatterTests.cs` shape during execution.)

#### Impact on Existing Tests
- No existing tests affected — enum additions are backward-compatible.

### Step 2: Add the `WithUnit` AST node

**Rationale:** A pure new record with no existing references; needed before the
parser can produce it and the evaluator can dispatch on it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/WithUnit.cs` | create | New sealed record AST node |

#### New Code
```csharp
namespace Calc.Core.Ast;

/// <summary>
/// The <c>withUnit UNIT VALUE</c> special form (spec §1663-1671): stamps
/// <see cref="Unit"/> onto the dimensionless <see cref="Value"/> with no magnitude
/// change (it asserts the value is already in that unit, it does not convert).
/// Syntactically special: the first argument is parsed as a <see cref="UnitExpr"/>
/// (like the RHS of <c>=&gt;</c>), not as a value/variable lookup, so
/// <c>withUnit K 20.1</c> reads <c>K</c> as kelvin, not an identifier.
/// </summary>
/// <param name="Unit">The parsed unit expression to attach.</param>
/// <param name="Value">The (expected dimensionless) value expression.</param>
public sealed record WithUnit(UnitExpr Unit, Expr Value) : Expr;
```

#### Impact on Existing Tests
- No existing tests affected.

### Step 3: Recognize `withUnit` in the parser

**Rationale:** Produces the node the evaluator will consume. Recognition lives in
`ParsePrefix` (by lexeme), so it composes with the existing application/precedence
machinery and the bare-identifier fallthrough never sees `withUnit`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Add `WithUnitKeyword` const; intercept it in `ParsePrefix` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add `WithUnit` parse tests |

#### Current Code (the `Identifier` arm of `ParsePrefix`)
```csharp
            case TokenKind.Identifier:
                Advance();
                return new Identifier(token.Lexeme) { Span = token.Span };
```

#### New Code
```csharp
            case TokenKind.Identifier:
                // `withUnit` is a soft keyword (lexes as Identifier). In prefix
                // position it introduces the unit-stamping special form: arg1 is a
                // unit expression (resolved against the registry now → UnknownUnit on
                // a bad unit), arg2 is an ordinary value expression. Spec §1663-1671.
                if (token.Lexeme == WithUnitKeyword)
                {
                    return ParseWithUnit();
                }

                Advance();
                return new Identifier(token.Lexeme) { Span = token.Span };
```

Add the keyword constant near `UnitKeyword`:
```csharp
    // The soft keyword string for the `withUnit` special form (lexes as Identifier).
    private const string WithUnitKeyword = "withUnit";
```

Add the parse method (modelled on `ParseUnitDefinition` / the `=>` branch):
```csharp
    // withunit_expr = 'withUnit' unit_expr expr   (spec §2158, syntactically special)
    // arg1 parses as a UnitExpr (same parser as the RHS of '=>'); arg2 parses as an
    // ordinary value expression at the Application floor so a trailing infix operator
    // is NOT swallowed into the value (mirrors function-argument binding).
    private Expr ParseWithUnit()
    {
        var keyword = Advance(); // consume the 'withUnit' soft keyword
        var unit = ParseUnitExpr();             // resolves atoms → UnknownUnit on bad unit
        var value = ParseExpr(BindingPower.Application);
        return new WithUnit(unit, value) { Span = SpanOf(keyword.Span, value) };
    }
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Parse_WithUnit_ScalarArgument_ProducesWithUnitNode()
{
    var wu = Assert.IsType<WithUnit>(Parse("withUnit K 20.1"));
    Assert.Equal("K", wu.Unit.DisplayName);
    var lit = Assert.IsType<NumberLiteral>(wu.Value);
    Assert.Equal(20.1m, lit.Value);
}

[Fact]
public void Parse_WithUnit_CompoundUnitArgument_ParsesUnitExpr()
{
    var wu = Assert.IsType<WithUnit>(Parse("withUnit kg*m/s^2 5"));
    Assert.Equal("kg*m/s^2", wu.Unit.DisplayName);
    Assert.IsType<NumberLiteral>(wu.Value);
}

[Fact]
public void Parse_WithUnit_ParenthesisedValue_ParsesInnerExpr()
{
    // withUnit m (5 kg): value is the parenthesised UnitAttachment.
    var wu = Assert.IsType<WithUnit>(Parse("withUnit m (5 kg)"));
    Assert.Equal("m", wu.Unit.DisplayName);
    Assert.IsType<UnitAttachment>(wu.Value);
}

[Fact]
public void Parse_WithUnit_UnknownUnit_RaisesUnknownUnit()
{
    var err = Assert.Throws<CalcError>(() => Parse("withUnit zorp 5"));
    Assert.Equal(ErrorKind.UnknownUnit, err.Kind);
}
```

#### Impact on Existing Tests
- No existing tests affected — `withUnit` was previously an undefined identifier
  (`withUnit K 20.1` would have parsed `withUnit` as a function applied to `K` then
  raised `UnknownUnit` on `K` as a unit-argument or `Undefined` on `withUnit`); no
  current test exercises a `withUnit` input. Verified by grep: no `withUnit`
  references exist in `src/` or `tests/`.

### Step 4: Evaluate `WithUnit`

**Rationale:** The behavioral core. Depends on the node (Step 2) and error kind
(Step 1). Adds one switch arm in `Evaluate` plus a helper, reusing
`BuildUnitDimension` and `NormalizeDisplayName`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `WithUnit` switch arm + `EvaluateWithUnit` helper |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add `withUnit` eval + error tests |

#### Current Code (the `Evaluate` switch, around the unit arms)
```csharp
        UnitAttachment ua => EvaluateUnitAttachment(ua, env),
        UnitConversion uc => EvaluateUnitConversion(uc, env),
```

#### New Code
```csharp
        UnitAttachment ua => EvaluateUnitAttachment(ua, env),
        UnitConversion uc => EvaluateUnitConversion(uc, env),
        WithUnit wu => EvaluateWithUnit(wu, env),
```

New helper (placed beside `EvaluateUnitAttachment`):
```csharp
    // Stamp a unit onto a dimensionless value WITHOUT converting its magnitude
    // (spec §1663-1671). Steps:
    //   1. Evaluate the value argument.
    //   2. Reject a value that already carries a unit → AlreadyHasUnit (spec §417-422).
    //   3. Reject a non-numeric value (boolean/string/complex/NaN) → Type: a unit on a
    //      non-number is ill-typed; vectors are deferred to P3.
    //   4. Build the dimension from the UnitExpr and prefer a canonical derived-unit
    //      name (kg*m/s^2 → N) via NormalizeDisplayName, else the verbatim spelling.
    //   5. Attach with no magnitude change.
    private CalcValue EvaluateWithUnit(WithUnit node, Environment env)
    {
        var value = Evaluate(node.Value, env);

        if (value.Unit is { } existing)
        {
            throw new CalcError(
                ErrorKind.AlreadyHasUnit,
                node.Unit.Span,
                $"value already has unit '{existing.DisplayName}'; cannot attach '{node.Unit.DisplayName}'",
                hint: "withUnit stamps a unit onto a dimensionless value; this value already has one");
        }

        if (value is BooleanValue or StringValue or ComplexValue or NaNValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.Unit.Span,
                "withUnit can only attach a unit to a number",
                hint: "the value passed to withUnit must be a dimensionless number");
        }

        var dimension = BuildUnitDimension(node.Unit);
        var displayName = _units.NormalizeDisplayName(dimension) ?? dimension.DisplayName;
        return value with { Unit = dimension with { DisplayName = displayName } };
    }
```

Note: the `WithUnit` arm must also be added to whatever exhaustiveness the switch
expects — but since `Evaluate` already has a trailing `_ =>` programmer-bug arm and
explicit unreachable arms for `UnitExpr`/`UnitDefinition`/etc., the new arm slots in
cleanly with no further change.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("withUnit K 20.1", "20.1 K")]            // magnitude unchanged, K stays K
[InlineData("withUnit kg*m/s^2 5", "5 N")]           // compound normalizes to N
[InlineData("withUnit m 5", "5 m")]                  // integer magnitude preserved
public void Eval_WithUnit_AttachesUnitNoConversion(string src, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(src)));

[Fact]
public void Eval_WithUnit_AlreadyHasUnit_RaisesError()
{
    var err = Assert.Throws<CalcError>(() => Evaluate("withUnit m (5 kg)"));
    Assert.Equal(ErrorKind.AlreadyHasUnit, err.Kind);
    Assert.Equal("value already has unit 'kg'; cannot attach 'm'", err.Message);
}

[Fact]
public void Eval_WithUnit_DoesNotConvertMagnitude()
{
    // 20.1 stays 20.1 — withUnit asserts, it does not convert (spec §1670).
    var v = Evaluate("withUnit K 20.1");
    Assert.Equal("20.1 K", ValueFormatter.Format(v));
}

[Fact]
public void Eval_WithUnit_UnitShadowingCarriesUnitForward()
{
    // let temp = withUnit K temp where temp was dimensionless (behavior 6).
    Assert.Equal("300 K", Interpreter.Run("let temp = 300; let temp = withUnit K temp; temp"));
}

[Fact]
public void Eval_WithUnit_NonNumericValue_RaisesType()
{
    var err = Assert.Throws<CalcError>(() => Evaluate("withUnit m true"));
    Assert.Equal(ErrorKind.Type, err.Kind);
}
```

#### Impact on Existing Tests
- No existing tests affected. The `Evaluate`/`Interpreter.Run` helpers already share
  a registry where needed (`Interpreter.Run` constructs one `UnitRegistry` shared by
  parser and evaluator), so the shadowing test resolves correctly.

### Step 5: Update help text (completeness contract)

**Rationale:** Surface step — the feature must be documented where the existing
custom-units paragraph lives. Pure text; no behavior impact.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add a `withUnit` line to the custom-units help block |

#### Current Code
```csharp
    Custom units: define your own with `unit NAME = [coefficient] <unit-expr>` at the
    top level (e.g. `unit min2 = 60 s`, `unit myforce = kg*m/s^2`). User units then work
    in arithmetic and '=>' conversions. Definitions are top-level only (not inside a
    function body) and cannot redefine a built-in unit or an existing user unit.
```

#### New Code
```csharp
    Custom units: define your own with `unit NAME = [coefficient] <unit-expr>` at the
    top level (e.g. `unit min2 = 60 s`, `unit myforce = kg*m/s^2`). User units then work
    in arithmetic and '=>' conversions. Definitions are top-level only (not inside a
    function body) and cannot redefine a built-in unit or an existing user unit.

    Attach a unit to a dimensionless value with `withUnit <unit> <value>` (e.g.
    `withUnit K 20.1` prints 20.1 K, `withUnit kg*m/s^2 5` prints 5 N). withUnit
    asserts the value is already in that unit — it does NOT convert the magnitude.
    Attaching a unit to a value that already has one is an error (exit 3).
```

#### Impact on Existing Tests
- A help-text integration test, if it asserts on exact content, may need updating.
  Verified: `CliTests` asserts `--help` exits 0 and contains substrings; check for a
  brittle full-text assertion during execution and extend it if present (grep showed
  only substring/exit-code assertions, so this is low-risk).

### Step 6: Golden corpus + integration test

**Rationale:** Locks the observable behavior into the unfakeable oracle and exercises
the real binary (DoD). Done last so the success cases are already implemented.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `## withUnit (spec §6) — P2-011` `calc` fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add `withUnit` success + already-has-unit error tests |

#### Golden examples to add (`docs/golden/examples.md`)
```markdown
## withUnit — attach a unit to a dimensionless value (spec §6) — P2-011

`withUnit <unit> <value>` stamps a unit onto a dimensionless number without
converting the magnitude. Compound units normalize to their named derived unit.

```calc
withUnit K 20.1        #=> 20.1 K
withUnit kg*m/s^2 5    #=> 5 N
withUnit m 5           #=> 5 m
```
```
Note: the already-has-unit error case is NOT a golden example — the golden seam
(`CalcRunner.Evaluate` → `Interpreter.Run`) throws on error and cannot encode an
error string. The error is covered by the integration test below (exit 3 + message).

#### Integration tests to add (`CliTests.cs`)
```csharp
[Theory]
[InlineData("withUnit K 20.1", "20.1 K")]
[InlineData("withUnit kg*m/s^2 5", "5 N")]
public void Cli_WithUnit_AttachesUnitExit0(string expression, string expected)
{
    var result = RunCli("-e", expression);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_WithUnit_AlreadyHasUnit_WritesStderrExit3()
{
    var result = RunCli("-e", "withUnit m (5 kg)");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[already-has-unit]", result.Stderr);
    Assert.Contains("value already has unit 'kg'; cannot attach 'm'", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- The golden corpus regeneration adds three new rows; the freshness check
  (`gen-golden.py --check`, run in pre-push/CI) will pass once regenerated and
  committed. No existing golden rows change.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | `KindToken_*` | extend | Add `already-has-unit` case |
| `tests/Calc.Core.Tests/ParserTests.cs` | new `Parse_WithUnit_*` | add | Four new parser tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new `Eval_WithUnit_*` | add | Six new evaluator tests |
| `tests/Calc.Integration.Tests/CliTests.cs` | new `Cli_WithUnit_*` | add | Two new integration tests; possibly extend help-text test |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | corpus | regenerate | Three new rows via gen-golden.py |
| — | (no existing test breaks) | none | — |

## Risks and Edge Cases

- **Risk: `withUnit` shadowed by a user binding.** Since `withUnit` is detected by
  lexeme in `ParsePrefix`, a statement like `let withUnit = 5` would bind the name in
  the value namespace, but any subsequent `withUnit X Y` still parses as the special
  form (recognition is purely syntactic). → **Mitigation:** This matches the spec's
  "function, not keyword" stance and is acceptable; `withUnit` as a bare reference
  (`withUnit + 1`) would try to parse a unit expr after it and fail with a parse/
  unknown-unit error — an acceptable, rare edge. Documented here; no code guard added
  (keeping the value namespace open per spec §1576).

- **Edge case: compound-unit scale ≠ 1 must NOT normalize.** `withUnit km*m/s^2 5`
  would have Scale 1000, so `NormalizeDisplayName` (exact-scale match) returns null
  and the verbatim `km*m/s^2` spelling is kept — correct, and already guarded by the
  registry's `dim.Scale == derived.Scale` check. → **Handling:** Covered by reusing
  `NormalizeDisplayName` unchanged; an evaluator test could assert this but is not
  required by the task.

- **Edge case: `withUnit K 20.1` must keep `K`, not normalize.** `K` is a base unit
  (not in `Derived`), so `NormalizeDisplayName` returns null and the verbatim `K`
  spelling (from `BuildUnitDimension`'s single-factor path) is kept. → **Handling:**
  Covered by the `??` fallback to `dimension.DisplayName`.

- **Edge case: non-numeric value.** `withUnit m true` — a unit on a boolean is
  ill-typed. Not in the task's enumerated behaviors, but the value model must stay
  sound. → **Handling:** Type guard raises `ErrorKind.Type` (decision 8). Documented
  as an out-of-enumerated-behavior safety guard, not scope creep.

- **Edge case: unknown unit anchors at the unit atom.** `withUnit zorp 5` → the
  `UnknownUnit` error is raised by `ParseUnitAtom` at `zorp`'s column, with a
  did-you-mean hint — consistent with `5 zorp` and `10 zorp => m`. → **Handling:**
  Free from reusing `ParseUnitExpr`.

- **Risk: registry sharing for the shadowing case.** Behavior 6
  (`let temp = withUnit K temp`) must resolve through one pipeline. `Interpreter.Run`
  already shares a single `UnitRegistry` between parser and evaluator, so the
  integration/`Interpreter.Run` tests are authoritative for shadowing. The standalone
  `Evaluate` helper (fresh registries) is fine for built-in-unit cases. → **Mitigation:**
  Use `Interpreter.Run` for the shadowing test (Step 4).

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
dotnet run --project src/Calc.Cli -- -e "withUnit K 20.1"       # prints: 20.1 K
dotnet run --project src/Calc.Cli -- -e "withUnit kg*m/s^2 5"   # prints: 5 N
dotnet run --project src/Calc.Cli -- -e "withUnit m (5 kg)"     # prints the
  # already-has-unit error to stderr and exits 3:
  # Error[already-has-unit] ... value already has unit 'kg'; cannot attach 'm'
```
