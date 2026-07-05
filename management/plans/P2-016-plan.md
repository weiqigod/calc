# Implementation Plan: P2-016

## Overview

Add the SI base unit `mol` (amount of substance) to the built-in unit catalog, and extend
the unit-expression parser to accept parenthesized unit groups (`J/(mol*K)`). The catalog
row alone satisfies 3 of the 4 behaviors; the observable (`8.314 J/(mol*K)`) additionally
requires the parser change, confirmed empirically against the current binary (see
"Open questions" below).

## Task Details
- **ID:** P2-016
- **Title:** Add missing mol (amount-of-substance) unit to the built-in catalog
- **Phase:** P2: Units and Conversion
- **Priority:** 3
- **Complexity:** low (revised: low-medium — see scope note below)

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P2-006 | Unit catalog data file | done |

## Scope note (judgment call, documented per pipeline instructions)

The task's `scope` field says "add the new base dimension and the `mol` catalog row" —
implying a pure-data change. Verified empirically that this is **not sufficient** for the
observable:

```
$ dotnet run --project src/Calc.Cli -- -e "let R = 8.314 J/(mol*K); R"
Error[undefined] at col 18: undefined name 'mol'; did you mean 'cos'?
```

Tracing the parser (`src/Calc.Core/Parsing/Parser.cs`): postfix unit attachment on `8.314`
calls `ParseUnitExpr()`, which parses `J`, then checks whether `/` is followed by an
`Identifier` to continue the unit expression. It is followed by `(`, not an identifier, so
the unit expression stops at `J`. The remaining `/(mol*K)` is left for the ordinary
value-expression grammar, where `(mol*K)` parses as `BinaryOp(Mul, Name("mol"), Name("K"))`
— two bare identifier lookups. `mol` is not a value binding, so `ResolveName` throws
`ErrorKind.Undefined`. This is confirmed by the error kind itself: an *unknown unit* in
atom position raises `ErrorKind.UnknownUnit` (verified: `1 mol` alone today raises
`Error[unknown-unit] unknown unit 'mol'`), but the task's own stated current error is
`Error[undefined]` — the fingerprint of a bare-identifier parse, not a unit-atom parse.

Directly confirmed the parenthesized-group gap is general, not mol-specific, by testing a
fresh (non-built-in) unit name: `unit Foo = kg*m^2/(s^3*A^2)` fails today with
`Error[parse] at col 18: unexpected token '/'` — the same shape as spec's own custom-unit
example `unit Ohm = kg*m^2/(s^3*A^2)` (`calc-unified-spec.md` line 387; not directly
testable since `Ohm` is already a built-in name, confirmed via
`Error[unit-redefinition] cannot redefine built-in unit 'Ohm'`).

**Decision:** implement the parser extension as part of P2-016 rather than deferring it,
because the task's own observable cannot pass without it. The change is scoped tightly
(one parser method, additive-only, one new helper) and is ordered last among code changes
(Step 4) specifically so the smaller catalog-only change can be validated in isolation
first (Step 3) before the parser is touched.

## Implementation Steps

### Step 1: Write failing tests (RED)

**Rationale:** locks all four behaviors, the observable, and the DoD's help/`:units`
requirement before any production code changes, per mandatory TDD.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | modify | add `mol` catalog/category/base assertions |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | modify | add `mol` resolution + SI-prefix assertions |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | add parenthesized-unit-group parse tests + regression |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | add `1 mol => kg` → `UnitMismatch` test |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | add observable + behavior CLI tests, help-listing tokens |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | modify | add `:units` mol/amount assertions |

#### Tests to Write FIRST (RED phase)

`tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` — add near the P2-013 `Base` region and
extend `AllSpecUnitNames`:

```csharp
[Fact]
public void Units_Mol_HasAmountDimension1()
{
    var dim = UnitCatalog.Units["mol"];
    Assert.Equal(1, dim.Amount);
    Assert.Equal(0, dim.Mass);
    Assert.Equal(1m, dim.Scale);
    Assert.Equal(0m, dim.Offset);
    Assert.Equal("mol", dim.DisplayName);
}

[Fact]
public void Base_ContainsMol() =>
    Assert.Contains("mol", UnitCatalog.Base.Select(b => b.Name));

[Fact]
public void Categories_IncludeAmount_WithMol()
{
    var cats = UnitCatalog.Categories.ToDictionary(c => c.Category, c => c.Members);
    Assert.Contains("amount", cats.Keys);
    Assert.Contains("mol", cats["amount"]);
}
```

Also add `"mol"` to the existing `AllSpecUnitNames` `TheoryData<string>` (line ~104-120) so
`Units_EverySpecUnitName_IsPresent` covers it, and add `"mol"` to
`Categories_IncludeSpecGroups_WithMembers`'s assertions is optional (existing `Assert.Contains`
calls there are unaffected either way).

`tests/Calc.Core.Tests/Units/UnitRegistryTests.cs`:

```csharp
[Fact]
public void Resolve_Mol_HasAmountDimension1()
{
    var mol = new UnitRegistry().Resolve("mol");
    Assert.NotNull(mol);
    Assert.Equal(1, mol!.Value.Amount);
    Assert.Equal(1m, mol!.Value.Scale);
    Assert.Equal("mol", mol!.Value.DisplayName);
}

[Theory]
[InlineData("mmol", 0.001)]
[InlineData("kmol", 1000)]
public void Resolve_PrefixedMol_HasExpectedScale(string name, decimal scale)
{
    var dim = new UnitRegistry().Resolve(name);
    Assert.NotNull(dim);
    Assert.Equal(1, dim!.Value.Amount);
    Assert.Equal(scale, dim!.Value.Scale);
}
```

`tests/Calc.Core.Tests/ParserTests.cs` — add near the existing `=>`/compound-unit tests
(reuses the file's `Parse(source)` helper, which defaults to a builtin `UnitRegistry`, so
these only pass once Step 2's catalog row exists):

```csharp
[Fact]
public void ParseUnitAttachment_ParenthesizedDenominator_DistributesDivision()
{
    var attach = Assert.IsType<UnitAttachment>(Parse("8.314 J/(mol*K)"));
    var factors = attach.Unit.Factors;
    Assert.Equal(3, factors.Length);
    Assert.Equal("J", factors[0].Name);
    Assert.Equal(1, factors[0].Exponent);
    Assert.Equal("mol", factors[1].Name);
    Assert.Equal(-1, factors[1].Exponent);
    Assert.Equal("K", factors[2].Name);
    Assert.Equal(-1, factors[2].Exponent);
    Assert.Equal("J/(mol*K)", attach.Unit.DisplayName);
}

[Fact]
public void ParseUnitAttachment_NestedParenGroup_DistributesDivisionThroughDivision()
{
    // x/(a/b) = x*b/a: division through an inner division flips the inner sign.
    var attach = Assert.IsType<UnitAttachment>(Parse("1 m/(s/kg)"));
    var factors = attach.Unit.Factors;
    Assert.Equal(3, factors.Length);
    Assert.Equal("s", factors[1].Name);
    Assert.Equal(-1, factors[1].Exponent);
    Assert.Equal("kg", factors[2].Name);
    Assert.Equal(1, factors[2].Exponent);
}

[Fact]
public void ParseUnitAttachment_ParenGroup_SpanIncludesClosingParen()
{
    // Regression guard for the span-truncation bug caught during planning: the group's
    // ')' must be included in UnitExpr.Span, or downstream error spans undercount by 1.
    var attach = Assert.IsType<UnitAttachment>(Parse("8.314 J/(mol*K)"));
    Assert.Equal("J/(mol*K)".Length, attach.Unit.Span.Length);
}

[Fact] // regression: a value-level division by a parenthesized VALUE still wins
public void ParseExpr_DivByParenthesizedValueGroup_StaysArithmetic()
{
    var expr = Parse("10 m / (2 s)");
    Assert.IsType<BinaryOp>(expr); // not folded into a single UnitAttachment's UnitExpr
}
```

`tests/Calc.Core.Tests/EvaluatorTests.cs` — add near the existing `UnitMismatch` region
(reuses the file's private `Evaluate(string)` helper):

```csharp
[Fact]
public void Eval_MolToKg_RaisesUnitMismatch()
{
    var err = Assert.Throws<CalcError>(() => Evaluate("1 mol => kg"));
    Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
    Assert.Contains("amount", err.Message);
    Assert.Contains("mass", err.Message);
}
```

`tests/Calc.Integration.Tests/CliTests.cs` — add to the unit-related region (near
`Cli_Help_ListsFullUnitCatalog`, line ~1409):

```csharp
[Fact] // OBSERVABLE
public void Cli_IdealGasConstant_Evaluates()
{
    var result = RunCli("-e", "let R = 8.314 J/(mol*K); R");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("8.314 J/(mol*K)", result.Stdout.Trim());
}

[Theory]
[InlineData("1 mol", "1 mol")]                 // behavior 1
[InlineData("8.314 J/(mol*K)", "8.314 J/(mol*K)")] // behavior 2
[InlineData("1000 mmol => mol", "1.0 mol")]    // behavior 3 (=> always renders IsFloat)
public void Cli_MolExpressions_ProduceExpectedOutput(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
}

[Fact] // behavior 4
public void Cli_MolToKg_DimensionMismatch_Exit3() =>
    Assert.Equal(3, RunCli("-e", "1 mol => kg").ExitCode);

[Theory]
[InlineData("mol")]
[InlineData("amount")]
public void Cli_Help_ListsMol(string token) =>
    Assert.Contains(token, RunCli("--help").Stdout);
```

Also add `"mol"`/`"amount"` as new `[InlineData]` rows directly on the existing
`Cli_Help_ListsFullUnitCatalog` theory (line 1401-1408) rather than a new test method, to
match that test's own stated intent ("must advertise representative units ... well beyond
that stale six").

`tests/Calc.Repl.Tests/ReplCommandsTests.cs` — extend the existing P2-012 `:units` test
rather than adding a new one:

```csharp
[Fact]
public void Dispatch_Units_ListsBuiltinCategories()
{
    var outcome = ReplCommands.Dispatch(":units", new Session());
    Assert.False(outcome.Exit);
    Assert.Contains("length", outcome.Output);
    Assert.Contains("Ohm", outcome.Output);
    Assert.Contains("amount", outcome.Output);   // P2-016
    Assert.Contains("mol", outcome.Output);      // P2-016
}
```

#### Impact on Existing Tests
- None break. This step only adds new test methods / new `[InlineData]` rows to existing
  `[Theory]` methods; no existing assertion is removed or weakened.

---

### Step 2: Add the `mol` catalog row (pure data change)

**Rationale:** smallest possible blast radius — a single TSV row addition, zero C# code
touched. Turns behaviors 1, 3, 4 green immediately (verified: they only need `mol` to
resolve as a unit-atom, not the parser fix). Ordered before the parser step so the parser
change (Step 4) can be validated against a `mol`-equipped registry, and so its own
correctness can be isolated from the data change.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Units/units.tsv` | modify | add `# amount (SI base: mol)` section + `mol` row |

#### Current Code

`src/Calc.Core/Units/units.tsv` lines 41-46 (temperature block, immediately followed by
the volume block):

```
deltaC	0	0	0	0	1	0	0	0	0	1	0
deltaF	0	0	0	0	1	0	0	0	0	0.5555555555555555555555555556	0

# volume (SI base: m^3; L = 0.001 m^3)
mL	3	0	0	0	0	0	0	0	0	0.000001	0
```

#### New Code

```
deltaC	0	0	0	0	1	0	0	0	0	1	0
deltaF	0	0	0	0	1	0	0	0	0	0.5555555555555555555555555556	0

# amount (SI base: mol)
mol	0	0	0	0	0	1	0	0	0	1	0

# volume (SI base: m^3; L = 0.001 m^3)
mL	3	0	0	0	0	0	0	0	0	0.000001	0
```

Column order (from the file's own header, line 2-3): `name L M T I Th N J A D Scale
Offset [derived]`. `mol`'s row: `Amount(N)=1`, all other exponents 0, `Scale=1`,
`Offset=0`, no `derived` flag (it is a base unit, not a named-derived compound — mirrors
`K`, `m`, `kg`, `s`, `A`).

This single row, mediated by the existing (unchanged) `UnitCatalog` static constructor:
- Populates `UnitCatalog.Units["mol"]`.
- Is classified into `UnitCatalog.Base` by the existing `IsBaseUnit` switch, which already
  has a case for the pure-`Amount` vector: `(0, 0, 0, 0, 0, 1, 0, 0, 0) => true` — this
  case exists today and is currently dead code (unreachable, since nothing in the catalog
  has `Amount:1` before this row). No change to `IsBaseUnit` needed.
- Creates a new `"amount"` entry in `UnitCatalog.Categories` (extracted from `# amount ...`
  via `ExtractCategoryName`, first word after `#`), which flows automatically into
  `UnitRegistry.BuiltinCategories` → `Session.UnitCategories` → both
  `Program.RenderUnitsSection()` (`--help`) and `ReplCommands`'s `:units` handler — so no
  code change is needed to satisfy the DoD's help/`:units` requirement.
- Is reachable via `mmol`/`kmol`/etc through `UnitRegistry.ResolvePrefixed`, which is
  fully generic over the exact-name table (tries each of `da,T,G,M,k,h,d,c,m,µ,n,p`
  longest-first, strips it, looks up the remainder) — no prefix-table change needed.

#### Tests to Write FIRST
Already written in Step 1 (`Units_Mol_HasAmountDimension1`, `Base_ContainsMol`,
`Categories_IncludeAmount_WithMol`, `Resolve_Mol_HasAmountDimension1`,
`Resolve_PrefixedMol_HasExpectedScale`, `Cli_MolExpressions_ProduceExpectedOutput`
[`1 mol`, `1000 mmol => mol` cases], `Cli_MolToKg_DimensionMismatch_Exit3`,
`Eval_MolToKg_RaisesUnitMismatch`, `Cli_Help_ListsMol`, `Dispatch_Units_ListsBuiltinCategories`).

#### Impact on Existing Tests
- None break: `Units_Count_AtLeast60` only increases; `Base_ExcludesScaledOffsetAndHigherPowerUnits`
  asserts specific *exclusions* (km, degC, N, mph) that remain excluded; `Categories_DropsEmptyAndProseOnlyComments`
  stays true (the new "amount" category has a non-empty `mol` member).

---

### Step 3: Empirically confirm the remaining gap before writing parser code

**Rationale:** verifies the Step-2-only hypothesis (behaviors 1/3/4 pass, behavior 2 /
observable still fails with `undefined name 'mol'`) instead of assuming it, so the parser
work in Step 4 is proven necessary, not speculative. If contrary to analysis the observable
already passes after Step 2, Step 4 is skipped entirely (it would not be, per the empirical
check already performed during planning — see "Scope note" above — but re-running after the
real catalog change is the correct TDD checkpoint).

```bash
dotnet test --filter "FullyQualifiedName~UnitCatalogTests|FullyQualifiedName~UnitRegistryTests|FullyQualifiedName~Cli_MolExpressions|FullyQualifiedName~Cli_IdealGasConstant|FullyQualifiedName~Eval_MolToKg"
```

Expected: `Cli_MolExpressions_ProduceExpectedOutput("1 mol", ...)`,
`("1000 mmol => mol", ...)`, `Cli_MolToKg_DimensionMismatch_Exit3`, `Eval_MolToKg_RaisesUnitMismatch`,
`Dispatch_Units_ListsBuiltinCategories`, `Cli_Help_ListsMol` all **pass**.
`Cli_IdealGasConstant_Evaluates` and the `"8.314 J/(mol*K)"` row of
`Cli_MolExpressions_ProduceExpectedOutput` and all `ParserTests` paren-group tests **fail**
(still `Error[undefined] undefined name 'mol'` for the CLI cases).

No files modified in this step.

---

### Step 4: Extend `ParseUnitExpr` to accept parenthesized unit groups

**Rationale:** highest blast radius among the remaining changes (touches a parser method
shared by postfix unit attachment, `=>` conversion targets, `unit` statement RHS, and
`withUnit`'s first argument), so it is isolated last, after the lower-risk data change is
proven in place and after Step 3 has empirically justified it. The change is additive only
(new continuation condition is a superset of the old one), so no other unit-expression
parse path can regress.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | extend `ParseUnitExpr`; add `ParseUnitFactor`, `TokenKindAt` |

#### Current Code

`src/Calc.Core/Parsing/Parser.cs` lines 1457-1546:

```csharp
    private UnitExpr ParseUnitExpr()
    {
        var factors = ImmutableArray.CreateBuilder<UnitFactor>();
        var displayBuilder = new StringBuilder();
        var startSpan = Current.Span;

        factors.Add(ParseUnitAtom(sign: 1, displayBuilder));
        while (Current.Kind is TokenKind.Star or TokenKind.Slash
               && NextTokenKind() == TokenKind.Identifier)
        {
            var isStar = Current.Kind == TokenKind.Star;
            displayBuilder.Append(isStar ? '*' : '/');
            var sign = isStar ? 1 : -1;
            Advance();
            factors.Add(ParseUnitAtom(sign, displayBuilder));
        }

        var endFactor = factors[^1];
        var displayName = displayBuilder.ToString();
        return new UnitExpr(factors.ToImmutable(), displayName)
        {
            Span = new SourceSpan(startSpan.Line, startSpan.Column,
                endFactor.Span.Column + endFactor.Span.Length - startSpan.Column,
                startSpan.FileName)
        };
    }

    // ... ParseUnitAtom unchanged (lines 1486-1540) ...

    // Returns the kind of the token one position ahead of Current without advancing.
    // Used for lookahead in ParseUnitExpr to distinguish unit-separator '*'/'/' from
    // arithmetic '*'/'/' (which is followed by a number, not a unit identifier).
    private TokenKind NextTokenKind() =>
        _pos + 1 < _tokens.Count ? _tokens[_pos + 1].Kind : TokenKind.Eof;
```

#### New Code

```csharp
    private UnitExpr ParseUnitExpr()
    {
        var factors = ImmutableArray.CreateBuilder<UnitFactor>();
        var displayBuilder = new StringBuilder();
        var startSpan = Current.Span;

        var endSpan = ParseUnitFactor(sign: 1, displayBuilder, factors);
        while (Current.Kind is TokenKind.Star or TokenKind.Slash
               && (NextTokenKind() == TokenKind.Identifier
                   || (NextTokenKind() == TokenKind.LParen && TokenKindAt(2) == TokenKind.Identifier)))
        {
            var isStar = Current.Kind == TokenKind.Star;
            displayBuilder.Append(isStar ? '*' : '/');
            var sign = isStar ? 1 : -1;
            Advance();
            endSpan = ParseUnitFactor(sign, displayBuilder, factors);
        }

        var displayName = displayBuilder.ToString();
        return new UnitExpr(factors.ToImmutable(), displayName)
        {
            Span = new SourceSpan(startSpan.Line, startSpan.Column,
                endSpan.Column + endSpan.Length - startSpan.Column,
                startSpan.FileName)
        };
    }

    // UnitFactor ← UnitAtom | '(' UnitExpr ')'   (spec §20 unit_factor, P2-016).
    // UnitExpr.Factors has no nested-group shape — BuildUnitDimension/ComputeUnitDefinitionDimension
    // only ever fold a FLAT factor list — so a parenthesized group's inner factors are folded
    // into the SAME 'factors' builder, with the outer 'sign' distributed into every inner
    // factor's exponent: '/(mol*K)' contributes mol^-1 and K^-1 (division distributes over a
    // product), and '/(a/b)' contributes a^-1 and b^+1 (division distributes over a division
    // by flipping the inner sign) — matching how 'x/(a/b) = x*b/a' would fold if spelled out
    // as 'x/a*b'. Returns the span of the last token actually consumed (either the atom's own
    // span, or — for a group — the closing ')' token's span), so the caller's overall
    // UnitExpr.Span correctly extends past a trailing ')' instead of stopping at the last atom.
    private SourceSpan ParseUnitFactor(int sign, StringBuilder displayBuilder, ImmutableArray<UnitFactor>.Builder factors)
    {
        if (Current.Kind != TokenKind.LParen)
        {
            var atom = ParseUnitAtom(sign, displayBuilder);
            factors.Add(atom);
            return atom.Span;
        }

        Advance(); // consume '('
        displayBuilder.Append('(');
        ParseUnitFactor(sign, displayBuilder, factors);
        while (Current.Kind is TokenKind.Star or TokenKind.Slash
               && (NextTokenKind() == TokenKind.Identifier
                   || (NextTokenKind() == TokenKind.LParen && TokenKindAt(2) == TokenKind.Identifier)))
        {
            var isStar = Current.Kind == TokenKind.Star;
            displayBuilder.Append(isStar ? '*' : '/');
            var innerSign = isStar ? sign : -sign;
            Advance();
            ParseUnitFactor(innerSign, displayBuilder, factors);
        }

        var closeToken = Current;
        Expect(TokenKind.RParen, "expected ')' to close unit group");
        displayBuilder.Append(')');
        return closeToken.Span;
    }

    // ... ParseUnitAtom unchanged (lines 1486-1540) ...

    // Returns the kind of the token one position ahead of Current without advancing.
    // Used for lookahead in ParseUnitExpr/ParseUnitFactor to distinguish unit-separator
    // '*'/'/' from arithmetic '*'/'/' (which is followed by a number or a value-expression
    // '(', not a unit identifier or a unit GROUP '(').
    private TokenKind NextTokenKind() =>
        _pos + 1 < _tokens.Count ? _tokens[_pos + 1].Kind : TokenKind.Eof;

    // Returns the kind of the token 'offset' positions ahead of Current without advancing.
    // Generalizes NextTokenKind (offset=1) to a 2-ahead lookahead so ParseUnitExpr/
    // ParseUnitFactor can tell a parenthesized UNIT group ('/(mol*K)', first inner token an
    // Identifier) from a parenthesized VALUE group ('/(2 s)', first inner token a Number) —
    // unit names never start with a numeric coefficient, so this lookahead is unambiguous.
    private TokenKind TokenKindAt(int offset) =>
        _pos + offset < _tokens.Count ? _tokens[_pos + offset].Kind : TokenKind.Eof;
```

`ParseUnitAtom` itself is unchanged (still `private UnitFactor ParseUnitAtom(int sign,
StringBuilder displayBuilder)`); `ParseUnitFactor` is a new dispatcher in front of it.

**Off-by-one span bug caught and fixed during planning:** a naive version of this change
(reusing `factors[^1].Span` for `endFactor`, as the original code does) would compute
`UnitExpr.Span` ending at the last *atom* inside the group (e.g. `K`) rather than the
group's closing `)`, silently truncating the span by however many closing parens follow the
last atom. Any later error whose message anchors on `node.TargetUnit.Span`/`node.Unit.Span`
(e.g. a `UnitMismatch` on `1 mol => (kg*m)`) would then underline one character short of the
actual source text. Threading the real "last consumed token span" through the return value
of `ParseUnitFactor` (rather than reading it back off the `factors` list) fixes this. Covered
by the `ParseUnitAttachment_ParenGroup_SpanIncludesClosingParen` regression test in Step 1.

**Disambiguation preserved:** `10 m / (2 s)` — after `m`, `Current` is `/`,
`NextTokenKind()` is `(`, `TokenKindAt(2)` is `2` (an `Integer`, not `Identifier`) → the
new guard's second clause is false, so the loop stops exactly as before, and `/ (2 s)` is
left for ordinary value-expression parsing (unaffected). Verified empirically: this
expression evaluates to `5.0 m/s` today, and must continue to.

#### Tests to Write FIRST (RED phase)
Already written in Step 1: `ParseUnitAttachment_ParenthesizedDenominator_DistributesDivision`,
`ParseUnitAttachment_NestedParenGroup_DistributesDivisionThroughDivision`,
`ParseUnitAttachment_ParenGroup_SpanIncludesClosingParen`,
`ParseExpr_DivByParenthesizedValueGroup_StaysArithmetic`, plus `Cli_IdealGasConstant_Evaluates`
and the `"8.314 J/(mol*K)"` row of `Cli_MolExpressions_ProduceExpectedOutput`.

#### Impact on Existing Tests
- None break. The new continuation guard is a strict superset of the old one (old condition
  OR the new parenthesized-unit-group condition), so every unit expression that parsed
  before parses identically (same factors, same display name). Manually re-checked every
  existing `ParseUnitExpr`-reachable test category (`=>` targets, `unit` RHS, `withUnit`,
  postfix attachment) — none of their fixtures contain a `*`/`/` immediately followed by
  `(`+identifier today, so none take the new branch.
- One existing behavior is *exercised differently* but not *broken*: `Parse_CompoundConversionTarget_ParsesUnitExpr`
  (`"(10 m) => m/s"`) — the `(10 m)` is parsed by the ordinary primary-expression grammar
  (parenthesized value expression), not by `ParseUnitExpr`, so it is unaffected; confirmed
  by reading the call site (`ParseExpr` handles `(` before unit attachment is ever
  considered).

---

### Step 5: Add golden examples for the spec §16 ideal-gas-law scenario

**Rationale:** satisfies the DoD's explicit "golden test added for the spec §16
ideal-gas-law example" requirement. Ordered after Steps 2 and 4 because the golden values
must reflect real, already-passing evaluator output, not aspirational output.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | append `#=>`-annotated single-line cases (spec §16 is multi-line and un-tagged, so not directly consumable by `gen-golden.py`) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` (generated, must be committed) |

#### New Code

Append to `docs/golden/examples.md` (matching the file's existing `## <title> (spec §N) —
<TASK-ID>` + ` ```calc ` convention, e.g. the P2-013/P3-018 sections already there):

```markdown
## Amount-of-substance unit and ideal-gas constant (spec §16) — P2-016

```calc
1 mol                        #=> 1 mol
8.314 J/(mol*K)               #=> 8.314 J/(mol*K)
let R = 8.314 J/(mol*K); R    #=> 8.314 J/(mol*K)
1000 mmol => mol              #=> 1.0 mol
```
```

Then regenerate the committed corpus (CI's `scripts/ci-local.sh` runs `gen-golden.py
--check` and fails on staleness):

```bash
python3 scripts/gen-golden.py
```

Note: `1 mol => kg` (behavior 4, an error case) is **not** added as a golden — confirmed
`grep -c Error tests/Calc.Golden.Tests/golden-examples.tsv` is 0 today; there is no
established error-golden convention. It stays covered by the Step 1
`Eval_MolToKg_RaisesUnitMismatch` and `Cli_MolToKg_DimensionMismatch_Exit3` tests.

#### Tests to Write FIRST
N/A — golden tests are generated from `docs/golden/examples.md`, consumed by the existing
`Calc.Golden.Tests` project via `[MemberData]` reading the regenerated TSV. No hand-written
test code; the four new rows become four new test cases automatically once regenerated.

#### Impact on Existing Tests
- None. Purely additive rows in a generated TSV; existing rows are untouched (verified the
  generator processes each source file's lines independently and only appends).

---

### Step 6: Documentation consistency (spec grammar, unit category list, CHANGELOG)

**Rationale:** lowest priority/blast radius, ordered last. Not required by the DoD's test
criteria, but keeps the authoritative spec's own grammar and unit-category list consistent
with what the implementation now actually accepts — otherwise the spec would describe a
grammar (`unit_expr = unit_atom { ('*'|'/') unit_atom }`, no parens) that its own §16 and
§379-388 examples already contradict, and a category list that omits the only unit this
task adds.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `calc-unified-spec.md` | modify | §20 grammar: add `unit_factor`; §6 "Supported Unit Categories": add `Amount: mol` |
| `CHANGELOG.md` | modify | add an `[Unreleased]` entry |

#### Current Code

`calc-unified-spec.md` lines 2139-2140:
```
unit_expr    = unit_atom { ( '*' | '/' ) unit_atom } ;
unit_atom    = UNIT_IDENT [ '^' INTEGER ] ;
```

`calc-unified-spec.md` lines 424-438 (excerpt, no `Amount` row today):
```
### Supported Unit Categories (built-in)

- **Length**: mm, cm, m, km, inch, ft, yard, mile
- **Mass**: mg, g, kg, tonne, oz, lb, ton
- **Time**: ms, s, min, h, day, week, month, year
- **Temperature**: K, degC, degF (see Temperature Conversions); deltaC, deltaF for differences
- **Volume**: mL, L, m^3, gal, qt, pt, cup, fl_oz
...
```

#### New Code

```
unit_expr    = unit_factor { ( '*' | '/' ) unit_factor } ;
unit_factor  = unit_atom | '(' unit_expr ')' ;
unit_atom    = UNIT_IDENT [ '^' INTEGER ] ;
```

```
### Supported Unit Categories (built-in)

- **Length**: mm, cm, m, km, inch, ft, yard, mile
- **Mass**: mg, g, kg, tonne, oz, lb, ton
- **Time**: ms, s, min, h, day, week, month, year
- **Temperature**: K, degC, degF (see Temperature Conversions); deltaC, deltaF for differences
- **Amount**: mol
- **Volume**: mL, L, m^3, gal, qt, pt, cup, fl_oz
...
```

(Insert the `Amount` row after `Temperature` to mirror the SI-base ordering used in
`units.tsv` and in `UnitDimension`'s own field order: L, M, T, I, Θ, N — i.e. length, mass,
time, temperature/current, amount.)

`CHANGELOG.md`, under `## [Unreleased]` → `### Added` (matching the prose density of the
existing P1-030 entry):

```markdown
- **Added the SI base unit `mol` (amount of substance) and parenthesized unit-expression
  groups (P2-016).** The built-in catalog now includes `mol` (a new `Amount` dimension row
  in `units.tsv`; the `UnitDimension` record already reserved this slot), so `1 mol`,
  SI-prefixed forms (`mmol`, `kmol`, ...), and `=>` conversions (`1000 mmol => mol` →
  `1.0 mol`) all work, and a genuine mismatch like `1 mol => kg` raises
  `Error[unit-mismatch] cannot convert amount to mass`. Separately, the unit-expression
  parser now accepts parenthesized groups (`unit_factor = unit_atom | '(' unit_expr ')'`),
  distributing a leading `/` across the group — enabling spec §16's ideal-gas-law example
  `let R = 8.314 J/(mol*K)` (previously `Error[undefined] undefined name 'mol'`, because
  `/(mol*K)` fell through to ordinary value-expression parsing) and spec §6's
  `unit Ohm = kg*m^2/(s^3*A^2)`-style custom units. Both changes are additive: no dimension
  enum to widen (there is none — `Amount` already existed), and no existing unit-expression
  parse changes shape.
```

#### Tests to Write FIRST
N/A — documentation-only; no test asserts spec/engineering-doc prose content.

#### Impact on Existing Tests
None.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/Units/UnitCatalogTests.cs` | all existing | none | add `mol`-only new methods |
| `tests/Calc.Core.Tests/Units/UnitRegistryTests.cs` | all existing | none | add `mol`-only new methods |
| `tests/Calc.Core.Tests/ParserTests.cs` | all existing (incl. `Parse_CompoundConversionTarget_ParsesUnitExpr`) | none | add new paren-group + regression methods |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | all existing | none | add new mismatch method |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Help_ListsFullUnitCatalog` | extended | add `mol`/`amount` `[InlineData]` rows |
| `tests/Calc.Integration.Tests/CliTests.cs` | all other existing | none | add new methods |
| `tests/Calc.Repl.Tests/ReplCommandsTests.cs` | `Dispatch_Units_ListsBuiltinCategories` | extended | add `mol`/`amount` assertions |
| `tests/Calc.Golden.Tests/*` | generated corpus | additive | regenerate TSV via `gen-golden.py` after editing `docs/golden/examples.md` |

## Risks and Edge Cases

- **Risk: scope grew beyond the task's literal wording ("add the catalog row") to include a
  parser change.** → **Mitigation:** documented and justified with reproducible empirical
  evidence (exact current error text, exact error kind, a fresh-unit-name test proving the
  gap is general) in the "Scope note" section above; Step 3 re-verifies the gap against the
  real code before Step 4 is attempted, so the parser work is never speculative.
- **Risk: span-truncation regression in `ParseUnitExpr`'s `Span` computation for
  parenthesized groups.** → **Mitigation:** caught during planning by tracing the naive
  implementation by hand; fixed by threading the last-consumed-token span through
  `ParseUnitFactor`'s return value instead of reading `factors[^1].Span`; covered by a
  dedicated regression test (`ParseUnitAttachment_ParenGroup_SpanIncludesClosingParen`).
- **Risk: new parenthesized-group continuation guard accidentally reclassifies an existing
  value-level division as a unit expression** (e.g. `10 m / (2 s)`, `beamStress ... => psi`
  patterns from spec §16's engineering example). → **Mitigation:** guard requires the
  group's *first inner token* to be an `Identifier`; a value group always starts with a
  number (unit names cannot start with a numeric coefficient by lexer construction).
  Verified today's actual behavior for `10 m / (2 s)` (evaluates to `5.0 m/s`) before
  changing anything, and added a regression test asserting it stays a `BinaryOp`.
- **Risk: recursive `ParseUnitFactor` on adversarial input (deeply nested parens) could
  stack-overflow the parser**, which the project's fuzzing target (spec §22, 1M random
  inputs) explicitly guards against. → **Mitigation:** identical recursion-depth profile to
  the existing recursive-descent `ParseExpr`/parenthesized-primary path, which already
  handles arbitrarily nested `(((...)))` value expressions; no new class of risk introduced.
  Not adding an explicit depth cap in this task (consistent with the rest of the parser),
  but noting it as a pre-existing, not new, characteristic.
- **Edge case: `1000 mmol => mol` prints `1.0 mol`, not the task's literal `1 mol`.** →
  **Handling:** `EvaluateUnitConversion` always returns `ScalarValue(..., IsFloat: true)` for
  `=>` — confirmed by reading the code and cross-checking every existing `=>` golden (e.g.
  `1 km => m #=> 1000.0 m`). Tests and the new golden assert the true `1.0 mol` output; the
  behavior text's `1 mol` is treated as shorthand for "the value one mole," not a literal
  string match.
- **Edge case: candela (`cd`, `Luminosity`) is also missing from the catalog.** →
  **Handling:** explicitly out of scope. The dimension model has no shared enum, so adding
  `mol` requires zero changes to any `cd`-adjacent code; `cd` is left for its own (currently
  nonexistent) backlog task. Verified no existing production code path forces `cd` and
  `mol` to be added together.
- **Edge case: dimensionless-source `=>` and offset-temperature `=>` guards run *before* the
  `AreDimensionsCompatible` check that produces the `UnitMismatch` for `1 mol => kg`.** →
  **Handling:** traced `EvaluateUnitConversion`'s guard order (dimensionless source →
  offset-temperature source → dimension compatibility) and confirmed `1 mol` is neither
  dimensionless nor an offset unit, so it reaches the `AreDimensionsCompatible` branch and
  produces exactly `cannot convert amount to mass`, matching behavior 4 as written.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
python3 scripts/gen-golden.py --check
./scripts/ci-local.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "let R = 8.314 J/(mol*K); R"
# expects: 8.314 J/(mol*K)   (exit 0)
```

Additional spot checks (behaviors 1, 3, 4):
```bash
dotnet run --project src/Calc.Cli -- -e "1 mol"                # 1 mol
dotnet run --project src/Calc.Cli -- -e "1000 mmol => mol"     # 1.0 mol
dotnet run --project src/Calc.Cli -- -e "1 mol => kg"          # Error[unit-mismatch], exit 3
dotnet run --project src/Calc.Cli -- --help | grep -i mol      # lists mol under "amount"
```
