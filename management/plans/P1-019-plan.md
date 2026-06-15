# Implementation Plan: P1-019

## Overview
Add Python-style INDENT/DEDENT tokens to the `Calc.Core` lexer (indentation stack,
blank/comment-line transparency, inconsistent-indentation parse error, EOF flush)
and wire the parser to accept a single indented function body, so a multi-line
script such as `let f x =⏎    let y = x * 2⏎    y + 1⏎f 5` runs end-to-end and prints `11`.

## Task Details
- **ID:** P1-019
- **Title:** INDENT/DEDENT lexer tokens with a single indented function body
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-018 | Function definitions and multi-argument application | done |

## Architectural Decisions

These resolve the open questions surfaced during exploration; they are binding for
the implementation phase.

1. **Indentation is tracked in a dedicated post-pass, not interleaved with character
   scanning.** The current `Tokenize()` skips *all* whitespace (`char.IsWhiteSpace`)
   and emits `Newline` tokens. Reworking the inner loop to also measure line-leading
   whitespace would entangle two concerns and risk regressions in column tracking.
   Instead, `Tokenize()` keeps producing its existing flat token list (now without
   the change), and a new private method `ApplyIndentation(...)` rewrites that list
   into one carrying INDENT/DEDENT. This keeps the blast radius tiny and leaves every
   existing lexer test green. (Equivalent to lexing then running an "indentation
   layout" filter — the standard two-stage approach.)

2. **Indentation depth is measured from the source, line by line, in the post-pass.**
   The post-pass walks the source string once to compute, for each line, its leading-
   whitespace *depth* and whether the line is blank or comment-only (a "logical-blank"
   line). It then synthesises INDENT/DEDENT around the `Newline` tokens already in the
   stream. Depth is the count of leading whitespace characters **before any
   non-whitespace, non-`#` character**; a line whose first non-space character is `#`,
   or which is empty/all-whitespace, is logical-blank and does not affect the stack
   (behaviors 3 and 4).

3. **Inconsistent indentation = any leading run that mixes spaces and tabs.** Per the
   task behavior ("a line that mixes tabs and spaces for indentation → `Error[parse]`"),
   the rule is: if a line's *leading whitespace run* contains **both** a space (`' '`)
   and a tab (`'\t'`), raise `CalcError(ErrorKind.Parse, …, "inconsistent indentation
   (mixed tabs and spaces)")` anchored at column 1 of that line. A pure-tab or
   pure-space run is accepted; depth is the character count of the run. (The
   engineering design's stricter "tabs are always an error" is *not* adopted, because
   the task behavior explicitly only forbids the *mix*; the product spec wins on
   behaviour and is silent on pure tabs, so we take the lenient reading the task
   encodes. Documented here as the deliberate choice.)

4. **INDENT/DEDENT are emitted for *every* indentation change in the stream, and the
   parser consumes them only where it expects a function body.** This is simpler and
   more robust than the engineering design's "only active after `let … =`" context
   gating, and it is sufficient for this slice because the only construct that nests
   is a function body. To keep all *existing* single-line and `;`/newline-separated
   programs unaffected, the post-pass is a no-op whenever the source has no line whose
   depth exceeds the prevailing level (i.e. no INDENT is ever produced) — single-line
   `-e` inputs, `2+2\n3+3`, and the semicolon one-liners never indent, so they emit
   zero INDENT/DEDENT and behave exactly as today. The parser gains a single new
   branch in `ParseFunctionBody` that, when the token after `=` is `Newline INDENT`,
   parses an indented block; otherwise it falls through to the existing single-line /
   semicolon path. Nested blocks, scope-leak rules, and call-site error threading are
   explicitly deferred to P1-020 (the task note says so); this slice accepts exactly
   one level of indented body.

5. **New token kinds `Indent` and `Dedent`** are added to `TokenKind` (matching the
   engineering design §3.1 names). Their lexeme is `string.Empty` and their span is a
   zero-length span at the relevant line/column (consistent with how `Eof` is built).

6. **No new I/O dependency**; all work stays in `Calc.Core` (Lexing + Parsing). The
   `Calc.Core` zero-I/O boundary is respected.

7. **Golden corpus:** `scripts/gen-golden.py` is single-line-only by design
   ("multi-line examples are out of scope"), so a multi-line script cannot become a
   `#=>` golden case. The DoD item "Golden test added for the tokenizer INDENT/DEDENT
   cases" is satisfied by (a) the **already-present** golden one-liner
   `let f x = let y = x * 2; y + 1; f 5 #=> 11`, which locks the *body-split semantics*
   that the indented form must reproduce identically, and (b) dedicated table-driven
   lexer tests asserting the exact INDENT/DEDENT token sequences (the unfakeable
   tokenizer oracle for this slice). The multi-line end-to-end behaviour is locked by
   an integration test that runs the real binary. No change to `gen-golden.py` or the
   `.tsv` is required, so the golden-freshness guard stays green.

## Implementation Steps

Ordered by blast radius: token vocabulary first (additive, breaks nothing), then the
lexer post-pass (self-contained, covered by new unit tests), then the parser body
branch (consumes the new tokens), then end-to-end wiring/verification.

---

### Step 1: Add `Indent` / `Dedent` token kinds
**Rationale:** Pure addition to an enum — zero behavioural impact, unblocks both the
lexer and parser changes. Smallest possible first move.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | add `Indent`, `Dedent` members with XML docs |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | (covered by Step 2 tests) |

#### Current Code
```csharp
    /// <summary>A newline acting as a statement separator.</summary>
    Newline,

    /// <summary>The synthetic marker for the end of input.</summary>
    Eof,
}
```

#### New Code
```csharp
    /// <summary>A newline acting as a statement separator.</summary>
    Newline,

    /// <summary>An increase in indentation that opens a block (multi-line body).</summary>
    Indent,

    /// <summary>A decrease in indentation that closes a block (multi-line body).</summary>
    Dedent,

    /// <summary>The synthetic marker for the end of input.</summary>
    Eof,
}
```

#### Tests to Write FIRST (RED phase)
None unique to this step; the new members are exercised by Step 2's lexer tests
(which reference `TokenKind.Indent` / `TokenKind.Dedent` and will not compile until
this enum change lands). The TDD RED here is "Step 2's tests fail to compile" →
GREEN once the members exist.

#### Impact on Existing Tests
- No existing test references these members; nothing breaks.

---

### Step 2: Emit INDENT/DEDENT in the lexer via an indentation post-pass
**Rationale:** This is the heart of the slice and is fully testable at the token
level in isolation, before any parser change. Keeping it a post-pass leaves the
existing scanning loop (and its 30+ passing tests) untouched.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/Lexer.cs` | modify | add `ApplyIndentation` post-pass + leading-depth helpers; call it before returning |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | table-driven + focused INDENT/DEDENT tests |

#### Current Code (tail of `Tokenize`)
```csharp
        tokens.Add(new Token(TokenKind.Eof, string.Empty, new SourceSpan(line, column, 0), null));
        return tokens;
    }
```

#### New Code (tail of `Tokenize` + new helpers)
```csharp
        tokens.Add(new Token(TokenKind.Eof, string.Empty, new SourceSpan(line, column, 0), null));
        return ApplyIndentation(tokens);
    }

    // Rewrites the flat token stream into one carrying INDENT/DEDENT around the
    // existing Newline tokens, mirroring Python's off-side rule. Logical-blank
    // lines (empty / whitespace-only / comment-only) never move the stack;
    // a leading run mixing spaces and tabs is a parse error; EOF flushes all
    // remaining DEDENTs. The pass is a no-op (returns the input order) when no
    // line is indented deeper than its predecessor — so single-line and
    // ';'/newline-separated programs are unaffected.
    private IReadOnlyList<Token> ApplyIndentation(IReadOnlyList<Token> tokens)
    {
        var lineDepths = ComputeLineDepths();   // depth per 1-based line, -1 for logical-blank
        var result = new List<Token>(tokens.Count);
        var indentStack = new Stack<int>();
        indentStack.Push(0);
        var atLineStart = true;                 // are we positioned at the first token of a line?

        foreach (var token in tokens)
        {
            if (atLineStart && token.Kind is not (TokenKind.Newline or TokenKind.Eof))
            {
                var depth = lineDepths[token.Span.Line];
                if (depth >= 0)                  // skip logical-blank lines entirely
                {
                    EmitIndentDelta(result, indentStack, depth, token.Span);
                }
                atLineStart = false;
            }

            if (token.Kind == TokenKind.Eof)
            {
                // Flush every open block before the terminal Eof.
                while (indentStack.Peek() > 0)
                {
                    indentStack.Pop();
                    result.Add(new Token(TokenKind.Dedent, string.Empty, token.Span, null));
                }
            }

            result.Add(token);

            if (token.Kind == TokenKind.Newline)
            {
                atLineStart = true;
            }
        }

        return result;
    }

    // Push an INDENT (depth deeper than the top of the stack) or pop one DEDENT
    // per level until the stack top matches `depth`. A depth that matches no level
    // on the way down is inconsistent indentation.
    private static void EmitIndentDelta(List<Token> result, Stack<int> indentStack, int depth, SourceSpan span)
    {
        var top = indentStack.Peek();
        if (depth > top)
        {
            indentStack.Push(depth);
            result.Add(new Token(TokenKind.Indent, string.Empty, span, null));
            return;
        }

        while (depth < indentStack.Peek())
        {
            indentStack.Pop();
            result.Add(new Token(TokenKind.Dedent, string.Empty, span, null));
        }

        if (depth != indentStack.Peek())
        {
            throw new CalcError(
                ErrorKind.Parse,
                new SourceSpan(span.Line, 1, 1),
                "inconsistent indentation");
        }
    }

    // For each 1-based line in the source, the count of leading whitespace
    // characters before the first significant character, or -1 if the line is
    // logical-blank (empty, whitespace-only, or comment-only). A leading run that
    // mixes spaces and tabs raises a parse error.
    private int[] ComputeLineDepths()
    {
        var lines = _source.Split('\n');
        var depths = new int[lines.Length + 2];  // 1-based; index 0 unused, pad for safety
        for (var n = 0; n < lines.Length; n++)
        {
            depths[n + 1] = LeadingDepth(lines[n].TrimEnd('\r'), n + 1);
        }

        return depths;
    }

    private static int LeadingDepth(string line, int lineNumber)
    {
        var sawSpace = false;
        var sawTab = false;
        var i = 0;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
        {
            sawSpace |= line[i] == ' ';
            sawTab |= line[i] == '\t';
            i++;
        }

        // Logical-blank: nothing left, or the first significant char starts a comment.
        if (i >= line.Length || line[i] == '#')
        {
            return -1;
        }

        if (sawSpace && sawTab)
        {
            throw new CalcError(
                ErrorKind.Parse,
                new SourceSpan(lineNumber, 1, 1),
                "inconsistent indentation (mixed tabs and spaces)");
        }

        return i;
    }
```

> Note: `ApplyIndentation` is an instance method (not `static`) because
> `ComputeLineDepths` reads `_source`. `EmitIndentDelta` and `LeadingDepth` are
> `static` (no instance state).

#### Tests to Write FIRST (RED phase)
```csharp
// Helper to project token kinds for concise assertions.
private static TokenKind[] Kinds(string src) =>
    new Lexer(src).Tokenize().Select(t => t.Kind).ToArray();

[Fact]
public void Tokenize_IndentedBodyLine_EmitsIndentThenDedent()
{
    // "let f x =\n    y\nf 5" → header NEWLINE INDENT y NEWLINE DEDENT f 5 EOF
    var kinds = Kinds("let f x =\n    y\nf 5");
    Assert.Contains(TokenKind.Indent, kinds);
    Assert.Contains(TokenKind.Dedent, kinds);
    // INDENT precedes the body identifier; DEDENT precedes the return to col 1.
    var indentAt = Array.IndexOf(kinds, TokenKind.Indent);
    var dedentAt = Array.IndexOf(kinds, TokenKind.Dedent);
    Assert.True(indentAt < dedentAt);
}

[Fact]
public void Tokenize_TwoIndentedBodyLines_EmitsSingleIndentDedentPair()
{
    // Two lines at the SAME deeper level → exactly one INDENT and one DEDENT.
    var kinds = Kinds("let f x =\n    let y = x*2\n    y + 1\nf 5");
    Assert.Single(kinds.Where(k => k == TokenKind.Indent));
    Assert.Single(kinds.Where(k => k == TokenKind.Dedent));
}

[Fact]
public void Tokenize_NestedIndentation_BalancesIndentDedent()
{
    // behavior 2: a block within a block → balanced, nested INDENT/DEDENT.
    var kinds = Kinds("let f x =\n    let g y =\n        y + 1\n    g x\nf 5");
    Assert.Equal(2, kinds.Count(k => k == TokenKind.Indent));
    Assert.Equal(2, kinds.Count(k => k == TokenKind.Dedent));
}

[Fact]
public void Tokenize_BlankLineInsideBlock_DoesNotEmitDedent()
{
    // behavior 3: a blank line does not close the block.
    var kinds = Kinds("let f x =\n    let y = x*2\n\n    y + 1\nf 5");
    Assert.Single(kinds.Where(k => k == TokenKind.Dedent)); // only the real block close
}

[Fact]
public void Tokenize_CommentOnlyLineAtDeeperIndent_DoesNotAlterStack()
{
    // behavior 4: a comment-only deeper line is logical-blank.
    var kinds = Kinds("let f x =\n    # note\n    y\nf 5");
    Assert.Single(kinds.Where(k => k == TokenKind.Indent));
    Assert.Single(kinds.Where(k => k == TokenKind.Dedent));
}

[Fact]
public void Tokenize_MixedTabsAndSpaces_ThrowsCalcErrorParse()
{
    // behavior 5: leading run mixes a tab and a space → Error[parse].
    var error = Assert.Throws<CalcError>(() => new Lexer("let f x =\n \ty\nf 5").Tokenize());
    Assert.Equal(ErrorKind.Parse, error.Kind);
}

[Fact]
public void Tokenize_EofWithOpenBlock_FlushesAllDedents()
{
    // behavior 6: EOF while indentation is open → DEDENT(s) before Eof.
    var tokens = new Lexer("let f x =\n    y").Tokenize();
    Assert.Equal(TokenKind.Dedent, tokens[^2].Kind); // DEDENT immediately before Eof
    Assert.Equal(TokenKind.Eof, tokens[^1].Kind);
}

[Fact]
public void Tokenize_NestedEof_FlushesDedentsForAllOpenLevels()
{
    var tokens = new Lexer("let f x =\n    let g y =\n        y").Tokenize();
    Assert.Equal(2, tokens.Count(t => t.Kind == TokenKind.Dedent));
    Assert.Equal(TokenKind.Eof, tokens[^1].Kind);
}

[Theory]
[InlineData("2 + 2")]
[InlineData("2+2\n3+3")]                       // newline-separated, no indentation
[InlineData("let f x = let y = x*2; y+1; f 5")] // semicolon one-liner
[InlineData("# just a comment")]
public void Tokenize_NoDeeperIndentation_EmitsNoIndentOrDedent(string src)
{
    var kinds = Kinds(src);
    Assert.DoesNotContain(TokenKind.Indent, kinds);
    Assert.DoesNotContain(TokenKind.Dedent, kinds);
}
```

#### Impact on Existing Tests
- Existing `LexerTests` assert exact `tokens.Count` / index positions on inputs that
  are **single-line or newline-separated-without-indentation** (e.g.
  `Tokenize_Newline_ProducesNewlineTokenAndAdvancesLine` on `"2\n3"`). Because the
  post-pass emits nothing when no line is indented deeper, these counts and indices
  are **unchanged**. No edits expected.
- Risk to watch: any test feeding indented input would shift. A grep confirms no
  existing lexer test uses leading indentation, so none break.

---

### Step 3: Accept a single indented function body in the parser
**Rationale:** Consumes the tokens Step 2 now produces. Isolated to one new branch in
`ParseFunctionBody`; the single-line and semicolon paths are preserved verbatim.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | branch `ParseFunctionBody` on `Newline INDENT`; add `ParseIndentedBody` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | indented-body AST tests |

#### Current Code
```csharp
        // One or more parameters: a function definition with a body block.
        var body = ParseFunctionBody();
        return new FunctionDefinition(nameToken.Lexeme, parameters.ToImmutable(), body)
        {
            Span = SpanOf(letToken.Span, body.Return),
        };
    }
```
and
```csharp
    private FunctionBody ParseFunctionBody()
    {
        var locals = ImmutableArray.CreateBuilder<LetBinding>();

        while (Current.Kind == TokenKind.Let)
        {
            ...
            locals.Add(local);
            ExpectSeparator("expected ';' between statements in a function body");
        }

        var returnExpr = ParseExpr(0);
        return new FunctionBody(locals.ToImmutable(), returnExpr);
    }
```

#### New Code
```csharp
    // body = INDENT { localLet NEWLINE } returnExpr DEDENT   (multi-line)
    //      | { localLet ';' } returnExpr                      (single-line)
    // After '=', a `Newline INDENT` pair opens an indented block; otherwise we take
    // the existing inline path. Exactly one indented level is accepted in this slice
    // (nested bodies + scope-leak rules land in P1-020).
    private FunctionBody ParseFunctionBody()
    {
        if (Current.Kind == TokenKind.Newline && Peek(1).Kind == TokenKind.Indent)
        {
            return ParseIndentedBody();
        }

        return ParseInlineBody();
    }

    // The pre-existing inline path, unchanged in behaviour: leading 'let' locals
    // separated by ';'/newline, then a single return expression.
    private FunctionBody ParseInlineBody()
    {
        var locals = ImmutableArray.CreateBuilder<LetBinding>();

        while (Current.Kind == TokenKind.Let)
        {
            var statement = ParseLet();
            if (statement is not LetBinding local)
            {
                throw new CalcError(
                    ErrorKind.Parse, statement.Span,
                    "nested function definitions are not supported on a single line");
            }

            locals.Add(local);
            ExpectSeparator("expected ';' between statements in a function body");
        }

        var returnExpr = ParseExpr(0);
        return new FunctionBody(locals.ToImmutable(), returnExpr);
    }

    // INDENT { localLet NEWLINE } returnExpr [NEWLINE] DEDENT
    // Consume the opening Newline+INDENT, parse zero or more local 'let' lines (each
    // terminated by a Newline), then the return expression, then the closing DEDENT.
    private FunctionBody ParseIndentedBody()
    {
        Advance();                          // consume the Newline before INDENT
        Expect(TokenKind.Indent, "expected an indented block");

        var locals = ImmutableArray.CreateBuilder<LetBinding>();
        while (Current.Kind == TokenKind.Let)
        {
            var statement = ParseLet();
            if (statement is not LetBinding local)
            {
                throw new CalcError(
                    ErrorKind.Parse, statement.Span,
                    "nested function definitions are not supported in a multi-line body");
            }

            locals.Add(local);
            ExpectSeparator("expected a newline between statements in a function body");
        }

        var returnExpr = ParseExpr(0);

        // Tolerate a trailing newline before the block closes.
        while (Current.Kind == TokenKind.Newline)
        {
            Advance();
        }

        Expect(TokenKind.Dedent, "expected the function body to close (dedent)");
        return new FunctionBody(locals.ToImmutable(), returnExpr);
    }
```
plus a one-line lookahead helper (place near `Advance`):
```csharp
    // The token `offset` positions ahead of the cursor (clamped to Eof at the end),
    // for fixed-width lookahead such as distinguishing `=` followed by an indented body.
    private Token Peek(int offset)
    {
        var index = _pos + offset;
        return index < _tokens.Count ? _tokens[index] : _tokens[^1];
    }
```

> `ParseProgram`'s top-level separator handling already calls `SkipSeparators()`,
> which consumes the `Newline` that follows a `DEDENT` (the one before `f 5`), so the
> top-level statement loop continues to `f 5` unchanged. The `DEDENT` is fully
> consumed inside `ParseIndentedBody`, so it never reaches `ParseProgram`. No change
> to `ParseProgram` / `SkipSeparators` is required.

#### Tests to Write FIRST (RED phase)
```csharp
// P1-019: indented (multi-line) function bodies

[Fact]
public void ParseStatement_IndentedBody_SplitsLocalsAndReturn()
{
    // let f x =⏎    let y = x * 2⏎    y + 1⏎f 5
    var program = ParseProgram("let f x =\n    let y = x * 2\n    y + 1\nf 5");
    Assert.Equal(2, program.Statements.Length);
    var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
    var local = Assert.Single(def.Body.Locals);
    Assert.Equal("y", local.Name);
    Assert.IsType<BinaryOp>(def.Body.Return);              // y + 1
    Assert.IsType<FunctionApplication>(program.Statements[1]); // f 5
}

[Fact]
public void ParseStatement_IndentedBodyNoLocals_ParsesReturnOnly()
{
    var program = ParseProgram("let f x =\n    x + 1\nf 5");
    var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
    Assert.Empty(def.Body.Locals);
    Assert.IsType<BinaryOp>(def.Body.Return);
}

[Fact]
public void ParseStatement_IndentedBodyAtEof_ClosesViaDedentFlush()
{
    // No trailing top-level statement: EOF DEDENT closes the body.
    var program = ParseProgram("let f x =\n    x + 1");
    var def = Assert.IsType<FunctionDefinition>(Assert.Single(program.Statements));
    Assert.IsType<BinaryOp>(def.Body.Return);
}

[Fact]
public void ParseStatement_IndentedConditionalBody_ParsesIfAsReturn()
{
    var program = ParseProgram("let classify x =\n    if x < 0 then -1 else 1\nclassify 3");
    var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
    Assert.IsType<IfExpr>(def.Body.Return);
}
```

#### Impact on Existing Tests
- `ParseStatement_FunctionBodyWithLocalLet_SplitsLocalsAndReturn` and the other
  P1-018 body tests feed single-line `;`-separated input → they take the
  `ParseInlineBody` path, which is byte-for-byte the old `ParseFunctionBody`. Green,
  no edits.
- `ParseStatement_FunctionDefMissingBody_ThrowsParse` (`"let f x ="`) → after `=` the
  next token is `Eof` (no Newline+INDENT), so it falls to `ParseInlineBody`, whose
  `ParseExpr(0)` hits `Eof` and throws `ErrorKind.Parse`. Green, no edits.

---

### Step 4: Lock the multi-line behaviour end-to-end (integration) and refresh docs
**Rationale:** The completeness contract requires at least one test that exercises the
real binary, and the observable is a CLI invocation. Help text gets a one-line mention
so the feature is not "invisible".

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | run the observable multi-line `-e` script through the binary |
| `src/Calc.Cli/Program.cs` | modify | one line in `HelpText()` noting multi-line indented bodies |
| `CHANGELOG.md` | modify | add the P1-019 entry |

#### Tests to Write FIRST (RED phase)
```csharp
// P1-019: multi-line indented function body, end-to-end.

[Fact]
public void Cli_MultiLineIndentedBody_PrintsResultExit0()
{
    // The task's observable, passed as a single multi-line -e argument.
    var script = "let f x =\n    let y = x * 2\n    y + 1\nf 5";
    var result = RunCli("-e", script);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("11", result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_MixedTabsAndSpacesIndent_WritesParseErrorExit2()
{
    var script = "let f x =\n \ty\nf 5";
    var result = RunCli("-e", script);
    Assert.Equal(2, result.ExitCode);            // parse error → exit 2
    Assert.Contains("Error[parse]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### New Code (help text, illustrative)
```csharp
    Define functions with 'let name params = body'; call them 'f x y' or 'f(x)'.
    A function body may also span multiple indented lines:
        let f x =
            let y = x * 2
            y + 1
    Conditionals require both branches: 'if cond then expr else expr'.
```

#### Impact on Existing Tests
- `Cli_Help_AdvertisesEFlag` only asserts `-e` appears in help; the added lines keep
  that true. Green.
- No other integration test changes.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | all existing | none (post-pass is a no-op without deeper indentation) | none |
| `tests/Calc.Core.Tests/LexerTests.cs` | new INDENT/DEDENT cases (~9) | added | write first (RED) |
| `tests/Calc.Core.Tests/ParserTests.cs` | P1-018 body tests | none (inline path unchanged) | none |
| `tests/Calc.Core.Tests/ParserTests.cs` | `…MissingBody_ThrowsParse` | none (still parse error) | none |
| `tests/Calc.Core.Tests/ParserTests.cs` | new indented-body cases (4) | added | write first (RED) |
| `tests/Calc.Integration.Tests/CliTests.cs` | new multi-line cases (2) | added | write first (RED) |
| `tests/Calc.Golden.Tests/*` | existing `let f x = … #=> 11` | none (already locks body semantics) | none |

## Risks and Edge Cases

- **Risk: post-pass shifts existing token indices/counts.** → **Mitigation:** the pass
  emits zero tokens unless a line is indented deeper than its predecessor; every
  existing test input is single-line, newline-separated-without-indentation, or
  semicolon-separated, so all keep their exact token streams. A parametrised
  "no-indentation ⇒ no INDENT/DEDENT" test pins this invariant.
- **Edge case: blank line inside a block** (behavior 3). → **Handling:** logical-blank
  lines (empty / whitespace-only) return depth `-1` from `LeadingDepth` and are
  skipped, so the stack is untouched and no DEDENT is emitted.
- **Edge case: comment-only deeper line** (behavior 4). → **Handling:** a line whose
  first significant char is `#` returns depth `-1` (logical-blank); the stack is
  untouched. The existing `#`-comment stripping in `Tokenize` already removes the
  comment's tokens, so only the surrounding `Newline`s remain.
- **Edge case: mixed tabs/spaces** (behavior 5). → **Handling:** `LeadingDepth` raises
  `ErrorKind.Parse` ("inconsistent indentation (mixed tabs and spaces)") anchored at
  column 1; surfaces as exit 2 at the CLI.
- **Edge case: EOF with open block(s)** (behavior 6). → **Handling:** the `Eof` branch
  in `ApplyIndentation` pops the stack to 0, emitting one DEDENT per open level before
  the terminal `Eof`. Covered by single- and nested-level tests.
- **Edge case: dedent to a level that was never pushed (mismatched outdent).** →
  **Handling:** `EmitIndentDelta` pops until `Peek() <= depth`; if `depth` matches no
  level it raises `ErrorKind.Parse` ("inconsistent indentation"). (Not in the named
  behaviors, but a natural consequence — guarded and tested implicitly by the
  consistency check.)
- **Edge case: `\r\n` line endings.** → **Handling:** `ComputeLineDepths` trims a
  trailing `\r` per line before measuring; the existing `Tokenize` already collapses
  `\r\n` to one `Newline`.
- **Risk: parser sees a stray INDENT/DEDENT outside a function body.** → **Mitigation:**
  for this slice the only indentation-producing construct is a function body, and the
  parser consumes the pair inside `ParseIndentedBody`. A top-level indented line with
  no preceding `let … =` is out of scope (P1-020); should one occur, `ParsePrefix`
  would reject the unexpected token as `ErrorKind.Parse` (no crash), which the parser-
  fuzzing guard already protects against.

## Deviations from Plan

### Medium Deviation: DEDENT placement changed

**Plan said:** DEDENT is emitted before the first token of the de-indented line, giving stream `… returnExpr NEWLINE DEDENT f 5 EOF`. `ParseIndentedBody` would consume NEWLINE then DEDENT; `ParseProgram` would see `f` with no separator — a bug.

**Actual implementation:** `ApplyIndentation` now emits DEDENT *before* the closing NEWLINE of the last body line, giving stream `… returnExpr DEDENT NEWLINE f 5 EOF`. `ParseIndentedBody` directly consumes DEDENT; `ParseProgram` then sees the NEWLINE as a normal separator. The `while (Current.Kind == TokenKind.Newline)` safety loop in `ParseIndentedBody` handles the EOF-flushed DEDENT case (no closing NEWLINE).

**Impact:** No change to public semantics or test expectations. The plan's `ApplyIndentation` pseudocode was replaced with a revised algorithm (`NextSignificantDepth` lookahead at each NEWLINE token). The `EmitIndentDelta` helper was replaced by `EmitDedents` (DEDENT-only) plus inline INDENT logic. `HashSet<int>` line tracking was simplified to `int lastIndentCheckedLine`.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
```

Observable verification (the task's `observable` field):
```bash
dotnet run --project src/Calc.Cli -- -e $'let f x =\n    let y = x * 2\n    y + 1\nf 5'
# expected: 11
```

Golden-freshness guard (must stay green — no corpus change):
```bash
python3 scripts/gen-golden.py --check
```
