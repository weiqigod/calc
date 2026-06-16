# Implementation Plan: P1-015

## Overview

Add `NaN` as a usable literal that produces a new `NaNValue`, propagates through
all arithmetic operations (yielding `NaN`), follows IEEE comparison semantics
(`NaN == NaN` is `false`, `NaN != NaN` is `true`, every ordering comparison is
`false`), renders as `NaN`, and is enforced as a reserved word in binding
position (`let NaN = 5` → `Error[reserved-word]`).

## Task Details

- **ID:** P1-015
- **Title:** NaN literal, propagation through arithmetic, comparison semantics
- **Phase:** P1: Core Calculator
- **Priority:** 3
- **Complexity:** low

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-007 | Comparison and equality operators | done |

P1-007 delivered `EvaluateRelational` / `BooleanValue` and the `== != < <= > >=`
operators that this slice extends with NaN semantics. Verified `done` in
`management/backlog.yaml`.

## Key Architectural Decisions

1. **`NaNValue` is a new fieldless sealed record under `CalcValue`.** CLAUDE.md's
   value model explicitly lists `NaNValue` as a DU variant. NaN carries no payload
   (it is a single distinguished value), so a parameterless `sealed record` is the
   right shape — same pattern as the other variants, immutable by construction.
   Record equality means `new NaNValue() == new NaNValue()` is `true` at the *C#*
   level; that is fine — the calculator-level `NaN == NaN → false` semantics live
   in the evaluator's relational path, NOT in record equality, and nothing in the
   codebase compares `CalcValue`s with `==` to decide calc semantics.

2. **`NaN` is a keyword/literal, not an identifier.** It joins `true`/`false` as a
   lexer keyword (`TokenKind.NaN`), parses to a new `NaNLiteral` AST node, and
   evaluates to `NaNValue`. This mirrors the existing boolean-literal pipeline
   exactly and keeps `NaN` un-rebindable by construction (an identifier token never
   reaches the binding name in `let NaN = …`).

3. **Reserved-word enforcement happens in the parser's `let` path.** Because `NaN`
   now lexes as `TokenKind.NaN` (not `Identifier`), `let NaN = 5` would otherwise
   hit the generic "expected a name after 'let'" *parse* error. The task requires
   `ErrorKind.ReservedWord`. We add a targeted check in `ParseLet`: when the token
   immediately after `let` is `TokenKind.NaN`, raise `ReservedWord`. Scope is kept
   to `NaN` only — the broader "reserve `if`/`then`/`else`/`unit`/`load` in binding
   position" sweep is out of scope for this slice and not in the behaviors.

4. **Propagation is a short-circuit check at the top of each operator path.**
   - `EvaluateBinary`: if either operand is `NaNValue` and the operator is
     arithmetic (`+ - * / % ^`), return `NaNValue` *before* the zero-guards, so
     `NaN / 0` and `NaN % 0` yield `NaN` (NaN-ness dominates division-by-zero —
     the operand is already "not a number", so there is no meaningful division to
     reject). This matches IEEE, where `NaN / 0` is `NaN`, not a trap.
   - `EvaluateRelational`: `NaN` on either side → `==` and all ordering operators
     yield `false`; `!=` yields `true`. Checked before the boolean/complex/numeric
     branches.
   - `EvaluateUnary` (`Negate`): `-NaN → NaN`. (`!NaN` stays a type error — logical
     not is boolean-only, unchanged.)

5. **`NaN` is the float-domain "not a number"; mixing it with complex or boolean
   operands is governed by the same NaN-dominates rule.** `NaN + true` → because
   the NaN short-circuit runs first, this returns `NaN` rather than a boolean type
   error. This is acceptable and arguably correct for this slice (NaN is contagious);
   it is not contradicted by any behavior or spec example. Documented as an edge
   case below.

6. **Exit code for `let NaN = 5` is 3.** `ReservedWord` is not `ErrorKind.Parse`,
   so `Program.RunSource` maps it to exit 3 — identical to the existing `let ans = 5`
   behavior. The integration test asserts exit 3 + `Error[reserved-word]`.

## Implementation Steps

Steps are ordered by blast radius: the leaf value type first (no dependents),
then the lexer keyword, the AST node, the parser wiring, the evaluator
propagation, the formatter, and finally the cross-cutting CLI/golden/integration
surface.

---

### Step 1: Add the `NaNValue` runtime type

**Rationale:** A new leaf in the `CalcValue` DU with zero dependents. Everything
downstream (evaluator, formatter) references it, so it must exist first. Smallest
possible blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Types/NaNValue.cs` | create | New sealed record variant of `CalcValue`. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | (later steps) assert `NaNValue` results. |

#### New Code

```csharp
namespace Calc.Core.Types;

/// <summary>
/// The floating-point "not a number" value. Arises from a <c>NaN</c> literal
/// (and, in later phases, from CSV empty cells). It propagates through every
/// arithmetic operation (any arithmetic involving NaN yields NaN) and follows
/// IEEE comparison rules: <c>NaN == NaN</c> is <see langword="false"/>,
/// <c>NaN != NaN</c> is <see langword="true"/>, and every ordering comparison
/// against NaN is <see langword="false"/> (spec §"Special Values").
/// </summary>
public sealed record NaNValue : CalcValue;
```

#### Tests to Write FIRST (RED phase)

No dedicated test for the bare type; it is exercised through the evaluator and
formatter steps below. (A type with no behavior of its own is covered by the
behaviors that consume it — consistent with `BooleanValue`, which has no
standalone test.)

#### Impact on Existing Tests

- None. New file, no existing references.

---

### Step 2: Lex `NaN` as a keyword token

**Rationale:** The lexer is the entry point of the pipeline; the parser step
depends on the new token kind existing. No existing token changes, so this is
additive and cannot break current lexing.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `NaN` member with XML doc. |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Recognize `NaN` in `KeywordKind`. |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | Assert `NaN` lexes to `TokenKind.NaN`. |

#### Current Code (`Lexer.KeywordKind`)

```csharp
private static TokenKind KeywordKind(string lexeme) => lexeme switch
{
    "let" => TokenKind.Let,
    "true" => TokenKind.True,
    "false" => TokenKind.False,
    "if" => TokenKind.If,
    "then" => TokenKind.Then,
    "else" => TokenKind.Else,
    _ => TokenKind.Identifier,
};
```

#### New Code

```csharp
private static TokenKind KeywordKind(string lexeme) => lexeme switch
{
    "let" => TokenKind.Let,
    "true" => TokenKind.True,
    "false" => TokenKind.False,
    "if" => TokenKind.If,
    "then" => TokenKind.Then,
    "else" => TokenKind.Else,
    "NaN" => TokenKind.NaN,
    _ => TokenKind.Identifier,
};
```

`TokenKind.cs` adds (placed after `Else`):

```csharp
/// <summary>The <c>NaN</c> (not-a-number) literal keyword.</summary>
NaN,
```

#### Tests to Write FIRST (RED phase)

In `LexerTests.cs`:

```csharp
[Fact]
public void Tokenize_NaN_ProducesNaNKeyword()
{
    var tokens = new Lexer("NaN").Tokenize();
    Assert.Equal(TokenKind.NaN, tokens[0].Kind);
    Assert.Equal("NaN", tokens[0].Lexeme);
}

[Fact]
public void Tokenize_NaNFollowedByLetters_IsIdentifier()
{
    // 'NaNny' is a normal identifier — the keyword match is exact, not a prefix.
    var tokens = new Lexer("NaNny").Tokenize();
    Assert.Equal(TokenKind.Identifier, tokens[0].Kind);
    Assert.Equal("NaNny", tokens[0].Lexeme);
}
```

#### Impact on Existing Tests

- None. `NaN` was previously lexed as an `Identifier` (then resolved as an
  undefined name); no test relies on that. Identifier scanning is unchanged for
  every other lexeme.

---

### Step 3: Add the `NaNLiteral` AST node

**Rationale:** The parser produces it and the evaluator consumes it; it must
exist before either is wired. Additive leaf in the `Expr` hierarchy.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/NaNLiteral.cs` | create | New `Expr` record for the `NaN` literal. |

#### New Code

```csharp
namespace Calc.Core.Ast;

/// <summary>The <c>NaN</c> (not-a-number) literal. Evaluates to a
/// <see cref="Types.NaNValue"/>.</summary>
public sealed record NaNLiteral : Expr;
```

(Modeled on `BooleanLiteral`, which is a one-line `Expr` record. `Span` is the
`init`-only property inherited from `Expr` and set by the parser, exactly as for
`BooleanLiteral`.)

#### Tests to Write FIRST (RED phase)

Covered through the parser and evaluator steps; no standalone AST test (matches
how `BooleanLiteral` is tested only via parser/evaluator).

#### Impact on Existing Tests

- None. New file.

---

### Step 4: Parse `NaN` to `NaNLiteral` and reserve it in binding position

**Rationale:** Wires the new token into the expression grammar and adds the
reserved-word guard. Depends on Steps 2 and 3. Touches two `Parser` methods
(`ParsePrefix`, `ParseLet`) plus the argument-start predicate.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Prefix-parse `NaN`; reserve it after `let`; allow it as a function argument. |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Assert `NaN` parses to `NaNLiteral`; `let NaN` raises `ReservedWord`. |

#### Current Code (`ParsePrefix`, boolean arms)

```csharp
case TokenKind.True:
    Advance();
    return new BooleanLiteral(true) { Span = token.Span };

case TokenKind.False:
    Advance();
    return new BooleanLiteral(false) { Span = token.Span };
```

#### New Code (add a `NaN` arm next to the boolean literals)

```csharp
case TokenKind.NaN:
    Advance();
    return new NaNLiteral { Span = token.Span };
```

#### Current Code (`ParseLet`, name check)

```csharp
var letToken = Advance(); // consume 'let'

if (Current.Kind != TokenKind.Identifier)
{
    throw new CalcError(ErrorKind.Parse, Current.Span, "expected a name after 'let'");
}
```

#### New Code (reserve `NaN` before the generic name check)

```csharp
var letToken = Advance(); // consume 'let'

// 'NaN' is a reserved literal (spec §"Reserved Words") and cannot be a binding
// name. It lexes as TokenKind.NaN, so guard it explicitly here — otherwise the
// generic "expected a name" check below would mislabel it as a parse error.
if (Current.Kind == TokenKind.NaN)
{
    throw new CalcError(
        ErrorKind.ReservedWord, Current.Span,
        "'NaN' is a reserved literal and cannot be rebound",
        hint: "'NaN' is the not-a-number value; choose a different name");
}

if (Current.Kind != TokenKind.Identifier)
{
    throw new CalcError(ErrorKind.Parse, Current.Span, "expected a name after 'let'");
}
```

#### Current Code (`CanStartArgument` default arm)

```csharp
_ => Current.Kind is
    TokenKind.Integer or TokenKind.Float or TokenKind.Complex or
    TokenKind.Identifier or TokenKind.LParen or
    TokenKind.True or TokenKind.False or TokenKind.If,
```

#### New Code (allow `NaN` as a function argument, e.g. `abs NaN`)

```csharp
_ => Current.Kind is
    TokenKind.Integer or TokenKind.Float or TokenKind.Complex or
    TokenKind.Identifier or TokenKind.LParen or
    TokenKind.True or TokenKind.False or TokenKind.If or TokenKind.NaN,
```

#### Tests to Write FIRST (RED phase)

In `ParserTests.cs`:

```csharp
[Fact]
public void Parse_NaN_ProducesNaNLiteral()
{
    var program = Parse("NaN");
    var stmt = Assert.Single(program.Statements);
    Assert.IsType<NaNLiteral>(stmt);
}

[Fact]
public void Parse_LetNaN_ThrowsReservedWord()
{
    var error = Assert.Throws<CalcError>(() => Parse("let NaN = 5"));
    Assert.Equal(ErrorKind.ReservedWord, error.Kind);
}
```

(Use the existing `Parse` helper in `ParserTests.cs`; mirror its current style.)

#### Impact on Existing Tests

- None. `NaN` was an undefined identifier before; no parser test asserted that.
  All other prefix/let/application paths are unchanged.

---

### Step 5: Evaluate `NaNLiteral` and propagate through arithmetic, unary, and comparisons

**Rationale:** The behavioral core. Depends on Steps 1, 3, 4. Touches
`Evaluate` (dispatch), `EvaluateUnary` (negate), `EvaluateBinary` (arithmetic
short-circuit), and `EvaluateRelational` (IEEE comparison). Ordered after the
front-end so the literal can actually reach the evaluator.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Dispatch `NaNLiteral`; propagate NaN through unary, arithmetic, and relational paths. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | NaN literal, propagation, and comparison tests. |

#### New Code — `Evaluate` dispatch (add next to `BooleanLiteral`)

```csharp
BooleanLiteral b => new BooleanValue(b.Value),
NaNLiteral => new NaNValue(),
Identifier id => ResolveName(id, env),
```

#### New Code — `EvaluateBinary` arithmetic short-circuit

Insert immediately after the relational dispatch returns (so comparisons handle
their own NaN rules) and **before** the complex-promotion / Div / Mod / Pow
guards, so `NaN / 0` and `NaN % 0` yield `NaN` rather than a division error:

```csharp
// NaN dominates arithmetic: any arithmetic operator with a NaN operand yields
// NaN, regardless of the other operand. This runs BEFORE the division and modulo
// zero-guards so `NaN / 0` → NaN (IEEE: an operand that is already not-a-number
// has no division to reject). Relational operators are handled above with their
// own IEEE rules, so they never reach here.
if (left is NaNValue || right is NaNValue)
{
    return new NaNValue();
}
```

(Placement: directly after the `EvaluateRelational` block, before the
`left is ComplexValue || right is ComplexValue` block.)

#### New Code — `EvaluateUnary` negate arm

```csharp
UnaryOperator.Negate => operand switch
{
    IntegerValue i => NegateInteger(i.Value),
    ScalarValue s => new ScalarValue(-s.Value, s.IsFloat),
    ComplexValue c => new ComplexValue(-c.Real, -c.Imaginary),
    NaNValue => new NaNValue(),          // -NaN is NaN
    BooleanValue => throw new CalcError(/* unchanged */ ...),
    _ => throw new InvalidOperationException(...),
},
```

#### New Code — `EvaluateRelational` IEEE NaN rules

Insert at the very top of `EvaluateRelational`, before the equality/ordering
branches:

```csharp
// IEEE NaN comparison semantics (spec §"Special Values"): every comparison
// involving NaN is false, EXCEPT '!=' which is true. This dominates the
// boolean/complex/numeric branches below.
if (left is NaNValue || right is NaNValue)
{
    return new BooleanValue(op == BinaryOperator.Ne);
}
```

#### Tests to Write FIRST (RED phase)

In `EvaluatorTests.cs`:

```csharp
[Fact]
public void Eval_NaNLiteral_ReturnsNaNValue() =>
    Assert.IsType<NaNValue>(Evaluate("NaN"));

[Theory]
[InlineData("NaN + 5")]
[InlineData("NaN * 0")]
[InlineData("5 - NaN")]
[InlineData("NaN / 2")]
[InlineData("NaN / 0")]   // NaN dominates division-by-zero
[InlineData("NaN % 0")]   // NaN dominates modulo-by-zero
[InlineData("NaN ^ 2")]
[InlineData("2 ^ NaN")]
[InlineData("-NaN")]
public void Eval_ArithmeticWithNaN_PropagatesNaN(string src) =>
    Assert.IsType<NaNValue>(Evaluate(src));

[Theory]
[InlineData("NaN == NaN", false)]
[InlineData("NaN != NaN", true)]
[InlineData("NaN < 5", false)]
[InlineData("NaN > 5", false)]
[InlineData("NaN <= 5", false)]
[InlineData("NaN >= 5", false)]
[InlineData("5 == NaN", false)]
[InlineData("5 != NaN", true)]
public void Eval_ComparisonWithNaN_FollowsIeee(string src, bool expected)
{
    var value = Assert.IsType<BooleanValue>(Evaluate(src));
    Assert.Equal(expected, value.Value);
}

[Fact]
public void Eval_NaNFlowsThroughBinding()
{
    // `let missing = NaN; missing + 5` → NaN
    var values = EvaluateAll("let missing = NaN; missing + 5");
    Assert.IsType<NaNValue>(Assert.Single(values));
}

[Fact]
public void Eval_LetNaN_ThrowsReservedWord()
{
    var error = Assert.Throws<CalcError>(() => EvaluateAll("let NaN = 5"));
    Assert.Equal(ErrorKind.ReservedWord, error.Kind);
}
```

#### Impact on Existing Tests

- None. NaN was never reachable as a value before this slice, so no existing
  evaluator assertion changes. The relational and arithmetic paths gain a guard
  that only fires on a `NaNValue` operand, which no prior test produces.

---

### Step 6: Format `NaNValue` as `NaN`

**Rationale:** Makes the value observable. Depends on Step 1. The formatter
switch must handle every variant (an unhandled variant is a bug, not a default),
so this is required for the build to be correct, not just for output.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | Add `NaNValue => "NaN"` arm. |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | Assert `NaNValue` formats to `"NaN"`. |

#### Current Code (`ValueFormatter.Format`)

```csharp
BooleanValue b => b.Value ? "true" : "false",
Types.ComplexValue c => FormatComplex(c, precision),
```

#### New Code

```csharp
BooleanValue b => b.Value ? "true" : "false",
NaNValue => "NaN",
Types.ComplexValue c => FormatComplex(c, precision),
```

#### Tests to Write FIRST (RED phase)

In `ValueFormatterTests.cs`:

```csharp
[Fact]
public void Format_NaNValue_PrintsNaN() =>
    Assert.Equal("NaN", ValueFormatter.Format(new NaNValue()));
```

#### Impact on Existing Tests

- None. New arm; no existing value formats to `"NaN"`.

---

### Step 7: Golden examples, CLI help, and integration tests

**Rationale:** The cross-cutting completeness surface — exercised last because it
depends on the whole pipeline working end-to-end. Adds the spec examples to the
golden corpus (the unfakeable oracle), a help-text mention, and a real-binary
integration test (required by the Definition of Done).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `NaN` section with `#=>` examples; regenerate the corpus. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Via `python3 scripts/gen-golden.py` (never hand-edited). |
| `src/Calc.Cli/Program.cs` | modify | Mention `NaN` in the help text (keep help honest with shipped behavior). |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Real-binary NaN propagation + comparison + reserved-word tests. |

#### New Code — `docs/golden/examples.md` (new section)

```markdown
## NaN semantics (spec §"Special Values") — P1-015

```calc
NaN                    #=> NaN
NaN + 5                #=> NaN
NaN * 0                #=> NaN
5 - NaN                #=> NaN
NaN == NaN             #=> false
NaN != NaN             #=> true
NaN < 5                #=> false
NaN > 5                #=> false
let missing = NaN; missing + 5   #=> NaN
```
```

Then run `python3 scripts/gen-golden.py` to refresh `golden-examples.tsv`
(CI's `gen-golden.py --check` enforces freshness). Note `gen-golden.py` reads
`docs/golden/*.md`, not the spec directly — the spec's NaN block is a plain
fence and is not auto-scanned, so adding the examples to `examples.md` is the
correct mechanism.

#### New Code — `Program.HelpText()` (extend the constants/notes area)

Add a one-line mention so the help text matches shipped behavior, e.g. alongside
the constants/functions block:

```
Special values: NaN (not-a-number; propagates through arithmetic; NaN != NaN)
```

(Exact placement chosen during execute to read cleanly; the rule is only that
help must not advertise anything not shipped, and must mention this shipped
literal.)

#### New Code — `CliTests.cs`

```csharp
[Theory]
[InlineData("NaN + 5", "NaN")]
[InlineData("NaN * 0", "NaN")]
[InlineData("5 - NaN", "NaN")]
[InlineData("NaN == NaN", "false")]
[InlineData("NaN != NaN", "true")]
[InlineData("NaN < 5", "false")]
[InlineData("NaN > 5", "false")]
[InlineData("let missing = NaN; missing + 5", "NaN")]
public void Cli_NaNSemantics_PrintsResultExit0(string expression, string expected)
{
    var result = RunCli("-e", expression);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_LetNaN_WritesStderrExit3()
{
    var result = RunCli("-e", "let NaN = 5");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[reserved-word]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests

- `gen-golden.py --check` would FAIL until the corpus is regenerated — fix by
  running `python3 scripts/gen-golden.py` and committing the updated TSV.
- `Cli_Help_*` tests assert on `-e` presence only; adding a help line does not
  break them.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_NaN_*` (new) | adds | write new |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_NaN_*`, `Parse_LetNaN_*` (new) | adds | write new |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_*NaN*` (new) | adds | write new |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | `Format_NaNValue_*` (new) | adds | write new |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_NaN*` (new) | adds | write new |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated) | regenerated | run `gen-golden.py` |
| — | any existing test | none | NaN was previously undefined; no behavior changes |

## Risks and Edge Cases

- **Edge case — `NaN / 0` and `NaN % 0`:** NaN must dominate the zero-guard so
  these yield `NaN`, not `Error[division-by-zero]`. **Handling:** the arithmetic
  NaN short-circuit is placed *before* the Div/Mod guards in `EvaluateBinary`.
  Both are covered by explicit `[InlineData]` cases.

- **Edge case — `NaN` mixed with `complex` / `boolean` operands** (`NaN + (1+2i)`,
  `NaN + true`): the NaN short-circuit runs first, so the result is `NaN` rather
  than a complex value or a boolean type error. **Decision:** acceptable — NaN is
  contagious and this contradicts no behavior or spec example. Not asserted as a
  behavior, but noted so a reviewer does not flag it as a regression.

- **Edge case — `NaNny`, `NaN_x` identifiers:** the keyword match is exact
  (whole-lexeme `switch`), so identifiers that merely start with `NaN` stay
  identifiers. **Handling:** covered by `Tokenize_NaNFollowedByLetters_IsIdentifier`.

- **Risk — `let NaN = 5` exit code / error kind:** must be `ReservedWord` (exit 3),
  not `Parse` (exit 2). Because `NaN` lexes as a keyword, the naive path would
  produce a parse error. **Mitigation:** the explicit `ParseLet` guard, with both
  a unit test (`Parse_LetNaN_ThrowsReservedWord`) and an integration test
  (`Cli_LetNaN_WritesStderrExit3`) pinning the kind and exit code.

- **Risk — formatter exhaustiveness:** the `CalcValue` switch must handle the new
  variant or fall through to the `InvalidOperationException` default.
  **Mitigation:** Step 6 adds the explicit `NaNValue => "NaN"` arm; the formatter
  test pins it.

- **Risk — `Calc.Core` boundary:** all changes live in `Calc.Core` (Types, Lexing,
  Ast, Parsing, Evaluation) plus `Calc.Cli` help text and test projects. No new
  I/O, console, or filesystem dependency is introduced into `Calc.Core`.
  **Mitigation:** confirmed by file list; the boundary holds.

- **Risk — record equality on `NaNValue`:** `new NaNValue() == new NaNValue()` is
  `true` at the C# record level, which superficially conflicts with calc's
  `NaN == NaN → false`. **Mitigation:** calc-level equality is decided solely in
  `EvaluateRelational`, never via `CalcValue.Equals`. No code path uses record
  equality to compute calc semantics, so there is no conflict. Documented here so
  a reviewer does not "fix" the record into a non-equal type unnecessarily.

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
dotnet run --project src/Calc.Cli -- -e "NaN + 5"     # prints NaN
dotnet run --project src/Calc.Cli -- -e "NaN == NaN"  # prints false
dotnet run --project src/Calc.Cli -- -e "NaN != NaN"  # prints true
dotnet run --project src/Calc.Cli -- -e "let NaN = 5" # Error[reserved-word], exit 3
```
