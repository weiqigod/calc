# Implementation Plan: P3-009

## Overview

Add list comprehensions `[body for v in src {, for v in src} [if pred]]` to calc: single- and
multi-clause iteration over range or vector sources, optional boolean filtering, and Python/Haskell-style
local scoping where each loop variable lives in a child environment and never leaks to the enclosing scope.

## Task Details

- **ID:** P3-009
- **Title:** List comprehensions with local scope and filtering
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-001 | Vector literals and indexing | done |
| P3-003 | Ranges and step ranges | done |

Both verified `done` in `management/backlog.yaml`. P3-003 is load-bearing: a bare-infix range
`1..5` already parses to a `RangeLiteral` and materialises to a `VectorValue` via `EvalRange`,
so comprehension sources need no new enumeration code.

## Key Architectural Decisions

1. **`Span` is an `init` property, not a constructor parameter.** Every AST node is a
   `sealed record ... : Expr` where `Expr` exposes `public SourceSpan Span { get; init; }`.
   The new node is constructed `new Comprehension(...) { Span = ... }`. (The engineering-design
   sketch that puts `Span` in the constructor is wrong for this codebase.)
2. **Sources materialise uniformly to `VectorValue`.** A `RangeLiteral` source evaluates through
   the existing `EvalRange` (which already guards zero-step → `Domain`, oversized → `Overflow`,
   non-integer endpoint → `Domain`); a vector literal/identifier source is already a `VectorValue`.
   The comprehension iterates `VectorValue.Elements` and never special-cases the source kind.
3. **Child scope via non-mutating `Environment.Bind`.** `Environment` is a flat immutable
   `record` over `ImmutableDictionary`. `env.Bind(var, element)` returns a new env; the caller's
   `env` is structurally untouched, so loop variables cannot leak (behavior 3). No new
   `Environment` API is needed.
4. **Nested clauses are a depth-first recursion**, first clause = slowest-varying outer loop,
   inner clauses evaluated in the bound child scope so they see outer loop variables (behavior 4).
   The filter and body run at the innermost clause and see all loop variables.
5. **`for`/`in` become hard keyword tokens.** They are already in `ReservedWords.All`, so this is
   not a user-visible regression. `IsReservedKeywordToken` must be extended so `let for = ...`
   keeps raising `ErrorKind.ReservedWord`.
6. **Result is always a `VectorValue`.** Element types fall out of evaluating the body
   (`x^2` over an integer range stays `IntegerValue`), so the formatter renders `[1, 4, 9, 16, 25]`
   and `[]` with no formatter change. Matrix-producing comprehensions are deferred (out of scope).

## Spec / Engineering Grounding

- **Grammar (spec §20):** `comprehension = '[' expr for_clause { ',' for_clause } [ 'if' expr ] ']'`;
  `for_clause = 'for' IDENT 'in' expr`. Multi-clause repeats `for` after the comma.
- **Output (spec §7):** `[x^2 for x in 1..5] # [1, 4, 9, 16, 25]`,
  `[x^2 for x in 1..10 if x % 2 == 0] # [4, 16, 36, 64, 100]`. Comma-space between elements.
- **Scoping (spec §11):** loop variables are local; inner clauses reference outer clause variables;
  the `if` and body see all; outer bindings are restored after the comprehension. Engineering §12
  item 3, §14.3, and §13 critical-path note all stress: create a child environment or the loop
  variable leaks.
- **Nested order (spec §11):** `[a + b for a in 1..3, for b in 1..a]` → a=1→[2], a=2→[3,4],
  a=3→[4,5,6] → `[2, 3, 4, 4, 5, 6]`.
- **Deferred:** matrix-producing comprehensions (spec §16). Vector-source filtering (spec §16
  `[p for p in prices if p < 50]`) is IN scope (behavior 7).

## Implementation Steps

### Step 1: Lexer — `for`/`in` keyword tokens

**Rationale:** Foundational and lowest-risk — nothing downstream can detect `for` without the token,
and it is an isolated change.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `For`, `In` enum members with XML docs |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Add `for`/`in` to `KeywordKind` (line 736) |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | Add keyword rows; fix `3in` expectation |

#### Current Code (`Lexer.cs` ~line 736)
```csharp
private static TokenKind KeywordKind(string lexeme) => lexeme switch
{
    "let" => TokenKind.Let, "true" => TokenKind.True, "false" => TokenKind.False,
    "if" => TokenKind.If, "then" => TokenKind.Then, "else" => TokenKind.Else,
    "NaN" => TokenKind.NaN, _ => TokenKind.Identifier,
};
```

#### New Code
```csharp
private static TokenKind KeywordKind(string lexeme) => lexeme switch
{
    "let" => TokenKind.Let, "true" => TokenKind.True, "false" => TokenKind.False,
    "if" => TokenKind.If, "then" => TokenKind.Then, "else" => TokenKind.Else,
    "for" => TokenKind.For, "in" => TokenKind.In,
    "NaN" => TokenKind.NaN, _ => TokenKind.Identifier,
};
```
And in `TokenKind.cs`:
```csharp
/// <summary>The <c>for</c> comprehension keyword (spec §7).</summary>
For,
/// <summary>The <c>in</c> comprehension keyword (spec §7).</summary>
In,
```

#### Tests to Write FIRST (RED)
```csharp
// Add to Tokenize_Keyword_ProducesExpectedKind theory:
[InlineData("for", TokenKind.For)]
[InlineData("in", TokenKind.In)]

// New: keyword is exact-match only, prefixes stay identifiers
[Theory]
[InlineData("forward")]
[InlineData("index")]
[InlineData("inner")]
public void Tokenize_KeywordPrefixIdentifier_IsIdentifier(string src) { /* assert Identifier */ }
```

#### Impact on Existing Tests
- `Tokenize_IdentifierAfterDigit_NotMistakenForImaginary` (`LexerTests.cs:548-556`) — `3in`'s
  `tokens[1]` was `Identifier "in"`; now it is `TokenKind.In`. **Fix:** change the expected kind to
  `TokenKind.In` (lexeme stays `"in"`); the intent (no imaginary misparse) is preserved.

### Step 2: Parser — keep `for`/`in` reserved-word errors green

**Rationale:** Promoting `for`/`in` to hard tokens silently changes `ParseLet`'s error path; fix it
before adding comprehension parsing so the reserved-word suite stays green.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Add `For`/`In` to `IsReservedKeywordToken` (line 1074) |

#### Current Code (`Parser.cs` ~line 1074)
```csharp
private static bool IsReservedKeywordToken(TokenKind kind) => kind switch
{
    TokenKind.If or TokenKind.Then or TokenKind.Else or
    TokenKind.True or TokenKind.False or TokenKind.NaN => true,
    _ => false,
};
```

#### New Code
```csharp
private static bool IsReservedKeywordToken(TokenKind kind) => kind switch
{
    TokenKind.If or TokenKind.Then or TokenKind.Else or
    TokenKind.True or TokenKind.False or TokenKind.NaN or
    TokenKind.For or TokenKind.In => true,
    _ => false,
};
```

#### Impact on Existing Tests
- `Parse_LetReservedWordName_ThrowsReservedWord` (`let for`, `let in`) and
  `Parse_LetReservedWordParameter_ThrowsReservedWord` (`let f for = for`) — without this step they
  regress from `ErrorKind.ReservedWord` to `ErrorKind.Parse`. With this step they continue to throw
  `ReservedWord` (the keyword-token branch calls `ReservedWordError`). **No test change needed**; run
  them as the green guard.

### Step 3: AST — `Comprehension` and `ComprehensionClause` nodes

**Rationale:** Both parser and evaluator need the node type to exist. Pure data, no behaviour.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/Comprehension.cs` | create | New AST records |

#### New Code
```csharp
using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A list comprehension <c>[body for v in src {, for v2 in src2} [if pred]]</c>
/// (spec §7, §11; engineering §14.3). Each <see cref="ComprehensionClause"/> binds its
/// variable to successive elements of a vector/range source in a CHILD scope, so loop
/// variables are local and never leak to the enclosing environment. Inner clauses see outer
/// loop variables; <see cref="Filter"/> and <see cref="Body"/> see all of them. Produces a
/// <see cref="Types.VectorValue"/>; matrix-producing comprehensions are deferred.
/// </summary>
public sealed record Comprehension(
    Expr Body,
    ImmutableArray<ComprehensionClause> Clauses,
    Expr? Filter) : Expr;

/// <summary>One <c>for VAR in SOURCE</c> clause of a <see cref="Comprehension"/>.</summary>
public sealed record ComprehensionClause(string Variable, Expr Source);
```
`ComprehensionClause` is a plain record (not an `Expr`) — never evaluated standalone, mirroring the
non-`Expr` helper-record pattern (e.g. `UnitFactor`).

#### Impact on Existing Tests
- None (additive type only).

### Step 4: Parser — recognise comprehensions inside `[...]`

**Rationale:** Parsing must precede evaluation; this is the highest-complexity change where edge
cases concentrate.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Hook `for` detection into `ParseVectorLiteral`; add `ParseComprehension` + `ParseForClause` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | AST-shape + malformed-syntax tests |

#### Current Code (`Parser.cs` ~line 860, inside `ParseVectorLiteral`)
```csharp
// Comprehensions are deferred (P3-009); ranges are handled above.
private Expr ParseVectorLiteral()
{
    ...
    firstRow.Add(ParseExpr(BindingPower.Range.L + 1));
    // (range '..' check follows)
```

#### New Code
```csharp
// Vectors, ranges, matrices, and comprehensions all open with '['.
private Expr ParseVectorLiteral()
{
    ...
    firstRow.Add(ParseExpr(BindingPower.Range.L + 1));

    // Comprehension: '[' body 'for' IDENT 'in' src {',' 'for' IDENT 'in' src} ['if' pred] ']'
    if (Current.Kind == TokenKind.For)
    {
        return ParseComprehension(firstRow[0], openToken);
    }
    // (range '..' check follows, unchanged)
```
New methods:
```csharp
// comprehension = body 'for' IDENT 'in' src {',' 'for' IDENT 'in' src} ['if' pred] ']'
// The leading body expr is already parsed; Current is the first 'for'.
private Expr ParseComprehension(Expr body, Token openToken)
{
    var clauses = ImmutableArray.CreateBuilder<ComprehensionClause>();
    clauses.Add(ParseForClause());
    while (Current.Kind == TokenKind.Comma)
    {
        Advance(); // ','
        if (Current.Kind != TokenKind.For)
            throw new CalcError(ErrorKind.Parse, Current.Span,
                "expected 'for' after ',' in a comprehension",
                hint: "each comprehension clause is 'for VAR in SOURCE'");
        clauses.Add(ParseForClause());
    }

    Expr? filter = null;
    if (Current.Kind == TokenKind.If)
    {
        Advance(); // 'if'
        filter = ParseExpr(0);
    }

    var close = Current;
    Expect(TokenKind.RBracket, "expected ']' to close the comprehension");
    return new Comprehension(body, clauses.ToImmutable(), filter)
    {
        Span = BracketSpan(openToken, close),
    };
}

// for_clause = 'for' IDENT 'in' src   (Current is 'for')
private ComprehensionClause ParseForClause()
{
    Advance(); // 'for'
    if (Current.Kind != TokenKind.Identifier)
        throw new CalcError(ErrorKind.Parse, Current.Span,
            "expected a loop variable name after 'for'");
    var varToken = Advance();
    ReservedWords.Validate(varToken.Lexeme, varToken.Span);
    Expect(TokenKind.In, "expected 'in' after the comprehension loop variable");
    var source = ParseExpr(0); // floor 0 so a bare range 1..a is captured
    return new ComprehensionClause(varToken.Lexeme, source);
}
```
Notes: the body parses at floor `Range.L + 1 = 3`, which leaves a bare top-level `..` unconsumed,
so the `for`-after-body check fires cleanly for in-scope inputs (`x^2 for ...`). Sources and the
filter parse at floor 0 so bare ranges bind fully. `BracketSpan` / `Expect` already exist; confirm
exact helper names against the file during execution (use the same span helper `ParseVectorLiteral`
uses for the literal it builds).

#### Tests to Write FIRST (RED)
```csharp
[Fact] // single clause
public void Parse_Comprehension_SingleClause_ProducesComprehension()
{
    var comp = Assert.IsType<Comprehension>(ParseSingle("[x^2 for x in 1..5]"));
    var clause = Assert.Single(comp.Clauses);
    Assert.Equal("x", clause.Variable);
    Assert.IsType<RangeLiteral>(clause.Source);
    Assert.Null(comp.Filter);
}

[Fact] public void Parse_Comprehension_WithFilter_SetsFilter() { /* "[x^2 for x in 1..10 if x % 2 == 0]" → Filter non-null */ }
[Fact] public void Parse_Comprehension_MultiClause_TwoClausesInnerRefsOuter() { /* "[a + b for a in 1..3, for b in 1..a]" → 2 clauses */ }

[Theory]
[InlineData("[x for x in 1..5,]")] // comma not followed by 'for'
[InlineData("[x for in 1..5]")]    // missing variable
[InlineData("[x for x 1..5]")]     // missing 'in'
public void Parse_ComprehensionMalformed_ThrowsParse(string src) { /* assert ErrorKind.Parse */ }

[Fact] public void Parse_Comprehension_ReservedLoopVar_ThrowsReservedWord() { /* "[x for for in 1..5]" */ }
```

#### Impact on Existing Tests
- None break (the `for` branch only fires when a `for` token follows a parsed body; existing vector,
  range, and matrix tests have no top-level `for` after the first element).

### Step 5: Evaluator — `EvalComprehension`

**Rationale:** Makes the parsed node compute; depends on Steps 3-4.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add dispatch arm + `EvalComprehension`/`ExpandClause`/`RequireComprehensionSource` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Value + error + scoping tests |

#### Current Code (`Evaluator.cs` central dispatch ~line 150-178)
```csharp
public CalcValue Evaluate(Expr expr, Environment env) => expr switch
{
    ...
    RangeLiteral range => EvalRange(range, env),
    ...
};
```

#### New Code
```csharp
public CalcValue Evaluate(Expr expr, Environment env) => expr switch
{
    ...
    RangeLiteral range => EvalRange(range, env),
    Comprehension comp => EvalComprehension(comp, env),
    ...
};

// Evaluate a comprehension to a VectorValue (spec §7, §11). Each clause binds its loop
// variable in a CHILD environment (Environment.Bind is non-mutating, so the caller's env
// is untouched and loop vars never leak — behavior 3). Clauses nest left-to-right: the
// first clause is the slowest-varying outer loop, inner clauses see outer loop variables
// (behavior 4). The filter and body see all loop variables.
private CalcValue EvalComprehension(Comprehension node, Environment env)
{
    var results = ImmutableArray.CreateBuilder<CalcValue>();
    ExpandClause(node, clauseIndex: 0, env, results);
    return new VectorValue(results.ToImmutable());
}

private void ExpandClause(
    Comprehension node, int clauseIndex, Environment env,
    ImmutableArray<CalcValue>.Builder results)
{
    var clause = node.Clauses[clauseIndex];
    var source = RequireComprehensionSource(clause, env);

    foreach (var element in source.Elements)
    {
        var scope = env.Bind(clause.Variable, element);

        if (clauseIndex + 1 < node.Clauses.Length)
        {
            ExpandClause(node, clauseIndex + 1, scope, results); // inner loop sees outer var
            continue;
        }

        if (node.Filter is { } filter)
        {
            var verdict = Evaluate(filter, scope);
            if (verdict is not BooleanValue predicate)
                throw new CalcError(
                    ErrorKind.Type, filter.Span,
                    $"comprehension filter must be a boolean, not a {TypeName.Of(verdict)}",
                    hint: "use a comparison, e.g. [x for x in 1..5 if x > 2]");
            if (!predicate.Value) continue;
        }

        results.Add(Evaluate(node.Body, scope));
    }
}

// The source of a 'for' clause must evaluate to a vector (a range materialises to one via
// EvalRange). Any other type is a Type error naming the offending type.
private VectorValue RequireComprehensionSource(ComprehensionClause clause, Environment env)
{
    var source = Evaluate(clause.Source, env);
    if (source is VectorValue vector) return vector;
    throw new CalcError(
        ErrorKind.Type, clause.Source.Span,
        $"comprehension source must be a vector or range, not a {TypeName.Of(source)}",
        hint: "iterate over a range (1..5) or a vector ([1, 2, 3])");
}
```
Confirm the exact `BooleanValue` non-boolean pattern against `EvalFilter` (line ~663) and `TypeName.Of`
usage during execution to keep error messages consistent.

#### Tests to Write FIRST (RED)
```csharp
[Theory]
[InlineData("[x^2 for x in 1..5]", "[1, 4, 9, 16, 25]")]                    // behavior 1
[InlineData("[x^2 for x in 1..10 if x % 2 == 0]", "[4, 16, 36, 64, 100]")]  // behavior 2
[InlineData("[a + b for a in 1..3, for b in 1..a]", "[2, 3, 4, 4, 5, 6]")]  // behavior 4
[InlineData("[x for x in 1..5 if x > 100]", "[]")]                          // behavior 5 (empty)
[InlineData("[x for x in 5..1]", "[]")]                                      // empty source
[InlineData("[x for x in 0..2..10]", "[0, 2, 4, 6, 8, 10]")]                // step-range source
[InlineData("[x*x for x in [2, 3, 4]]", "[4, 9, 16]")]                      // vector source
[InlineData("[a for a in 1..2, for b in 1..2, for c in 1..1]", "[1, 1, 2, 2]")] // 3 clauses
public void Eval_Comprehension_ProducesExpectedVector(string src, string expected) { /* ValueFormatter.Format */ }

[Fact] public void Eval_Comprehension_NonBooleanFilter_ThrowsType()   { /* "[x for x in 1..5 if x]" → ErrorKind.Type */ }
[Fact] public void Eval_Comprehension_NonVectorSource_ThrowsType()    { /* "[x for x in 5]" → ErrorKind.Type */ }
[Fact] public void Eval_Comprehension_VectorSourceFiltered()          { /* let prices=[29.99,85,12.5]; [p for p in prices if p < 50] (behavior 7) */ }
[Fact] public void Eval_Comprehension_LoopVarDoesNotLeak()            { /* EvaluateAll("let x = 10; [x^2 for x in 1..3]; x") → 3rd value IntegerValue 10 */ }
[Fact] public void Eval_Comprehension_ResultElementsAreIntegerValue() { /* "[x^2 for x in 1..3]" → Elements[0] is IntegerValue */ }
```

#### Impact on Existing Tests
- None break (new dispatch arm + private methods; no existing public signature changes).

### Step 6: Golden + integration tests

**Rationale:** Locks spec output to the real pipeline (Definition of Done).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add single-result `#=>` comprehension examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` (do NOT hand-edit) |
| `tests/Calc.Golden.Tests/ComprehensionGoldenTests.cs` | create | Hand-written test for the two-output scoping example |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Real-binary filtered + nested + scoping cases |

#### Golden corpus (`docs/golden/examples.md` — new `` ```calc `` fence)
```
## List comprehensions (spec §7, §11) — P3-009

[x^2 for x in 1..5]                  #=> [1, 4, 9, 16, 25]
[x^2 for x in 1..10 if x % 2 == 0]   #=> [4, 16, 36, 64, 100]
[a + b for a in 1..3, for b in 1..a] #=> [2, 3, 4, 4, 5, 6]
```
The scoping example (`let x = 10; [x^2 for x in 1..3]; x`) produces **two** output lines
(`[1, 4, 9]` then `10`), which the single-token `#=>` mechanism cannot express. It is covered by a
hand-written golden test instead (mirroring how `LambdaGoldenTests` handles cases `#=>` cannot
express).

#### Hand-written golden test (`ComprehensionGoldenTests.cs`)
```csharp
[Fact]
public void Comprehension_Scoping_LoopVarDoesNotLeak()
{
    var output = Interpreter.Run("let x = 10; [x^2 for x in 1..3]; x");
    Assert.Equal("[1, 4, 9]\n10", output.Replace("\r\n", "\n"));
}
```
(Confirm the exact `Interpreter.Run` return shape during execution; mirror `LambdaGoldenTests`.)

#### Integration tests (`CliTests.cs`)
```csharp
[Theory]
[InlineData("[x^2 for x in 1..5]", "[1, 4, 9, 16, 25]")]
[InlineData("[x^2 for x in 1..10 if x % 2 == 0]", "[4, 16, 36, 64, 100]")]
[InlineData("[a + b for a in 1..3, for b in 1..a]", "[2, 3, 4, 4, 5, 6]")]
public void Cli_Comprehension_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Replace("\r\n", "\n").Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_ComprehensionScoping_LoopVarDoesNotLeakExit0()
{
    var result = RunCli("-e", "let x = 10; [x^2 for x in 1..3]; x");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("[1, 4, 9]\n10", result.Stdout.Replace("\r\n", "\n").Trim());
}
```
(Confirm the exact CLI-runner helper name in `CliTests.cs` during execution.)

#### Impact on Existing Tests
- `gen-golden.py --check` (pre-push + CI) fails until the `.tsv` is regenerated after editing
  `examples.md`. **Fix:** run `python3 scripts/gen-golden.py` and commit the regenerated corpus.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_IdentifierAfterDigit_NotMistakenForImaginary` | breaks | Change `tokens[1]` expected kind to `TokenKind.In` |
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_Keyword_ProducesExpectedKind` | extend | Add `for`/`in` InlineData (additive) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_LetReservedWordName_ThrowsReservedWord` | none (with Step 2) | Verify still `ReservedWord`; no edit |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_LetReservedWordParameter_ThrowsReservedWord` | none (with Step 2) | Verify still `ReservedWord`; no edit |
| `tests/Calc.Core.Tests/ReservedWordsTests.cs` | `for`/`in` rows | none | Already green |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated) | regenerate | `python3 scripts/gen-golden.py` |

## Risks and Edge Cases

- **Loop var leaks to outer scope (behavior 3).** → `Environment.Bind` is non-mutating; the loop
  scope is local and never returned. Unit + integration test assert outer `x == 10`.
- **Shadowing an outer `let`.** `let x = 10; [x^2 for x in 1..3]` — inside, `Bind("x", element)`
  shadows; body sees the loop value. → Covered by the scoping test.
- **Inner clause references outer var (behavior 4).** `for b in 1..a` — the inner source is evaluated
  in the bound child `scope`, so `a` resolves. → Recursion passes `scope` (not `env`) to the inner call.
- **Non-boolean predicate (behavior 6).** `[x for x in 1..5 if x]` → `ErrorKind.Type` at `filter.Span`,
  mirroring `EvalFilter`.
- **Filter removes all / empty source range.** Empty builder → `VectorValue.Empty` → `[]`.
- **Vector source (behavior 7).** Any `VectorValue` source iterates identically, regardless of origin.
- **Non-vector/non-range source.** `[x for x in 5]` → `ErrorKind.Type` (completeness-contract sad path).
- **Step-range source.** `[x for x in 0..2..10]` parses as a stepped `RangeLiteral`, materialises fine.
- **Domain/Overflow from the source.** `[x for x in 1..2000000]` → `EvalRange` raises `Overflow`
  (1M guard) before allocation; `[x for x in 1..1.5]` → `Domain`. Reusing `EvalRange` means no new guard.
- **Division-by-zero / NaN in body.** Produced by the normal `Evaluate(node.Body, scope)`, anchored at
  the body operator span; no special handling.
- **3+ clauses.** `ExpandClause` recursion handles arbitrary clause counts (spec §16 triples). Tested
  with a 3-clause case.
- **Aggregate cartesian size.** A pathological multi-clause comprehension could exceed 1M total
  elements even with each source ≤1M; out of scope for this slice (matches existing per-source range
  behaviour). Documented as a known boundary; no aggregate guard added.
- **Body with a top-level `..` before `for`.** Body parses at floor `Range.L + 1`, so a hypothetical
  `[a..b for ...]` would be read as a range then choke on `for`. No observable needs it; documented
  as a known boundary.
- **`for`/`in` no longer usable as identifiers.** Already in `ReservedWords.All`; previously rejected
  via the soft-keyword path. Step 2 keeps `let for` → `ReservedWord`. No user regression.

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
dotnet run --project src/Calc.Cli -- -e "[x^2 for x in 1..5]"                 # [1, 4, 9, 16, 25]
dotnet run --project src/Calc.Cli -- -e "[x^2 for x in 1..10 if x % 2 == 0]"  # [4, 16, 36, 64, 100]
dotnet run --project src/Calc.Cli -- -e "let x = 10; [x^2 for x in 1..3]; x"   # [1, 4, 9] then 10
dotnet run --project src/Calc.Cli -- -e "[a + b for a in 1..3, for b in 1..a]" # [2, 3, 4, 4, 5, 6]
```
