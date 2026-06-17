# Implementation Plan: P3-008

## Overview
Add arrow lambdas `(x -> body)` and underscore shorthand `(_ * 2)` to the lexer, AST,
and parser (parsing, underscore desugaring, arity), plus the inline-only guard that
rejects lambdas standalone, in `let` right-hand sides, and in function-return positions
with `Error[lambda-not-value]`. Actually invoking lambdas is deferred to P3-010.

## Task Details
- **ID:** P3-008
- **Title:** Arrow lambdas and underscore shorthand (parse + arity, inline-only)
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-001 | Vector literals and indexing | done |

## Key Architectural Decisions (resolved open questions)

- **D1 — Combined `Arrow` token.** Add a combined `TokenKind.Arrow` (`->`) lexed in
  `TwoCharKind`, rather than parsing `Minus` + `Greater` adjacency. Matches the
  engineering doc and gives the parser a clean single-token lookahead.
- **D2 — No `UnderscoreLambda` AST node.** Desugar `_` lambdas to `ArrowLambda`
  immediately in the parser. The evaluator never sees an underscore form; adding a
  node the evaluator never handles would be a CLAUDE.md "unhandled variant" liability
  for no test benefit.
- **D3 — Synthetic underscore parameter name is `"_"`.** `_` is already a reserved word
  (cannot be a user identifier), so it cannot collide with any real name in scope. This
  is safer than the doc's `_arg` (which *is* typeable). Define it as a parser constant
  `SyntheticLambdaParam = "_"` so a future rename (for P3-010 binding) is one line.
- **D4 — Lambda-vs-grouped disambiguation via finite lookahead** at the `(` in
  `ParsePrefix`: `IDENT {IDENT} Arrow` → arrow lambda; a top-level `Underscore` before
  the matching `RParen` → underscore lambda; otherwise grouped expression.
- **D5 — Two complementary inline-only guards, both `ErrorKind.LambdaNotValue`
  (≠ `Parse` → exit 3):**
  1. **Eval-time** arm in `Evaluator.Evaluate` for `ArrowLambda` → behavior 1
     (standalone) + backstop.
  2. **Parse-time** structural rejection for `let` RHS (behavior 2, needs the
     binding-specific hint) and function-return positions (behavior 3, body is never
     evaluated at definition time). Mirrors the confirmed `RejectUnitInBody` precedent:
     a parse-phase check that uses a **non-`Parse`** `ErrorKind`, so `Program.cs` maps
     it to **exit 3** (verified: `Program.cs:77` `return error.Kind == ErrorKind.Parse ? 2 : 3;`
     and integration test `Cli_UnitInsideFunctionBody_ExitsThree`).
- **D6 — Duplicate params `(x x -> ...)`:** out of scope; accept silently (binding
  semantics land with invocation in P3-010).
- **D7 — Degenerate forms:** `(-> x)`, `(x ->)`, bare `1 + _` → `ErrorKind.Parse`
  (exit 2, genuine syntax errors). `(_)` → harmless identity arrow lambda arity 1.
  Nested `(x -> (y -> ...))` → parses; never crashes.

## Implementation Steps

### Step 1: Add `ErrorKind.LambdaNotValue`
**Rationale:** Zero behavioural coupling; every later step references it. Smallest blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add `LambdaNotValue` enum member |
| `tests/Calc.Core.Tests/Errors/ErrorFormatterTests.cs` | modify | Assert kebab rendering |

#### New Code
```csharp
/// <summary>A lambda used where a value is required — assigned to a name, returned
/// from a function, or evaluated standalone. Lambdas are inline-only (spec §8a, §12).
/// Renders as <c>lambda-not-value</c>.</summary>
LambdaNotValue,
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void KindToken_LambdaNotValue_RendersKebabCase() =>
    Assert.Equal("lambda-not-value", ErrorFormatter.KindToken(ErrorKind.LambdaNotValue));
```
(`ErrorFormatter.KindToken` is `public static` — confirmed `ErrorFormatter.cs:57`; PascalCase → kebab is automatic.)

#### Impact on Existing Tests
- None.

### Step 2: Add `TokenKind.Arrow` and `TokenKind.Underscore`
**Rationale:** Lexer and parser both depend on these enum values; no behaviour yet.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `Arrow` (`->`) and `Underscore` (`_`) |

#### New Code
```csharp
/// <summary>The <c>-&gt;</c> lambda arrow (spec §8a). Valid only inside a
/// parenthesized lambda; binds the entire body up to the closing ')'.</summary>
Arrow,

/// <summary>A bare <c>_</c> lambda placeholder (spec §8a, §"Identifiers"). Distinct
/// from an identifier; underscores inside identifiers (<c>my_var</c>) are unaffected.</summary>
Underscore,
```

#### Impact on Existing Tests
- None.

### Step 3: Lexer — scan `->` (Arrow) and bare `_` (Underscore)
**Rationale:** Small, isolated; unblocks all parser work. Ships together with Step 8 (the
`let _` regression fix) so no integration test breaks.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Add `('-', '>') => TokenKind.Arrow` in `TwoCharKind`; emit `Underscore` for a lexeme of exactly `"_"` |
| `tests/Calc.Core.Tests/Lexing/LexerTests.cs` | modify | Token tests |

#### Current Code (Lexer.cs, identifier branch ~lines 187-201)
```csharp
// (after computing `lexeme` for an identifier run)
tokens.Add(new Token(KeywordKind(lexeme), lexeme, span, null));
```

#### New Code
```csharp
// In TwoCharKind(char c, char next) — checked before SingleCharKind:
('-', '>') => TokenKind.Arrow,

// In the identifier branch, before the keyword classification:
if (lexeme == "_")
{
    tokens.Add(new Token(TokenKind.Underscore, "_", span, null));
    continue;
}
tokens.Add(new Token(KeywordKind(lexeme), lexeme, span, null));
```
Note: `->` is reached only when the digit-prefixed complex-suffix scanner did not consume
the `-` (it consumes `+`/`-` only when immediately followed by an ASCII digit; `>` is not a
digit, so it backtracks cleanly). `my_var`, `_x`, `temp_c` keep lexeme ≠ `"_"` → stay identifiers.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("->")]
public void Tokenize_Arrow_ProducesArrowToken(string src)
{
    var t = new Lexer(src).Tokenize();
    Assert.Equal(TokenKind.Arrow, t[0].Kind);
    Assert.Equal("->", t[0].Lexeme);
}

[Fact]
public void Tokenize_BareUnderscore_ProducesUnderscoreToken() =>
    Assert.Equal(TokenKind.Underscore, new Lexer("_").Tokenize()[0].Kind);

[Theory]
[InlineData("my_var")]
[InlineData("_x")]
[InlineData("temp_c")]
public void Tokenize_UnderscoreInIdentifier_StaysIdentifier(string src) =>
    Assert.Equal(TokenKind.Identifier, new Lexer(src).Tokenize()[0].Kind);

[Fact]
public void Tokenize_MinusGreater_WithSpaces_IsArrowNotMinusThenGreater()
{
    var k = new Lexer("x -> y").Tokenize().Select(t => t.Kind).ToArray();
    Assert.Equal(
        new[] { TokenKind.Identifier, TokenKind.Arrow, TokenKind.Identifier, TokenKind.Eof },
        k);
}

[Fact]
public void Tokenize_DigitMinusGreater_DoesNotMisreadComplex()
{
    var kinds = new Lexer("2 -> 3").Tokenize().Select(t => t.Kind).ToArray();
    Assert.Contains(TokenKind.Arrow, kinds);
    Assert.DoesNotContain(TokenKind.Complex, kinds);
}
```

#### Impact on Existing Tests
- Complex-literal tests (`3+4i`, `3-4i`): unaffected (`->` requires `>`, never a digit).

### Step 4: Add `ArrowLambda` AST node
**Rationale:** Parser produces it, evaluator consumes it. Pure additive type.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/ArrowLambda.cs` | create | New sealed record `Expr` node |

#### New Code
```csharp
using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A lambda <c>(params -&gt; body)</c> (spec §8a). NOT a value: lambdas are inline-only
/// arguments to higher-order functions and may not be named, returned, or evaluated
/// standalone (spec §12). Underscore lambdas <c>(_ * 2)</c> are desugared by the parser
/// into this node with a single synthetic parameter, so the evaluator never sees an
/// underscore form. Evaluating one directly raises
/// <see cref="Errors.ErrorKind.LambdaNotValue"/>.
/// </summary>
/// <param name="Params">The positional parameter names (≥ 1).</param>
/// <param name="Body">The lambda body expression.</param>
public sealed record ArrowLambda(ImmutableArray<string> Params, Expr Body) : Expr;
```

#### Impact on Existing Tests
- None (covered by Step 5 parser tests). `TypeName`, `ValueFormatter`, `Session`,
  `BuiltinFunctions` switch over `CalcValue`, not `Expr`, so they are untouched.

### Step 5: Parser — lambda detection, arrow parsing, underscore desugaring
**Rationale:** Bulk of new behaviour (behaviors 4, 5, 6, 7). Depends on Steps 2–4.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | `LParen` lambda detection; `ParseArrowLambda`; `ParseUnderscoreLambda`; `Underscore` prefix case; helpers |
| `tests/Calc.Core.Tests/Parsing/ParserTests.cs` | modify | AST-shape tests |

#### Current Code (Parser.cs, `ParsePrefix` `LParen` ~lines 647-651)
```csharp
case TokenKind.LParen:
    Advance();
    var inner = ParseExpr(0);
    Expect(TokenKind.RParen, "expected ')'");
    return inner;
```

#### New Code
```csharp
private const string SyntheticLambdaParam = "_";

// ParsePrefix:
case TokenKind.LParen:
{
    var lparen = Advance();                       // consume '('
    if (LooksLikeArrowLambda())
        return ParseArrowLambda(lparen);
    if (ContainsTopLevelUnderscoreBeforeRParen())
        return ParseUnderscoreLambda(lparen);
    var inner = ParseExpr(0);
    Expect(TokenKind.RParen, "expected ')'");
    return inner;
}

case TokenKind.Underscore:
    // Inside an underscore-lambda body this becomes the synthetic param. A bare `_`
    // outside a lambda is a parse error (D7).
    Advance();
    return new Identifier(SyntheticLambdaParam) { Span = token.Span };

// --- helpers ---
private bool LooksLikeArrowLambda()
{
    var i = _pos;
    if (_tokens[i].Kind != TokenKind.Identifier) return false;
    while (i < _tokens.Count && _tokens[i].Kind == TokenKind.Identifier) i++;
    return i < _tokens.Count && _tokens[i].Kind == TokenKind.Arrow;
}

private bool ContainsTopLevelUnderscoreBeforeRParen()
{
    var depth = 0;
    for (var i = _pos; i < _tokens.Count; i++)
    {
        var k = _tokens[i].Kind;
        if (k is TokenKind.LParen or TokenKind.LBracket) depth++;
        else if (k is TokenKind.RBracket) depth--;
        else if (k == TokenKind.RParen) { if (depth == 0) return false; depth--; }
        else if (k == TokenKind.Underscore && depth == 0) return true;
        else if (k == TokenKind.Eof) return false;
    }
    return false;
}

private Expr ParseArrowLambda(Token lparen)
{
    var paramNames = ImmutableArray.CreateBuilder<string>();
    while (Current.Kind == TokenKind.Identifier)
    {
        var p = Advance();
        ReservedWords.Validate(p.Lexeme, p.Span);    // rejects soft keywords / ans as params
        paramNames.Add(p.Lexeme);
    }
    Expect(TokenKind.Arrow, "expected '->' in lambda");
    var body = ParseExpr(0);                          // arrow binds the entire body
    var close = Current;
    Expect(TokenKind.RParen, "expected ')' to close the lambda");
    return new ArrowLambda(paramNames.ToImmutable(), body) { Span = BracketSpan(lparen, close) };
}

private Expr ParseUnderscoreLambda(Token lparen)
{
    var body = ParseExpr(0);                          // `_` tokens become Identifier("_")
    var close = Current;
    Expect(TokenKind.RParen, "expected ')' to close the lambda");
    return new ArrowLambda(ImmutableArray.Create(SyntheticLambdaParam), body)
        { Span = BracketSpan(lparen, close) };
}
```
Note: `BracketSpan(open, close)` is the existing helper used for vector/paren spans — the
executor should reuse whatever span-combining helper the parser already exposes (verify the
exact name during implementation; `SpanOf`/`BracketSpan` exist in the file).

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] // behavior 5/general
public void Parse_ArrowLambda_SingleParam_ProducesArrowLambda()
{
    var lambda = Assert.IsType<ArrowLambda>(Parse("(x -> x * 2)"));
    Assert.Equal(new[] { "x" }, lambda.Params);
    var body = Assert.IsType<BinaryOp>(lambda.Body);
    Assert.Equal(BinaryOperator.Mul, body.Op);
}

[Fact] // behavior 4 — arrow binds whole body
public void Parse_ArrowLambda_ArrowBindsWholeBody()
{
    var lambda = Assert.IsType<ArrowLambda>(Parse("(x -> x * 2 + 1)"));
    var add = Assert.IsType<BinaryOp>(lambda.Body);
    Assert.Equal(BinaryOperator.Add, add.Op);
    Assert.Equal(BinaryOperator.Mul, Assert.IsType<BinaryOp>(add.Left).Op);
}

[Fact] // behavior 5
public void Parse_ArrowLambda_TwoParams_ProducesTwoParamList()
{
    var lambda = Assert.IsType<ArrowLambda>(Parse("(x y -> x + y)"));
    Assert.Equal(new[] { "x", "y" }, lambda.Params);
}

[Fact]
public void Parse_ArrowLambda_ThreeParams()
{
    var lambda = Assert.IsType<ArrowLambda>(Parse("(a b c -> a + b + c)"));
    Assert.Equal(3, lambda.Params.Length);
}

[Fact] // behavior 6
public void Parse_UnderscoreLambda_DesugarsToSingleParam()
{
    var lambda = Assert.IsType<ArrowLambda>(Parse("(_ * 2)"));
    Assert.Equal(new[] { "_" }, lambda.Params);
    var body = Assert.IsType<BinaryOp>(lambda.Body);
    Assert.Equal("_", Assert.IsType<Identifier>(body.Left).Name);
}

[Fact] // behavior 7
public void Parse_UnderscoreLambda_BothUnderscoresBindSameParam()
{
    var lambda = Assert.IsType<ArrowLambda>(Parse("(_ * _)"));
    Assert.Single(lambda.Params);
    var body = Assert.IsType<BinaryOp>(lambda.Body);
    Assert.Equal("_", Assert.IsType<Identifier>(body.Left).Name);
    Assert.Equal("_", Assert.IsType<Identifier>(body.Right).Name);
}

[Fact]
public void Parse_GroupedExpr_SingleIdent_IsNotLambda() =>
    Assert.IsType<Identifier>(Parse("(x)"));

[Fact]
public void Parse_GroupedExpr_BinaryOp_IsNotLambda() =>
    Assert.IsType<BinaryOp>(Parse("(x + y)"));

[Fact]
public void Parse_ArrowWithNoParams_IsParseError() =>
    Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("(-> x)")).Kind);

[Fact]
public void Parse_BareUnderscore_OutsideLambda_IsParseError() =>
    Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("1 + _")).Kind);

[Fact]
public void Parse_WhitespaceAroundArrow_StillLambda() =>
    Assert.IsType<ArrowLambda>(Parse("( x -> y )"));
```
Note on `Parse_BareUnderscore_OutsideLambda_IsParseError`: emitting `Identifier("_")` for a
top-level `_` would instead surface a reserved/undefined error. For a crisp message, the
executor may special-case the `Underscore` prefix to throw `ErrorKind.Parse` ("'_' is only
valid inside a lambda") when not in a lambda body. Either is acceptable for the slice; the
test asserts `Parse`, so prefer the explicit parse-error.

#### Impact on Existing Tests
- None expected. Grouped-expression parsing is preserved on the fall-through path.

### Step 6: Evaluator — reject `ArrowLambda` at normal dispatch (behavior 1)
**Rationale:** Behavior 1 (standalone) + backstop. Avoids the `_ =>` programmer-bug fallback
in the `Evaluate` switch (the only exhaustive switch over `Expr` subtypes).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `ArrowLambda` arm in `Evaluate` |
| `tests/Calc.Core.Tests/Evaluation/EvaluatorTests.cs` | modify | Standalone rejection tests |

#### New Code (in the `Evaluate(Expr, Environment)` switch, before `_ =>`)
```csharp
ArrowLambda lambda => throw new CalcError(
    ErrorKind.LambdaNotValue,
    lambda.Span,
    "lambdas are only valid as arguments to functions",
    hint: "use a lambda inline, e.g. map (x -> x * 2) [1, 2, 3]"),
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] // behavior 1
public void Evaluate_StandaloneArrowLambda_RaisesLambdaNotValue() =>
    Assert.Equal(ErrorKind.LambdaNotValue,
        Assert.Throws<CalcError>(() => Evaluate("(x -> x * 2)")).Kind);

[Fact]
public void Evaluate_StandaloneUnderscoreLambda_RaisesLambdaNotValue() =>
    Assert.Equal(ErrorKind.LambdaNotValue,
        Assert.Throws<CalcError>(() => Evaluate("(_ * 2)")).Kind);
```

#### Impact on Existing Tests
- None.

### Step 7: Parser — inline-only guard for `let` RHS and function bodies (behaviors 2 & 3)
**Rationale:** Behaviors 2 & 3. Parse-time structural rejection using `ErrorKind.LambdaNotValue`
(≠ `Parse` → exit 3), mirroring the confirmed `RejectUnitInBody` precedent. Required because a
function body is stored in a closure and **never** evaluated at definition time, and because
behavior 2 needs the binding-name-specific hint.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Reject lambda in `let` value branch; `RejectLambdaInReturn` in inline + indented bodies |
| `tests/Calc.Core.Tests/Parsing/ParserTests.cs` | modify | Rejection tests |
| `tests/Calc.Core.Tests/Evaluation/EvaluatorTests.cs` | modify | End-to-end rejection tests |

#### New Code
```csharp
// ParseLet, value-binding branch (parameters.Count == 0), after `var value = ParseExpr(0);`
if (value is ArrowLambda)
    throw new CalcError(
        ErrorKind.LambdaNotValue, value.Span,
        "lambdas cannot be assigned to names",
        hint: $"use 'let {nameToken.Lexeme} x = ...' to define a function instead");

// New helper, called in BOTH ParseInlineBody and ParseIndentedBody after the return expr:
private static void RejectLambdaInReturn(Expr returnExpr)
{
    if (returnExpr is ArrowLambda)
        throw new CalcError(
            ErrorKind.LambdaNotValue, returnExpr.Span,
            "lambdas cannot be returned from functions",
            hint: "lambdas are inline-only; pass them directly to map/filter, etc.");
}
```
Wire-up (mirroring `RejectUnitInBody`):
```csharp
// ParseInlineBody:
RejectUnitInBody();
var returnExpr = ParseExpr(0);
RejectLambdaInReturn(returnExpr);
return new FunctionBody(statements.ToImmutable(), returnExpr);
// ParseIndentedBody: same RejectLambdaInReturn(returnExpr) after the return expr is parsed.
```
The exact field/variable name for the `let` binding name token (`nameToken`) must be confirmed
against `ParseLet` during implementation; reuse the existing identifier captured there.

#### Tests to Write FIRST (RED phase)
```csharp
[Fact] // behavior 2
public void Evaluate_LetBindingToLambda_RaisesLambdaNotValue()
{
    var e = Assert.Throws<CalcError>(() => EvaluateAll("let f = (x -> x * 2)"));
    Assert.Equal(ErrorKind.LambdaNotValue, e.Kind);
    Assert.Contains("cannot be assigned", e.Message);
    Assert.Contains("let f x", e.Hint!);
}

[Fact] // behavior 3
public void Evaluate_FunctionReturningLambda_RaisesLambdaNotValue()
{
    var e = Assert.Throws<CalcError>(() => EvaluateAll("let make_adder n = (x -> x + n)"));
    Assert.Equal(ErrorKind.LambdaNotValue, e.Kind);
    Assert.Contains("returned from functions", e.Message);
}

// Parser-side equivalents (close to the code under test):
[Fact]
public void ParseStatement_LetValueLambda_ThrowsLambdaNotValue() =>
    Assert.Equal(ErrorKind.LambdaNotValue,
        Assert.Throws<CalcError>(() => ParseProgram("let f = (x -> x * 2)")).Kind);

[Fact]
public void ParseStatement_FunctionReturnLambda_ThrowsLambdaNotValue() =>
    Assert.Equal(ErrorKind.LambdaNotValue,
        Assert.Throws<CalcError>(() => ParseProgram("let make_adder n = (x -> x + n)")).Kind);
```

#### Impact on Existing Tests
- None (no existing test binds a lambda to a name or returns one).

### Step 8: Regression fix — keep `let _ = ...` / `let f _ = ...` as `Error[reserved-word]`
**Rationale:** Step 3 makes a bare `_` an `Underscore` token; `ParseLet`'s `Current.Kind !=
TokenKind.Identifier` name check would otherwise turn `let _ = 5` into a generic `Parse` error
(exit 2), breaking the integration test `Cli_LetReservedWord_WritesStderrExit3` (`"let _ = 5"`).
**Ships in the same change as Step 3.**

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Reject `Underscore` in `let` name and parameter positions as `ReservedWord` |
| `tests/Calc.Core.Tests/Parsing/ParserTests.cs` | modify | Focused parser tests |

#### New Code
```csharp
// ParseLet, before the binding-name Identifier check:
if (Current.Kind == TokenKind.Underscore)
    throw ReservedWordError("_", Current.Span);

// In the parameter-collection loop (around line 257-268), same guard for a `_` param:
if (Current.Kind == TokenKind.Underscore)
    throw ReservedWordError("_", Current.Span);
```
`ReservedWordError` already exists (`Parser.cs:825`) and produces `ErrorKind.ReservedWord`
(exit 3). (`ReservedWords.Validate("_", span)` is an equivalent alternative with the
lambda-placeholder hint; either is acceptable.)

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void ParseStatement_LetUnderscoreName_ThrowsReservedWord() =>
    Assert.Equal(ErrorKind.ReservedWord,
        Assert.Throws<CalcError>(() => ParseProgram("let _ = 5")).Kind);

[Fact]
public void ParseStatement_LetUnderscoreParam_ThrowsReservedWord() =>
    Assert.Equal(ErrorKind.ReservedWord,
        Assert.Throws<CalcError>(() => ParseProgram("let f _ = 5")).Kind);
```

#### Impact on Existing Tests
- **Fixes** `Cli_LetReservedWord_WritesStderrExit3` (`"let _ = 5"`, `CliTests.cs:1111`), which
  would otherwise regress to exit 2. With this guard it stays `Error[reserved-word]` exit 3.

### Step 9: Integration tests (real binary) — the three observable commands
**Rationale:** DoD requires an integration test exercising the real binary for standalone +
let-RHS lambda errors and exit codes.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Three exit-3 lambda tests |

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Cli_StandaloneLambda_WritesLambdaNotValueExit3()
{
    var r = RunCli("-e", "(x -> x * 2)");
    Assert.Equal(3, r.ExitCode);
    Assert.Contains("Error[lambda-not-value]", r.Stderr);
    Assert.Equal(string.Empty, r.Stdout.Trim());
}

[Fact]
public void Cli_LetBoundLambda_WritesLambdaNotValueExit3()
{
    var r = RunCli("-e", "let f = (x -> x * 2)");
    Assert.Equal(3, r.ExitCode);
    Assert.Contains("Error[lambda-not-value]", r.Stderr);
    Assert.Equal(string.Empty, r.Stdout.Trim());
}

[Fact]
public void Cli_FunctionReturningLambda_WritesLambdaNotValueExit3()
{
    var r = RunCli("-e", "let make_adder n = (x -> x + n)");
    Assert.Equal(3, r.ExitCode);
    Assert.Contains("Error[lambda-not-value]", r.Stderr);
    Assert.Equal(string.Empty, r.Stdout.Trim());
}
```
(Match the existing `RunCli`/result-tuple shape in `CliTests.cs`.)

#### Impact on Existing Tests
- None.

### Step 10: Golden test for the spec §8a lambda-not-value examples
**Rationale:** DoD requires a golden test for the §8a error examples. The `#=>` golden
mechanism (`scripts/gen-golden.py` + `golden-examples.tsv`) is **success-only** and
`Interpreter.Run` throws on `CalcError`, so the §8a REPL-prompt error block (spec lines
927-931) is not auto-extracted. Lock the examples with a hand-written golden-style test via
`Interpreter.TryRun` + `ErrorFormatter` — the same pipeline the CLI prints — **without** touching
`gen-golden.py` or the `.tsv`, so the `gen-golden.py --check` pre-push hook stays green.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/LambdaGoldenTests.cs` | create | Lock §8a error examples |

#### Tests to Write FIRST (RED phase)
```csharp
using Calc.Core;
using Calc.Core.Errors;
using Xunit;

namespace Calc.Golden.Tests;

public class LambdaGoldenTests
{
    [Theory]
    [InlineData("let f = (x -> x * 2)", "lambda-not-value", "cannot be assigned")]
    [InlineData("let make_adder n = (x -> x + n)", "lambda-not-value", "returned from functions")]
    public void SpecLambdaExample_RaisesDocumentedError(
        string input, string kind, string messageFragment)
    {
        var result = Interpreter.TryRun(input);
        Assert.NotNull(result.Error);
        Assert.Equal(kind, ErrorFormatter.KindToken(result.Error!.Value.Kind));
        Assert.Contains(messageFragment, result.Error!.Value.Message);
    }
}
```
(`Interpreter.TryRun` returns a `RunResult` with a nullable `CalcError? Error` — confirmed
`Interpreter.cs:48,76-78`. The executor should confirm the exact member-access shape for the
nullable `CalcError?` during implementation.)

#### Impact on Existing Tests
- None. No `.tsv` change; pre-push `gen-golden.py --check` stays green.

### Step 11: CHANGELOG (completeness contract)
**Rationale:** CLAUDE.md completeness contract + DoD.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `CHANGELOG.md` | modify | `### Added` bullet under `[Unreleased]` for P3-008 |

Bullet: arrow lambdas `(x -> body)` and underscore shorthand `(_ * 2)` parsing, arity, and
underscore desugaring; inline-only guard rejecting lambdas standalone / in `let` RHS / in
function-return positions with `Error[lambda-not-value]`; new `ArrowLambda` AST node, `Arrow`
and `Underscore` tokens, `ErrorKind.LambdaNotValue`. Lambda **invocation** is deferred to P3-010.

**Help text decision:** Do NOT advertise lambda syntax in `--help` this slice — lambdas are not
yet invocable (they only error), so per the "always runnable / invisible until built"
philosophy, help text is deferred to P3-010 when lambdas become usable. No help assertion added.

#### Impact on Existing Tests
- None.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_LetReservedWord_WritesStderrExit3` (`let _ = 5`) | would break without Step 8 | Step 8 keeps it `reserved-word` exit 3 |
| `tests/Calc.Core.Tests/Lexing/LexerTests.cs` | (complex literal tests) | none | `->` never collides with complex suffix |
| All other parser/evaluator/golden tests | — | none | — |
| Golden corpus / `gen-golden.py --check` | — | none | no `.tsv` change |

## Risks and Edge Cases

- **Risk: bare `_` regression (highest).** `_` becoming a token breaks `let _ = ...` →
  **Mitigation:** Step 8 rejects `Underscore` as `ReservedWord` in `let` name/param positions;
  ship with Step 3. Guard: `Cli_LetReservedWord_WritesStderrExit3`.
- **Risk: behavior 3 lazy evaluation / exit code.** Function bodies are stored in a closure and
  never evaluated at definition time, so an eval-time arm can't fire for `make_adder` →
  **Mitigation:** Step 7 parse-time `RejectLambdaInReturn` with `ErrorKind.LambdaNotValue`
  (≠ `Parse` → exit 3), per the `UnitInFunctionBody` precedent.
- **Risk: behavior 2 hint.** The generic eval arm can't produce the binding-name hint →
  **Mitigation:** Step 7 parse-time check in `ParseLet` value branch emits `use 'let f x = ...'`
  and still exits 3; eval arm remains a backstop.
- **Edge case: disambiguation false positives.** `(f x)`, `(x + y)` have no `IDENT+ Arrow`
  adjacency and no top-level `_` → grouped → **Handling:** `LooksLikeArrowLambda` /
  `ContainsTopLevelUnderscoreBeforeRParen` + `Parse_GroupedExpr_*` tests.
- **Edge case: degenerate forms.** `(-> x)`, `(x ->)`, bare `1 + _` → **Handling:** parse error
  (exit 2); `(_)` → harmless identity arrow lambda; nested `(x -> (y -> ...))` → parses, never
  crashes (D7). Tests: `Parse_ArrowWithNoParams_IsParseError`,
  `Parse_BareUnderscore_OutsideLambda_IsParseError`.
- **Edge case: arrow binds whole body (behavior 4).** Body parsed at `ParseExpr(0)` →
  **Handling:** `Parse_ArrowLambda_ArrowBindsWholeBody` asserts `((x*2)+1)`.
- **Risk: golden mechanism mismatch.** `#=>` extractor can't represent errors →
  **Mitigation:** Step 10 hand-written `TryRun`+`ErrorFormatter` golden test; no generator/`.tsv`
  change → `--check` stays green.
- **Risk: coverage ≥ 80%.** New code is small and fully exercised; degenerate-error branches are
  covered by the edge-case tests.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "(x -> x * 2)"                 # Error[lambda-not-value], exit 3
dotnet run --project src/Calc.Cli -- -e "let f = (x -> x * 2)"          # Error[lambda-not-value], exit 3
dotnet run --project src/Calc.Cli -- -e "let make_adder n = (x -> x + n)"  # Error[lambda-not-value], exit 3
```
