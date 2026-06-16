# Implementation Plan: P1-017

## Overview
Add double-quoted string literals to calc as display-only values with equality-only
semantics: `"hello"` prints `hello`, `"a" == "a"` is `true`, and any ordering,
arithmetic, or unit attachment raises `Error[type]`. Strings flow through `let`,
conditionals, function returns, and `ans` like any other `CalcValue`.

## Task Details
- **ID:** P1-017
- **Title:** String literals with equality-only semantics
- **Phase:** P1: Core Calculator
- **Priority:** 3
- **Complexity:** low

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-007 | Comparison / equality operators | done |

## Resolved Design Decisions (no open questions)

These were settled during exploration and are recorded here so `/execute` does not
have to re-derive them:

1. **`StringValue` shape.** The engineering design (`calc-engineering-design.md` §2.1,
   line 114) already pre-specifies `public sealed record StringValue(string Value) : CalcValue;`.
   Use exactly that — same name, same single `Value` member.
2. **Token reuse.** `TokenKind.String` already exists in the design's token enum
   (reserved there for `load` paths), but it is **not yet present** in
   `src/Calc.Core/Lexing/TokenKind.cs`. Add it now and use it for the general string
   literal; the parser decides meaning. No separate token kind is warranted.
3. **No escape sequences in this slice.** The spec (§"String Literals", line 1675)
   says strings "can contain any characters" and defines **no** escape syntax for
   Phase 1. Therefore a backslash is a literal backslash and the only terminator is
   an unescaped `"`. A string may **not** span a newline (a raw newline before the
   closing quote is an unterminated-string parse error) — this keeps the off-side-rule
   lexer (`ApplyIndentation`) unaffected, since string tokens never contain `\n`.
4. **Unterminated string → `ErrorKind.Parse`.** Reaching end-of-input (or a newline)
   before the closing `"` raises `CalcError(ErrorKind.Parse, …, "unterminated string literal")`,
   anchored at the opening quote. Exit code 2 (parse), consistent with other lexer errors.
5. **Empty string is valid.** `""` lexes to a `StringValue("")` and prints an empty line.
6. **The load-bearing edge case — strings must never crash the evaluator.** The
   arithmetic / ordering coercion helpers (`ToDecimalOperand`, `ToComparable`,
   `ToComplex`, `ToComplexForEquality`) currently end in
   `_ => throw new InvalidOperationException(...)` — a *programmer-bug* path. A
   `StringValue` reaching any of them (e.g. `"a" + "b"`, `"a" < "b"`, `"a" * 2`,
   `-"a"`) must instead raise a **user-facing** `CalcError(ErrorKind.Type, …)`. Each
   helper gets an explicit `StringValue` arm. This is the difference between
   `Error[type]` + exit 3 (correct) and an uncaught exception (a crash).
7. **Golden coverage.** The spec's string examples sit in an **untagged** fence with
   no `#=>` markers, so `scripts/gen-golden.py` will not pick them up. To satisfy the
   DoD "Golden test added for any new spec example," add `#=>`-annotated examples to
   `docs/golden/examples.md` (the generator scans `docs/golden/*.md`). Then run
   `python3 scripts/gen-golden.py` to regenerate `golden-examples.tsv`.

## Implementation Steps

Steps are ordered by blast radius: the leaf value type first (nothing depends on it
yet), then the AST node, then lexer, parser, evaluator, formatter, and finally the
runnable surface (golden + integration). Each layer compiles against the one below it.

---

### Step 1: Add the `StringValue` runtime type
**Rationale:** Zero dependencies — a new leaf variant of the `CalcValue` DU. Every
later step (evaluator, formatter) references it, so it must exist first. Adding it does
not break any existing `switch` because none of them is declared exhaustive over a
closed hierarchy with the compiler — the `_ =>` arms absorb it until we wire it in
deliberately (which is exactly the point: we wire each one in on purpose).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Types/StringValue.cs` | create | The `StringValue` sealed record. |

#### New Code
```csharp
namespace Calc.Core.Types;

/// <summary>
/// A display-only string value. Produced by a double-quoted string literal.
/// Strings support only equality (<c>==</c>/<c>!=</c>); every ordering,
/// arithmetic, and unit operation on a string raises
/// <see cref="Errors.ErrorKind.Type"/>. Strings can be bound with <c>let</c>,
/// returned from functions and conditionals, and held by <c>ans</c>
/// (spec §12 "String Literals").
/// </summary>
/// <param name="Value">The string's character content (no surrounding quotes).</param>
public sealed record StringValue(string Value) : CalcValue;
```

#### Tests to Write FIRST (RED phase)
A record needs no behaviour test of its own; its behaviour is exercised through the
evaluator and formatter steps below. (No standalone test file for the record — the
project does not unit-test bare records, e.g. there is no `BooleanValueTests.cs`.)

#### Impact on Existing Tests
- None.

---

### Step 2: Add the `StringLiteral` AST node
**Rationale:** Second-smallest blast radius — a new leaf `Expr`. The parser will
produce it and the evaluator will consume it; both come after. Mirrors
`BooleanLiteral`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/StringLiteral.cs` | create | The `StringLiteral` AST record. |

#### New Code
```csharp
namespace Calc.Core.Ast;

/// <summary>A string literal (e.g. <c>"hello"</c>). Carries the unquoted content.</summary>
/// <param name="Value">The literal's string content, without the surrounding quotes.</param>
public sealed record StringLiteral(string Value) : Expr;
```

#### Impact on Existing Tests
- None.

---

### Step 3: Lex double-quoted string literals
**Rationale:** The lexer is upstream of the parser; a `String` token must exist before
the parser can consume one. Adding a new scanning branch and a new `TokenKind` value
does not alter any existing token, so prior lexer tests are unaffected.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add the `String` member + doc comment. |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Scan `"…"` into a `String` token; error on unterminated. |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | Add string-lexing tests (incl. unterminated, empty). |

#### Current Code (TokenKind.cs — tail of the enum)
```csharp
    /// <summary>The synthetic marker for the end of input.</summary>
    Eof,
}
```

#### New Code (TokenKind.cs)
```csharp
    /// <summary>
    /// A double-quoted string literal (spec §12 "String Literals"). The token's
    /// <c>Lexeme</c> and <c>Value</c> both carry the content *without* the
    /// surrounding quotes. Display-only: strings support equality only.
    /// </summary>
    String,

    /// <summary>The synthetic marker for the end of input.</summary>
    Eof,
}
```

#### Current Code (Lexer.cs — the comment branch, just before the digit branch)
```csharp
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

            if (char.IsAsciiDigit(c))
```

#### New Code (Lexer.cs — insert a string branch immediately after the `#` comment branch)
```csharp
            // A '"' opens a double-quoted string literal. Scan to the closing quote;
            // the content carries no surrounding quotes. A string may not span a
            // newline and must be closed before end-of-input — either is an
            // unterminated-string parse error anchored at the opening quote. No escape
            // sequences in this slice (spec §12): every interior char is literal.
            if (c == '"')
            {
                var startColumn = column;
                i++; column++;                    // consume the opening '"'
                var contentStart = i;
                while (i < _source.Length && _source[i] != '"' && _source[i] != '\n')
                {
                    i++; column++;
                }

                if (i >= _source.Length || _source[i] == '\n')
                {
                    throw new CalcError(
                        ErrorKind.Parse,
                        new SourceSpan(line, startColumn, 1),
                        "unterminated string literal",
                        hint: "add a closing '\"'");
                }

                var content = _source[contentStart..i];
                i++; column++;                    // consume the closing '"'
                var span = new SourceSpan(line, startColumn, content.Length + 2);
                tokens.Add(new Token(TokenKind.String, content, span, content));
                continue;
            }

            if (char.IsAsciiDigit(c))
```

> Note: `CalcError` already supports an optional `hint:` argument (used throughout the
> lexer); confirm the constructor signature when implementing. If the lexer's existing
> errors do not pass `hint:`, drop it here for consistency rather than introducing a new
> style — the message alone is sufficient for the parse exit-code contract.

#### Tests to Write FIRST (RED phase) — `LexerTests.cs`
```csharp
[Fact]
public void Tokenize_StringLiteral_ProducesStringTokenWithUnquotedContent()
{
    var tokens = new Lexer("\"hello\"").Tokenize();
    Assert.Equal(TokenKind.String, tokens[0].Kind);
    Assert.Equal("hello", tokens[0].Lexeme);
    Assert.Equal("hello", tokens[0].Value);
}

[Fact]
public void Tokenize_EmptyString_ProducesEmptyStringToken()
{
    var tokens = new Lexer("\"\"").Tokenize();
    Assert.Equal(TokenKind.String, tokens[0].Kind);
    Assert.Equal(string.Empty, tokens[0].Lexeme);
}

[Fact]
public void Tokenize_StringWithSpacesAndColon_KeepsContentVerbatim()
{
    var tokens = new Lexer("\"Grade: A\"").Tokenize();
    Assert.Equal("Grade: A", tokens[0].Lexeme);
}

[Fact]
public void Tokenize_UnterminatedString_RaisesParseError()
{
    var error = Assert.Throws<CalcError>(() => new Lexer("\"hello").Tokenize());
    Assert.Equal(ErrorKind.Parse, error.Kind);
}

[Fact]
public void Tokenize_StringSpanningNewline_RaisesParseError()
{
    var error = Assert.Throws<CalcError>(() => new Lexer("\"a\nb\"").Tokenize());
    Assert.Equal(ErrorKind.Parse, error.Kind);
}
```

#### Impact on Existing Tests
- None. No existing token kind, lexeme, or span changes. The new `'"'` branch only
  fires on a character the lexer previously rejected as "unexpected character", so no
  prior input changes meaning.

---

### Step 4: Parse `String` tokens into `StringLiteral` nodes
**Rationale:** With the token in place, the parser can build the AST node. `ParsePrefix`
is the single literal dispatch point; `CanStartArgument` governs whether a string may be
a function argument. Both change here.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Add a `TokenKind.String` arm to `ParsePrefix`; add `String` to `CanStartArgument`. |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add string-literal parse tests. |

#### Current Code (Parser.cs — `ParsePrefix`, the `NaN`/`If` arms)
```csharp
            case TokenKind.NaN:
                Advance();
                return new NaNLiteral { Span = token.Span };

            case TokenKind.If:
                return ParseIf();
```

#### New Code (Parser.cs — insert a `String` arm alongside the other literals)
```csharp
            case TokenKind.NaN:
                Advance();
                return new NaNLiteral { Span = token.Span };

            case TokenKind.String:
                Advance();
                return new StringLiteral(token.Lexeme) { Span = token.Span };

            case TokenKind.If:
                return ParseIf();
```

#### Current Code (Parser.cs — `CanStartArgument`)
```csharp
        _ => Current.Kind is
            TokenKind.Integer or TokenKind.Float or TokenKind.Complex or
            TokenKind.Identifier or TokenKind.LParen or
            TokenKind.True or TokenKind.False or TokenKind.If or TokenKind.NaN,
    };
```

#### New Code (Parser.cs — `CanStartArgument`, add `String`)
```csharp
        _ => Current.Kind is
            TokenKind.Integer or TokenKind.Float or TokenKind.Complex or
            TokenKind.Identifier or TokenKind.LParen or
            TokenKind.True or TokenKind.False or TokenKind.If or TokenKind.NaN or
            TokenKind.String,
    };
```

> Rationale for including `String` in `CanStartArgument`: a string can legitimately be a
> function argument syntactically (e.g. `f "x"`). Whether the *callee* accepts it is a
> runtime type concern, not a parse concern — keeping parsing permissive matches how
> `True`/`NaN` are already accepted as argument starters.

#### Tests to Write FIRST (RED phase) — `ParserTests.cs`
```csharp
[Fact]
public void Parse_StringLiteral_ProducesStringLiteralNode()
{
    var program = Parse("\"hello\"");
    var literal = Assert.IsType<StringLiteral>(Assert.Single(program.Statements));
    Assert.Equal("hello", literal.Value);
}

[Fact]
public void Parse_EmptyString_ProducesEmptyStringLiteral()
{
    var program = Parse("\"\"");
    var literal = Assert.IsType<StringLiteral>(Assert.Single(program.Statements));
    Assert.Equal(string.Empty, literal.Value);
}
```
(Use whatever `Parse(...)` helper the existing `ParserTests` already define; match the
file's established pattern rather than introducing a new one.)

#### Impact on Existing Tests
- None. New `switch` arm and one added alternative in a boolean predicate; no existing
  token path changes.

---

### Step 5: Evaluate strings and enforce equality-only semantics
**Rationale:** This is the semantic core. It depends on `StringValue`, `StringLiteral`,
and the relational machinery. Split into two concerns: (a) producing a `StringValue`
from a `StringLiteral`, plus equality in `EvaluateRelational`; (b) turning every
*non-equality* string operation into a user-facing `ErrorKind.Type` instead of a
programmer-bug exception.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `StringLiteral` arm in `Evaluate`; string equality in `EvaluateRelational`; `StringValue` → `ErrorKind.Type` arms in the four coercion helpers and unary negate. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add string evaluation + error tests. |

#### Current Code (Evaluator.cs — `Evaluate` switch, the `NaNLiteral` arm)
```csharp
        BooleanLiteral b => new BooleanValue(b.Value),
        NaNLiteral => new NaNValue(),
        Identifier id => ResolveName(id, env),
```

#### New Code (Evaluate switch — add a `StringLiteral` arm)
```csharp
        BooleanLiteral b => new BooleanValue(b.Value),
        NaNLiteral => new NaNValue(),
        StringLiteral s => new StringValue(s.Value),
        Identifier id => ResolveName(id, env),
```

#### Current Code (Evaluator.cs — `EvaluateRelational`, the boolean-equality block)
```csharp
        // Equality is the only relation defined over booleans.
        if (op is BinaryOperator.Eq or BinaryOperator.Ne)
        {
            if (left is BooleanValue lb && right is BooleanValue rb)
            {
                var equal = lb.Value == rb.Value;
                return new BooleanValue(op == BinaryOperator.Eq ? equal : !equal);
            }
```

#### New Code (insert a string-equality arm at the top of the `Eq`/`Ne` block, before the boolean arm)
```csharp
        // Equality is the only relation defined over booleans and strings.
        if (op is BinaryOperator.Eq or BinaryOperator.Ne)
        {
            // String equality: two strings compare by ordinal content. A string
            // vs non-string operand is a type error (no cross-type equality).
            if (left is StringValue || right is StringValue)
            {
                if (left is StringValue ls && right is StringValue rs)
                {
                    var equalStr = string.Equals(ls.Value, rs.Value, StringComparison.Ordinal);
                    return new BooleanValue(op == BinaryOperator.Eq ? equalStr : !equalStr);
                }

                throw new CalcError(
                    ErrorKind.Type,
                    operatorSpan,
                    "cannot compare a string to a non-string value",
                    hint: "== and != require both operands to be strings, or both numbers/booleans");
            }

            if (left is BooleanValue lb && right is BooleanValue rb)
            {
                var equal = lb.Value == rb.Value;
                return new BooleanValue(op == BinaryOperator.Eq ? equal : !equal);
            }
```

> Ordering (`< <= > >=`) needs **no** new arm in `EvaluateRelational`: a `StringValue`
> falls through to `ToComparable`, which we give a `StringValue → ErrorKind.Type` arm
> (below). That single change makes `"a" < "b"` raise `Error[type]` with the right span.

#### Current Code (Evaluator.cs — `ToComparable`, the catch-all)
```csharp
        ComplexValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "complex numbers have no ordering",
            hint: "use abs() to compare magnitudes, or compare real/imaginary parts separately"),
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };
```

#### New Code (`ToComparable` — add a `StringValue` arm before the catch-all)
```csharp
        ComplexValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "complex numbers have no ordering",
            hint: "use abs() to compare magnitudes, or compare real/imaginary parts separately"),
        StringValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "strings have no ordering",
            hint: "strings support == and != only"),
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };
```

#### Current + New Code (`ToDecimalOperand` — arithmetic path)
Add a `StringValue` arm before the `_ =>` catch-all (mirrors the existing `BooleanValue`
arm):
```csharp
        StringValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "arithmetic operands must be numbers, not strings",
            hint: "strings are display-only; they support == and != only"),
```

#### Current + New Code (`ToComplex` — complex-promotion path)
Add a `StringValue` arm before the `_ =>` catch-all (mirrors the existing `BooleanValue`
arm), so `"a" + (1+2i)` is a clean type error rather than a crash:
```csharp
        StringValue => throw new CalcError(
            ErrorKind.Type, operatorSpan,
            "arithmetic operands must be numbers, not strings"),
```

#### Current + New Code (`ToComplexForEquality`)
This helper is only reached when one operand is complex inside the `Eq`/`Ne` block.
Because the new string-equality arm runs **before** the complex-equality arm, a
`StringValue` can no longer reach `ToComplexForEquality`. Its existing `_ =>`
`ErrorKind.Type` fallback already covers any residual case, so **no change is required
here** — but verify during implementation that the ordering of arms in the `Eq`/`Ne`
block puts the string check first.

#### Current Code (Evaluator.cs — `EvaluateUnary`, `Negate` arm)
```csharp
                NaNValue => new NaNValue(),          // -NaN is NaN (IEEE)
                BooleanValue => throw new CalcError(
                    ErrorKind.Type,
                    node.OperatorSpan,
                    "cannot negate a boolean",
                    hint: "negation applies to numbers, not booleans"),
                _ => throw new InvalidOperationException($"non-numeric operand {operand.GetType().Name}"),
```

#### New Code (`EvaluateUnary` Negate — add a `StringValue` arm)
```csharp
                NaNValue => new NaNValue(),          // -NaN is NaN (IEEE)
                BooleanValue => throw new CalcError(
                    ErrorKind.Type,
                    node.OperatorSpan,
                    "cannot negate a boolean",
                    hint: "negation applies to numbers, not booleans"),
                StringValue => throw new CalcError(
                    ErrorKind.Type,
                    node.OperatorSpan,
                    "cannot negate a string",
                    hint: "negation applies to numbers, not strings"),
                _ => throw new InvalidOperationException($"non-numeric operand {operand.GetType().Name}"),
```

> The logical-not (`!`) and logical-and/or (`&&`/`||`) paths already raise
> `ErrorKind.Type` for any non-boolean via `RequireBoolean` / the `Not` arm's `_ =>`
> `CalcError`, so a string there is already a clean type error — no change needed.
> Likewise the `if` condition check (`condition is not BooleanValue`) already rejects a
> string condition with `ErrorKind.Type`.

#### Tests to Write FIRST (RED phase) — `EvaluatorTests.cs`
```csharp
[Fact]
public void Evaluate_StringLiteral_ProducesStringValue()
{
    Assert.Equal(new StringValue("hello"), Eval("\"hello\""));
}

[Theory]
[InlineData("\"a\" == \"a\"", true)]
[InlineData("\"a\" == \"b\"", false)]
[InlineData("\"a\" != \"b\"", true)]
[InlineData("\"a\" != \"a\"", false)]
public void Evaluate_StringEquality_ReturnsBoolean(string input, bool expected)
{
    Assert.Equal(new BooleanValue(expected), Eval(input));
}

[Theory]
[InlineData("\"a\" + \"b\"")]   // arithmetic
[InlineData("\"a\" * 2")]       // mixed arithmetic
[InlineData("\"a\" < \"b\"")]   // ordering
[InlineData("\"a\" <= \"b\"")]
[InlineData("\"a\" > \"b\"")]
[InlineData("-\"a\"")]          // unary negate
[InlineData("\"a\" == 1")]      // cross-type equality
[InlineData("\"a\" == true")]   // cross-type equality
public void Evaluate_StringNonEqualityOperation_RaisesTypeError(string input)
{
    var error = Assert.Throws<CalcError>(() => Eval(input));
    Assert.Equal(ErrorKind.Type, error.Kind);
}

[Fact]
public void Evaluate_StringBoundWithLet_ResolvesToString()
{
    Assert.Equal(new StringValue("Grade: A"),
        EvalLast("let label = \"Grade: A\"; label"));
}

[Fact]
public void Evaluate_StringAsConditionalResult_ReturnsChosenBranch()
{
    Assert.Equal(new StringValue("Grade: A"),
        EvalLast("let label = \"Grade: A\"; if 90 > 80 then label else \"fail\""));
}

[Fact]
public void Evaluate_StringValueFlowsIntoAns()
{
    // Match the existing two-statement / ans pattern used elsewhere in EvaluatorTests.
    Assert.Equal(new StringValue("hi"), EvalLast("\"hi\"\nans"));
}
```
(Use the file's established `Eval` / `EvalLast` helpers — confirm their exact names and
adopt them; do not invent new harness methods.)

#### Impact on Existing Tests
- None expected. All changes are additive (new `switch` arms placed before existing
  catch-alls). No existing operand type or error message changes. If any test asserted
  that a string input throws `InvalidOperationException`, it would break — but none does
  (strings were previously rejected at the lexer, never reaching the evaluator).

---

### Step 6: Format `StringValue` as unquoted text
**Rationale:** The formatter is the final stop before stdout. It depends on `StringValue`
existing. Text mode prints the content with no quotes (spec §12: "printed as-is (no
quotes) in text mode"). JSON-mode quoting is out of scope (no JSON formatter in P1).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | Add a `StringValue` arm to `Format`. |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | Add string-formatting tests. |

#### Current Code (ValueFormatter.cs — `Format` switch)
```csharp
        BooleanValue b => b.Value ? "true" : "false",
        NaNValue => "NaN",
        Types.ComplexValue c => FormatComplex(c, precision),
```

#### New Code (add a `StringValue` arm)
```csharp
        BooleanValue b => b.Value ? "true" : "false",
        NaNValue => "NaN",
        StringValue s => s.Value,
        Types.ComplexValue c => FormatComplex(c, precision),
```

#### Tests to Write FIRST (RED phase) — `ValueFormatterTests.cs`
```csharp
[Theory]
[InlineData("hello", "hello")]
[InlineData("Grade: A", "Grade: A")]
[InlineData("", "")]
public void Format_StringValue_PrintsContentUnquoted(string content, string expected)
{
    Assert.Equal(expected, ValueFormatter.Format(new StringValue(content)));
}
```

#### Impact on Existing Tests
- None. New `switch` arm before the catch-all.

---

### Step 7: Golden examples + integration test (the runnable surface)
**Rationale:** Last because it depends on the entire pipeline being live. Locks the
observable behaviour to the spec and exercises the real binary (DoD requirements).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `calc`-tagged fence with string `#=>` examples. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py`. |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add string equality + type-error binary tests. |
| `CHANGELOG.md` | modify | Note the new string-literal capability (done at `/verify`). |

#### New Code (`docs/golden/examples.md` — add a new section)
```calc
"hello"            #=> hello
"Grade: A"         #=> Grade: A
"a" == "a"         #=> true
"a" != "b"         #=> true
"a" == "b"         #=> false
```
(Place it under a `## String literals (spec §12) — P1-017` heading, matching the
file's existing section style. Then run `python3 scripts/gen-golden.py` and commit the
regenerated `golden-examples.tsv`. Do **not** hand-edit the TSV.)

#### New Code (`CliTests.cs` — new integration tests)
```csharp
[Theory]
[InlineData("\"hello\"", "hello")]
[InlineData("\"a\" == \"a\"", "true")]
[InlineData("\"a\" != \"b\"", "true")]
public void Cli_StringExpression_PrintsResultExit0(string expression, string expected)
{
    var result = RunCli("-e", expression);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
}

[Fact]
public void Cli_StringArithmetic_WritesTypeErrorExit3()
{
    var result = RunCli("-e", "\"a\" + \"b\"");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[type]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```
(Match the existing `RunCli` helper and `CliResult` shape already in the file.)

#### Impact on Existing Tests
- None.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | new string-lexing tests | add | write 5 new tests |
| `tests/Calc.Core.Tests/ParserTests.cs` | new string-parse tests | add | write 2 new tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new string eval/error tests | add | write the theories above |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | `Format_StringValue_*` | add | write 1 theory |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_String*` | add | write 2 tests |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated) | regenerate | run gen-golden.py |
| — (all existing tests) | — | none | none expected |

## Risks and Edge Cases

- **Risk: a string reaching an arithmetic/ordering helper crashes with
  `InvalidOperationException` instead of a clean `Error[type]`.**
  → **Mitigation:** Step 5 adds explicit `StringValue → ErrorKind.Type` arms to
  `ToDecimalOperand`, `ToComparable`, and `ToComplex`, and to the unary `Negate` arm.
  The theory `Evaluate_StringNonEqualityOperation_RaisesTypeError` covers `+`, `*`,
  `<`, `<=`, `>`, unary `-`, and cross-type `==`. This is the load-bearing safety net.

- **Edge case: cross-type equality (`"a" == 1`, `"a" == true`).**
  → **Handling:** The string-equality arm runs first and, when exactly one operand is a
  string, raises `ErrorKind.Type`. Covered by the theory above. (Spec defines equality
  only between two strings.)

- **Edge case: unterminated / newline-spanning string.**
  → **Handling:** Lexer raises `ErrorKind.Parse` (exit 2) anchored at the opening quote.
  Forbidding embedded newlines keeps the off-side-rule indentation pass (which splits on
  `\n`) correct, since string tokens never contain a newline. Covered by two lexer tests.

- **Edge case: empty string `""`.**
  → **Handling:** Lexes to `StringValue("")`, prints an empty line, formats to `""`.
  Covered in lexer, parser, and formatter tests.

- **Edge case: string as a function argument (`f "x"`).**
  → **Handling:** Parses (via `CanStartArgument`); a user function binds it like any
  value, and any arithmetic inside the body raises `Error[type]`. No special-casing
  needed; not in the observable, so no dedicated test required beyond the type-error
  coverage.

- **Risk: golden corpus drift fails the pre-push/CI `gen-golden.py --check` gate.**
  → **Mitigation:** Regenerate `golden-examples.tsv` with `python3 scripts/gen-golden.py`
  after editing `docs/golden/examples.md`, and commit the regenerated file in the same
  change.

- **Risk: `dotnet format` / analyzer warnings on the new code.**
  → **Mitigation:** XML doc comments on the two new public types (`StringValue`,
  `StringLiteral`); follow the existing brace/arm style; run
  `dotnet format --verify-no-changes` before committing.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Observable verification (exact commands from the task YAML):
```bash
dotnet run --project src/Calc.Cli -- -e '"hello"'      # prints: hello
dotnet run --project src/Calc.Cli -- -e '"a" == "a"'   # prints: true
dotnet run --project src/Calc.Cli -- -e '"a" + "b"'    # prints Error[type] to stderr, exit 3
```
