# Implementation Plan: P1-030

## Overview

Extend the Pratt parser so a parenthesized, comma-separated argument list —
`f(2, 3)` — is accepted as sugar for curried application, identical to the
existing space-separated form `f 2 3`. No new AST node and no evaluator
change: the fix is confined to `Parser.cs`'s existing juxtaposition loop.

## Task Details

- **ID:** P1-030
- **Title:** Support parenthesized multi-argument function calls f(a, b, c)
- **Phase:** P1: Core Calculator
- **Priority:** 3
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-018 | Function definitions and application | done |

## Design Decision (resolves the task's open question)

**`f(a, b, c)` desugars at parse time into the same left-nested curried
`FunctionApplication` chain the space-separated form produces:**
`f(a, b, c) ≡ f a b c ≡ App(App(App(f, a), b), c)`. This is **not** tuple-call
sugar — the language has no tuple type — it is purely an alternative surface
syntax for curried application. **No new AST node, no `Evaluator.cs` change.**

Justification, confirmed by reading the actual source (not assumed):

- `src/Calc.Core/Ast/FunctionApplication.cs` is already documented as shared
  between the two forms: *"Both the space-separated and parenthesised
  argument forms produce this same node."* `g(4)` and `sqrt(49)` **already**
  go through this exact path today (see below) — they are not calls in a
  distinct sense, they are single-argument juxtaposition where the argument
  happens to be a parenthesized/grouped expression.
- `src/Calc.Core/Evaluation/Evaluator.cs`'s `EvaluateApplication` /
  `Flatten` (~lines 860-935) walks *any* left-nested `FunctionApplication`
  chain back into `(head, args[])` before dispatch — so an AST built by
  folding comma-separated arguments is byte-for-byte indistinguishable from
  one built by folding space-separated arguments. Reusing it means arity
  checking (`ApplyUserFunction`, exact-arity, no partial application — spec
  §1 excludes currying) and builtin dispatch (`BuiltinFunctions.Apply`) need
  **zero** changes to support the new syntax correctly, including their
  error messages and spans.
- **`calc-unified-spec.md` §20 (Grammar Sketch) already specifies this
  exact production** — `apply = postfix { primary | '(' [ args ] ')' }`
  (line 2136) and `args = expr { ',' expr }` (line 2168). The task's own
  scope note flagged this as the open question; having read §20 directly,
  the answer is definitive and requires **no spec edit** — the spec was
  already ahead of the implementation, and per `CLAUDE.md` ("if the two
  disagree, the product spec wins") the parser must simply catch up.
  `calc-unified-spec.md` §4 line 186 (`f(2, 3)  # call (parenthesized, also
  valid)`) is the illustrative example already present; also no edit needed.
- `calc-engineering-design.md` §4.6's PEG grammar (the formal, mechanically
  precise counterpart) has **no** production for the parenthesized call
  form at all — only a bp-table comment (`# bp 28: function application
  (juxtaposition)`). This is the one grammar artifact that is actually
  stale and must be updated (see Step 5 below) — this satisfies the DoD
  item "calc-engineering-design.md §4/§20 grammar sketch updated."

### How today's parser actually works (verified by reading the full file)

`src/Calc.Core/Parsing/Parser.cs`:

- `ParseApplication()` (line 709) is a dedicated juxtaposition loop, **not**
  a Pratt infix/postfix parselet:
  ```csharp
  private Expr ParseApplication()
  {
      var callee = ParsePrefix();
      var calleeSpan = callee.Span;
      while ((callee is Identifier or FunctionApplication) && CanStartArgument(callee))
      {
          var argument = ParseArgument();
          callee = new FunctionApplication(callee, argument, calleeSpan)
          {
              Span = SpanOf(callee, argument),
          };
      }
      return callee;
  }
  ```
- `CanStartArgument` (line 765) already returns `true` for `TokenKind.LParen`
  unconditionally (its `_ => …` default arm, line 790-794) — **the loop
  already fires for `f(...)` today.**
- `ParseArgument()` (line 743) is `=> ParsePrefix()`. For `g(4)`,
  `ParsePrefix()`'s `LParen` case (lines 888-898) parses `(4)` as an
  ordinary *grouped expression* (`LooksLikeArrowLambda()` false,
  `ContainsTopLevelUnderscoreBeforeRParen()` false, so it falls to
  `var inner = ParseExpr(0); Expect(TokenKind.RParen, "expected ')'"); return inner;`),
  returning the bare `NumberLiteral(4)`. So **`g(4)` already produces
  `App(g, 4)` — identical to `g 4`.** This is confirmed by the existing test
  `Parse_ParenSingleArgCall_ProducesApplication` (`ParserTests.cs:612`).
- **Why `f(2, 3)` fails today** (`Error[parse] at col 23: expected ')'`):
  callee `f` is parsed; the loop enters on `LParen`; `ParseArgument()` →
  `ParsePrefix()`'s `LParen` case parses `2` via `ParseExpr(0)`, then hits
  `Expect(TokenKind.RParen, "expected ')'")` (line 896) — but `Current` is
  the comma, not `)`, so it throws right there, *before* the comma can ever
  be interpreted as an argument separator. The bug is that the comma is
  never given a chance to mean anything.
- **Lambda disambiguation is unaffected by design**, because neither lambda
  form uses a top-level comma: `LooksLikeArrowLambda()` (line 1215) matches
  `IDENT {IDENT} Arrow`; `ContainsTopLevelUnderscoreBeforeRParen()` (line
  1227) scans (bracket-depth-aware) for a top-level `_`. Multi-parameter
  lambdas are **space-separated** (`(x y -> x + y)`), and there is no comma
  operator in the language, so a top-level comma inside `(...)` can never
  be part of either lambda form. This removes the disambiguation risk the
  task scope flagged.

## Implementation Steps

### Step 1: RED — write failing tests first

**Rationale:** TDD (mandatory per `CLAUDE.md`); locks the observable and
every edge case as an executable spec before any parser code changes, so the
GREEN step has an unambiguous target and no edge case is discovered late.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add AST-shape tests for the new production and regression guards for existing forms |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add value/arity tests, including the task's exact observable and the `nCr` equivalence behavior |

#### Tests to Write FIRST (RED phase)

Add to `ParserTests.cs` (after `Parse_ParenSingleArgCall_ProducesApplication`,
currently ending at line 618 — insert the new tests there so all
paren-application tests stay grouped):

```csharp
[Fact] // P1-030
public void Parse_ParenMultiArgCall_NestsLikeJuxtaposition()
{
    // f(2, 3) => App(App(f, 2), 3) — identical shape to `f 2 3`
    var outer = Assert.IsType<FunctionApplication>(Parse("f(2, 3)"));
    AssertInteger(3, outer.Argument);
    var inner = Assert.IsType<FunctionApplication>(outer.Callee);
    Assert.Equal("f", Assert.IsType<Identifier>(inner.Callee).Name);
    AssertInteger(2, inner.Argument);
}

[Theory] // P1-030: three+ args, nested calls, negative/expression args, unit args
[InlineData("f(1, 2, 3)")]
[InlineData("f(g(1, 2), 3)")]
[InlineData("f(-2, 3)")]
[InlineData("f(2 + 1, 3 * 4)")]
[InlineData("f(2 m, 3 s)")]
public void Parse_ParenMultiArgCall_Parses(string src) =>
    Assert.IsType<FunctionApplication>(Parse(src));

[Fact] // P1-030: vector argument is one argument, not three (bracket-depth guard)
public void Parse_ParenCallWithVectorArg_IsSingleArgument()
{
    var app = Assert.IsType<FunctionApplication>(Parse("f([1, 2, 3])"));
    Assert.IsType<VectorLiteral>(app.Argument);
}

[Fact] // P1-030: two vector arguments (top-level comma outside the brackets)
public void Parse_ParenCallWithTwoVectorArgs_ProducesTwoArgApplication()
{
    var outer = Assert.IsType<FunctionApplication>(Parse("dot([1, 2], [3, 4])"));
    Assert.IsType<VectorLiteral>(outer.Argument);
    var inner = Assert.IsType<FunctionApplication>(outer.Callee);
    Assert.IsType<VectorLiteral>(inner.Argument);
}

[Fact] // P1-030 regression guard: single-arg paren call is unchanged (P1-018 behavior)
public void Parse_ParenSingleArgCall_StillGrouping()
{
    var app = Assert.IsType<FunctionApplication>(Parse("g(4)"));
    AssertInteger(4, app.Argument); // (4) is the grouped inner value, not a 1-tuple
}

[Fact] // P1-030 regression guard: grouped expression with no callee is still arithmetic
public void Parse_GroupedExpression_NotACall() =>
    Assert.IsType<BinaryOp>(Parse("(2 + 3)"));

[Fact] // P1-030: a parenthesized lambda as the first element of a paren-call argument
       // list disambiguates correctly — the lambda's own comma-free inner parens are not
       // confused with the outer call's top-level comma, and vice versa.
public void Parse_ParenCallWithLambdaArg_DisambiguatesCorrectly()
{
    // f((x -> x * 2), 5) => App(App(f, ArrowLambda([x], x*2)), 5)
    var outer = Assert.IsType<FunctionApplication>(Parse("f((x -> x * 2), 5)"));
    AssertInteger(5, outer.Argument);
    var inner = Assert.IsType<FunctionApplication>(outer.Callee);
    Assert.IsType<ArrowLambda>(inner.Argument);
}

[Fact] // P1-030: bare parenthesized comma list with no callee stays a parse error (no tuple type)
public void Parse_BareCommaTuple_ThrowsParse() =>
    Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("(2, 3)")).Kind);

[Fact] // P1-030: trailing comma in a call argument list is a parse error
public void Parse_TrailingCommaCall_ThrowsParse() =>
    Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("f(2, 3,)")).Kind);
```

Add to `EvaluatorTests.cs`'s existing P1-018 theory (`EvaluateProgram_UserFunction_ReturnsExpected`,
lines 541-552) — append new `[InlineData]` rows:

```csharp
[InlineData("let f x y = x + y; f(2, 3)", 5L)]              // P1-030 observable (task behavior 1)
[InlineData("let f x y z = x + y + z; f(1, 2, 3)", 6L)]      // P1-030: 3-arg call
[InlineData("let f x y = x + y; f(2 + 1, 4)", 7L)]           // P1-030: expression args
[InlineData("let f x y = x - y; f(-2, 3)", -5L)]             // P1-030: negative first arg needs no inner parens
```

Add a new theory for the builtin-equivalence behavior (task behavior 5):

```csharp
[Theory] // P1-030 behavior 5: parenthesized multi-arg builtin call == space-separated
[InlineData("nCr(10, 3)", 120L)]
[InlineData("nCr 10 3", 120L)]
public void Evaluate_ParenAndSpaceMultiArgBuiltinCall_MatchExactly(string src, long expected)
{
    var value = Assert.IsType<IntegerValue>(EvaluateLast(src));
    Assert.Equal(expected, value.Value);
}
```

Add arity-consistency facts near `EvaluateProgram_OverApplication_ThrowsArity` (line 569):

```csharp
[Fact] // P1-030: f(2) on a 2-arg function is an arity error, same as `f 2` — no partial application
public void Evaluate_ParenUnderApplication_ThrowsArity()
{
    var error = Assert.Throws<CalcError>(() => EvaluateAll("let f x y = x + y; f(2)"));
    Assert.Equal(ErrorKind.Arity, error.Kind);
}

[Fact] // P1-030: sqrt(1, 2) — too many args to a unary builtin via the paren-list form — is an arity error
public void Evaluate_BuiltinParenOverArity_ThrowsArity()
{
    var error = Assert.Throws<CalcError>(() => EvaluateAll("sqrt(1, 2)"));
    Assert.Equal(ErrorKind.Arity, error.Kind);
}
```

Run the full suite now and confirm every new test **fails** (most with the
current `Error[parse] expected ')'`, the arity ones may currently already
throw `Parse` rather than `Arity` — either way, RED).

#### Impact on Existing Tests

- No existing tests affected. All new inputs contain a top-level comma
  inside parens following an applicable callee — a construct that is a
  hard parse error today, so no currently-passing input is touched.
  The space-juxtaposed lambda-as-argument case is already regression-covered
  by the existing `Parse_MapLambdaVector_ProducesTwoArgApplication`
  (`ParserTests.cs:1657`, `map (x -> x * 2) [1, 2, 3]`) — no new test needed
  for that specific shape; the new
  `Parse_ParenCallWithLambdaArg_DisambiguatesCorrectly` test above instead
  covers the previously-untested shape of a parenthesized lambda nested
  *inside* a paren-call argument list.

---

### Step 2: GREEN — add two pure lookahead/parse helpers, then wire them in

**Rationale:** implement the smallest correct change directly against the
now-failing tests. Two additions, ordered so the parser can build cleanly at
each point: first the two new (unused) private helpers, then a one-line
wiring change in the one call site that matters.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Add `ParenHasTopLevelComma()` and `ParseCallArguments()`; modify the `ParseApplication()` loop body |

#### Current Code

`src/Calc.Core/Parsing/Parser.cs`, `ParseApplication()` (lines 709-728):

```csharp
private Expr ParseApplication()
{
    var callee = ParsePrefix();
    var calleeSpan = callee.Span;

    // Identifiers and already-accumulated FunctionApplication nodes are callable:
    // `f 2 3` accumulates App(f,2) then App(App(f,2),3).  Numbers, booleans, etc.
    // cannot be applied, so we never enter the argument loop for them — this
    // preserves `10 - 2 - 3` as subtraction rather than `App(10, Negate(2))`.
    while ((callee is Identifier or FunctionApplication) && CanStartArgument(callee))
    {
        var argument = ParseArgument();
        callee = new FunctionApplication(callee, argument, calleeSpan)
        {
            Span = SpanOf(callee, argument),
        };
    }

    return callee;
}
```

#### New Code

```csharp
private Expr ParseApplication()
{
    var callee = ParsePrefix();
    var calleeSpan = callee.Span;

    // Identifiers and already-accumulated FunctionApplication nodes are callable:
    // `f 2 3` accumulates App(f,2) then App(App(f,2),3).  Numbers, booleans, etc.
    // cannot be applied, so we never enter the argument loop for them — this
    // preserves `10 - 2 - 3` as subtraction rather than `App(10, Negate(2))`.
    while ((callee is Identifier or FunctionApplication) && CanStartArgument(callee))
    {
        // P1-030: a '(' immediately following an applicable callee that contains a
        // top-level comma is a parenthesized argument list — sugar for curried
        // application: f(a, b, c) ≡ f a b c ≡ App(App(App(f,a),b),c). This is checked
        // BEFORE the ordinary single-argument path so the comma gets a chance to mean
        // something; a comma-free '(' (grouped expression, or either lambda form,
        // neither of which can contain a top-level comma) falls through unchanged to
        // the existing ParseArgument()/ParsePrefix() single-argument path below,
        // preserving g(4), sqrt(49), (x -> ...), and (_ * 2) byte-for-byte.
        if (Current.Kind == TokenKind.LParen && ParenHasTopLevelComma())
        {
            foreach (var arg in ParseCallArguments())
            {
                callee = new FunctionApplication(callee, arg, calleeSpan)
                {
                    Span = SpanOf(callee, arg),
                };
            }

            continue;
        }

        var argument = ParseArgument();
        callee = new FunctionApplication(callee, argument, calleeSpan)
        {
            Span = SpanOf(callee, argument),
        };
    }

    return callee;
}

// Returns true when the parens beginning at the current unconsumed '(' contain a
// comma at bracket depth 1 (directly inside this '(') before the matching ')'.
// Distinguishes a call-argument list f(a, b) from a grouped expression f(a + b) or a
// single-argument parenthesized call f(a) (neither has a top-level comma). Nested
// parens/brackets are skipped via depth tracking, so f([1,2,3]) and f(g(1,2)) are NOT
// mis-detected as top-level-comma calls. Mirrors the existing
// ContainsTopLevelUnderscoreBeforeRParen depth-tracking idiom. Does NOT advance _pos;
// _pos is positioned AT the unconsumed '(' when this is called (unlike
// ContainsTopLevelUnderscoreBeforeRParen, which is called after the '(' is consumed).
private bool ParenHasTopLevelComma()
{
    var depth = 0;
    for (var i = _pos; i < _tokens.Count; i++)
    {
        var k = _tokens[i].Kind;
        if (k is TokenKind.LParen or TokenKind.LBracket) depth++;
        else if (k == TokenKind.RBracket) depth--;
        else if (k == TokenKind.RParen) { depth--; if (depth == 0) return false; }
        else if (k == TokenKind.Comma && depth == 1) return true;
        else if (k == TokenKind.Eof) return false;
    }

    return false;
}

// callargs = '(' expr { ',' expr } ')'   (spec §20: args = expr { ',' expr }).
// Current is at the unconsumed '('; ParenHasTopLevelComma has already confirmed a
// top-level comma is present. Each argument is a full expression (ParseExpr(0)), so
// f(2 + 1, 4) and f(-2, 3) work without inner parens — unlike the space-separated
// form, which needs `f (-2) 3` for a negative first argument. A trailing comma
// (f(a, b,)) is not a valid production here: after consuming the trailing comma,
// ParseExpr(0) is invoked on the closing ')' and the default arm of ParsePrefix's
// switch raises "unexpected token ')'" — still Error[parse] (exit 2), just via the
// existing generic path rather than a bespoke message.
private ImmutableArray<Expr> ParseCallArguments()
{
    Advance(); // consume '('
    var args = ImmutableArray.CreateBuilder<Expr>();
    args.Add(ParseExpr(0));
    while (Current.Kind == TokenKind.Comma)
    {
        Advance(); // consume ','
        args.Add(ParseExpr(0));
    }

    Expect(TokenKind.RParen, "expected ')' to close the argument list");
    return args.ToImmutable();
}
```

Insertion point: add both new private methods directly after `ParseApplication()`
(i.e., before the `ParseArgument()` doc comment at line ~730), keeping all
application-related parsing together.

Run `dotnet build` (must be warning-free) then `dotnet test` — all Step 1
tests must now pass; run the full suite to confirm zero regressions.

#### Impact on Existing Tests

- None break. `ParenHasTopLevelComma()` only returns `true` for inputs that
  are new (previously a hard parse error), so every existing passing input
  takes the same code path as before.

---

### Step 3: Add the golden examples

**Rationale:** DoD requires a golden test; the corpus is the project's
"unfakeable" test oracle (`scripts/gen-golden.py` scans `docs/golden/*.md`
and `calc-unified-spec.md` for ` ```calc ` fences containing `#=>` lines).
Comes after the parser change is GREEN so the exact values are verified
against the real evaluator, not asserted blind.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `docs/golden/examples.md` | modify | Add `f(2, 3) #=> 5` to the existing "User-defined functions" fence; add `nCr(10, 3) #=> 120` to the existing "Combinatorics" fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` to regenerate (generated file, do not hand-edit) |

Add to the fence at `docs/golden/examples.md` lines 122-130 (the
"User-defined functions (spec §8, §12) — P1-018" section), immediately
after the existing `let g x = x^2; g(4) #=> 16` line (124):

```
let f x y = x + y; f(2, 3)                                           #=> 5
```

Add to the fence at `docs/golden/examples.md` lines 229-236 (the
"Combinatorics (spec §8) — P1-012" section), immediately after the existing
`nCr 10 3 #=> 120` line (232):

```
nCr(10, 3)    #=> 120
```

Then regenerate and verify no drift:

```bash
python3 scripts/gen-golden.py
git diff --stat tests/Calc.Golden.Tests/golden-examples.tsv
dotnet test --filter FullyQualifiedName~Golden
python3 scripts/gen-golden.py --check   # must exit 0
```

#### Impact on Existing Tests

- None. Purely additive rows in an already-passing generated corpus.

---

### Step 4: Add the CLI integration test

**Rationale:** DoD requires exercising the real binary on the observable
command; this is the outermost, most end-to-end layer, so it comes after
the parser/evaluator/golden layers are all green.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add `[InlineData]` rows to `Cli_EvalExpression_PrintsResultExit0` |

Add to the existing `[Theory]` at lines 9-19:

```csharp
[InlineData("let f x y = x + y; f(2, 3)", "5")]   // P1-030 observable
[InlineData("nCr(10, 3)", "120")]                  // P1-030 builtin equivalence (behavior 5)
```

```bash
dotnet test --filter FullyQualifiedName~CliTests
dotnet run --project src/Calc.Cli -- -e "let f x y = x + y; f(2, 3)"   # must print 5
```

#### Impact on Existing Tests

- None. Purely additive `[InlineData]` rows on an existing passing theory.

---

### Step 5: Update `calc-engineering-design.md` §4.5 / §4.6

**Rationale:** DoD requires the engineering grammar to formally document the
new production. `calc-unified-spec.md` §20 already specifies it correctly
(verified above) and needs **no change**; `calc-engineering-design.md`'s
PEG grammar (§4.6) is the one artifact that is actually stale. This is
docs-only and has zero blast radius on the build, so it is safe to do last.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `calc-engineering-design.md` | modify | Add "Problem 6" to §4.5; add a `CallArgs` production to §4.6's PEG grammar and a note to the bp-28 comment |

#### Current Code

`calc-engineering-design.md`, end of §4.5 (lines 566-580, "Problem 4" and
"Problem 5", immediately before "### 4.6 Full Grammar in PEG Notation"):

```
**Problem 4: Negative numbers vs. subtraction**

`let x = -5` should parse as `LetBinding("x", [], UnaryOp(Negate, NumberLiteral(5)))`, not as subtraction. The Pratt parser handles this naturally: unary minus has binding power between multiplication and power (bp=20), and is parsed in the nud position (when no left-hand expression exists).

**Problem 5: Multi-line body detection**

When parsing a `let` binding:

1. Parse `let name {params} =`
2. Check if the next token is `Indent` (emitted by the lexer when the next line is indented)
3. If `Indent`: parse a block of statements until `Dedent`, taking the last expression as the return value
4. If no `Indent`: parse a single expression as the body

This is clean because the lexer has already resolved indentation into tokens.

### 4.6 Full Grammar in PEG Notation
```

`calc-engineering-design.md`, §4.6 PEG block (lines 585-671), the relevant
`LambdaOrGroup` production (lines 615-618) and bp-table comment (line 636):

```
# Lambda or grouped expression
LambdaOrGroup ← IDENT+ '->' Expr       # arrow lambda
              / '_' BodyWithUnderscore  # underscore lambda
              / Expr                    # grouped expression
```
```
#   bp 28: function application (juxtaposition)
```

#### New Code

Insert a new "Problem 6" after "Problem 5" and before `### 4.6`:

```
**Problem 6: Parenthesized multi-argument calls vs. grouped expression / lambda forms (P1-030)**

`f(2, 3)` must call `f` with two arguments, `f(2 + 3)` must call `f` with the single value 5, and a standalone `(2 + 3)` (no preceding callee) is grouping — all three begin with the same `(`.

Strategy: the ambiguity is resolved not in the `(` null-denotation handler but at the application call site. The existing juxtaposition loop already fires for an applicable callee (an `IDENT` or an in-progress application chain) followed by `(`. When that happens, look ahead — bracket-depth-aware, without consuming tokens — for a comma at depth 1 before the matching `)`. If found, parse a comma-separated argument list and fold each argument into the same left-nested application chain the space-separated form produces: `f(a, b, c) ≡ f a b c ≡ App(App(App(f, a), b), c)`. This is pure sugar: no new AST node, no evaluator change, so arity checking (there is no partial application — spec §1) and error-span anchoring are identical to the space-separated form.

If there is no top-level comma, control falls through unchanged to the existing single-argument path: `(` is parsed as an ordinary atom — grouped expression, arrow lambda, or underscore lambda. None of the three can contain a top-level comma (there is no comma operator in the language), so this lookahead never misfires against either lambda form, and a parenthesized comma list with no preceding callee (`(2, 3)`) is never reachable through this path — it remains a parse error, since the grammar has no tuple type.

```
After an applicable callee, when Current is '(':
  Scan ahead (bracket-depth-aware, non-consuming) for a top-level ',' before the matching ')'.
  If found:  →  parse a comma-separated argument list; fold into curried application (P1-030)
  Else:      →  unchanged: '(' is parsed as the existing grouped-expression / lambda atom
```
```

Modify the `LambdaOrGroup` block in §4.6 to add the new production immediately
after it:

```
# Lambda or grouped expression
LambdaOrGroup ← IDENT+ '->' Expr       # arrow lambda
              / '_' BodyWithUnderscore  # underscore lambda
              / Expr                    # grouped expression

# Parenthesized call-argument list (P1-030) — sugar for curried application, not a
# tuple (the grammar has no tuple type). Selected only when a top-level comma is
# present (bracket-depth-aware lookahead) inside the '(' immediately following an
# applicable callee (IDENT or in-progress application chain); a comma-free '(' Expr ')'
# in the same position is the ordinary LambdaOrGroup case above (g(4), sqrt(49)
# unchanged).
CallArgs      ← '(' Expr (',' Expr)* ')'   # f(a, b, c) ≡ f a b c ≡ App(App(App(f,a),b),c)
```

Modify the bp-table comment line:

```
#   bp 28: function application (juxtaposition, or '(' CallArgs ')' — P1-030)
```

#### Tests to Write FIRST (RED phase)

None — this step is documentation-only. (Steps 1-4 already provide full
executable coverage of the behavior being documented.)

#### Impact on Existing Tests

- None. Markdown-only change.

---

### Step 6: Update `CHANGELOG.md`

**Rationale:** Project quality gate (`CLAUDE.md`: "Before task completion:
CHANGELOG.md updated"). Last, since the entry summarizes the now-complete
and verified change.

#### Files to Modify

| File | Action | Description |
|------|--------|--------------|
| `CHANGELOG.md` | modify | Add an entry under `## [Unreleased]` → `### Added` (the first such heading, line 10), directly below the heading and above the existing top entry (P1-029) |

#### New Code

```
- **Parenthesized multi-argument function calls `f(a, b, c)` are now accepted as sugar for curried application (P1-030).** `let f x y = x + y; f(2, 3)` previously failed with `Error[parse] at col 23: expected ')'`; it now evaluates to `5`, identical to the space-separated form `f 2 3`. The parser's juxtaposition loop (`ParseApplication`) now intercepts an applicable callee (an `Identifier` or an in-progress `FunctionApplication`) immediately followed by a parenthesized list containing a **top-level comma**, and folds each comma-separated argument into the same left-nested `FunctionApplication` chain the space-separated form produces — so `f(a, b, c)` ≡ `f a b c` ≡ `App(App(App(f, a), b), c)`, and the evaluator's existing `Flatten`/arity-checking path is reused with **zero** `Evaluator.cs` changes. Detection is bracket-depth-aware (`ParenHasTopLevelComma`), so a vector argument (`f([1, 2, 3])`), a grouped expression (`f(a + b)`), an existing single-argument call (`g(4)`, `sqrt(49)`), and both lambda forms (`(x y -> ...)`, `(_ * 2)`) are unaffected — none of them carry a top-level comma. Multi-argument built-ins match exactly: `nCr(10, 3)` dispatches identically to `nCr 10 3` (`120`). Because calc has no currying (spec §1) and no tuple type, `f(2)` on a two-parameter function still raises `Error[arity]` (as `f 2` does), a bare `(2, 3)` with no callee is still `Error[parse]` (no tuple type), and a trailing comma (`f(2, 3,)`) remains a parse error. A side benefit of the paren form: negative and expression arguments need no inner parens (`f(-2, 3)`, `f(2 + 1, 4)`), unlike the juxtaposed form. Matches `calc-unified-spec.md` §20's grammar (`apply = postfix { primary | '(' [ args ] ')' }`, `args = expr { ',' expr }`), which already specified this production; `calc-engineering-design.md` §4.5/§4.6 is updated to formally document it (the one grammar artifact that had lagged). Locked by AST-shape tests in `ParserTests`, value/arity tests in `EvaluatorTests`, golden `#=>` examples (`f(2, 3) #=> 5`, `nCr(10, 3) #=> 120`), and CLI integration tests. (P1-030)
```

#### Impact on Existing Tests

- None. Markdown-only change.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|------------------|
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_ParenSingleArgCall_ProducesApplication` | none | already passes, unchanged input path |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_ParenApplication_SameShapeAsSpace` | none | already passes, unchanged input path |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_Parens_OverridePrecedence` | none | no top-level comma in `(2 + 3)` |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_UnbalancedParen_ThrowsParse` | none | no comma in the input |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `EvaluateProgram_UserFunction_ReturnsExpected` (`g(4)` row, `f 2 3` row) | none | existing rows unaffected; new rows appended |
| `tests/Calc.Golden.Tests/*` (generated) | golden `#=>` corpus | additive | regenerate via `scripts/gen-golden.py` after Step 3 |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_EvalExpression_PrintsResultExit0` | additive | new `[InlineData]` rows only |
| **New** `ParserTests.cs` | `Parse_ParenMultiArgCall_NestsLikeJuxtaposition` | new | — |
| **New** `ParserTests.cs` | `Parse_ParenMultiArgCall_Parses` (theory, 5 cases) | new | — |
| **New** `ParserTests.cs` | `Parse_ParenCallWithVectorArg_IsSingleArgument` | new | — |
| **New** `ParserTests.cs` | `Parse_ParenCallWithTwoVectorArgs_ProducesTwoArgApplication` | new | — |
| **New** `ParserTests.cs` | `Parse_ParenSingleArgCall_StillGrouping` | new | — |
| **New** `ParserTests.cs` | `Parse_GroupedExpression_NotACall` | new | — |
| **New** `ParserTests.cs` | `Parse_ParenCallWithLambdaArg_DisambiguatesCorrectly` | new | — |
| **New** `ParserTests.cs` | `Parse_BareCommaTuple_ThrowsParse` | new | — |
| **New** `ParserTests.cs` | `Parse_TrailingCommaCall_ThrowsParse` | new | — |
| **New** `EvaluatorTests.cs` | 4 new rows on `EvaluateProgram_UserFunction_ReturnsExpected` | new | — |
| **New** `EvaluatorTests.cs` | `Evaluate_ParenAndSpaceMultiArgBuiltinCall_MatchExactly` (theory, 2 cases) | new | — |
| **New** `EvaluatorTests.cs` | `Evaluate_ParenUnderApplication_ThrowsArity` | new | — |
| **New** `EvaluatorTests.cs` | `Evaluate_BuiltinParenOverArity_ThrowsArity` | new | — |
| **New** golden corpus | `f(2, 3) #=> 5`, `nCr(10, 3) #=> 120` | new | — |
| **New** `CliTests.cs` | 2 new `[InlineData]` rows | new | — |

## Enumerated Edge Cases and Decided Handling

| # | Input | Handling | Rationale |
|---|-------|----------|-----------|
| 1 | `let f x y = x+y; f(2, 3)` | `App(App(f,2),3)` → `5` | Task observable; curried desugaring. |
| 2 | `g(4)`, `sqrt(49)` | Unchanged: `App(g,4)` / `App(sqrt,49)` — no top-level comma → falls through to the pre-existing single-arg grouping path | Regression guard; task behaviors 2-3. |
| 3 | `(2 + 3)` (no callee) | Grouping → `5` | Unchanged `ParsePrefix` LParen grouping branch. |
| 4 | `(2, 3)` (no callee) | `Error[parse]` (exit 2), at the comma, via the existing `Expect(RParen)` in `ParsePrefix` | No tuple type; `ParsePrefix` throws before the new code in `ParseApplication` is ever reached. |
| 5 | `nCr(10, 3)` | `Apply("nCr",[10,3])` → `120`, identical AST to `nCr 10 3` after `Flatten` | Task behavior 5. |
| 6 | `f()` (zero args) | `Error[parse]` — **explicitly out of scope** | No comma inside empty parens → falls through to grouping path → `()` is `unexpected token ')'`. calc has no nullary-call syntax today (spec §20's `[ args ]` optionality is not implemented by this task); not required by any task behavior. |
| 7 | `f(2, 3,)` trailing comma | `Error[parse]` (exit 2), `unexpected token ')'`, via the generic `ParsePrefix` default arm | No trailing-comma production in `ParseCallArguments`; acceptable per DoD (no behavior requires trailing-comma support). |
| 8 | `f(g(1, 2), 3)` nested call | `App(App(f, App(App(g,1),2)), 3)` | Each argument parsed via `ParseExpr(0)`, which recurses through `ParseApplication`; the inner comma sits at depth 2 and is ignored by `ParenHasTopLevelComma`. |
| 9 | `h f(2, 3)` (paren call as a space-juxtaposed argument) | `h` and `f(2,3)` still combine via the outer application loop: `f(2,3)` is parsed first as `ParseArgument()`'s atom (a full paren-call), then the outer loop can continue if further arguments follow. Nesting a call as a *non-final* argument still requires explicit parens per the pre-existing P1-028 rule (`h (f(2, 3))` for multi-arg composition) | Consistent with the already-shipped P1-028 juxtaposition-bounding rule; not a task behavior, no new test required. |
| 10 | `f(2 m, 3 s)` unit-bearing args | `App(App(f, 2 m), 3 s)` | `ParseExpr(0)` (floor 0) parses postfix unit attachment on each element, same as any top-level expression. |
| 11 | `f(-2, 3)` negative first arg | `App(App(f, Negate(2)), 3)` — needs **no** inner parens, unlike the juxtaposed form (`f (-2) 3`) | `ParseExpr(0)`'s `nud` handles unary minus directly; documented as a side benefit in the CHANGELOG entry. |
| 12 | `f(2, 3) + 1` | `(App(App(f,2),3)) + 1` | After folding all call arguments, the `ParseApplication` loop exits (next token `+` doesn't start an argument and isn't `(`); the outer `ParseExpr` infix loop applies `+`. |
| 13 | `f(2)` on a 2-arg user function | `Error[arity] 'f' requires 2 arguments, got 1` (exit 3) | No comma → falls through to existing single-arg path → `App(f, 2)` → `ApplyUserFunction`'s exact-arity check. No partial application (spec §1), consistent with `f 2`. |
| 14 | `sqrt(1, 2)` (builtin over-arity via paren-list) | `Error[arity]` from `BuiltinFunctions`' unary-arity check (`UnarySafe`/`Unary`) | Registry-owned arity check; identical to what `sqrt 1 2` would need to reach (not reachable via juxtaposition today since a second bare-literal argument to a Unary builtin already over-applies) but explicitly tested via the paren form per DoD coverage. |
| 15 | `f([1,2,3])` vector arg | `App(f, [1,2,3])` — one argument | Vector's internal commas sit at bracket depth 2, hidden from `ParenHasTopLevelComma`'s depth-1 check. |
| 16 | `dot([1,2], [3,4])` two vector args | `App(App(dot, [1,2]), [3,4])` | The comma *between* the two vectors sits at depth 1 (outside both `[...]`), correctly detected as top-level. |
| 17 | `(x y -> x + y)`, `(_ * 2)` lambdas | Unchanged | Neither contains a top-level comma; `LooksLikeArrowLambda` / `ContainsTopLevelUnderscoreBeforeRParen` in `ParsePrefix` still fire exactly as before — the new check lives one layer up, in `ParseApplication`, and only activates when a callee already precedes the `(`. |

## Risks and Edge Cases

- **Risk:** Off-by-one in `ParenHasTopLevelComma`'s depth accounting (the
  helper starts scanning **at** the unconsumed `(`, unlike the existing
  `ContainsTopLevelUnderscoreBeforeRParen`, which starts scanning **after**
  the `(` is already consumed — the two helpers have different calling
  conventions and must not be copy-pasted carelessly).
  → **Mitigation:** `Parse_ParenCallWithVectorArg_IsSingleArgument` and
  `Parse_ParenMultiArgCall_Parses("f(g(1, 2), 3)")` both specifically lock
  correct depth handling; write these before the implementation (Step 1).
- **Risk:** Matrix/vector indexing `M[i, j]` could theoretically collide
  with the new comma-scanning logic. → **Mitigation:** indexing is
  bracket-based (`[`/`]`), handled entirely outside `ParseApplication`'s
  paren-scanning path; `ParenHasTopLevelComma` only activates on `LParen`
  and only scans for commas relative to *that* paren's depth, so `[i, j]`
  is never inspected by it. No code path overlap; no dedicated test needed
  beyond the existing indexing test suite (unaffected, not touched).
- **Risk:** `f()` (empty parens) misinterpreted as requiring support.
  → **Mitigation:** explicitly scoped out (edge case 6); the task's
  behaviors list does not require it, and implementing it would require a
  zero-arg call convention that doesn't exist anywhere else in the
  language today (out of scope for this task; would need its own task if
  ever wanted).
- **Risk:** `dotnet format`/analyzer flags the new plain `if/else if` chain
  in `ParenHasTopLevelComma` for not being a switch expression.
  → **Mitigation:** the existing, already-merged
  `ContainsTopLevelUnderscoreBeforeRParen` uses the identical `if/else if`
  chain style over `TokenKind` for the same kind of non-exhaustive
  lookahead scan (it is a `switch`-avoiding depth-tracking loop, not a
  DU-dispatch switch expression covered by the `CLAUDE.md` "handle every
  variant" rule, which applies to `CalcValue` pattern matching) — mirror it
  exactly and `dotnet format --verify-no-changes` / analyzers will treat it
  the same way they already treat that method.
- **Edge case:** `h f(2, 3)` — a paren call as a non-final juxtaposed
  argument. → **Handling:** decided in edge-case table row 9; not a task
  behavior, consistent with the pre-existing P1-028 rule, no new test
  required (documented in the plan for the implementer's awareness only).

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./scripts/ci-local.sh
./smoke/run.sh
```

Observable verification (from the task YAML):

```bash
dotnet run --project src/Calc.Cli -- -e "let f x y = x + y; f(2, 3)"
# must print: 5
```

Additional behavior verification:

```bash
dotnet run --project src/Calc.Cli -- -e "let g x = x^2; g(4)"      # 16 (unchanged)
dotnet run --project src/Calc.Cli -- -e "sqrt(49)"                  # 7 (unchanged)
dotnet run --project src/Calc.Cli -- -e "(2 + 3)"                   # 5 (unchanged grouping)
dotnet run --project src/Calc.Cli -- -e "nCr(10, 3)"                # 120, same as `nCr 10 3`
```
