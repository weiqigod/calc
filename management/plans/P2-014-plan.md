# Implementation Plan: P2-014

## Overview
Allow an arbitrary constant-foldable value expression (e.g. `(2*pi/60)`, `2*3`) as the
leading coefficient of a `unit NAME = [coefficient] <unit-expr>` definition, instead of
only a bare numeric literal. The coefficient is parsed as an `Expr` (not folded in the
parser, which has no evaluator) and folded to a real scale in `Evaluator.RegisterUserUnit`,
reusing the evaluator's arithmetic, constant lookup (`pi`/`e`/`tau`/`phi`), and
division-by-zero/overflow/type-error handling.

## Deviations (found during /execute)

- **Step 3 test expected value fixed:** `Evaluate_ExprCoefficient_Consistent`'s expected
  strings were `"6 m"`; the actual (and correct, pre-existing) output is `"6.0 m"`. The
  `=>` conversion operator (`EvaluateUnitConversion`, `Evaluator.cs`) unconditionally
  returns `new ScalarValue(magnitude, IsFloat: true)` for every conversion, integer or
  not — this is existing behavior unrelated to P2-014 (the same pattern already holds
  for `"10 myforce => N"` → `"10.0 N"` in `Evaluate_CompoundUserUnit_ConvertsToDerived`).
  Small correction: updated both `[InlineData]` expected values to `"6.0 m"`.

## Task Details
- **ID:** P2-014
- **Title:** Allow general expressions as the coefficient in custom unit definitions
- **Phase:** P2: Units and Conversion
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-010 | Custom unit definitions | done |

## Architectural Decision

**Chosen: defer coefficient evaluation to eval time.** `UnitDefinition.Coefficient` changes
from `decimal` to `Expr`. The parser parses (but does not fold) the coefficient; the
numeric fold happens in `Evaluator.RegisterUserUnit` against `Environment.Empty`.

Key findings that drive this (see full exploration trail in the agent research that
produced this plan):
- A `unit` definition is registered **twice**: once eagerly at parse time
  (`Parser.ParseUnitDefinition` → `_units.RegisterUnit`, so later statements in the same
  parse can resolve the name), and once at eval time (`Evaluator.RegisterUserUnit`, which
  runs before the unit is ever used and **overwrites** the parse-time entry). This means
  only the *dimension exponents* need to be correct at parse time; the numeric *scale* is
  a throwaway placeholder at parse time and is always finalized at eval time before use.
- `Evaluator` already depends on `Parsing` (`Evaluator.cs` has `using Calc.Core.Parsing;`).
  `Parser.cs` has no dependency on `Evaluation`. Making the parser fold arbitrary
  expressions (arithmetic + `pi`/`e`/`tau`/`phi` + div-by-zero + overflow handling) would
  either duplicate all of that logic in the parser, or invert the module dependency by
  having the parser call into the evaluator. Both are worse than deferring the fold.
- `pi`, `e`, `tau`, `phi` (`src/Calc.Core/Functions/Constants.cs`) are **not** parse-time
  constants — they resolve at eval time via a fallback in `Evaluator.ResolveName`
  (`Constants.Lookup(id.Name)`, checked after `Environment.TryLookup` misses). A
  parser-side fold could not special-case them without duplicating `Constants.cs`.
- **Can the coefficient reference `let`-bound variables from earlier in the script?**
  No. Spec §6 "Custom Units" (`calc-unified-spec.md` lines 379-395) lists the unit-def
  rules (no built-in/user redefinition, separate namespace, SI prefixes, offset units) and
  says nothing about variables; its own example (`unit rpm = (2*pi/60) rad/s`) uses only
  the built-in constant `pi`. The task itself says "constant-foldable." Therefore
  `RegisterUserUnit` evaluates the coefficient against `Environment.Empty` — via the
  `Constants.Lookup` fallback this still resolves `pi`/`e`/`tau`/`phi`, but intentionally
  excludes user `let` bindings, keeping the fold deterministic regardless of what
  bindings are in scope when the definition runs.

**Rejected alternatives:**
- *Parser-embedded constant fold* — re-implements arithmetic/constants/div-by-zero/overflow
  handling a second time in the parser; exactly "full expression evaluation," which is not
  a parser's job.
- *Defer registration entirely to eval time* (drop parse-time registration) — would break
  `ParseUnitAtom` name resolution for a second `unit` definition later in the same parse
  that references the first (unnecessary breakage, since dimension exponents don't need
  the coefficient at all).

## Delimiting Strategy (the crux)

**(a) Is a coefficient present?** A bare unit RHS always begins with an `Identifier` (a
unit name, e.g. `kg*m/s^2`). A coefficient value-expression begins with a number or `(`.
So the parser now parses a coefficient **iff** `Current.Kind is Integer or Float or
LParen` (previously: `Integer or Float` only). This one-token broadening:
- Covers all four required behaviors: `(2*pi/60) rad/s` (LParen), `0.1047197551 rad/s`
  (Float, unchanged), `2*3 m` (Integer, `*3` folds via ordinary infix parsing), `(1/0) s`
  (LParen; errors at eval, not parse).
- Covers `(-1) m`, `(3+4i) rad/s` for free (both parenthesized).
- Leaves `unit N = kg*m/s^2` unchanged (starts with `Identifier` → no coefficient parsed).
- A bare identifier coefficient (e.g. `unit x = pi rad`, no parens) is *not* covered by
  this gate and is treated as a unit expression → `ErrorKind.UnknownUnit` ("unknown unit
  'pi'"). None of the four required behaviors need this, and it fails cleanly (a
  `CalcError`, not a crash), so it is out of scope.

**(b) Where does the coefficient stop and the unit expression begin?** No single
binding-power floor works: postfix unit attachment (`BindingPower.UnitAttachment = 24`)
binds *tighter* than every arithmetic operator (Power 22, Multiplicative 18, Additive 16),
so folding `2*pi/60` needs floors ≤18, but at any floor ≤24 a trailing `rad`/`m` would be
swallowed into the coefficient by the same postfix-attachment branch that lets
`5 kg` parse as a unit-bearing *value* elsewhere. The fix is a parser mode flag,
`_inUnitCoefficient`, that suppresses the postfix unit-attachment branch while parsing the
coefficient sub-expression — mirroring the existing save/restore idiom used for
`_inComprehensionSource` / `_inUnderscoreLambdaBody`. With the flag set, `ParseExpr(0)`
folds all arithmetic (parens, `*`, `/`, unary `-`, etc.) but stops at a bare trailing
`Identifier`, which becomes the start of `ParseUnitExpr`.

Traced:
- `(2*pi/60) rad/s`: `ParseExpr(0)` parses the grouped `(2*pi/60)`; postfix attachment is
  suppressed so `rad` is left as the next token → `ParseUnitExpr` reads `rad/s`. Matches.
- `2*3 m`: `2`, postfix suppressed, infix `*` → `3`, postfix suppressed, `m` (Identifier)
  stops the expression → coefficient `2*3`; `ParseUnitExpr` reads `m`. This is consistent
  with the already-correct value-expression parse of `2*3 m` (verified against the built
  binary: `2*3 m` → `6 m`, because when the flag is *not* set, `3 m` attaches at floor 24
  before the outer `*`).
- `60 s`: unchanged, `60` then `s`.
- Nonsensical `(5 m) s`: inside the parens, the flag suppresses the inner attachment, so
  after `5` the parser expects `)` but sees `m` → `CalcError(Parse, "expected ')'")`. Errors
  cleanly, no crash.

## Current-Failure Confirmation (verified against the built binary)

```
$ dotnet run --project src/Calc.Cli -- -e "unit rpm = (2*pi/60) rad/s; 60 rpm => rad/s"
Exit code 2
Error[parse] at col 12: expected a unit name
  unit rpm = (2*pi/60) rad/s; 60 rpm => rad/s
             ^
```//
(The task text says "col 13"; the actual column for this exact one-space observable is
**col 12** — the spec's own §6 line uses two spaces after `rpm`, which would shift the
column by one. The substantive point — failure anchored at the `(` — matches.)

Golden-value derivation, verified against the built binary:
```
$ dotnet run --project src/Calc.Cli -- -e "60 * (2*pi/60)"
6.28318530718
$ dotnet run --project src/Calc.Cli -- -e "unit rpm2 = 0.1047197551 rad/s; 60 rpm2 => rad/s"
6.283185306 rad/s
```
So `unit rpm = (2*pi/60) rad/s; 60 rpm => rad/s` must produce **`6.28318530718 rad/s`**
once this task is implemented (the ` rad/s` suffix format matches the control example's
conversion output format).

## Implementation Steps

### Step 1: AST — widen `UnitDefinition.Coefficient` from `decimal` to `Expr`
**Rationale:** Smallest, most upstream change; deliberately breaks compilation at exactly
the two known call sites (`Parser.cs`, `Evaluator.cs`) plus the one test assertion, giving
a compiler-verified checklist for the rest of the steps.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `src/Calc.Core/Ast/UnitDefinition.cs` | modify | `Coefficient` type `decimal` → `Expr` |

#### Current Code
```csharp
/// <param name="Coefficient">The leading scalar coefficient (1 when absent).</param>
/// <param name="Definition">The compound unit expression on the right-hand side.</param>
public sealed record UnitDefinition(
    string Name,
    decimal Coefficient,
    UnitExpr Definition) : Expr;
```

#### New Code
```csharp
/// <param name="Coefficient">
/// The constant-foldable coefficient expression (the literal <c>1</c> when absent).
/// Parsed but not folded — <c>Evaluator.RegisterUserUnit</c> evaluates it against an
/// empty environment to produce the real scale factor at registration time.
/// </param>
/// <param name="Definition">The compound unit expression on the right-hand side.</param>
public sealed record UnitDefinition(
    string Name,
    Expr Coefficient,
    UnitExpr Definition) : Expr;
```

#### Tests to Write FIRST (RED phase)
Compile-breaking assertion (fixed in this step so the solution builds again):

`tests/Calc.Core.Tests/ParserTests.cs` (existing `ParseUnitDefinition_ScalarTimesUnit_ProducesNode`, ~line 1479):
```csharp
// BEFORE
Assert.Equal(60m, def.Coefficient);
// AFTER
var coeff = Assert.IsType<NumberLiteral>(def.Coefficient);
Assert.Equal(60m, coeff.Value);
```

#### Impact on Existing Tests
- `ParserTests.cs:1486` (`ParseUnitDefinition_ScalarTimesUnit_ProducesNode`) — breaks
  compilation because `.Coefficient` is no longer `decimal`; fixed by the edit above.
- No other test constructs `UnitDefinition` directly or reads `.Coefficient`.

---

### Step 2: Parser — parse (don't fold) a general coefficient expression
**Rationale:** Follows directly from Step 1's new field type; this is the actual bug fix
described in the task's `scope`. Comes before the evaluator change so the parser alone can
be unit-tested (parses to the right node shape, registers the name) independent of
whether the eval-time fold is wired up yet.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | broaden coefficient gate, add `_inUnitCoefficient` flag + `ParseCoefficientExpr`, guard postfix unit attachment, drop coefficient fold from `ComputeUnitDefinitionDimension`, delete `ReadNumericCoefficient` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | new parser-level tests for the parenthesized/unparenthesized expression coefficient |

#### Current Code
```csharp
        Expect(TokenKind.Equals, "expected '=' in unit definition");

        // Optional leading numeric coefficient (60 s, 0.001 m^3, 2.54 cm).
        var coefficient = 1m;
        if (Current.Kind is TokenKind.Integer or TokenKind.Float)
        {
            coefficient = ReadNumericCoefficient();
        }

        // RHS unit expression: resolves every atom against the registry immediately,
        // so an unknown RHS unit fails here with ErrorKind.UnknownUnit.
        var unitExpr = ParseUnitExpr();

        // Compute the dimension from the RHS, fold in the coefficient as extra scale,
        // and register so subsequent statements resolve `name`.
        var dimension = ComputeUnitDefinitionDimension(unitExpr, coefficient, name);
        _units.RegisterUnit(name, dimension);

        return new UnitDefinition(name, coefficient, unitExpr)
        {
            Span = SpanOf(unitToken.Span, unitExpr),
        };
    }
```
```csharp
    // Read a literal numeric coefficient after '='. Handles Integer and Float tokens.
    // Rejects the ScalarOverflow sentinel (out-of-range float literal) with an error.
    private decimal ReadNumericCoefficient()
    {
        var token = Current;
        Advance();
        return token.Value switch
        {
            long l => (decimal)l,
            decimal d => d,
            Lexing.ScalarOverflow => throw new CalcError(
                ErrorKind.Overflow, token.Span,
                "unit coefficient exceeds representable range",
                hint: "use a smaller numeric coefficient"),
            _ => throw new InvalidOperationException(
                $"unexpected numeric token value type {token.Value?.GetType().Name ?? "null"}"),
        };
    }
```
```csharp
    private UnitDimension ComputeUnitDefinitionDimension(UnitExpr unitExpr, decimal coefficient, string name)
    {
        UnitDimension? acc = null;
        foreach (var factor in unitExpr.Factors)
        {
            // ...
        }

        var dim = acc!.Value;
        return dim with { Scale = dim.Scale * coefficient, DisplayName = name, Offset = 0m };
    }
```
```csharp
        if (BindingPower.UnitAttachment >= minBp && Current.Kind == TokenKind.Identifier)
        {
            var unit = ParseUnitExpr();
            left = new UnitAttachment(left, unit) { Span = SpanOf(left, unit) };
        }
```

#### New Code
```csharp
        Expect(TokenKind.Equals, "expected '=' in unit definition");

        // Optional leading coefficient. A bare unit RHS begins with an Identifier
        // (kg*m/s^2); a coefficient begins with a number or '(' — an arbitrary
        // constant-foldable value sub-expression: (2*pi/60), 2*3, 0.001. It is parsed
        // but NOT folded here (the parser has no evaluator); RegisterUserUnit folds it
        // at eval time. Absent coefficient defaults to the literal 1.
        Expr coefficient = new NumberLiteral(1m, IsInteger: true) { Span = Current.Span };
        if (Current.Kind is TokenKind.Integer or TokenKind.Float or TokenKind.LParen)
        {
            coefficient = ParseCoefficientExpr();
        }

        // RHS unit expression: resolves every atom against the registry immediately,
        // so an unknown RHS unit fails here with ErrorKind.UnknownUnit.
        var unitExpr = ParseUnitExpr();

        // Register the name and its coefficient-INDEPENDENT dimension now so later
        // statements in this parse resolve it (dimension exponents don't need the
        // coefficient). The numeric Scale is a base (coefficient = 1) placeholder here;
        // Evaluator.RegisterUserUnit finalizes it before the unit is ever used.
        var dimension = ComputeUnitDefinitionDimension(unitExpr, name);
        _units.RegisterUnit(name, dimension);

        return new UnitDefinition(name, coefficient, unitExpr)
        {
            Span = SpanOf(unitToken.Span, unitExpr),
        };
    }

    // Parse the dimensionless coefficient of a unit definition as an arbitrary value
    // sub-expression, with postfix unit attachment suppressed (via _inUnitCoefficient)
    // so the trailing unit expression is left for ParseUnitExpr rather than being
    // swallowed into the coefficient. Returns an unevaluated Expr; RegisterUserUnit
    // folds it to a real scale at eval time (arithmetic, pi/e/tau/phi, div-by-zero,
    // overflow, and type checks are all reused from the evaluator, not duplicated here).
    private Expr ParseCoefficientExpr()
    {
        var saved = _inUnitCoefficient;
        _inUnitCoefficient = true;
        try
        {
            return ParseExpr(0);
        }
        finally
        {
            _inUnitCoefficient = saved;
        }
    }
```
```csharp
    // Fold a UnitExpr into a single UnitDimension for registration. Mirrors the
    // evaluator's RegisterUserUnit fold (which resolves at eval time from the same
    // registry); we duplicate the fold here so the parser can register the unit name
    // immediately and allow subsequent statements to resolve it. DisplayName is set to
    // `name` so that values bearing the new unit display it by its defined name. The
    // coefficient is NOT folded here (P2-014): it may be an arbitrary expression that
    // only the evaluator can fold, so this dimension carries a base (x1) Scale that
    // Evaluator.RegisterUserUnit overwrites before the unit is ever used.
    private UnitDimension ComputeUnitDefinitionDimension(UnitExpr unitExpr, string name)
    {
        UnitDimension? acc = null;
        foreach (var factor in unitExpr.Factors)
        {
            // ... (unchanged fold loop)
        }

        // ! justified: unitExpr.Factors is non-empty (ParseUnitExpr requires at least one).
        var dim = acc!.Value;
        return dim with { DisplayName = name, Offset = 0m };
    }
```
```csharp
        if (!_inUnitCoefficient && BindingPower.UnitAttachment >= minBp && Current.Kind == TokenKind.Identifier)
        {
            var unit = ParseUnitExpr();
            left = new UnitAttachment(left, unit) { Span = SpanOf(left, unit) };
        }
```

Also add the mode-flag field near the other parser mode flags (e.g. beside
`_inComprehensionSource` / `_inUnderscoreLambdaBody`):
```csharp
// When true, the parser is reading the dimensionless coefficient of a `unit`
// definition; postfix unit attachment is suppressed so the trailing unit
// expression is not swallowed into the coefficient (P2-014). Save/restore in
// ParseCoefficientExpr, mirroring _inComprehensionSource.
private bool _inUnitCoefficient;
```

And delete `ReadNumericCoefficient` entirely (its only caller is replaced above; leaving
it would trip the unused-private-member analyzer and violate the "no build warnings"
Definition of Done item).

#### Tests to Write FIRST (RED phase)
`tests/Calc.Core.Tests/ParserTests.cs`, added to the existing P2-010 block:
```csharp
// P2-014: parenthesized expression coefficient parses and registers
[Fact]
public void ParseUnitDefinition_ParenExprCoefficient_ProducesNode()
{
    var units = new UnitRegistry();
    var program = ParseWith("unit rpm = (2*pi/60) rad/s", units);
    var def = Assert.IsType<UnitDefinition>(Assert.Single(program.Statements));
    Assert.Equal("rpm", def.Name);
    Assert.IsType<BinaryOp>(def.Coefficient);      // (2*pi/60) folds to a Div BinaryOp
    Assert.NotNull(units.Resolve("rpm"));           // registered during parse
}

// behavior 3: unparenthesized arithmetic coefficient also registers
[Theory]
[InlineData("unit foo = 2*3 m", "foo")]
public void ParseUnitDefinition_UnparenExprCoefficient_Registers(string src, string name)
{
    var units = new UnitRegistry();
    ParseWith(src, units);
    Assert.NotNull(units.Resolve(name));
}
```

#### Impact on Existing Tests
- `ParserTests.cs:1490-1498` (`ParseUnitDefinition_Variants_RegistersName`,
  `kg*m/s^2` / `0.001 m^3` cases) — pass unchanged: only asserts `Resolve(name) != null`,
  and parse-time registration behavior is unchanged for these inputs (neither starts with
  `(`, and the Float case is still gated the same way as before).
- `ParserTests.cs:1500-1524` (builtin/user redefinition, unknown-RHS-unit) — pass
  unchanged: these checks occur before coefficient parsing or in `ParseUnitExpr`, neither
  of which changes for these inputs.
- No other parser test affected.

---

### Step 3: Evaluator — fold the coefficient expression at registration time
**Rationale:** Comes last because it depends on the `Expr`-typed field from Step 1 and
consumes the parser's output from Step 2; this is where the actual numeric scale (and all
error behavior — division by zero, overflow, non-numeric coefficients) is produced, so it
is verified last, against the full pipeline (parse → register → convert).

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `RegisterUserUnit` evaluates `unitDef.Coefficient` against `Environment.Empty` and folds via a new `CoerceUnitCoefficient` helper |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | new tests for behaviors 1-4 + edge cases |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | new integration tests (real binary) |

#### Current Code
```csharp
        // ! justified: unitDef.Definition.Factors is non-empty (the parser requires at least one unit atom).
        var dim = acc!.Value;
        var registered = dim with
        {
            Scale = dim.Scale * unitDef.Coefficient,
            DisplayName = unitDef.Name,
            Offset = 0m,
        };

        _units.RegisterUnit(unitDef.Name, registered);
    }
```

#### New Code
```csharp
        // ! justified: unitDef.Definition.Factors is non-empty (the parser requires at least one unit atom).
        var dim = acc!.Value;

        // Fold the constant-foldable coefficient expression to a real scale. Evaluated
        // against Environment.Empty so only literals + built-in constants (pi, e, tau,
        // phi, via the Constants fallback inside ResolveName) and arithmetic
        // participate — user `let` bindings are intentionally out of scope (spec §6
        // coefficients are constant; see plan P2-014 for the rationale). Division-by-zero,
        // overflow, and non-numeric-coefficient errors surface here as a CalcError
        // (exit 3), not a crash.
        var coefficient = CoerceUnitCoefficient(
            Evaluate(unitDef.Coefficient, Environment.Empty), unitDef.Coefficient.Span);

        var registered = dim with
        {
            Scale = dim.Scale * coefficient,
            DisplayName = unitDef.Name,
            Offset = 0m,
        };

        _units.RegisterUnit(unitDef.Name, registered);
    }

    // A unit coefficient must fold to a real, dimensionless scalar. A unit-bearing value
    // (e.g. a stray withUnit or unit-suffixed sub-expression), a complex value, NaN, or
    // any non-number is rejected with a Type error rather than silently producing a
    // wrong scale.
    private static decimal CoerceUnitCoefficient(CalcValue value, SourceSpan span) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue { Unit: null } s => s.Value,
        ScalarValue => throw new CalcError(ErrorKind.Type, span,
            "a unit coefficient must be dimensionless",
            hint: "put the unit after the coefficient, e.g. '2 rad/s' not '(2 rad) /s'"),
        _ => throw new CalcError(ErrorKind.Type, span,
            "a unit coefficient must be a real number",
            hint: "use a real-valued constant expression for the coefficient"),
    };
```

#### Tests to Write FIRST (RED phase)
`tests/Calc.Core.Tests/EvaluatorTests.cs`, added to the existing P2-010 block:
```csharp
// P2-014 observable: parenthesized expression coefficient with pi
[Fact]
public void Evaluate_ParenExprCoefficient_ConvertsUserUnit() =>
    Assert.Equal("6.28318530718 rad/s",
        Interpreter.Run("unit rpm = (2*pi/60) rad/s; 60 rpm => rad/s"));

// behavior 3: unparenthesized coeff parses/evaluates like the parenthesized form
[Theory]
[InlineData("unit foo = 2*3 m; 1 foo => m", "6.0 m")]
[InlineData("unit foo = (2*3) m; 1 foo => m", "6.0 m")]
public void Evaluate_ExprCoefficient_Consistent(string src, string expected) =>
    Assert.Equal(expected, Interpreter.Run(src));

// behavior 2 regression: bare literal coefficient unchanged
[Fact]
public void Evaluate_BareLiteralCoefficient_Unchanged() =>
    Assert.Equal("1.5 h", Interpreter.Run("unit min2 = 60 s; 90 min2 => h"));

// behavior 4: erroring coefficient raises CalcError, not a crash
[Fact]
public void Evaluate_DivByZeroCoefficient_RaisesDivisionByZero()
{
    var ex = Assert.Throws<CalcError>(() => Interpreter.Run("unit bad = (1/0) s"));
    Assert.Equal(ErrorKind.DivisionByZero, ex.Kind);
}

// edge: complex coefficient is not a valid dimensionless scale
[Fact]
public void Evaluate_ComplexCoefficient_RaisesType()
{
    var ex = Assert.Throws<CalcError>(() => Interpreter.Run("unit x = (3+4i) rad/s"));
    Assert.Equal(ErrorKind.Type, ex.Kind);
}
```

`tests/Calc.Integration.Tests/CliTests.cs`, added near the existing P2-010/P2-004 unit tests:
```csharp
// P2-014 DoD: real binary, observable succeeds
[Fact]
public void Cli_ExprCoefficientUnit_PrintsResultExit0()
{
    var result = RunCli("-e", "unit rpm = (2*pi/60) rad/s; 60 rpm => rad/s");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("6.28318530718 rad/s", result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

// erroring coefficient -> clean CalcError exit 3, not a crash
[Fact]
public void Cli_DivByZeroCoefficient_WritesStderrExit3()
{
    var result = RunCli("-e", "unit bad = (1/0) s");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[division-by-zero]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- `EvaluatorTests.cs:1612-1647` (P2-010: `Evaluate_DefineThenConvert_ResolvesUserUnit`,
  `Evaluate_CompoundUserUnit_ConvertsToDerived`, `Evaluate_UnitDefinitionOnly_PrintsNothing`,
  `Evaluate_UnitDefinition_DoesNotUpdateAns`, `Evaluate_UnitNameSharesValueName_BothResolve`)
  — pass unchanged: bare-literal/compound coefficients (`60`, `kg*m/s^2` with implicit `1`)
  still evaluate to the same `NumberLiteral`/product and fold to the same scale.
- CLI/REPL `:units` tests exercising existing unit definitions — pass unchanged; behavior
  for all pre-existing forms is byte-identical.

---

### Step 4: Golden test + corpus regeneration
**Rationale:** Last, because it depends on the feature actually working end-to-end (the
expected value must be produced by the real binary, per TDD/golden-test discipline) and is
explicitly required by the Definition of Done.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `docs/golden/examples.md` | modify | add one `#=>`-annotated line to the existing custom-units `calc` fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | via `python3 scripts/gen-golden.py` |

#### Current Code
```
unit min2 = 60 s; 90 min2 => h            #=> 1.5 h
unit myforce = kg*m/s^2; 10 myforce => N  #=> 10.0 N
unit L2 = 0.001 m^3; 5 L2 => m^3          #=> 0.005 m^3
unit inch2 = 2.54 cm; 10 inch2 => cm      #=> 25.4 cm
```
(lines 367-370 of `docs/golden/examples.md`, inside the ```` ```calc ```` fence that
closes at line 371)

#### New Code
```
unit min2 = 60 s; 90 min2 => h            #=> 1.5 h
unit myforce = kg*m/s^2; 10 myforce => N  #=> 10.0 N
unit L2 = 0.001 m^3; 5 L2 => m^3          #=> 0.005 m^3
unit inch2 = 2.54 cm; 10 inch2 => cm      #=> 25.4 cm
unit rpm = (2*pi/60) rad/s; 60 rpm => rad/s  #=> 6.28318530718 rad/s
```

Then:
```bash
python3 scripts/gen-golden.py
```
which regenerates `tests/Calc.Golden.Tests/golden-examples.tsv` (adds one row); the
committed regenerated file is required because CI runs `gen-golden.py --check` and fails
on a stale corpus. Note: the spec's own §6 `unit rpm = (2*pi/60) rad/s` line
(`calc-unified-spec.md:386`) lives inside an **untagged** fence (not ```` ```calc ````) and
is a bare definition with no output, so it is not itself scraped by `gen-golden.py` — the
golden case is added to `docs/golden/examples.md` instead, consistent with how the other
P2-010 custom-unit golden rows are sourced.

#### Tests to Write FIRST (RED phase)
N/A — this step's "test" is the regenerated TSV row consumed by the existing
`SpecGoldenTests.Examples()` `[Theory]/[MemberData]` machinery; there is no new test code
to hand-write, only the corpus regeneration.

#### Impact on Existing Tests
- `SpecGoldenTests` — unaffected for existing rows; gains one new `[Theory]` case from the
  regenerated TSV.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/ParserTests.cs` | `ParseUnitDefinition_ScalarTimesUnit_ProducesNode` | breaks (compile) | unwrap `NumberLiteral` from `.Coefficient` (Step 1) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `ParseUnitDefinition_Variants_RegistersName` | none | — |
| `tests/Calc.Core.Tests/ParserTests.cs` | builtin/user-redef/unknown-RHS unit tests | none | — |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | P2-010 custom-unit tests (`min2`, `myforce`, print-nothing, `ans`, shared-name) | none | — |
| `docs/golden/examples.md` + `SpecGoldenTests` | existing custom-unit golden rows | none; corpus regenerated | run `gen-golden.py`, commit new tsv |
| `tests/Calc.Integration.Tests/CliTests.cs` | existing unit/conversion/`:units` REPL tests | none | — |
| (new) `ParserTests.cs` | `ParseUnitDefinition_ParenExprCoefficient_ProducesNode`, `ParseUnitDefinition_UnparenExprCoefficient_Registers` | new | write per Step 2 |
| (new) `EvaluatorTests.cs` | `Evaluate_ParenExprCoefficient_ConvertsUserUnit`, `Evaluate_ExprCoefficient_Consistent`, `Evaluate_BareLiteralCoefficient_Unchanged`, `Evaluate_DivByZeroCoefficient_RaisesDivisionByZero`, `Evaluate_ComplexCoefficient_RaisesType` | new | write per Step 3 |
| (new) `CliTests.cs` | `Cli_ExprCoefficientUnit_PrintsResultExit0`, `Cli_DivByZeroCoefficient_WritesStderrExit3` | new | write per Step 3 |

No source file other than `Parser.cs` and `Evaluator.cs` reads `UnitDefinition.Coefficient`;
no test constructs `UnitDefinition` directly (all go through `ParseWith`/`Interpreter.Run`).

## Risks and Edge Cases

- **Risk:** the parse-time placeholder scale (`Scale = dim.Scale` with an implicit `x1`,
  since Step 2 stops folding the coefficient in `ComputeUnitDefinitionDimension`) is
  observed by some code path before the eval-time fold runs. → **Mitigation:** every
  `unit`-definition-processing path (`EvaluateProgram`, `EvaluateProgramItems`,
  `EvaluateStatement`) calls `RegisterUserUnit` before evaluating any later statement, and
  `UnitRegistry.RegisterUnit` is an idempotent dictionary overwrite (`_userDefined[name] =
  dimension`), so the placeholder is always replaced before the unit is used in an
  arithmetic operation or conversion. The data-import path (CSV column units) uses
  `ParseUnitExpression` on unit strings, never `UnitDefinition`, so it cannot observe the
  placeholder either. Confirmed via the existing P2-010 evaluator tests, which pass
  unchanged.
- **Edge case:** division by zero in the coefficient, `unit bad = (1/0) s`. → **Handling:**
  `Evaluate` on the `Div` `BinaryOp` throws `CalcError(ErrorKind.DivisionByZero, ...)` at
  eval time inside `RegisterUserUnit`; propagates as a normal error (exit 3,
  `Error[division-by-zero]`). Covered by `Evaluate_DivByZeroCoefficient_RaisesDivisionByZero`
  and `Cli_DivByZeroCoefficient_WritesStderrExit3`.
- **Edge case:** overflow in the coefficient (literal or arithmetic). → **Handling:** an
  out-of-range float literal already produces `NumberLiteral { IsOverflow: true }`, which
  `Evaluate` turns into `ErrorKind.Overflow`; decimal arithmetic overflow throws
  `OverflowException`, caught and rethrown as `ErrorKind.Overflow` elsewhere in the
  evaluator. This subsumes (and is a superset of) the old `ScalarOverflow`-sentinel
  handling that `ReadNumericCoefficient` used to do — no special-casing needed after its
  removal.
- **Edge case:** `NaN` in the coefficient. `unit x = (NaN) m` evaluates to `NaNValue` →
  `CoerceUnitCoefficient`'s default arm throws `ErrorKind.Type`. The unparenthesized form
  `unit x = NaN m` is not in the coefficient gate (`NaN` lexes as `TokenKind.NaN`, not
  `Integer`/`Float`/`LParen`) so it falls through to `ParseUnitExpr`, which rejects it with
  `ErrorKind.Parse` ("expected a unit name"). Both fail cleanly.
- **Edge case:** complex coefficient, `unit x = (3+4i) rad/s`. → **Handling:** evaluates to
  a `ComplexValue`; `CoerceUnitCoefficient`'s default arm rejects it with `ErrorKind.Type`
  ("a unit coefficient must be a real number"). Complex values are valid for ordinary
  *values* (`(3+4i) Ohm`) but not for a unit's scale factor. Covered by
  `Evaluate_ComplexCoefficient_RaisesType`.
- **Edge case:** negative coefficient, `unit x = (-1) m`. → **Handling:** parses via the
  `LParen` gate, folds to `IntegerValue(-1)`, registers a scale of `-1`. Unusual but not
  rejected — no spec rule forbids it, and it is not one of the four required behaviors, so
  it is accepted rather than special-cased; not blocking for this task.
- **Edge case:** a unit reference nested inside the coefficient, `unit x = (5 m) s`. →
  **Handling:** `_inUnitCoefficient` suppresses the inner postfix attachment, so after `5`
  the parser expects `)` but sees `m` → `CalcError(ErrorKind.Parse, "expected ')'")`.
  Errors cleanly on this nonsensical input; no crash.
- **Edge case:** a bare-identifier coefficient with no arithmetic, `unit x = pi rad`
  (no parens). → **Handling:** not covered by the `Integer/Float/LParen` gate, so `pi` is
  parsed as a unit atom by `ParseUnitExpr` → `ErrorKind.UnknownUnit` ("unknown unit
  'pi'"). A clean `CalcError`, not a crash; out of scope per the task's four required
  behaviors (all either use a bare literal or parentheses).
- **Edge case:** an undefined name inside the coefficient, `unit x = (y) m` (no prior `let
  y`). → **Handling:** evaluated against `Environment.Empty`, so `y` resolves to neither a
  binding nor a `Constants.Lookup` hit → `ErrorKind.Undefined`. This is the intended
  behavior per the "no let-bound variables in coefficients" decision above.
- **Edge case:** empty/absent coefficient, `unit N = kg*m/s^2`. → **Handling:** the gate is
  not matched (`Current.Kind` is `Identifier`), so `coefficient` defaults to
  `NumberLiteral(1m, IsInteger: true)`, which folds to scale `1` — behavior unchanged from
  today.
- **Risk:** analyzer/warning regression from removing `ReadNumericCoefficient`. →
  **Mitigation:** delete it entirely in the same step that removes its only call site, so
  there is no dead-code window; re-run `dotnet build` and `dotnet format
  --verify-no-changes` after Step 2 to confirm zero warnings before proceeding to Step 3.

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
dotnet run --project src/Calc.Cli -- -e "unit rpm = (2*pi/60) rad/s; 60 rpm => rad/s"
# expected: 6.28318530718 rad/s, exit 0
```
