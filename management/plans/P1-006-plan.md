# Implementation Plan: P1-006

## Overview
Add `if`/`then`/`else` conditional expressions to calc, folding in minimal
`true`/`false` boolean literals (`BooleanValue`) so the conditional is runnable on
its own. A conditional is an expression: it evaluates its boolean condition and
returns the chosen branch. A non-boolean condition raises the newly-introduced
`Error[type]`; a missing `else` is a parse error.

## Task Details
- **ID:** P1-006
- **Title:** if/then/else conditional expressions (with minimal true/false literals)
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** low

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-005 | `ans` last-result | done |

All dependencies are `done`. (P1-001..P1-005 are all complete.)

## Architectural Decisions

These resolve the open questions surfaced during exploration; rationale is captured
inline so `/execute` and `/review` need no re-derivation.

1. **`if` is a prefix construct, not an infix operator.** A conditional begins with
   the `if` keyword, so it is parsed in `ParsePrefix` (like `(`, unary `-`, and
   identifiers), not via the `PeekInfix`/`BindingPower` infix loop. There is no
   "left operand" for `if` to fold into.

2. **Branch precedence via the recursion floor, not an infix rung.** The spec
   (§9 precedence table, level 10) requires `if/then/else` to bind *looser than all
   arithmetic and comparisons but tighter than `=>`*. Concretely this governs how
   much each branch swallows: `if false then 10 else 20 * 2` must yield `40` (the
   else-branch is the whole `20 * 2`). Each of the three sub-expressions
   (condition, then-branch, else-branch) is parsed with `ParseExpr(0)`, which lets
   every operator that exists in this slice bind tighter than the conditional's
   keywords. A `BindingPower.Conditional` constant (value `10`, matching the spec
   level) is added and documented as the floor future slices (`=>`, comparisons)
   will use, but in this slice the branches parse at floor `0` because no looser
   operator (`=>`) exists yet. **Decision:** parse all three sub-expressions with
   `ParseExpr(0)`; add the `Conditional` constant for forward-documentation only.

3. **Else-if chaining is free.** `if false then 1 else if true then 2 else 3`
   parses because the else-branch is parsed by `ParseExpr` → `ParsePrefix`, which
   re-enters the `if` case. The AST nests as
   `IfExpr(false, 1, IfExpr(true, 2, 3))`. No special "elif" handling is needed.

4. **AST node names follow the task.** The task scope names the node `IfExpr`; the
   engineering design (§2.1) sketches it as `IfThenElse`. The task is authoritative
   for this slice, so the node is `IfExpr`. The boolean literal node is
   `BooleanLiteral` (consistent with the existing `NumberLiteral`; the eng-design's
   `BoolLiteral` sketch is non-binding). The runtime value is `BooleanValue` exactly
   as eng-design §2.1 line 109 specifies.

5. **Lazy branch evaluation.** Only the taken branch is evaluated. `if true then 1
   else (1/0)` returns `1` and does **not** raise division-by-zero. This is correct
   conditional semantics and is locked with a test even though it is not in the
   task's behavior list.

6. **`true`/`false` are keyword tokens (lexeme-classified), value carried as the
   token kind.** The lexer's existing identifier block already classifies `let` by
   lexeme; this is extended to a small keyword map (`let`, `true`, `false`, `if`,
   `then`, `else`). Boolean tokens carry no pre-parsed `Value` (kept `null`, like
   punctuation); the parser builds `BooleanLiteral(true/false)` from the token kind.
   This keeps `Token.Value` reserved for numeric literals.

7. **`ErrorKind.Type` is introduced and renders as `type`.** `KindToken` lower-cases
   the single-word enum name, so `Error[type]` is produced with no change to
   `ErrorFormatter`. This matches the spec's `Error[type]` token (spec §12, §17).

8. **Booleans reaching arithmetic raise `Error[type]`, not a raw exception
   (scoped robustness).** Introducing `true`/`false` literals makes inputs like
   `true + 1`, `-true`, and `if true then 1` (with the then-value fed to an
   operator) newly *parseable*. Today the arithmetic paths
   (`EvaluateUnary` operand switch, `ToDecimal`) end in
   `throw new InvalidOperationException("non-numeric…")`, which would leak to the
   CLI catch-all as `Error[runtime]`. Per the completeness contract ("the sad path
   ships with the happy path"), this slice converts the boolean-operand arithmetic
   case to a clean `CalcError(ErrorKind.Type)` anchored at the operator span. The
   broader comparison/equality operators that *produce* booleans remain in P1-007;
   this slice only ensures a boolean *operand* in arithmetic fails cleanly rather
   than crashing. The `_ =>` arms stay `InvalidOperationException` for variants that
   are still genuinely unconstructible (Complex/Vector/Matrix/String/NaN).

## Implementation Steps

Steps are ordered by blast radius: leaf types first (value, AST, error kind), then
the lexer, then the parser, then the evaluator, then the formatter, then the
observable wiring (golden corpus + integration + CLI help + changelog). Each layer
compiles on top of the last.

---

### Step 1: Add the `BooleanValue` runtime variant

**Rationale:** Smallest leaf. The value type has no dependencies and everything
downstream (evaluator, formatter) references it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Types/BooleanValue.cs` | create | New sealed-record `CalcValue` variant. |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | (Step 5) add boolean rendering cases. |

#### New Code
```csharp
namespace Calc.Core.Types;

/// <summary>
/// A boolean truth value. Produced in this slice only by the <c>true</c>/<c>false</c>
/// literals and consumed by the <c>if</c> condition; comparison and logical
/// operators that also yield booleans arrive in P1-007/P1-008.
/// </summary>
/// <param name="Value">The boolean value.</param>
public sealed record BooleanValue(bool Value) : CalcValue;
```

#### Tests to Write FIRST (RED phase)
Covered indirectly via the evaluator and formatter tests in later steps (a record
with a single property needs no dedicated unit test); no standalone test file.

#### Impact on Existing Tests
- None. New file only.

---

### Step 2: Add `ErrorKind.Type`

**Rationale:** Leaf enum addition with no behavioural change until the evaluator
uses it. `KindToken` already lower-cases single-word kinds, so `type` renders for
free.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add the `Type` member. |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Lock `KindToken(Type) == "type"`. |

#### Current Code
```csharp
    /// <summary>Use of a reserved word or built-in name as a user identifier.</summary>
    ReservedWord,
}
```

#### New Code
```csharp
    /// <summary>Use of a reserved word or built-in name as a user identifier.</summary>
    ReservedWord,

    /// <summary>An operation applied to a value of the wrong type (e.g. a
    /// non-boolean <c>if</c> condition, or arithmetic on a boolean).</summary>
    Type,
}
```

#### Tests to Write FIRST (RED phase)
`ErrorFormatterTests` already has a `KindToken_MapsToKebab` `[Theory]` over
`[InlineData(ErrorKind.X, "x")]` rows. Add one row to it (do not create a new test):
```csharp
[InlineData(ErrorKind.Type, "type")]
```

#### Impact on Existing Tests
- None break. New assertion only.

---

### Step 3: Add the `BooleanLiteral` and `IfExpr` AST nodes

**Rationale:** AST nodes are leaves the parser produces and the evaluator consumes.
Adding them before the parser/evaluator keeps each subsequent step compiling.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/BooleanLiteral.cs` | create | `true`/`false` literal node. |
| `src/Calc.Core/Ast/IfExpr.cs` | create | Conditional node, both branches mandatory. |

#### New Code
```csharp
// BooleanLiteral.cs
namespace Calc.Core.Ast;

/// <summary>A boolean literal (<c>true</c> or <c>false</c>).</summary>
/// <param name="Value">The literal's boolean value.</param>
public sealed record BooleanLiteral(bool Value) : Expr;
```
```csharp
// IfExpr.cs
namespace Calc.Core.Ast;

/// <summary>
/// An <c>if</c>/<c>then</c>/<c>else</c> conditional expression. Both branches are
/// mandatory (no dangling <c>else</c>, spec §9). Evaluates <see cref="Condition"/>
/// — which must be a boolean — then returns the value of the chosen branch; the
/// untaken branch is not evaluated. Else-if chaining is just an <see cref="IfExpr"/>
/// in the <see cref="Else"/> position.
/// </summary>
/// <param name="Condition">The boolean condition.</param>
/// <param name="Then">The branch taken when the condition is true.</param>
/// <param name="Else">The branch taken when the condition is false.</param>
public sealed record IfExpr(Expr Condition, Expr Then, Expr Else) : Expr;
```

#### Tests to Write FIRST (RED phase)
Parser-level tests (Step 4) assert these node types are produced; no standalone AST
construction test is warranted for plain records.

#### Impact on Existing Tests
- None. New files only.

---

### Step 4: Lex `true`/`false`/`if`/`then`/`else` keywords

**Rationale:** The parser cannot build the new nodes until the keywords are
distinct tokens. The lexer change is self-contained and the smallest unit that
unblocks parsing.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `True`, `False`, `If`, `Then`, `Else`. |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Classify the new keywords by lexeme. |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | Assert each keyword's `TokenKind`. |

#### Current Code (`TokenKind.cs`, after `Let`)
```csharp
    /// <summary>The <c>let</c> binding keyword.</summary>
    Let,
```

#### New Code (`TokenKind.cs`)
```csharp
    /// <summary>The <c>let</c> binding keyword.</summary>
    Let,

    /// <summary>The <c>true</c> boolean literal keyword.</summary>
    True,

    /// <summary>The <c>false</c> boolean literal keyword.</summary>
    False,

    /// <summary>The <c>if</c> conditional keyword.</summary>
    If,

    /// <summary>The <c>then</c> conditional keyword.</summary>
    Then,

    /// <summary>The <c>else</c> conditional keyword.</summary>
    Else,
```

#### Current Code (`Lexer.cs`, lines 99-103)
```csharp
                var lexeme = _source[start..i];
                var span = new SourceSpan(line, startColumn, lexeme.Length);
                var identKind = lexeme == "let" ? TokenKind.Let : TokenKind.Identifier;
                tokens.Add(new Token(identKind, lexeme, span, null));
                continue;
```

#### New Code (`Lexer.cs`)
```csharp
                var lexeme = _source[start..i];
                var span = new SourceSpan(line, startColumn, lexeme.Length);
                tokens.Add(new Token(KeywordKind(lexeme), lexeme, span, null));
                continue;
```
…and a new helper beside `SingleCharKind`:
```csharp
    // Identifier runs that exactly match a reserved keyword become that keyword's
    // token; everything else is a user identifier. Boolean literals carry no
    // pre-parsed Value — the parser builds BooleanLiteral from the token kind.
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

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("true", TokenKind.True)]
[InlineData("false", TokenKind.False)]
[InlineData("if", TokenKind.If)]
[InlineData("then", TokenKind.Then)]
[InlineData("else", TokenKind.Else)]
public void Tokenize_Keyword_ProducesExpectedKind(string src, TokenKind kind)
{
    var tokens = new Lexer(src).Tokenize();
    Assert.Equal(kind, tokens[0].Kind);
    Assert.Equal(src, tokens[0].Lexeme);
    Assert.Equal(TokenKind.Eof, tokens[1].Kind);
}

[Theory]
[InlineData("iffy")]      // keyword is a prefix of the identifier
[InlineData("trueish")]
[InlineData("then_")]
public void Tokenize_KeywordPrefixIdentifier_IsIdentifier(string src)
{
    var tokens = new Lexer(src).Tokenize();
    Assert.Equal(TokenKind.Identifier, tokens[0].Kind);
}
```

#### Impact on Existing Tests
- `Tokenize_Let_ProducesLetKeyword` and the identifier-forms theory still pass
  (the helper preserves `let` → `Let` and all non-keywords → `Identifier`). The
  identifier-forms theory (`foo`, `my_var`, `_x`, `x1`, `temp_c`) contains no
  keyword, so none reclassify.

---

### Step 5: Format `BooleanValue` as `true`/`false`

**Rationale:** Pairs naturally with Step 1's value type and is needed before any
end-to-end (golden/CLI) check can pass. Independent of the parser/evaluator.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | Add a `BooleanValue` arm. |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | Lock `true`/`false` rendering. |

#### Current Code (`ValueFormatter.Format` switch)
```csharp
        IntegerValue i => i.Value.ToString(CultureInfo.InvariantCulture),
        ScalarValue { IsFloat: true } s => FormatFloat(s.Value, precision),
        ScalarValue { IsFloat: false } s => FormatIntegerOriginScalar(s.Value, precision),
        _ => throw new InvalidOperationException($"unhandled value {value.GetType().Name}"),
```

#### New Code
```csharp
        IntegerValue i => i.Value.ToString(CultureInfo.InvariantCulture),
        ScalarValue { IsFloat: true } s => FormatFloat(s.Value, precision),
        ScalarValue { IsFloat: false } s => FormatIntegerOriginScalar(s.Value, precision),
        BooleanValue b => b.Value ? "true" : "false",
        _ => throw new InvalidOperationException($"unhandled value {value.GetType().Name}"),
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData(true, "true")]
[InlineData(false, "false")]
public void Format_Boolean_LowercaseWord(bool value, string expected)
{
    Assert.Equal(expected, ValueFormatter.Format(new BooleanValue(value)));
}
```

#### Impact on Existing Tests
- None break. New arm + new assertions only.

---

### Step 6: Parse boolean literals and `if`/`then`/`else`

**Rationale:** With keywords and AST nodes in place, the parser can produce
`BooleanLiteral` and `IfExpr`. This is the largest logic change; it sits after its
leaf dependencies so it compiles immediately.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/BindingPower.cs` | modify | Add the documented `Conditional` floor. |
| `src/Calc.Core/Parsing/Parser.cs` | modify | Add `True`/`False`/`If` cases to `ParsePrefix`. |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Assert node shapes and the missing-`else` parse error. |

#### Current Code (`ParsePrefix`, `Identifier` case onward)
```csharp
            case TokenKind.Identifier:
                Advance();
                return new Identifier(token.Lexeme) { Span = token.Span };

            default:
                var message = token.Kind == TokenKind.Eof
                    ? "unexpected end of input"
                    : $"unexpected token '{token.Lexeme}'";
                throw new CalcError(ErrorKind.Parse, token.Span, message);
```

#### New Code (`ParsePrefix`)
```csharp
            case TokenKind.Identifier:
                Advance();
                return new Identifier(token.Lexeme) { Span = token.Span };

            case TokenKind.True:
                Advance();
                return new BooleanLiteral(true) { Span = token.Span };

            case TokenKind.False:
                Advance();
                return new BooleanLiteral(false) { Span = token.Span };

            case TokenKind.If:
                return ParseIf();

            default:
                var message = token.Kind == TokenKind.Eof
                    ? "unexpected end of input"
                    : $"unexpected token '{token.Lexeme}'";
                throw new CalcError(ErrorKind.Parse, token.Span, message);
```
…and a new `ParseIf` helper:
```csharp
    // ifexpr = 'if' expr 'then' expr 'else' expr   (both branches mandatory, spec §9).
    // Each sub-expression is parsed at floor 0 so every operator in this slice binds
    // tighter than the conditional keywords; the else-branch re-enters this method for
    // else-if chaining. A missing 'then' or 'else' is a parse error.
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

> **Note on the floor value:** `BindingPower.Conditional` is `10`. In this slice
> the only infix operators have L ≥ 16 (additive and above), so a floor of `10`
> and a floor of `0` are observationally identical — every existing operator binds.
> Using `Conditional` makes the intent explicit and keeps the conditional looser
> than future comparisons/logical operators while remaining tighter than a future
> `=>` (which will sit below `10`). This is forward-documentation; behaviour in this
> slice is unchanged from a `0` floor.

#### Current Code (`BindingPower.cs`, after `Power`)
```csharp
    public static readonly (int L, int R) Power = (22, 21);
}
```

#### New Code (`BindingPower.cs`)
```csharp
    public static readonly (int L, int R) Power = (22, 21);

    /// <summary>
    /// The recursion floor for the three sub-expressions of an <c>if/then/else</c>
    /// (spec §9 precedence level 10): looser than all arithmetic/comparison/logical
    /// operators, tighter than a future <c>=&gt;</c> conversion. Every operator in the
    /// current slice has a left binding power ≥ this, so each branch greedily swallows
    /// its arithmetic (e.g. the else-branch of <c>if false then 10 else 20 * 2</c> is
    /// the whole <c>20 * 2</c>).
    /// </summary>
    public const int Conditional = 10;
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("true", true)]
[InlineData("false", false)]
public void Parse_BooleanLiteral_ProducesBooleanLiteralNode(string src, bool expected)
{
    var lit = Assert.IsType<BooleanLiteral>(Parse(src));
    Assert.Equal(expected, lit.Value);
}

[Fact]
public void Parse_IfThenElse_ProducesIfExprNode()
{
    var ife = Assert.IsType<IfExpr>(Parse("if true then 1 else 2"));
    Assert.IsType<BooleanLiteral>(ife.Condition);
    AssertInteger(1, ife.Then);
    AssertInteger(2, ife.Else);
}

[Fact]
public void Parse_ElseBranch_SwallowsArithmetic()
{
    // "if false then 10 else 20 * 2" => else-branch is (20 Mul 2), not just 20.
    var ife = Assert.IsType<IfExpr>(Parse("if false then 10 else 20 * 2"));
    var mul = Assert.IsType<BinaryOp>(ife.Else);
    Assert.Equal(BinaryOperator.Mul, mul.Op);
}

[Fact]
public void Parse_ElseIfChain_NestsInElseBranch()
{
    // "if false then 1 else if true then 2 else 3" => IfExpr(_, _, IfExpr(...))
    var outer = Assert.IsType<IfExpr>(Parse("if false then 1 else if true then 2 else 3"));
    var inner = Assert.IsType<IfExpr>(outer.Else);
    AssertInteger(2, inner.Then);
    AssertInteger(3, inner.Else);
}

[Fact]
public void Parse_IfMissingElse_ThrowsParse()
{
    var error = Assert.Throws<CalcError>(() => Parse("if true then 1"));
    Assert.Equal(ErrorKind.Parse, error.Kind);
}

[Fact]
public void Parse_IfMissingThen_ThrowsParse()
{
    var error = Assert.Throws<CalcError>(() => Parse("if true 1 else 2"));
    Assert.Equal(ErrorKind.Parse, error.Kind);
}
```

#### Impact on Existing Tests
- None break. New `ParsePrefix` cases are reached only for the new token kinds;
  the `default` arm still fires for genuinely unexpected tokens. `Parse("if true
  then 1")` previously would have errored at the unknown `if` identifier — now it
  errors on the missing `else`, still `ErrorKind.Parse`.

---

### Step 7: Evaluate `BooleanLiteral` and `IfExpr`; raise `Error[type]` for non-boolean conditions and boolean arithmetic operands

**Rationale:** Final core layer. Consumes every type added above and produces the
observable result. Sits last among the core steps because it depends on all of them.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `BooleanLiteral`/`IfExpr` eval; boolean-operand type errors. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Branch selection, type error, laziness, chaining. |

#### Current Code (`Evaluate` switch)
```csharp
        NumberLiteral n => n.IsInteger ? new IntegerValue((long)n.Value) : new ScalarValue(n.Value),
        Identifier id => env.Lookup(id.Name, id.Span),
        UnaryOp u => EvaluateUnary(u, env),
        BinaryOp b => EvaluateBinary(b, env),
```

#### New Code (`Evaluate` switch)
```csharp
        NumberLiteral n => n.IsInteger ? new IntegerValue((long)n.Value) : new ScalarValue(n.Value),
        BooleanLiteral b => new BooleanValue(b.Value),
        Identifier id => env.Lookup(id.Name, id.Span),
        UnaryOp u => EvaluateUnary(u, env),
        BinaryOp b => EvaluateBinary(b, env),
        IfExpr ife => EvaluateIf(ife, env),
```

#### New Code (helper, near `EvaluateUnary`)
```csharp
    // Evaluate the condition (which must be a boolean), then evaluate and return
    // ONLY the chosen branch — the untaken branch is never evaluated, so
    // `if true then 1 else 1/0` returns 1 without a division-by-zero error.
    private CalcValue EvaluateIf(IfExpr node, Environment env)
    {
        var condition = Evaluate(node.Condition, env);
        if (condition is not BooleanValue boolean)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.Condition.Span,
                "if condition must be a boolean",
                hint: "use a comparison (e.g. x > 0) or a true/false value");
        }

        return Evaluate(boolean.Value ? node.Then : node.Else, env);
    }
```

#### Current Code (`EvaluateUnary` Negate operand switch, line ~103)
```csharp
            UnaryOperator.Negate => operand switch
            {
                IntegerValue i => NegateInteger(i.Value),
                ScalarValue s => new ScalarValue(-s.Value, s.IsFloat),
                _ => throw new InvalidOperationException($"non-numeric operand {operand.GetType().Name}"),
            },
```

#### New Code (`EvaluateUnary`)
```csharp
            UnaryOperator.Negate => operand switch
            {
                IntegerValue i => NegateInteger(i.Value),
                ScalarValue s => new ScalarValue(-s.Value, s.IsFloat),
                BooleanValue => throw new CalcError(
                    ErrorKind.Type,
                    node.OperatorSpan,
                    "cannot negate a boolean",
                    hint: "negation applies to numbers, not booleans"),
                _ => throw new InvalidOperationException($"non-numeric operand {operand.GetType().Name}"),
            },
```

#### Current Code (`ToDecimal`, line ~262)
```csharp
    private static decimal ToDecimal(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };
```

#### New Code (`ToDecimal` — gains an operator span for a clean type error)
`ToDecimal` is called from `EvaluateBinary` with operands of an operator. Add an
overload (or thread the operator span) so a boolean operand in arithmetic raises a
`CalcError(ErrorKind.Type)` anchored at the operator rather than an
`InvalidOperationException`. Concretely, introduce a private helper used by the
binary path:
```csharp
    // Coerce a numeric operand to decimal for the binary-arithmetic path. A boolean
    // operand is a user type error (e.g. `true + 1`), anchored at the operator;
    // any other non-numeric variant is still an impossible-state programmer bug.
    private static decimal ToDecimalOperand(CalcValue value, SourceSpan operatorSpan) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        BooleanValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "arithmetic operands must be numbers, not booleans",
            hint: "if/then/else branches can return numbers; remove the boolean operand"),
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };
```
`EvaluateBinary` switches its `ToDecimal(left)`/`ToDecimal(right)` calls (the
division/modulo guards, power, and the decimal-arithmetic fallback) to
`ToDecimalOperand(left, node.OperatorSpan)` / `ToDecimalOperand(right, node.OperatorSpan)`.
The integer fast-path (`left is IntegerValue && right is IntegerValue`) is
unaffected. The bare `ToDecimal` used by `Modulo`/`Power` static helpers is kept,
but those helpers are only reached after `EvaluateBinary` has already coerced via
`ToDecimalOperand`, so a boolean can never reach them — keep the
`InvalidOperationException` there as an impossible-state guard. (During `/execute`,
verify by reading the call graph: if a boolean *can* reach `Modulo`/`Power`
un-coerced, thread the operator span there too.)

> **Implementation caution for `/execute`:** confirm the exact call sites. The
> safest minimal change is: in `EvaluateBinary`, coerce both operands up front for
> the non-integer path and the div/mod-zero guards using `ToDecimalOperand`. Do not
> over-engineer — only the operand-coercion entry points need the span; the internal
> `IntegerPow`/`Modulo` math stays on plain `decimal`.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("if true then 1 else 2", 1L)]
[InlineData("if false then 10 else 20", 20L)]
[InlineData("if false then 1 else if true then 2 else 3", 2L)]
[InlineData("if true then 10 else 20 * 2", 10L)]   // then taken; else swallows 20*2 but unused
[InlineData("if false then 10 else 20 * 2", 40L)]  // else = 20*2
public void Eval_IfThenElse_SelectsBranch(string src, long expected)
{
    var value = Assert.IsType<IntegerValue>(Evaluate(src));
    Assert.Equal(expected, value.Value);
}

[Fact]
public void Eval_IfNonBooleanCondition_ThrowsType()
{
    var error = Assert.Throws<CalcError>(() => Evaluate("if 1 then 2 else 3"));
    Assert.Equal(ErrorKind.Type, error.Kind);
}

[Fact]
public void Eval_IfUntakenBranchNotEvaluated_NoDivisionByZero()
{
    // The else-branch (1/0) must not be evaluated when the condition is true.
    var value = Assert.IsType<IntegerValue>(Evaluate("if true then 1 else 1 / 0"));
    Assert.Equal(1L, value.Value);
}

[Theory]
[InlineData("true")]
[InlineData("false")]
public void Eval_BooleanLiteral_ReturnsBooleanValue(string src)
{
    var value = Assert.IsType<BooleanValue>(Evaluate(src));
    Assert.Equal(src == "true", value.Value);
}

[Theory]
[InlineData("true + 1")]
[InlineData("-true")]
public void Eval_ArithmeticOnBoolean_ThrowsType(string src)
{
    var error = Assert.Throws<CalcError>(() => Evaluate(src));
    Assert.Equal(ErrorKind.Type, error.Kind);
}
```

#### Impact on Existing Tests
- None break. All existing arithmetic operands are numeric, so `ToDecimalOperand`
  behaves exactly as `ToDecimal` did for them. The new `Evaluate` switch arms are
  reached only for the new node types.

---

### Step 8: Golden corpus, integration tests, CLI help, and changelog (observable wiring)

**Rationale:** Last — the observable layer. The golden corpus must stay in sync
(enforced by `scripts/gen-golden.py --check` in pre-push/CI), the integration test
must exercise the real binary (DoD requirement), and the help/changelog complete
the slice's completeness contract.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `calc`-tagged P1-006 section with `#=>` cases; move the now-evaluable boolean examples up if applicable. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Via `python3 scripts/gen-golden.py` (never hand-edit). |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Real-binary if/then/else cases + a `Error[type]` case. |
| `src/Calc.Cli/Program.cs` | modify | Add an if/then/else line to the help text examples. |
| `CHANGELOG.md` | modify | Add a P1-006 entry under `[Unreleased] → Added`. |

#### Golden examples to add (`docs/golden/examples.md`, new `calc` fence)
```calc
if true then 1 else 2                       #=> 1
if false then 10 else 20                    #=> 20
if false then 1 else if true then 2 else 3  #=> 2
if true then 10 else 20 * 2                 #=> 10
if false then 10 else 20 * 2                #=> 40
true                                        #=> true
false                                       #=> false
```
> Do **not** add a `#=>` golden case for the error paths (`if 1 then 2 else 3`,
> missing `else`); the golden corpus only captures successful stdout. Error paths
> are covered by integration + unit tests.
>
> The "Not yet evaluable" plain-`text` fence at the bottom of `examples.md`
> contains `3 < 5 #=> true` etc. for P1-007 — leave those in the plain fence; this
> slice does not land comparisons. Only the boolean *literals* and `if` move up.

After editing the doc, run:
```bash
python3 scripts/gen-golden.py        # regenerate the TSV
python3 scripts/gen-golden.py --check # must exit 0 (corpus fresh)
```

#### Integration tests to add (`CliTests.cs`)
```csharp
[Theory]
[InlineData("if true then 1 else 2", "1")]
[InlineData("if false then 10 else 20", "20")]
[InlineData("if false then 1 else if true then 2 else 3", "2")]
[InlineData("if true then 10 else 20 * 2", "10")]
[InlineData("if false then 10 else 20 * 2", "40")]
[InlineData("true", "true")]
[InlineData("false", "false")]
public void Cli_IfThenElse_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_IfNonBooleanCondition_WritesStderrExit3()
{
    var result = RunCli("-e", "if 1 then 2 else 3");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[type]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_IfMissingElse_WritesStderrExit2()
{
    var result = RunCli("-e", "if true then 1");
    Assert.Equal(2, result.ExitCode);   // parse error → exit 2
    Assert.Contains("Error[parse]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### CLI help addition (`Program.cs`, in the `Examples:` block)
```
  calc -e "if true then 1 else 2"  # prints 1 (if/then/else is an expression)
```
…and a sentence noting both branches are required.

#### CHANGELOG entry (under `## [Unreleased]` → `### Added`, above the P1-005 bullet)
```markdown
- **`if`/`then`/`else` conditionals and `true`/`false` literals (P1-006).**
  `calc -e` now evaluates conditional expressions: `if true then 1 else 2` → `1`,
  `if false then 10 else 20` → `20`. Conditionals are expressions and chain via
  nested `else if` (`if false then 1 else if true then 2 else 3` → `2`). The
  condition must be a boolean (`if 1 then 2 else 3` → `Error[type]`, exit 3); both
  branches are mandatory (`if true then 1` → `Error[parse]`, exit 2). Only the
  taken branch is evaluated. Minimal `true`/`false` boolean literals
  (`BooleanValue`) are included so the conditional is runnable on its own;
  comparison and logical operators that also produce booleans arrive in P1-007/008.
```

#### Impact on Existing Tests
- The golden `--check` gate will fail until the TSV is regenerated; regeneration is
  part of this step. No existing golden case changes value.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | new keyword theory | add | new cases (Step 4) |
| `tests/Calc.Core.Tests/ParserTests.cs` | new if/bool theories | add | new cases (Step 6) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new if/bool/type theories | add | new cases (Step 7) |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | `Format_Boolean_LowercaseWord` | add | new cases (Step 5) |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | `KindToken_Type_RendersLowercase` | add | new case (Step 2) |
| `tests/Calc.Integration.Tests/CliTests.cs` | if/then/else + type + parse | add | new cases (Step 8) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated corpus | regenerate | `gen-golden.py` (Step 8) |
| — | all existing tests | none | unchanged — verified no reclassification/coercion change |

## Risks and Edge Cases
- **Risk: a raw `InvalidOperationException` leaks for boolean arithmetic operands**
  (`true + 1`, `-true`) now that boolean literals are lexable. → **Mitigation:**
  Step 7 converts those operand paths to `CalcError(ErrorKind.Type)`; tests
  `Eval_ArithmeticOnBoolean_ThrowsType` lock it.
- **Edge case: `else if` chaining** → **Handling:** the else-branch is parsed by
  `ParseExpr` → `ParsePrefix`, which re-enters the `if` case; nesting is automatic.
  Locked by `Parse_ElseIfChain_NestsInElseBranch` and the eval theory.
- **Edge case: branch precedence** (`if false then 10 else 20 * 2` → `40`) →
  **Handling:** each branch parses at the conditional floor (≤ every operator's L),
  so `20 * 2` is one branch. Locked by `Parse_ElseBranch_SwallowsArithmetic` and
  the eval theory.
- **Edge case: lazy evaluation** (`if true then 1 else 1/0`) → **Handling:**
  `EvaluateIf` evaluates only the chosen branch. Locked by
  `Eval_IfUntakenBranchNotEvaluated_NoDivisionByZero`.
- **Edge case: keyword-prefixed identifiers** (`iffy`, `trueish`, `then_`) →
  **Handling:** `KeywordKind` matches the *whole* lexeme only; the lexer already
  consumes the maximal identifier run before classifying. Locked by
  `Tokenize_KeywordPrefixIdentifier_IsIdentifier`.
- **Edge case: missing `then`** (`if true 1 else 2`) → **Handling:** `Expect`
  raises `ErrorKind.Parse`. Locked by `Parse_IfMissingThen_ThrowsParse`.
- **Risk: golden corpus drift** → **Mitigation:** regenerate via
  `scripts/gen-golden.py` and run `--check`; the pre-push/CI gate enforces freshness.
- **Boundary respected:** all new logic lives in `Calc.Core` (lexer/parser/
  evaluator/types/errors) — zero new I/O dependency. The CLI change is only help
  text + relying on the existing `Interpreter`/`ErrorFormatter` seam (parse → exit 2,
  type/runtime → exit 3, already implemented).

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification (from the task YAML `observable`):
```bash
dotnet run --project src/Calc.Cli -- -e "if true then 1 else 2"                  # prints 1
dotnet run --project src/Calc.Cli -- -e "if false then 10 else 20"               # prints 20
dotnet run --project src/Calc.Cli -- -e "if false then 1 else if true then 2 else 3"  # prints 2
```
