# Implementation Plan: P1-029

## Overview
Allow newlines inside `if`/`then`/`else` branches and inside bracket literals
(`[...]` vectors, matrices, and comprehensions) so the spec §16 multi-line
grading-function and Pythagorean-triples examples parse and evaluate verbatim.
The fix is a **hybrid**: a parser-local newline-tolerance change to `ParseIf`
for the bracket-free if/then/else case, plus a lexer-level bracket-depth-aware
suppression of `Newline`/`Indent`/`Dedent` (mandated by
`calc-engineering-design.md` §3.2) for everything inside `[...]`/`(...)`. A
third, independently-discovered parser bug (a trailing comma before a
comprehension's `if` filter) is fixed as a prerequisite for the Pythagorean
example, and a companion `InputCompleteness` change keeps the REPL's
multi-line continuation prompt correct for unclosed brackets.

## Task Details
- **ID:** P1-029
- **Title:** Allow newlines inside if/then/else branches and bracket literals ([...], matrices, comprehensions)
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-006 | if/then/else conditional expressions | done |
| P1-019 | (let multi-line function bodies / indentation) | done |
| P1-020 | (let multi-line function bodies / indentation, cont.) | done |
| P3-001 | (vector literals) | done |
| P3-005 | (matrix literals) | done |
| P3-009 | (comprehensions) | done |

## Root-Cause Analysis (confirmed by reading the code and by running the built binary)

### Pipeline and token model
Parsing is one-shot and fully materialized: `Interpreter.Run`
(`src/Calc.Core/Interpreter.cs:43-44, 88-89, 209-210`) calls
`new Lexer(source).Tokenize()` then `new Parser(tokens, units).ParseProgram()`.
`-f` reads the whole file via `File.ReadAllText` (`src/Calc.Cli/Program.cs:503`)
and runs it through the same `Interpreter`. `Lexer.Tokenize()` returns an
`IReadOnlyList<Token>` built up front (not streaming); `Parser` indexes it via
`_pos`. This means both a lexer-level and a parser-level fix are viable — the
whole script is available before parsing starts.

**The lexer has zero bracket/paren-depth awareness today.** The only existing
depth counter in the codebase, `Parser.ContainsTopLevelUnderscoreBeforeRParen`
(`Parser.cs:1110-1124`), is local to lambda-parameter detection and not
reusable here.

### Current Newline/Indent/Dedent logic (`src/Calc.Core/Lexing/Lexer.cs`)
- `\n` handling (`Lexer.cs:55-62`): unconditionally emits a `Newline` token,
  then advances `line`/resets `column`.
- `ApplyIndentation` (`Lexer.cs:263-324`) is a post-pass over the flat token
  stream. `ComputeLineDepths` (`369-379`) splits the source on `\n` and calls
  `LeadingDepth` (`385-412`) per physical line (leading-space count; `-1` for
  blank/comment-only lines; throws on mixed tab/space). `Indent` is emitted
  before the first token of a deeper line (`308-318`); `Dedent` is emitted
  **before** the `Newline` that ends the last deeper line (`274-290`), with
  all open levels flushed at `Eof` (`292-303`). There is **no bracket
  context** anywhere in this pass — any line that is textually deeper than its
  predecessor gets `INDENT`, regardless of whether it sits inside `[`/`(`.
- `(`, `)`, `[`, `]` are single-char tokens produced at `Lexer.cs:228-239` via
  `SingleCharKind` (`773-792`), with no depth tracking.

### Current `ParseIf` / vector / matrix / comprehension (`src/Calc.Core/Parsing/Parser.cs`)
The task YAML's claimed line numbers had drifted; verified actual locations:
- **`ParseIf`: `Parser.cs:891-903`** — `Advance('if')`; `ParseExpr(Conditional)`
  for the condition; `Expect(Then)`; `ParseExpr(Conditional)` for the
  then-branch; `Expect(Else)`; `ParseExpr(Conditional)` for the else-branch.
  No newline tolerance anywhere in this method.
- **`ParseVectorLiteral`: `Parser.cs:911-996`** — first element via
  `ParseExpr(Range.L+1)`; comma loop `954-958`; matrix `;`-row block
  `964-988`; `Expect(RBracket)` at the end.
- **`ParseComprehension`: `Parser.cs:1002-1030`** — comma-clause loop
  `1007-1015`; filter clause `1017-1022`. **`ParseForClause`: `1034-1067`.**
- **`ParseFunctionBody`: `376-384`** dispatches to **`ParseIndentedBody`:
  `465-510`** — the sole existing precedent for newline/indent/dedent
  handling in the parser, and private to `let` function bodies.

`ParseIndentedBody` (`Parser.cs:465-510`) is entered when
`ParseFunctionBody` (`376-384`) sees `Current == Newline` followed by an
`Indent` (via `NextNonNewlineIsIndent()`). It: `Advance()`s the header
`Newline`; calls `SkipSeparators()` (skips extra `Newline`/`Semicolon`,
`526-532`); `Expect(Indent)`; parses local `let` lines each ending in
`ExpectSeparator`; parses the return expression via `ParseExpr(0)`; calls
`SkipSeparators()`; `Expect(Dedent)`. The load-bearing trick — reused as the
template for this task's `ParseBranch` helper — is that it consumes a
**balanced** `Indent … Dedent` pair, relying on the lexer emitting `Dedent`
*before* the block-closing `Newline` so `ParseProgram`'s separator check still
sees that `Newline` afterward.

### Empirically confirmed failures (ran the built `calc.dll`)

| Input (via `-e`) | Current result |
|---|---|
| Multi-line vector `[\n1,\n2,\n3\n]` | `Error[parse] ... unexpected token '\n'` |
| Multi-line matrix `[\n1,2;\n3,4\n]` | `Error[parse] ... unexpected token '\n'` |
| §16 grade fn, Form A (newline before `else`) | `Error[parse] at line 2, col 28: expected 'else'` |
| `if 5>0 then\n 1\nelse\n 2` (Form B, indented branch) | `Error[parse] ... unexpected token '\n'` after `then` |
| §16 Pythagorean, **single-line**, with the comma the spec text has before `if` | `Error[parse] at col 58: expected 'for' after ','` |
| Same, without that comma | works: `[[3, 4, 5], [5, 12, 13], [6, 8, 10], [8, 15, 17], [9, 12, 15], [12, 16, 20]]` |
| `[[x,x] for x in 1..3]` (vector-valued comprehension body) | works: `[[1, 1], [2, 2], [3, 3]]` |

**Two discoveries beyond the task YAML's `scope` text:**
1. **The §16 Pythagorean example has a trailing comma before the `if` filter**
   (`for c in b..20,\n if ...`). `ParseComprehension`'s comma loop
   (`1007-1015`) requires `for` after every comma and throws on `, if` — this
   fails **even on a single line**, so it is a distinct, pre-existing parser
   bug, not a newline problem. It must be fixed for the Pythagorean behavior
   to pass, so it is included as Step 1 even though the task's `scope` field
   doesn't name it (it is required by the task's own `behaviors` list).
2. **DECISION — material-selector example is out of scope.** The task's
   `observable` field mentions the spec §16 "material-selector" example
   alongside grading/Pythagorean, but the task's `behaviors` list only
   requires the **grading** and **Pythagorean-triples** examples verbatim.
   Investigation confirms material-selector fails for a *units-semantics*
   reason unrelated to this task: `toCelsius temp_k` compared with `t < -40`
   raises `Error[unit-mismatch] cannot compare temperature and dimensionless`
   — a pre-existing gap in temperature/scalar comparison, not a parse error.
   Per the `behaviors` list (which is the literal, testable contract) this
   example is excluded from this task's Definition of Done; a follow-up
   backlog task should be filed for the units-comparison gap separately. This
   decision is made now, in planning, so `/execute` does not have to
   improvise scope under time pressure.

### Authoritative implementation guidance
- **`calc-engineering-design.md` §3.2 (lines ~387-394)** explicitly mandates
  the lexer-level approach for brackets: *"Inside brackets `[]` and
  parentheses `()`, indentation is ignored (continuation is implicit)"* — with
  a multi-line matrix example matching this task. The current lexer diverges
  from the design doc; this fix brings it into line.
- **§4.6 grammar (lines ~631-632)**: `IfExpr ← 'if' Expr 'then' Expr 'else'
  Expr` — no per-branch newline rule is specified, confirming if-newline
  tolerance is purely a parser-level concern, not a grammar/design change.

### Golden/test infrastructure
- `scripts/gen-golden.py` is **single-line only** by design ("multi-line
  examples are out of scope" per its own docstring) — the §16 multi-line
  examples cannot flow through the `#=>` TSV corpus. They must be
  **hand-written test methods**, following the existing pattern in
  `tests/Calc.Golden.Tests/ComprehensionGoldenTests.cs` (calls
  `Interpreter.Run` directly and asserts, normalizing `\r\n` → `\n`).
- Integration tests write temp scripts via `WriteTemp(content, ".calc")`
  (`CliTests.cs:2909`) and run `RunCli("-f", tmp)`; multi-line scripts can
  also be passed as a single `-e` argument (see `CliTests.cs:498`).
- REPL buffering: `ReplEngine` (`src/Calc.Repl/ReplEngine.cs:276-281`)
  normalizes `\n` → `' '` for `ContinueExpression` continuations (how
  `(1 +\n2)` already evaluates to `3` today) and **keeps** newlines for
  `ContinueBody`. `InputCompleteness.Classify`
  (`src/Calc.Core/Parsing/InputCompleteness.cs:45-52`) currently counts
  **only paren depth, not bracket depth** — an unclosed `[` does not trigger
  REPL continuation today, a gap this task's Step 4 closes as a companion fix.

## Chosen Approach: Hybrid (lexer-level for brackets, parser-level for if/then/else)

Two problems are physically different, so no single change point covers both:

- **Bracket-internal newlines** (multi-line `[...]`, matrices, comprehensions):
  the newlines are *inside* `[`/`(`. → **Lexer-level bracket-depth
  suppression** (the §3.2-mandated, Python-style approach). One change point;
  the parser needs **zero** structural changes for newlines inside vector,
  matrix, or comprehension literals.
- **if/then/else newlines** (grade example): the newlines sit between the
  then-branch and `else` at the *same* indentation, with no enclosing
  brackets. A bracket-suppression rule has nothing to key off here. →
  **Parser-level newline skipping**, local to `ParseIf`.
- **Comprehension comma-before-filter**: a pure grammar gap, parser-level,
  orthogonal to newlines.

**Why not lexer-only:** impossible — the grade if/then/else has no brackets,
so the lexer has no depth signal to suppress on. Context-sensitive
suppression keyed on the `then`/`else` keywords would be fragile and would
blur lexer/parser responsibilities.

**Why not parser-only:** feasible but strictly worse — it would require
newline/indent/dedent-skipping helpers at ~6 separate sites (after `[`, after
each `,`, each `;`-row separator, before `]`, around `for`/`if` clauses, plus
indexing `v[...]`), each an independent chance to get subtly wrong, and it
would leave the lexer diverging from the design doc's stated model.

**Why the hybrid is low-regression:** confirmed by search that **no existing
test has a newline inside brackets** (the only `[`-then-newline hits in
`tests/*.cs` are C# array-literal syntax in `LexerTests.cs:697` and
`ValueFormatterTests.cs:221`, not calc source). Any calc program with a
bracket-internal newline fails to parse today, so no such program can exist as
a currently-passing test — bracket suppression cannot regress existing
behavior by construction. The `ParseIf` change only adds newline tolerance at
points that are *currently* hard parse errors, so it cannot change the
meaning of any currently-valid program either. **No `Token`/`TokenKind`
change and no public API change** anywhere in this plan — `Tokenize()`'s
signature is unchanged; only private `ApplyIndentation`/`ComputeLineDepths`
helpers gain a parameter.

### Edge cases considered
- Newline immediately after `if`, or inside the condition itself: **not**
  supported and not required by the spec (conditions are single-line).
  Deliberately not adding newline-skipping inside general `ParseExpr` — that
  would corrupt statement separation everywhere else in the grammar.
- Form A (newline before `else`, no indent change) vs. Form B (branch body on
  its own deeper-indented line): both handled by `ParseBranch` (Step 2);
  Form B specifically requires consuming a *balanced* `Indent … Dedent` pair,
  not a blanket skip (a blanket skip would desynchronize with the enclosing
  function body's own closing `Dedent` — see the balance proof in Step 2).
- `let` body whose return is a multi-line `if` containing bracket literals:
  composes correctly — bracket newlines vanish in the lexer pass, the outer
  body's `Indent…Dedent` pair is untouched, and `ParseIndentedBody` still sees
  exactly one closing `Dedent` (traced in Step 2/Step 3).
- Comment-only or blank lines inside brackets: the line's `LeadingDepth`
  becomes `-1` (already the existing "invisible" sentinel) whenever the line
  *starts* inside a bracket, so its newline is suppressed and it does not
  perturb offside-rule depth tracking.
- CRLF line endings: `\r` is ordinary whitespace; `\n` drives suppression;
  `TrimEnd('\r')` on split lines is preserved — unaffected by this change.
- Mismatched indentation *inside* brackets: intentionally **not** an error —
  indentation inside brackets is cosmetic per §3.2, so the tab/space
  consistency check does not fire for bracket-continuation lines.
- Error position inside a multi-line bracket: `line`/`column` are still
  advanced on every suppressed newline, so `SourceSpan`s and
  `ErrorFormatter`'s "echo the offending line" behavior stay correct.
- REPL: `ContinueExpression` (space-normalizing) and `ContinueBody`
  (newline-preserving) both now succeed for bracket-internal newlines because
  the underlying lexer/parser accept them either way; `InputCompleteness`
  gains bracket-depth counting (Step 4) so an unclosed `[` at the REPL prompt
  triggers continuation instead of a premature parse attempt.

## Implementation Steps

The four production changes are decoupled: the grading example needs only
Step 2; multi-line vector/matrix need only Step 3; the Pythagorean example
needs Step 1 + Step 3. Steps are ordered by blast radius, smallest first, so
a regression bisects to exactly one diff.

### Step 1: Comprehension — allow a trailing comma before the `if` filter
**Rationale:** Smallest, fully self-contained parser bug. It fails even on a
single line (not a newline issue at all), and it is a hard prerequisite for
the Pythagorean-triples behavior — landing it first and independently means
its correctness is never entangled with the riskier lexer change in Step 3.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | `ParseComprehension` comma loop (~1007-1015): allow `,` immediately followed by `if` to end clause collection |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add parse-shape test + regression negative test |
| `tests/Calc.Golden.Tests/ComprehensionGoldenTests.cs` | modify | Add the Pythagorean-triples golden (single-line first) |

#### Current Code
```csharp
while (Current.Kind == TokenKind.Comma)
{
    Advance(); // consume ','
    if (Current.Kind != TokenKind.For)
        throw new CalcError(ErrorKind.Parse, Current.Span,
            "expected 'for' after ',' in a comprehension",
            hint: "each comprehension clause is 'for VAR in SOURCE'");
    clauses.Add(ParseForClause());
}
```

#### New Code
```csharp
while (Current.Kind == TokenKind.Comma)
{
    Advance(); // consume ','
    // A trailing ',' immediately before the filter clause is allowed (spec §16
    // Pythagorean-triples example): '..., if pred]'. Stop clause collection and
    // let the filter check below consume the 'if'.
    if (Current.Kind == TokenKind.If)
        break;
    if (Current.Kind != TokenKind.For)
        throw new CalcError(ErrorKind.Parse, Current.Span,
            "expected 'for' after ',' in a comprehension",
            hint: "each comprehension clause is 'for VAR in SOURCE'");
    clauses.Add(ParseForClause());
}
```

#### Tests to Write FIRST (RED phase)

```csharp
[Fact]
public void Parse_ComprehensionCommaBeforeFilter_ParsesThreeClausesAndFilter()
{
    var expr = Parse("[[a,b,c] for a in 1..20, for b in a..20, for c in b..20, if a^2+b^2==c^2]");
    var comp = Assert.IsType<ComprehensionExpr>(expr);
    Assert.Equal(3, comp.Clauses.Length);
    Assert.NotNull(comp.Filter);
}

[Fact]
public void Parse_ComprehensionCommaBeforeNonForNonIf_ThrowsParse()
{
    // Regression: ',' still requires 'for' (or the new 'if' exception) — anything else stays an error.
    var ex = Assert.Throws<CalcError>(() => Parse("[x for x in 1..5, 3]"));
    Assert.Equal(ErrorKind.Parse, ex.Kind);
    Assert.Contains("expected 'for' after ','", ex.Message);
}
```

Golden addition (`ComprehensionGoldenTests.cs`):
```csharp
[Fact]
public void Golden_PythagoreanTriples_CommaBeforeFilter_MatchesSpecOutput()
{
    var result = Interpreter.Run(
        "[[a,b,c] for a in 1..20, for b in a..20, for c in b..20, if a^2+b^2==c^2]");
    Assert.Equal(
        "[[3, 4, 5], [5, 12, 13], [6, 8, 10], [8, 15, 17], [9, 12, 15], [12, 16, 20]]",
        result.Output);
}
```

#### Impact on Existing Tests
- No existing tests affected. Confirmed by inspection: the one comma-bearing
  comprehension in the golden corpus
  (`[a + b for a in 1..3, for b in 1..a]`) has no comma immediately followed
  by `if`, so the new early-`break` branch never triggers for it — its
  parse path is identical.

---

### Step 2: `ParseIf` — tolerate newlines around branches (Form A + Form B)
**Rationale:** Parser-local; no token-stream/lexer change, so it is fully
testable and shippable independent of the riskier Step 3. Implements the
grading-function behavior and Behavior 1 (indented branch body) on their own.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | `ParseIf` (~891-903): call new `ParseBranch()`/`SkipNewlines()` instead of `ParseExpr` directly |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add if/then/else newline-tolerance shape tests + regressions |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add `[Theory]` multi-line if evaluation cases |

#### Current Code
```csharp
private Expr ParseIf()
{
    var ifToken = Advance(); // consume 'if'
    var condition = ParseExpr(BindingPower.Conditional);
    Expect(TokenKind.Then, "expected 'then' in if expression");
    var thenBranch = ParseExpr(BindingPower.Conditional);
    Expect(TokenKind.Else, "expected 'else' in if expression (both branches are required)");
    var elseBranch = ParseExpr(BindingPower.Conditional);
    return new IfExpr(condition, thenBranch, elseBranch)
    {
        Span = SpanOf(ifToken.Span, elseBranch),
    };
}
```
(exact current body inferred from `Parser.cs:891-903`; verified structurally
by the Plan agent against the live file — `ParseExpr(BindingPower.Conditional)`
is called directly after `then` and after `else`, with `Expect(Else)`
immediately following the then-branch parse, i.e. no token between them can
be a `Newline`.)

#### New Code
```csharp
private Expr ParseIf()
{
    var ifToken = Advance(); // consume 'if'
    var condition = ParseExpr(BindingPower.Conditional);
    Expect(TokenKind.Then, "expected 'then' in if expression");
    var thenBranch = ParseBranch();
    SkipNewlines(); // spec §16: a newline may separate the then-branch from 'else'
    Expect(TokenKind.Else, "expected 'else' in if expression (both branches are required)");
    var elseBranch = ParseBranch();
    return new IfExpr(condition, thenBranch, elseBranch)
    {
        Span = SpanOf(ifToken.Span, elseBranch),
    };
}

// Parse a then/else branch, tolerating a leading newline and an optional
// deeper-indented single-expression block (behavior 1: branch body on its own
// line below 'then'/'else'). Mirrors ParseIndentedBody's balanced
// Indent...Dedent discipline but for a single return expression, so the
// block's Dedent is never left dangling for an enclosing ParseIndentedBody.
private Expr ParseBranch()
{
    SkipNewlines();
    if (Current.Kind == TokenKind.Indent)
    {
        Advance(); // consume Indent
        var e = ParseExpr(BindingPower.Conditional);
        SkipNewlines(); // absorb blank lines before the block-closing dedent
        Expect(TokenKind.Dedent, "expected the branch body to close (dedent)");
        return e;
    }

    return ParseExpr(BindingPower.Conditional);
}

// Skip a run of Newline tokens (only) at if/then/else branch boundaries. A
// dedicated helper (not SkipSeparators) so a ';' is NOT silently absorbed
// inside a conditional, where it would be malformed.
private void SkipNewlines()
{
    while (Current.Kind == TokenKind.Newline)
    {
        Advance();
    }
}
```

**Balance proof (Form B, top-level `if 5>0 then\n 1\nelse\n 2`):** the lexer
stream is `if 5 > 0 then NEWLINE INDENT 1 DEDENT NEWLINE else NEWLINE INDENT 2
DEDENT EOF`. `ParseBranch()` for the then-branch skips the `NEWLINE`, consumes
`INDENT`, parses `1`, consumes its `DEDENT`; `SkipNewlines()` eats the
following `NEWLINE`; `Expect(Else)` succeeds; `ParseBranch()` for the
else-branch skips `NEWLINE`, consumes `INDENT`, parses `2`, consumes `DEDENT`
→ `EOF`. Fully balanced.

**Form A (grade function, newline before `else`, no indent change):** no
`INDENT` precedes `"A"` — `ParseBranch` takes the plain
`ParseExpr(Conditional)` path. The innermost `else "F"`'s trailing `DEDENT`
belongs to the enclosing `let` function body and is correctly left for
`ParseIndentedBody` to consume, not swallowed here.

#### Tests to Write FIRST (RED phase)

```csharp
// ParserTests.cs
[Fact]
public void Parse_IfThenElse_NewlineBeforeElse_ParsesSameAsSingleLine()
{
    var expr = Parse("if true then 1\nelse 2");
    var ifExpr = Assert.IsType<IfExpr>(expr);
    Assert.IsType<NumberLiteral>(ifExpr.Then);
    Assert.IsType<NumberLiteral>(ifExpr.Else);
}

[Fact]
public void Parse_IfMissingElse_StillThrowsParse_WithNewlineTolerance()
{
    // Regression: newline-skipping must not turn a genuinely missing 'else' into silence.
    var ex = Assert.Throws<CalcError>(() => Parse("if true then 1"));
    Assert.Equal(ErrorKind.Parse, ex.Kind);
}

[Fact]
public void Parse_IfThenNewlineThenExpr_StillRequiresElse()
{
    var ex = Assert.Throws<CalcError>(() => Parse("if true then 1\n2"));
    Assert.Contains("expected 'else'", ex.Message);
}

// EvaluatorTests.cs
[Theory]
[InlineData("if 3 > 5 then 1\nelse 2", "2")]                              // Form A: newline before else
[InlineData("if 5 > 0 then\n    1\nelse\n    2", "1")]                    // Form B: indented branch body
[InlineData("let f x =\n    if x > 0 then\n        1\n    else\n        0\nf 5", "1")] // composes with let body indentation
public void Evaluate_MultiLineIf_MatchesSingleLineSemantics(string source, string expected)
{
    var result = Interpreter.Run(source);
    Assert.Equal(expected, result.Output);
}

[Fact]
public void Evaluate_SpecSection16GradingFunction_Verbatim_ProducesB()
{
    var source =
        "let grade score =\n" +
        "    if score >= 90 then \"A\"\n" +
        "    else if score >= 80 then \"B\"\n" +
        "    else if score >= 70 then \"C\"\n" +
        "    else \"F\"\n" +
        "\n" +
        "grade 85";
    var result = Interpreter.Run(source);
    Assert.Equal("B", result.Output);
}
```

#### Impact on Existing Tests
- `ParserTests.Parse_IfThenElse_*`, `Parse_ElseIfChain_NestsInElseBranch`,
  `Parse_IfMissingElse_ThrowsParse`, `Parse_IfMissingThen_ThrowsParse` are all
  single-line inputs with no `Newline` token between `then`/`else` and the
  branch expression — `ParseBranch` falls straight to the plain
  `ParseExpr(Conditional)` path, producing an identical AST/error. Unaffected.

---

### Step 3: Lexer — suppress Newline/Indent/Dedent while bracket depth > 0
**Rationale:** Highest blast radius of the three production changes (it
touches core `Newline` semantics), so it lands last, after Steps 1-2 are
independently green — any regression this step introduces isolates cleanly to
this one diff. This step alone implements the multi-line vector/matrix
behaviors and, combined with Step 1, the Pythagorean-triples behavior.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Track bracket depth in `Tokenize()`; suppress `Newline` emission at depth > 0; mark bracket-continuation lines in `ComputeLineDepths` so `ApplyIndentation` never emits `Indent`/`Dedent` for them |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | Add token-sequence tests for bracket-suppressed newlines; add regression guards for existing (non-bracket) newline/indent behavior |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add multi-line vector/matrix/comprehension `[Theory]` evaluation cases |

#### Current Code
`Lexer.cs:55-62` (newline handling inside the main scan loop):
```csharp
if (c == '\n')
{
    tokens.Add(new Token(TokenKind.Newline, "\n", new SourceSpan(line, column, 1), null));
    line++;
    column = 1;
    i++;
    continue;
}
```

`Lexer.cs:228-239` (single-char token emission, includes brackets):
```csharp
var singleKind = SingleCharKind(c);
if (singleKind is not null)
{
    tokens.Add(new Token(singleKind.Value, c.ToString(), new SourceSpan(line, column, 1), null));
    i++;
    column++;
    continue;
}
```

`Lexer.cs:369-379` (`ComputeLineDepths`, called from `ApplyIndentation`):
```csharp
var lines = _source.Split('\n');
var depths = new int[lines.Length + 1];
for (var n = 0; n < lines.Length; n++)
{
    depths[n + 1] = LeadingDepth(lines[n].TrimEnd('\r'), n + 1);
}
return depths;
```

#### New Code
(a) Depth tracking + per-line bracket-continuation array, set up before the
main scan loop in `Tokenize()`:
```csharp
var bracketDepth = 0;
var lineCount = 1;
foreach (var ch in _source) if (ch == '\n') lineCount++;
var lineStartsInBracket = new bool[lineCount + 2]; // 1-based; line 1 starts outside
```

(b) Newline branch — suppress the token at depth > 0, but still advance
`line`/`column` and record the *next* line's bracket-continuation state:
```csharp
if (c == '\n')
{
    if (bracketDepth == 0)
    {
        tokens.Add(new Token(TokenKind.Newline, "\n", new SourceSpan(line, column, 1), null));
    }

    line++;
    column = 1;
    i++;
    if (line < lineStartsInBracket.Length)
    {
        lineStartsInBracket[line] = bracketDepth > 0;
    }

    continue;
}
```

(c) Bracket depth tracking on single-char token emission:
```csharp
var singleKind = SingleCharKind(c);
if (singleKind is not null)
{
    tokens.Add(new Token(singleKind.Value, c.ToString(), new SourceSpan(line, column, 1), null));
    if (singleKind.Value is TokenKind.LParen or TokenKind.LBracket)
    {
        bracketDepth++;
    }
    else if (singleKind.Value is TokenKind.RParen or TokenKind.RBracket)
    {
        bracketDepth = Math.Max(0, bracketDepth - 1); // clamp: a stray close-bracket must not mis-suppress
    }

    i++;
    column++;
    continue;
}
```

(d) Thread `lineStartsInBracket` through to `ComputeLineDepths`:
```csharp
return ApplyIndentation(tokens, lineStartsInBracket);
...
private IReadOnlyList<Token> ApplyIndentation(IReadOnlyList<Token> tokens, bool[] lineStartsInBracket)
{
    var depths = ComputeLineDepths(lineStartsInBracket);
    // ... rest unchanged ...
}

private int[] ComputeLineDepths(bool[] lineStartsInBracket)
{
    var lines = _source.Split('\n');
    var depths = new int[lines.Length + 1];
    for (var n = 0; n < lines.Length; n++)
    {
        depths[n + 1] = (n + 1 < lineStartsInBracket.Length && lineStartsInBracket[n + 1])
            ? -1 // continuation line inside brackets: invisible to the offside rule (design §3.2)
            : LeadingDepth(lines[n].TrimEnd('\r'), n + 1);
    }
    return depths;
}
```
Because bracket-continuation lines get depth `-1` — already the codebase's
existing "invisible line" sentinel for blank/comment-only lines — every
downstream consumer (`NextSignificantDepth`, `EmitDedents`, the `Indent`
check) skips them automatically with no further changes. Brackets inside
string literals or comments are never seen by this counter because those
constructs are consumed as atomic tokens earlier in the same scan loop, before
control reaches the single-char dispatch. **No `Token`/`TokenKind`/public-API
change**; `Tokenize()`'s public signature is unchanged.

#### Tests to Write FIRST (RED phase)

```csharp
// LexerTests.cs
[Fact]
public void Tokenize_MultiLineVector_HasNoNewlineInsideBrackets()
{
    var kinds = Kinds("[1,\n2,\n3]");
    Assert.DoesNotContain(TokenKind.Newline, kinds);
}

[Fact]
public void Tokenize_MultiLineParenExpr_HasNoNewlineInsideParens()
{
    var kinds = Kinds("(1 +\n2)");
    Assert.DoesNotContain(TokenKind.Newline, kinds);
}

[Fact]
public void Tokenize_MultiLineIndentedVector_HasNoIndentOrDedentInsideBrackets()
{
    var kinds = Kinds("[\n  1,\n  2\n]");
    Assert.DoesNotContain(TokenKind.Indent, kinds);
    Assert.DoesNotContain(TokenKind.Dedent, kinds);
}

[Fact]
public void Tokenize_TwoStatementsOnSeparateLines_StillHasNewline()
{
    // Regression: depth-0 newlines (no brackets involved) must still be emitted.
    var kinds = Kinds("1\n2");
    Assert.Contains(TokenKind.Newline, kinds);
}

[Fact]
public void Tokenize_NewlineAfterClosedBracket_IsStillEmitted()
{
    // Regression: the newline immediately after ']' (depth back to 0) is a real statement separator.
    var kinds = Kinds("[1,2]\n3");
    Assert.Contains(TokenKind.Newline, kinds);
}

// EvaluatorTests.cs
[Theory]
[InlineData("[\n1,\n2,\n3\n]", "[1, 2, 3]")]
[InlineData("[\n1, 2;\n3, 4\n]", "[1, 2; 3, 4]")]
[InlineData("[x^2\nfor x in 1..3]", "[1, 4, 9]")]
[InlineData("(1 +\n2)", "3")]
[InlineData("[[1,\n2],\n[3,\n4]]", "[[1, 2], [3, 4]]")]
[InlineData("let f x =\n    [x,\n     x+1]\nf 5", "[5, 6]")]
public void Evaluate_MultiLineBracketLiteral_MatchesSingleLineSemantics(string source, string expected)
{
    var result = Interpreter.Run(source);
    Assert.Equal(expected, result.Output);
}
```

#### Impact on Existing Tests
Audited every token-sequence-, indent-count-, and position-asserting test in
`LexerTests.cs`:
- Exact-sequence tests for operators/literals/vectors
  (`Tokenize_Vector_ProducesBracketCommaSequence` for `[1, 2, 3]`,
  `Tokenize_VectorFollowedByDotStar_LexesCorrectly`, and all the single-line
  operator/literal theory data) contain **no newline inside brackets** at
  all — bracket depth never exceeds 0 at any newline in these inputs, so the
  new suppression branch is never taken. Unaffected.
- `Indent`/`Dedent` tests (`Tokenize_IndentedBodyLine_*`,
  `Tokenize_TwoIndentedBodyLines_*`, `Tokenize_NestedIndentation_*`,
  `Tokenize_BlankLineInsideBlock_*`, `Tokenize_CommentOnlyLine_*`,
  `Tokenize_EofWithOpenBlock_*`, `Tokenize_MismatchedDedentLevel_*`,
  `Tokenize_NoDeeperIndentation_*`) all use `let f x =\n …` bodies with **no
  brackets** — `bracketDepth` is 0 at every newline in these programs, so
  `ComputeLineDepths` computes identical `LeadingDepth` values and
  `ApplyIndentation` emits identical `Indent`/`Dedent` sequences. Unaffected.
- `Tokenize_Newline_*` and `Tokenize_CrLf_*` tests: depth 0 throughout.
  Unaffected.
- `ParserTests.cs` if/then/else and `InputCompletenessTests.cs` cases:
  single-line, no brackets spanning a newline. Unaffected (verified again
  here since Step 3 changes the actual token stream these depend on).
- `Calc.Integration.Tests/CliTests.cs` P1-019/P1-020 multi-line-function-body
  tests and P1-023 REPL `(1 +\n2)`/continuation tests: bodies have no
  bracket-internal newlines in their current form; `(1 +\n2)` continues to
  evaluate to `3`, now via direct lexer suppression in addition to the
  pre-existing REPL space-normalization path — same observable result.
- `ErrorFormatterTests.cs` multi-line "echo the offending line" tests use
  function-body scripts with no brackets; spans are unaffected because
  `line`/`column` still advance on every suppressed newline.
- Golden corpus (`tests/Calc.Golden.Tests/golden-examples.tsv` and
  `docs/golden/examples.md`, driven by `scripts/gen-golden.py`) is
  single-line-only by construction — unaffected; `gen-golden.py --check` is
  not touched by this step since no `#=>` lines are added.

---

### Step 4: `InputCompleteness` — count bracket depth (REPL companion)
**Rationale:** Additive REPL-continuation support, not required by the
task's behavior list but necessary so the REPL doesn't regress relative to
`-f`/`-e` after Step 3 (an unclosed `[` at the REPL prompt should continue,
not error). Depends on Step 3 landing first since it reasons about the same
bracket-depth concept. No existing test asserts bracket depth here, so it
cannot regress anything.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/InputCompleteness.cs` | modify | Extend the existing paren-depth loop (~45-52) to also count `[`/`]` |
| `tests/Calc.Core.Tests/InputCompletenessTests.cs` | modify | Add bracket-depth continuation cases |

#### Current Code
```csharp
var depth = 0;
foreach (var t in tokens)
{
    if (t.Kind == TokenKind.LParen) depth++;
    else if (t.Kind == TokenKind.RParen) depth--;
}
if (depth > 0) return Completeness.ContinueExpression;
```

#### New Code
```csharp
var depth = 0;
foreach (var t in tokens)
{
    if (t.Kind is TokenKind.LParen or TokenKind.LBracket) depth++;
    else if (t.Kind is TokenKind.RParen or TokenKind.RBracket) depth--;
}
if (depth > 0) return Completeness.ContinueExpression;
```

#### Tests to Write FIRST (RED phase)

```csharp
[Fact]
public void Classify_UnclosedBracket_ReturnsContinueExpression()
{
    Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify(Tokenize("[1, 2")));
}

[Fact]
public void Classify_UnclosedBracketMultiLine_ReturnsContinueExpression()
{
    Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify(Tokenize("[\n1,\n2")));
}

[Fact]
public void Classify_ClosedBracket_ReturnsComplete()
{
    Assert.Equal(Completeness.Complete, InputCompleteness.Classify(Tokenize("[1, 2]")));
}

[Fact]
public void Classify_UnclosedParen_StillReturnsContinueExpression()
{
    // Regression: existing paren-depth behavior unchanged.
    Assert.Equal(Completeness.ContinueExpression, InputCompleteness.Classify(Tokenize("(1 + 2")));
}
```

#### Impact on Existing Tests
- No existing tests affected — no current `InputCompletenessTests` case
  involves an unclosed `[`/`]`, and the paren-only cases (`"2 ) 3"` stays
  `Complete` since depth never goes positive; `"(1 + 2"` stays
  `ContinueExpression`) are untouched by adding a second token-kind pair to
  the same increment/decrement logic.

---

### Step 5: Golden and integration tests for the §16 examples verbatim
**Rationale:** End-to-end lock-in after all four units are independently
green. Satisfies the Definition of Done's "golden tests added" and
"integration test runs the spec §16 grading and Pythagorean-triples examples
verbatim" requirements directly against the real binary.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Golden.Tests/MultiLineLiteralGoldenTests.cs` | create | Locks multi-line vector/matrix/comprehension/if output against their single-line equivalents |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add `-f`-based integration tests for the verbatim §16 grading and Pythagorean-triples scripts |
| `CHANGELOG.md` | modify | Add an `### Added`/`### Fixed` bullet under `## [Unreleased]` |

#### Current Code
N/A — new golden file, modeled on the existing
`tests/Calc.Golden.Tests/ComprehensionGoldenTests.cs` pattern (calls
`Interpreter.Run(...)` directly, normalizes `\r\n` → `\n` before comparing).
Integration tests follow the existing `WriteTemp`/`RunCli("-f", tmp)` pattern
already used elsewhere in `CliTests.cs` (e.g. around line 2909).

#### New Code
```csharp
// tests/Calc.Golden.Tests/MultiLineLiteralGoldenTests.cs
using Calc.Core;
using Xunit;

namespace Calc.Golden.Tests;

/// <summary>
/// P1-029: multi-line if/then/else and bracket literals must evaluate
/// identically to their single-line equivalents.
/// </summary>
public class MultiLineLiteralGoldenTests
{
    private static string Run(string source) => Interpreter.Run(source).Output;

    [Fact]
    public void Golden_MultiLineVector_MatchesSingleLine() =>
        Assert.Equal(Run("[1, 2, 3]"), Run("[\n1,\n2,\n3\n]"));

    [Fact]
    public void Golden_MultiLineMatrix_MatchesSingleLine() =>
        Assert.Equal(Run("[1, 2; 3, 4]"), Run("[\n1, 2;\n3, 4\n]"));

    [Fact]
    public void Golden_MultiLineComprehension_MatchesSingleLine() =>
        Assert.Equal(Run("[x^2 for x in 1..3]"), Run("[x^2\nfor x in 1..3]"));

    [Fact]
    public void Golden_MultiLineIf_MatchesSingleLine() =>
        Assert.Equal(Run("if true then 1 else 2"), Run("if true then\n    1\nelse\n    2"));
}
```

```csharp
// tests/Calc.Integration.Tests/CliTests.cs (new [Fact]s)
[Fact]
public void Cli_RunFile_SpecSection16GradingFunction_Exit0PrintsB()
{
    var script =
        "let grade score =\n" +
        "    if score >= 90 then \"A\"\n" +
        "    else if score >= 80 then \"B\"\n" +
        "    else if score >= 70 then \"C\"\n" +
        "    else \"F\"\n" +
        "\n" +
        "grade 85";
    var tmp = WriteTemp(script, ".calc");
    var result = RunCli("-f", tmp);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("B", result.Stdout.Trim());
}

[Fact]
public void Cli_RunFile_SpecSection16PythagoreanTriples_Exit0()
{
    var script =
        "let triples = [\n" +
        "    [a, b, c]\n" +
        "    for a in 1..20,\n" +
        "    for b in a..20,\n" +
        "    for c in b..20,\n" +
        "    if a^2 + b^2 == c^2\n" +
        "]\n" +
        "\n" +
        "triples";
    var tmp = WriteTemp(script, ".calc");
    var result = RunCli("-f", tmp);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(
        "[[3, 4, 5], [5, 12, 13], [6, 8, 10], [8, 15, 17], [9, 12, 15], [12, 16, 20]]",
        result.Stdout.Trim());
}
```

`CHANGELOG.md`:
```markdown
### Added
- `if`/`then`/`else` branches and bracket literals (`[...]`, matrices,
  comprehensions) may now span multiple lines; newlines inside `[`/`(` are
  treated as insignificant continuation (spec §16, engineering design §3.2).
  (P1-029)

### Fixed
- A comprehension's filter clause may now follow a trailing comma
  (`for c in b..20, if a^2+b^2==c^2]`), matching the spec §16 Pythagorean-
  triples example. (P1-029)
```

#### Tests to Write FIRST (RED phase)
These are the locking tests — written after Steps 1-4 land so they observe
real, already-implemented behavior; they are still run RED against a
pre-Step-3 build during implementation to confirm they reproduce the original
`Error[parse]` failure described in the task's `observable` field, then GREEN
after.

#### Impact on Existing Tests
- No existing tests affected — all new, independent `[Fact]`s.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_ComprehensionCommaBeforeFilter_ParsesThreeClausesAndFilter` | new | write (Step 1) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_ComprehensionCommaBeforeNonForNonIf_ThrowsParse` | new | write (Step 1) |
| `tests/Calc.Golden.Tests/ComprehensionGoldenTests.cs` | `Golden_PythagoreanTriples_CommaBeforeFilter_MatchesSpecOutput` | new | write (Step 1) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_IfThenElse_NewlineBeforeElse_ParsesSameAsSingleLine` | new | write (Step 2) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_IfMissingElse_StillThrowsParse_WithNewlineTolerance` | new | write (Step 2) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_IfThenNewlineThenExpr_StillRequiresElse` | new | write (Step 2) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_MultiLineIf_MatchesSingleLineSemantics` | new | write (Step 2) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_SpecSection16GradingFunction_Verbatim_ProducesB` | new | write (Step 2) |
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_MultiLineVector_HasNoNewlineInsideBrackets` | new | write (Step 3) |
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_MultiLineParenExpr_HasNoNewlineInsideParens` | new | write (Step 3) |
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_MultiLineIndentedVector_HasNoIndentOrDedentInsideBrackets` | new | write (Step 3) |
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_TwoStatementsOnSeparateLines_StillHasNewline` | new | write (Step 3) |
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_NewlineAfterClosedBracket_IsStillEmitted` | new | write (Step 3) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_MultiLineBracketLiteral_MatchesSingleLineSemantics` | new | write (Step 3) |
| `tests/Calc.Core.Tests/InputCompletenessTests.cs` | `Classify_UnclosedBracket_ReturnsContinueExpression` | new | write (Step 4) |
| `tests/Calc.Core.Tests/InputCompletenessTests.cs` | `Classify_UnclosedBracketMultiLine_ReturnsContinueExpression` | new | write (Step 4) |
| `tests/Calc.Core.Tests/InputCompletenessTests.cs` | `Classify_ClosedBracket_ReturnsComplete` | new | write (Step 4) |
| `tests/Calc.Core.Tests/InputCompletenessTests.cs` | `Classify_UnclosedParen_StillReturnsContinueExpression` | new | write (Step 4) |
| `tests/Calc.Golden.Tests/MultiLineLiteralGoldenTests.cs` | all 4 `[Fact]`s | new | write (Step 5) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_RunFile_SpecSection16GradingFunction_Exit0PrintsB` | new | write (Step 5) |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_RunFile_SpecSection16PythagoreanTriples_Exit0` | new | write (Step 5) |
| `tests/Calc.Core.Tests/LexerTests.cs` | all existing `Tokenize_*` theories (vector/operator/indent/dedent/newline/CRLF) | none | verified unaffected — do not edit |
| `tests/Calc.Core.Tests/ParserTests.cs` | all existing `Parse_IfThenElse_*`, `Parse_ElseIfChain_*`, `Parse_IfMissing*` | none | verified unaffected — do not edit |
| `tests/Calc.Core.Tests/InputCompletenessTests.cs` | all existing paren/if/let cases | none | verified unaffected — do not edit |
| `tests/Calc.Integration.Tests/CliTests.cs` | P1-019/P1-020/P1-023 multi-line-body and REPL continuation tests | none | verified unaffected — do not edit |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | multi-line "echo offending line" tests | none | verified unaffected — do not edit |
| `tests/Calc.Golden.Tests/golden-examples.tsv` / `docs/golden/examples.md` (`gen-golden.py`-driven corpus) | all | none | `gen-golden.py --check` unaffected — single-line-only corpus, no `#=>` lines added |

## Risks and Edge Cases

- **Risk: the lexer change (Step 3) is the regression epicenter** — it
  touches core `Newline` semantics used throughout the grammar. →
  **Mitigation:** land it last, behind two independently green parser
  changes; the audit above ("no existing calc test has a newline inside
  brackets") bounds its blast radius to genuinely new syntax; keep
  `Token`/`TokenKind`/`Tokenize()`'s public signature completely unchanged so
  no caller (`Interpreter`, `Parser`, `ReplEngine`, `InputCompleteness`) needs
  to change; run the **full** `dotnet test` suite (not just new tests) after
  this step, per the task's explicit regression-sensitivity warning.
- **Risk: Form B's `Indent`/`Dedent` handling in `ParseBranch` could
  desynchronize with the enclosing `let` body's own `Indent`/`Dedent`
  bookkeeping**, producing an unbalanced token consumption that manifests as
  a confusing downstream parse error. → **Mitigation:** `ParseBranch`
  consumes a strictly *balanced* `Indent…Dedent` pair (proof given in Step
  2), and the compositional test
  `let f x =\n    if x>0 then\n        1\n    else\n        0\nf 5` is
  included specifically to catch desynchronization if it exists.
- **Risk: over-broadening the comprehension comma fix** could silently accept
  malformed input like `[x for x in 1..5, garbage]`. → **Mitigation:** the
  new early-exit only triggers when the token immediately after `,` is `if`;
  every other non-`for` token still throws the original
  `"expected 'for' after ','"` error, preserved by the retained negative test.
- **Risk: REPL/CLI double-path divergence** — `ContinueExpression` (space
  normalization) and `ContinueBody` (newline-preserving) are two different
  REPL code paths that must both now succeed for bracket-internal newlines.
  → **Mitigation:** Step 4 makes `InputCompleteness` bracket-aware so the
  REPL correctly requests continuation for an unclosed `[`, and the
  underlying lexer/parser fix from Steps 2-3 makes both eventual paths
  (space-joined or newline-preserving) parse correctly regardless of which
  one a given REPL flow takes.
- **Decision — material-selector example excluded from DoD** (see Root-Cause
  Analysis above): fails due to a pre-existing units-comparison gap
  (`temperature` vs `dimensionless` in `<`), unrelated to parsing. Documented
  here rather than silently dropped; recommend filing a separate follow-up
  backlog task for temperature/scalar comparison semantics. This task's DoD
  is satisfied by the grading-function and Pythagorean-triples examples only,
  matching the literal `behaviors` list.
- **Edge case: nested nesting** (vector-of-vectors inside a comprehension,
  each multi-line) — covered by the `[[1,\n2],\n[3,\n4]]` test case in Step
  3; the bracket-depth counter is a simple increment/decrement so arbitrary
  nesting depth is handled uniformly with no special-casing needed.
- **Edge case: stray/unbalanced close-bracket** (malformed input like
  `1 ] 2`) — the depth decrement is clamped at `Math.Max(0, bracketDepth -
  1)` so a stray `]` cannot drive depth negative and incorrectly suppress
  subsequent newlines; the resulting parse error for the stray bracket itself
  is unchanged (still produced downstream by the parser, not swallowed by the
  lexer).

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Targeted verification during TDD (fast inner loop per step):
```bash
dotnet test tests/Calc.Core.Tests --filter "FullyQualifiedName~ParserTests.Parse_Comprehension"
dotnet test tests/Calc.Core.Tests --filter "FullyQualifiedName~ParserTests.Parse_If|FullyQualifiedName~EvaluatorTests.Evaluate_MultiLineIf|FullyQualifiedName~EvaluatorTests.Evaluate_SpecSection16Grading"
dotnet test tests/Calc.Core.Tests --filter "FullyQualifiedName~LexerTests.Tokenize_MultiLine|FullyQualifiedName~LexerTests.Tokenize_TwoStatements|FullyQualifiedName~LexerTests.Tokenize_NewlineAfterClosedBracket|FullyQualifiedName~EvaluatorTests.Evaluate_MultiLineBracketLiteral"
dotnet test tests/Calc.Core.Tests --filter "FullyQualifiedName~InputCompletenessTests.Classify_Unclosed|FullyQualifiedName~InputCompletenessTests.Classify_Closed"
dotnet test tests/Calc.Golden.Tests --filter "FullyQualifiedName~MultiLineLiteralGoldenTests"
dotnet test tests/Calc.Integration.Tests --filter "FullyQualifiedName~Cli_RunFile_SpecSection16"
```

Observable verification (from the task YAML), run against a real `-f` file
containing the verbatim spec §16 grading function and Pythagorean-triples
examples:
```bash
dotnet run --project src/Calc.Cli -- -f scratch-grading.calc      # expect stdout "B", exit 0
dotnet run --project src/Calc.Cli -- -f scratch-pythagorean.calc  # expect the documented triples list, exit 0
```
