# Implementation Plan: P1-003

## Overview
Turn calc from a single-expression evaluator into a **statement-sequence** evaluator: a program is a list of statements separated by `;` or newlines, each bare expression's value is printed on its own line, redundant/trailing separators and `#` comments are tolerated, and a comment-only program prints nothing and exits 0.

## Task Details
- **ID:** P1-003
- **Title:** Statement separators (semicolons + newlines); last statement is the result
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** low

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-002 | Power, floored modulo, unary minus | done |

## Architectural Decisions (resolved up front)

These were open questions; resolved here so `/execute` has no ambiguity.

1. **`Program` AST node, not reuse of `Expr`.** Introduce `Calc.Core.Ast.Program`, a sealed record wrapping `ImmutableArray<Expr> Statements`. In this slice every statement is a bare expression (no `let`/`if`/`unit` yet), so the element type is `Expr`. Named `Program` (not the engineering-design placeholder `StatementBlock`) to match the existing `Parser.ParseProgram` entry point and because this slice has no nested blocks. `StatementBlock`/`Stmt` can be introduced later when function bodies need them.

2. **`ImmutableArray<T>` is in-box for net10.0.** `System.Collections.Immutable` ships in the shared framework — no `PackageReference` needed (and it is on CLAUDE.md's sanctioned list). `Calc.Core`'s I/O-free boundary is unaffected.

3. **`Interpreter.Run` returns one `\n`-joined block.** A program's results are joined with `\n` (no trailing newline); empty statements contribute nothing. A single-statement program returns exactly today's string, so every existing Interpreter/golden test stays green. The CLI then prints that block with one trailing newline via `WriteLine` (unchanged), and a comment-only/empty program yields `string.Empty` → nothing printed, exit 0 (the CLI already guards `Output.Length > 0`).

4. **Newline is a real token.** The lexer currently *skips* `\n` (only bumping the line counter). It must now **emit** a `Newline` token at that position before advancing the line. Spaces, tabs and `\r` remain skipped whitespace, so `\r\n` produces a single `Newline`.

5. **Comments are stripped in the lexer, not parsed.** `#` to end-of-line is discarded by the lexer (matching engineering design `COMMENT ← '#' [^\n]* (discarded by lexer)`). No `Hash` token is surfaced to the parser. The newline that ends the comment line is still emitted (so `5 # c\n6` separates correctly); a comment at EOF just ends.

6. **Golden corpus: only the single-line cases.** `scripts/gen-golden.py` scans single-line `#=>` examples and the TSV holds one expected value per row, so it **cannot** represent a multi-line result. The multi-statement spec examples (`let x = 5; let y = 10; x + y`) use `let`, which is not evaluable until P1-004, so they are not golden-able here either. I will add golden examples only for the **single-line, single-result** cases this slice makes evaluable: a trailing-comment expression and a trailing-semicolon expression. The multi-line behaviour is locked by integration tests against the real binary (DoD requires this anyway).

## Implementation Steps

Steps are ordered by blast radius: lexer (additive token/skip changes, no existing
token removed) → AST (new node, nothing touched) → parser (rewrite the one-line
`ParseProgram` body) → evaluator (new program method, `Evaluate(Expr)` untouched)
→ interpreter (join results) → CLI/docs/golden (surface + lock).

---

### Step 1: Lexer — emit `Newline`/`Semicolon` tokens and strip `#` comments
**Rationale:** Smallest blast radius and the foundation everything else needs. All changes are additive (new `TokenKind` members, a new separator branch, comment skipping); no existing token kind changes, so existing lexer tests stay green except the explicit `\n`/`;`/`#` coverage we add.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | add `Semicolon`, `Newline` members |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | emit `Newline` for `\n`; emit `Semicolon` for `;`; strip `#`…EOL |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | add separator + comment tests (RED first) |

#### Current Code (`TokenKind.cs`, tail)
```csharp
    /// <summary>The closing parenthesis <c>)</c>.</summary>
    RParen,

    /// <summary>The synthetic marker for the end of input.</summary>
    Eof,
}
```

#### New Code (`TokenKind.cs`, tail)
```csharp
    /// <summary>The closing parenthesis <c>)</c>.</summary>
    RParen,

    /// <summary>The statement separator <c>;</c>.</summary>
    Semicolon,

    /// <summary>A newline acting as a statement separator.</summary>
    Newline,

    /// <summary>The synthetic marker for the end of input.</summary>
    Eof,
}
```

#### Current Code (`Lexer.cs`, the `\n` and whitespace branches + `SingleCharKind`)
```csharp
            if (c == '\n')
            {
                line++;
                column = 1;
                i++;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                column++;
                i++;
                continue;
            }
```
```csharp
    private static TokenKind? SingleCharKind(char c) => c switch
    {
        '+' => TokenKind.Plus,
        // ...
        '(' => TokenKind.LParen,
        ')' => TokenKind.RParen,
        _ => null,
    };
```

#### New Code (`Lexer.cs`)
```csharp
            // A newline is a significant statement separator: emit a token, then
            // advance to the next line. (Spaces, tabs, and a bare '\r' are skipped
            // below, so "\r\n" yields exactly one Newline.)
            if (c == '\n')
            {
                tokens.Add(new Token(TokenKind.Newline, "\n", new SourceSpan(line, column, 1), null));
                line++;
                column = 1;
                i++;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                column++;
                i++;
                continue;
            }

            // A '#' starts a comment: discard to end of line (the terminating
            // newline, if any, is emitted on the next loop iteration).
            if (c == '#')
            {
                while (i < _source.Length && _source[i] != '\n')
                {
                    i++;
                    column++;
                }

                continue;
            }
```
```csharp
    private static TokenKind? SingleCharKind(char c) => c switch
    {
        '+' => TokenKind.Plus,
        // ...
        '(' => TokenKind.LParen,
        ')' => TokenKind.RParen,
        ';' => TokenKind.Semicolon,
        _ => null,
    };
```

#### Tests to Write FIRST (RED phase) — `LexerTests.cs`
```csharp
[Fact]
public void Tokenize_Semicolon_ProducesSemicolonToken()
{
    var tokens = new Lexer("2;3").Tokenize();
    Assert.Equal(TokenKind.Integer, tokens[0].Kind);
    Assert.Equal(TokenKind.Semicolon, tokens[1].Kind);
    Assert.Equal(TokenKind.Integer, tokens[2].Kind);
    Assert.Equal(TokenKind.Eof, tokens[3].Kind);
}

[Fact]
public void Tokenize_Newline_ProducesNewlineTokenAndAdvancesLine()
{
    var tokens = new Lexer("2\n3").Tokenize();
    Assert.Equal(TokenKind.Newline, tokens[1].Kind);
    Assert.Equal(1, tokens[1].Span.Line);   // newline belongs to line 1
    Assert.Equal(2, tokens[2].Span.Line);   // the '3' is on line 2
    Assert.Equal(1, tokens[2].Span.Column);
}

[Fact]
public void Tokenize_CrLf_ProducesSingleNewline()
{
    var tokens = new Lexer("2\r\n3").Tokenize();
    Assert.Equal(TokenKind.Integer, tokens[0].Kind);
    Assert.Equal(TokenKind.Newline, tokens[1].Kind);
    Assert.Equal(TokenKind.Integer, tokens[2].Kind);
    Assert.Equal(TokenKind.Eof, tokens[3].Kind);
}

[Fact]
public void Tokenize_TrailingComment_IsStripped()
{
    var tokens = new Lexer("5 # this is a comment").Tokenize();
    Assert.Equal(TokenKind.Integer, tokens[0].Kind);
    Assert.Equal(TokenKind.Eof, tokens[1].Kind); // comment produced no tokens
}

[Fact]
public void Tokenize_CommentEndsAtNewline_KeepsFollowingExpression()
{
    var tokens = new Lexer("5 # c\n6").Tokenize();
    Assert.Equal(TokenKind.Integer, tokens[0].Kind); // 5
    Assert.Equal(TokenKind.Newline, tokens[1].Kind); // newline survives the comment
    Assert.Equal(TokenKind.Integer, tokens[2].Kind); // 6
}

[Fact]
public void Tokenize_CommentOnly_ProducesOnlyEof()
{
    var tokens = new Lexer("# just a comment").Tokenize();
    Assert.Single(tokens);
    Assert.Equal(TokenKind.Eof, tokens[0].Kind);
}
```

#### Impact on Existing Tests
- `Tokenize_Expression_SkipsWhitespaceAndTracksColumns` — unaffected (no `\n`/`;`/`#` in `"2 + 3"`).
- All other lexer tests — unaffected (additive change).

---

### Step 2: AST — add the `Program` statement-sequence node
**Rationale:** A new file that nothing depends on yet; introducing it before the parser/evaluator lets those steps compile against it. No existing AST type changes.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/Program.cs` | create | `Program(ImmutableArray<Expr> Statements)` record |

#### New Code (`Program.cs`)
```csharp
using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A whole parsed program: a sequence of statements in source order. In this
/// slice every statement is a bare <see cref="Expr"/>; later phases add bindings
/// and other statement forms. Empty statements (redundant or trailing separators)
/// are dropped during parsing, so this list holds only evaluable statements.
/// </summary>
/// <param name="Statements">The program's statements, in source order.</param>
public sealed record Program(ImmutableArray<Expr> Statements) : Expr;
```
> Note: `Program : Expr` so it carries a `Span` and reuses the existing AST root; the evaluator dispatches on it via a dedicated method rather than the value-producing `Evaluate(Expr)` switch (it is not a value-producing node).

#### Tests to Write FIRST (RED phase)
None directly — `Program` is exercised through the parser and evaluator steps below.

#### Impact on Existing Tests
- None.

---

### Step 3: Parser — `ParseProgram` returns a `Program` of statements
**Rationale:** Depends on Steps 1–2 (new tokens + node). This is the one substantive rewrite. Done after the lexer so the new separator tokens exist to consume. `ParseExpr`/`ParsePrefix`/`PeekInfix` are untouched.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | `ParseProgram` now loops statements; add `ParseProgram` helpers |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | update `Parse` helper; add program-level tests |

#### Current Code (`Parser.cs`, `ParseProgram`)
```csharp
    public Expr ParseProgram()
    {
        var expr = ParseExpr(0);
        if (Current.Kind != TokenKind.Eof)
        {
            throw new CalcError(ErrorKind.Parse, Current.Span, $"unexpected token '{Current.Lexeme}'");
        }

        return expr;
    }
```

#### New Code (`Parser.cs`)
```csharp
    /// <summary>
    /// Parses a complete program: a sequence of statements separated by <c>;</c>
    /// or newlines. Redundant and trailing separators are tolerated and produce no
    /// statement; a comment-only or empty program yields zero statements.
    /// </summary>
    /// <returns>The parsed <see cref="Program"/>.</returns>
    /// <exception cref="CalcError">A statement was malformed.</exception>
    public Program ParseProgram()
    {
        var statements = ImmutableArray.CreateBuilder<Expr>();

        SkipSeparators();
        while (Current.Kind != TokenKind.Eof)
        {
            statements.Add(ParseExpr(0));

            // After a statement, the next token must be a separator or end-of-input.
            if (Current.Kind is not (TokenKind.Semicolon or TokenKind.Newline or TokenKind.Eof))
            {
                throw new CalcError(ErrorKind.Parse, Current.Span, $"unexpected token '{Current.Lexeme}'");
            }

            SkipSeparators();
        }

        return new Program(statements.ToImmutable());
    }

    // Consume any run of statement separators (';' and newlines), so leading,
    // redundant, and trailing separators all collapse to nothing.
    private void SkipSeparators()
    {
        while (Current.Kind is TokenKind.Semicolon or TokenKind.Newline)
        {
            Advance();
        }
    }
```
> `using System.Collections.Immutable;` is added to the file's usings.

#### Tests to Write FIRST (RED phase) — `ParserTests.cs`
The existing `Parse` helper returns the single expression; add a `ParseProgram`
helper and keep `Parse` working by unwrapping a single-statement program.
```csharp
private static Calc.Core.Ast.Program ParseProgram(string source)
{
    var tokens = new Lexer(source).Tokenize();
    return new Parser(tokens).ParseProgram();
}

private static Expr Parse(string source)
{
    var program = ParseProgram(source);
    return Assert.Single(program.Statements); // existing single-expr tests still pass
}
```
```csharp
[Fact]
public void ParseProgram_ThreeStatements_ProducesThreeInOrder()
{
    var program = ParseProgram("1 + 1; 2 + 2; 3 + 3");
    Assert.Equal(3, program.Statements.Length);
}

[Fact]
public void ParseProgram_TrailingSemicolon_IgnoresEmptyStatement()
{
    var program = ParseProgram("2+2;");
    Assert.Single(program.Statements);
}

[Fact]
public void ParseProgram_RedundantSeparators_AreCollapsed()
{
    var program = ParseProgram(";;2+2;;");
    Assert.Single(program.Statements);
}

[Fact]
public void ParseProgram_NewlineSeparated_ProducesTwo()
{
    var program = ParseProgram("2+2\n3+3");
    Assert.Equal(2, program.Statements.Length);
}

[Fact]
public void ParseProgram_CommentOnly_ProducesNoStatements()
{
    var program = ParseProgram("# nothing here");
    Assert.Empty(program.Statements);
}

[Fact]
public void ParseProgram_Empty_ProducesNoStatements()
{
    var program = ParseProgram("");
    Assert.Empty(program.Statements);
}

[Fact]
public void ParseProgram_TrailingTokensWithinStatement_StillThrows()
{
    // "2 3" has no separator between statements → parse error (regression guard).
    var error = Assert.Throws<CalcError>(() => ParseProgram("2 3"));
    Assert.Equal(ErrorKind.Parse, error.Kind);
}
```

#### Impact on Existing Tests
- `Parse_TrailingTokens_ThrowsParse` (`"2 3"`) — still throws, because `3` follows `2` with no separator; the post-statement check rejects it. Kept green via the new `Parse` helper (single-statement programs unwrap).
- `Parse_UnterminatedExpression_ThrowsParse` (`"2 +"`) — `ParseExpr` still throws on the dangling `+` before any separator check. Green.
- `Parse_UnbalancedParen_ThrowsParse` (`"(2 + 3"`) — `ParseExpr` throws inside `Expect(RParen)`. Green.
- All single-expression parser tests — green via the unwrapping `Parse` helper.
- **`EvaluatorTests.Evaluate` helper** breaks at compile time (`ParseProgram` now returns `Program`, not `Expr`, so `Expr ast = …ParseProgram()` no longer compiles). Fixed in Step 4.

---

### Step 4: Evaluator — evaluate a program to a list of values
**Rationale:** Depends on the new `Program` node. Adds `EvaluateProgram`; the existing `Evaluate(Expr)` switch is unchanged (still used by `EvaluatorTests`). Smallest change that lets the interpreter join results.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | add `EvaluateProgram(Program)` → `ImmutableArray<CalcValue>` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | fix `Evaluate` helper; add a program test |

#### Current Code (`Evaluator.cs`, top of `Evaluate`)
```csharp
    public CalcValue Evaluate(Expr expr) => expr switch
    {
        NumberLiteral n => n.IsInteger ? new IntegerValue((long)n.Value) : new ScalarValue(n.Value),
        UnaryOp u => EvaluateUnary(u),
        BinaryOp b => EvaluateBinary(b),
        _ => throw new InvalidOperationException($"unhandled expression node {expr.GetType().Name}"),
    };
```

#### New Code (`Evaluator.cs`) — add a method (leave `Evaluate(Expr)` as-is)
```csharp
    /// <summary>
    /// Evaluates every statement in a program, in order, and returns one value per
    /// statement. An empty program yields an empty result.
    /// </summary>
    /// <param name="program">The parsed program.</param>
    /// <returns>The value of each statement, in source order.</returns>
    public ImmutableArray<CalcValue> EvaluateProgram(Program program)
    {
        var results = ImmutableArray.CreateBuilder<CalcValue>(program.Statements.Length);
        foreach (var statement in program.Statements)
        {
            results.Add(Evaluate(statement));
        }

        return results.ToImmutable();
    }
```
> `using System.Collections.Immutable;` added to the file's usings. `Program` is **not** added to the `Evaluate(Expr)` switch — it is a program container, not a value-producing expression; routing it there would be a category error.

#### Tests to Write FIRST (RED phase) — `EvaluatorTests.cs`
Fix the existing helper, then add:
```csharp
[Fact]
public void EvaluateProgram_ThreeBareExpressions_ReturnsThreeValues()
{
    var tokens = new Lexer("1 + 1; 2 + 2; 3 + 3").Tokenize();
    var program = new Parser(tokens).ParseProgram();
    var values = new Evaluator().EvaluateProgram(program);

    Assert.Equal(3, values.Length);
    Assert.Equal(2L, Assert.IsType<IntegerValue>(values[0]).Value);
    Assert.Equal(4L, Assert.IsType<IntegerValue>(values[1]).Value);
    Assert.Equal(6L, Assert.IsType<IntegerValue>(values[2]).Value);
}

[Fact]
public void EvaluateProgram_Empty_ReturnsNoValues()
{
    var tokens = new Lexer("").Tokenize();
    var program = new Parser(tokens).ParseProgram();
    Assert.Empty(new Evaluator().EvaluateProgram(program));
}
```
Update the private `Evaluate` helper:
```csharp
private static CalcValue Evaluate(string source)
{
    var tokens = new Lexer(source).Tokenize();
    var program = new Parser(tokens).ParseProgram();
    return new Evaluator().EvaluateProgram(program).Single(); // single-statement tests
}
```

#### Impact on Existing Tests
- `EvaluatorTests.Evaluate(string)` helper — updated to go through `EvaluateProgram(...).Single()`; all `[Theory]`/`[Fact]` cases that pass single expressions stay green (each yields exactly one value, and parse/eval errors still surface from inside the single statement).

---

### Step 5: Interpreter — join statement results into one output block
**Rationale:** Depends on the evaluator's `EvaluateProgram`. This is the seam the CLI and golden tests share, so changing it once keeps them byte-identical. Single-statement output is unchanged (no trailing newline), preserving every Interpreter/golden test.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Interpreter.cs` | modify | `Run` joins formatted results with `\n` |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | modify | add multi-statement + comment tests |

#### Current Code (`Interpreter.cs`, `Run`)
```csharp
    public static string Run(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return string.Empty;
        }

        var tokens = new Lexer(source).Tokenize();
        var ast = new Parser(tokens).ParseProgram();
        var value = new Evaluator().Evaluate(ast);
        return ValueFormatter.Format(value);
    }
```

#### New Code (`Interpreter.cs`)
```csharp
    public static string Run(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return string.Empty;
        }

        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens).ParseProgram();
        var values = new Evaluator().EvaluateProgram(program);

        // One formatted result per statement, one per line. A program with no
        // evaluable statements (only comments/separators) yields the empty string,
        // so the CLI prints nothing.
        return string.Join('\n', values.Select(ValueFormatter.Format));
    }
```
> `using System.Linq;` is implicit via `ImplicitUsings`. The early `IsNullOrWhiteSpace` guard still short-circuits truly empty input; a comment-only string is *not* whitespace, so it flows through and `EvaluateProgram` returns empty → `string.Join` yields `""`.

#### Tests to Write FIRST (RED phase) — `InterpreterTests.cs`
```csharp
[Theory]
[InlineData("1 + 1; 2 + 2; 3 + 3", "2\n4\n6")]
[InlineData("2+2;", "4")]              // trailing separator tolerated
[InlineData(";;2+2;;", "4")]           // redundant separators
[InlineData("2+2\n3+3", "4\n6")]       // newline separator
[InlineData("5 # comment", "5")]       // trailing comment stripped
public void Run_MultiStatement_JoinsResultsWithNewlines(string source, string expected)
{
    Assert.Equal(expected, Interpreter.Run(source));
}

[Theory]
[InlineData("# just a comment")]
[InlineData("  # leading-space comment")]
public void Run_CommentOnly_ReturnsEmptyString(string source)
{
    Assert.Equal(string.Empty, Interpreter.Run(source));
}
```

#### Impact on Existing Tests
- `Run_Expression_ProducesFormattedOutput`, `Run_Empty_ReturnsEmptyString`, `TryRun_*`, `Run_OversizedLiteral_RoundTripsToSameDigits` — all single-statement; `string.Join('\n', [oneValue])` == that value, so output is byte-identical. Green.
- `TryRun_ParseError_*` / `TryRun_DivisionByZero_*` — the error is thrown from within the single statement during `EvaluateProgram`; `TryRun` still catches the `CalcError`. Green.

---

### Step 6: CLI help text, smoke, docs, golden, CHANGELOG
**Rationale:** Pure surface/lock-in; depends on the behaviour being correct. No CLI dispatch logic changes (it already prints `result.Output` with one `WriteLine` and guards on length) — only the help text advertises the new capability, and the corpus/smoke/docs record it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | mention `;`/newline separators and `#` comments in help |
| `docs/golden/examples.md` | modify | add single-line golden examples (`5 # comment`, `2+2;`) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | multi-statement + comment-only binary tests |
| `smoke/run.sh` | modify | add a multi-statement smoke assertion |
| `CHANGELOG.md` | modify | document P1-003 under `[Unreleased] > Added` |

#### Current Code (`Program.cs`, `HelpText`)
```csharp
    Examples:
      calc -e "2 + 3 * 4"     # prints 14
      calc -e "(2 + 3) * 4"   # prints 20
    """;
```

#### New Code (`Program.cs`)
```csharp
    Examples:
      calc -e "2 + 3 * 4"        # prints 14
      calc -e "(2 + 3) * 4"      # prints 20
      calc -e "1 + 1; 2 + 2"     # prints 2 then 4 (one result per line)

    Separate statements with ';' or a newline; '#' starts a comment.
    """;
```
> The existing `Cli_Help_AdvertisesEFlag` test only asserts `-e` appears, so help-text edits don't break it.

#### New golden examples (`docs/golden/examples.md`, inside the `` ```calc `` fence)
```
5 # comment    #=> 5
2+2;           #=> 4
```
Then regenerate: `python3 scripts/gen-golden.py` (CI runs `--check`). Both are single-line, single-result, so they fit the corpus. *(Note: `gen-golden.py` strips the `#=>` right-hand side; the input keeps its inline `# comment` — verify the generated row's input column is exactly `5 # comment` and expected is `5`. The script partitions on the **first** `#=>`, so the earlier `# comment` survives in the input. If the generator mis-splits, fall back to integration-test-only coverage for the comment case and drop that golden line.)*

#### Tests to Write FIRST (RED phase) — `CliTests.cs`
```csharp
[Fact]
public void Cli_MultiStatement_PrintsOneResultPerLineExit0()
{
    var result = RunCli("-e", "1 + 1; 2 + 2; 3 + 3");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("2\n4\n6", result.Stdout.Replace("\r\n", "\n").Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_TrailingSemicolon_PrintsSingleResultExit0()
{
    var result = RunCli("-e", "2+2;");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("4", result.Stdout.Trim());
}

[Fact]
public void Cli_NewlineSeparator_PrintsBothResults()
{
    var result = RunCli("-e", "2+2\n3+3");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("4\n6", result.Stdout.Replace("\r\n", "\n").Trim());
}

[Fact]
public void Cli_TrailingComment_PrintsResultExit0()
{
    var result = RunCli("-e", "5 # comment");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("5", result.Stdout.Trim());
}

[Fact]
public void Cli_CommentOnly_PrintsNothingExit0()
{
    var result = RunCli("-e", "# just a comment");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(string.Empty, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}
```

#### New smoke assertion (`smoke/run.sh`, after the precedence check)
```bash
check "separators: 1+1; 2+2; 3+3" "2 4 6" "$(run -e '1 + 1; 2 + 2; 3 + 3' | tr '\n' ' ' | sed 's/ *$//')"
```
> `tr '\n' ' '` flattens the three output lines to `2 4 6` for a single-string compare (mirrors the existing `tr -d '[:space:]'` idiom).

#### Impact on Existing Tests
- Golden `SpecGoldenTests` — gains two `[MemberData]` rows; existing rows unchanged.
- Integration `Cli_*` — additive; no existing assertion changes.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate` helper | breaks (compile) | route through `EvaluateProgram(...).Single()` |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse` helper | breaks (return type) | unwrap single-statement `Program` via `Assert.Single` |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_TrailingTokens_ThrowsParse` | preserved | still throws (no separator between `2` and `3`) |
| `tests/Calc.Core.Tests/InterpreterTests.cs` | all existing | none | single-statement output is byte-identical |
| `tests/Calc.Core.Tests/LexerTests.cs` | all existing | none | additive token kinds only |
| `tests/Calc.Golden.Tests/SpecGoldenTests.cs` | `SpecExample_*` | additive | two new corpus rows |
| `tests/Calc.Integration.Tests/CliTests.cs` | all existing | none | additive |

## Risks and Edge Cases
- **Risk: golden corpus can't hold multi-line output.** → **Mitigation:** lock multi-line behaviour with integration tests (DoD-required) and add only single-line golden examples; multi-statement spec examples need `let` (P1-004) and are out of scope here.
- **Risk: `gen-golden.py` mis-splits `5 # comment #=> 5`.** → **Mitigation:** the script partitions on the first `#=>`, so the leading `# comment` stays in the input column; verify the generated TSV row after running, and if it mis-splits, drop the comment golden line and rely on the integration test (`Cli_TrailingComment_*`). The trailing-semicolon golden (`2+2;`) has no such ambiguity.
- **Risk: `ImmutableArray<T>` needs a package.** → **Mitigation:** `System.Collections.Immutable` is in-box in the net10.0 shared framework; no `PackageReference`. If a build error appears, add `<PackageReference Include="System.Collections.Immutable" />` to `Calc.Core.csproj` (sanctioned by CLAUDE.md). Core's I/O-free boundary is unaffected either way.
- **Edge case: comment-only / empty / whitespace-only program** → **Handling:** `EvaluateProgram` returns empty → `string.Join` returns `""` → CLI's `Output.Length > 0` guard prints nothing, exit 0.
- **Edge case: trailing/leading/redundant separators** (`;;2+2;;`, `\n2+2\n`) → **Handling:** `SkipSeparators` collapses every run of `;`/newline before and after each statement, so they contribute no statements.
- **Edge case: error inside one statement of many** (`2+2; 1/0; 3+3`) → **Handling:** `EvaluateProgram` throws the `CalcError` from `1/0`; `Interpreter.TryRun` catches it and the CLI exits 3 with no stdout. (Fail-fast matches spec §"Batch Error Handling" default; partial-output-then-error and `--continue` are later slices, out of scope.) No test asserts partial output, so this is safe.
- **Edge case: CRLF line endings on Windows / piped input** → **Handling:** `\r` is skipped as whitespace and `\n` emits the `Newline`, so `\r\n` is one separator; integration tests normalise `\r\n`→`\n` before comparing.
- **Regression guard: `"2 3"`** (two integers, no separator) → still a parse error, asserted by `ParseProgram_TrailingTokensWithinStatement_StillThrows` and the preserved `Parse_TrailingTokens_ThrowsParse`.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e "1 + 1; 2 + 2; 3 + 3"   # prints 2, 4, 6 (one per line)
dotnet run --project src/Calc.Cli -- -e "2+2;"                  # prints 4
dotnet run --project src/Calc.Cli -- -e "5 # comment"           # prints 5
```
