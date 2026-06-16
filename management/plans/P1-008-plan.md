# Implementation Plan: P1-008

## Overview
Add the logical operators `&&` (logical-and), `||` (logical-or), and prefix `!`
(logical-not) with short-circuit evaluation. `&&`/`||` are infix operators that
sit between equality (tighter) and `if/then/else` (looser); `!` shares the unary
prefix slot with `-`. All operands must be `BooleanValue`; anything else raises
`ErrorKind.Type`. No new runtime value types — `BooleanValue` already exists.

## Task Details
- **ID:** P1-008
- **Title:** Logical operators && || ! with short-circuit
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** low

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-007 | Comparison and equality operators | done |

## Key Architectural Decisions

1. **Three new tokens.** `AmpAmp` (`&&`), `PipePipe` (`||`) as two-char tokens
   (added to `TwoCharKind`), and `Bang` (`!`) as a single-char token (added to
   `SingleCharKind`). The existing `BangEqual` (`!=`) two-char match already takes
   priority over a bare `!` in `TwoCharKind`, so `!=` keeps lexing correctly; a
   lone `!` now falls through to `SingleCharKind` and becomes `Bang` instead of
   raising "unexpected character".

2. **Binding-power renumber (Conditional only).** The spec precedence (§5) is:
   level 7 `== != < …` (tighter), level 8 `&&`, level 9 `||`, level 10
   `if/then/else` (looser). The repo encodes left-assoc as `R = L + 1`, so two new
   left-assoc rungs need four free integers between `Conditional` and `Equality`.
   Today `Conditional = 10` and `Equality = (12, 13)` leave only `11` free.
   **Decision:** lower `Conditional` from `10` to `6` (this is purely relative —
   `Conditional` is only ever used as a recursion *floor* for `if`-branches and is
   already looser than every operator). That opens the band `{7,8,9,10,11}`, into
   which we slot `Or = (8, 9)` and `And = (10, 11)` — both left-associative, `Or`
   looser than `And`, both looser than `Equality (12)` and tighter than
   `Conditional (6)`. This matches the engineering-design table
   (`Or = 8, And = 10, IfThenElse = 6`). No other rung changes.

3. **Prefix `!` reuses the unary machinery.** Add `UnaryOperator.Not` and a
   `case TokenKind.Bang` in `ParsePrefix` that parses its operand at
   `BindingPower.UnaryPrefix` (exactly like unary `-`). This makes `!a && b` parse
   as `(!a) && b` and `!(3 > 5)` parse as `!(3 > 5)` (the parenthesised comparison
   is the operand). `!` does **not** participate in function-application argument
   starts (it is not added to `CanStartArgument`), matching unary `-`'s
   builtin-only special-casing; `!` as a standalone prefix is only reached through
   `ParsePrefix`.

4. **Short-circuit lives in the evaluator, not a generic binary path.** `&&` and
   `||` must NOT evaluate both operands up-front (the existing `EvaluateBinary`
   eagerly evaluates `left` and `right` on entry). A dedicated branch at the top of
   `EvaluateBinary` intercepts `BinaryOperator.And`/`Or`, evaluates the left
   operand, type-checks it to a `BooleanValue`, and only evaluates the right
   operand when the result is not already determined (`false &&` short-circuits to
   `false`; `true ||` short-circuits to `true`). The right operand is likewise
   type-checked to a boolean when evaluated. This is the same shape as the existing
   `EvaluateIf` lazy-branch logic.

5. **`And`/`Or` are added to `BinaryOperator`; `Not` to `UnaryOperator`.** They are
   handled in `PeekInfix` (And/Or) and `ParsePrefix` (Not). Because the short-circuit
   branch returns before the relational and arithmetic paths, `And`/`Or` never reach
   `EvaluateRelational`, `ToDecimalOperand`, or `IntegerArithmetic`.

6. **Operand type errors anchor at the operator span.** A non-boolean operand of
   `&&`/`||`/`!` raises `ErrorKind.Type` anchored at the operator's `OperatorSpan`
   (consistent with how arithmetic/relational type errors anchor), with a hint
   naming the boolean requirement.

## Implementation Steps

Steps are ordered by blast radius: lexer tokens first (smallest, additive), then
the AST enum extensions, then binding power, then the parser, then the evaluator,
then docs/golden/CLI/integration wiring.

---

### Step 1: Add `&&`, `||`, `!` tokens to the lexer

**Rationale:** Tokens are the foundation everything else builds on, and the change
is purely additive except for one existing test that asserted a bare `!` is an
error. Smallest blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `AmpAmp`, `PipePipe`, `Bang` enum members + XML docs |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Add `&&`/`||` to `TwoCharKind`; add `!` to `SingleCharKind` |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | New theory cases; replace the bare-`!`-is-error test |

#### Current Code (`Lexer.cs` `TwoCharKind`)
```csharp
private static TokenKind? TwoCharKind(char c, char next) => (c, next) switch
{
    ('=', '=') => TokenKind.EqualEqual,
    ('!', '=') => TokenKind.BangEqual,
    ('<', '=') => TokenKind.LessEqual,
    ('>', '=') => TokenKind.GreaterEqual,
    _ => null,
};
```

#### New Code
```csharp
private static TokenKind? TwoCharKind(char c, char next) => (c, next) switch
{
    ('=', '=') => TokenKind.EqualEqual,
    ('!', '=') => TokenKind.BangEqual,   // keep '!=' ahead of bare '!'
    ('<', '=') => TokenKind.LessEqual,
    ('>', '=') => TokenKind.GreaterEqual,
    ('&', '&') => TokenKind.AmpAmp,
    ('|', '|') => TokenKind.PipePipe,
    _ => null,
};
```

#### Current Code (`Lexer.cs` `SingleCharKind`)
```csharp
'<' => TokenKind.Less,
'>' => TokenKind.Greater,
_ => null,
```

#### New Code
```csharp
'<' => TokenKind.Less,
'>' => TokenKind.Greater,
'!' => TokenKind.Bang,   // prefix logical-not (P1-008); '!=' handled in TwoCharKind
_ => null,
```

> Note: a single `&` or `|` (not doubled) still falls through to
> `SingleCharKind`, returns null, and raises "unexpected character" — correct,
> since calc has no bitwise operators in this slice.

#### Tests to Write FIRST (RED phase) — `LexerTests.cs`
```csharp
[Theory]
[InlineData("&&", TokenKind.AmpAmp)]
[InlineData("||", TokenKind.PipePipe)]
[InlineData("!", TokenKind.Bang)]
public void Tokenize_LogicalOperator_ProducesExpectedKind(string src, TokenKind kind)
{
    var tokens = new Lexer(src).Tokenize();
    Assert.Equal(kind, tokens[0].Kind);
    Assert.Equal(src, tokens[0].Lexeme);
    Assert.Equal(TokenKind.Eof, tokens[1].Kind);
}

[Fact]
public void Tokenize_BangEquals_StillProducesBangEqual_NotBang()
{
    // Regression: '!=' must not be split into Bang + Equals now that '!' lexes.
    var tokens = new Lexer("2 != 3").Tokenize();
    Assert.Equal(TokenKind.BangEqual, tokens[1].Kind);
}

[Fact]
public void Tokenize_AmpAmp_HasLengthTwoAndCorrectColumn()
{
    var tokens = new Lexer("true && false").Tokenize();
    Assert.Equal(TokenKind.AmpAmp, tokens[1].Kind);
    Assert.Equal(6, tokens[1].Span.Column);
    Assert.Equal(2, tokens[1].Span.Length);
}

[Theory]
[InlineData("&")]   // single ampersand has no meaning in this slice
[InlineData("|")]
public void Tokenize_SingleAmpOrPipe_IsUnexpectedCharacter(string src)
{
    var error = Assert.Throws<CalcError>(() => new Lexer(src).Tokenize());
    Assert.Equal(ErrorKind.Parse, error.Kind);
}
```

#### Impact on Existing Tests
- `LexerTests.Tokenize_BareBang_IsUnexpectedCharacter` (lines 264–270) **breaks** —
  it asserts `!5` raises a parse error. **Action:** replace it with a test that
  `!5` now lexes to `Bang Integer` (the type error moves to eval time, covered in
  Step 5). Update the comment ("Logical-not '!' arrives in P1-008") which is now
  satisfied.

---

### Step 2: Extend the AST operator enums

**Rationale:** The parser (Step 4) and evaluator (Step 5) both depend on the new
enum members; adding them is additive and breaks nothing.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/BinaryOperator.cs` | modify | Add `And`, `Or` members + XML docs |
| `src/Calc.Core/Ast/UnaryOperator.cs` | modify | Add `Not` member + XML doc |

#### New Code (`BinaryOperator.cs`, appended after `Ge`)
```csharp
    /// <summary>Logical AND (<c>&amp;&amp;</c>), short-circuiting, left-associative.</summary>
    And,

    /// <summary>Logical OR (<c>||</c>), short-circuiting, left-associative.</summary>
    Or,
```

#### New Code (`UnaryOperator.cs`, appended after `Negate`)
```csharp
    /// <summary>Logical negation (prefix <c>!</c>): requires a boolean operand.</summary>
    Not,
```

> Update the enum-level XML summaries to mention logical operators (e.g.
> `BinaryOperator` summary: "… relational (== != < <= > >=), and logical (&amp;&amp; ||)").

#### Tests to Write FIRST
None directly — these enums are exercised through the parser tests (Step 4) and
evaluator tests (Step 5). The `switch` exhaustiveness in `EvaluateUnary` /
`EvaluateBinary` will fail to compile-cover the new members until Step 5, which is
the intended RED signal at the integration level.

#### Impact on Existing Tests
None.

---

### Step 3: Add `And`/`Or` binding-power rungs and lower `Conditional`

**Rationale:** The parser's `PeekInfix` (Step 4) needs these constants. Done before
the parser change so the parser compiles against final values.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/BindingPower.cs` | modify | Add `And`, `Or`; change `Conditional` 10 → 6 |

#### Current Code
```csharp
public static readonly (int L, int R) Equality = (12, 13);
...
public const int Conditional = 10;
```

#### New Code
```csharp
/// <summary>
/// <c>&amp;&amp;</c> (logical-and, left-associative, spec §5 level 8). Looser than
/// equality so <c>1 &lt; 2 &amp;&amp; 2 &lt; 3</c> parses as
/// <c>(1 &lt; 2) &amp;&amp; (2 &lt; 3)</c>; tighter than <c>||</c> so
/// <c>a || b &amp;&amp; c</c> parses as <c>a || (b &amp;&amp; c)</c>.
/// </summary>
public static readonly (int L, int R) And = (10, 11);

/// <summary>
/// <c>||</c> (logical-or, left-associative, spec §5 level 9). Loosest binary
/// operator in this slice — looser than <c>&amp;&amp;</c>, tighter than
/// <c>if/then/else</c>.
/// </summary>
public static readonly (int L, int R) Or = (8, 9);
...
/// <summary>
/// The recursion floor for the three sub-expressions of an <c>if/then/else</c>
/// (spec §9 precedence level 10): looser than all arithmetic/comparison/logical
/// operators. Lowered from 10 to 6 in P1-008 to open room for the && (10/11) and
/// || (8/9) rungs between Conditional and Equality. Purely relative — Conditional
/// is only ever a recursion floor, never a left binding power compared in the
/// infix loop, so every operator (lowest L is Or at 8) still binds tighter and each
/// if-branch greedily swallows its sub-expression.
/// </summary>
public const int Conditional = 6;
```

#### Tests to Write FIRST
Covered by the parser precedence tests in Step 4 (e.g.
`Parse_LogicalAnd_BindsLooserThanEquality`,
`Parse_Or_BindsLooserThanAnd`, and an `if`-condition-with-`||` test to lock that
`Conditional` is still looser than `||`).

#### Impact on Existing Tests
None — all existing rung *relative* orderings are preserved; only `Conditional`'s
absolute value drops, and it remains the loosest, so existing `if/then/else` and
precedence tests are unaffected. (Verified: `Parse_ElseBranch_SwallowsArithmetic`,
`Parse_ElseIfChain_NestsInElseBranch`, `Parse_ComparisonInsideIfCondition_*` all
rely only on `Conditional < every operator`, which still holds.)

---

### Step 4: Parse `&&`, `||` (infix) and `!` (prefix)

**Rationale:** With tokens, enums, and binding powers in place, wire the parser.
This is where the parse-shape behaviour becomes observable in `ParserTests`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Add And/Or to `PeekInfix`; add `Bang` case to `ParsePrefix` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | New parse-shape + precedence tests |

#### Current Code (`PeekInfix`, tail)
```csharp
TokenKind.EqualEqual => (BindingPower.Equality.L, BindingPower.Equality.R, BinaryOperator.Eq),
TokenKind.BangEqual => (BindingPower.Equality.L, BindingPower.Equality.R, BinaryOperator.Ne),
_ => null,
```

#### New Code
```csharp
TokenKind.EqualEqual => (BindingPower.Equality.L, BindingPower.Equality.R, BinaryOperator.Eq),
TokenKind.BangEqual => (BindingPower.Equality.L, BindingPower.Equality.R, BinaryOperator.Ne),
TokenKind.AmpAmp => (BindingPower.And.L, BindingPower.And.R, BinaryOperator.And),
TokenKind.PipePipe => (BindingPower.Or.L, BindingPower.Or.R, BinaryOperator.Or),
_ => null,
```

#### Current Code (`ParsePrefix`, `TokenKind.Minus` case)
```csharp
case TokenKind.Minus:
    var minusSpan = token.Span;
    Advance(); // consume the '-'
    var operand = ParseExpr(BindingPower.UnaryPrefix);
    return new UnaryOp(UnaryOperator.Negate, operand, minusSpan)
    {
        Span = SpanOf(minusSpan, operand),
    };
```

#### New Code (add a parallel `Bang` case right after the `Minus` case)
```csharp
case TokenKind.Bang:
    var bangSpan = token.Span;
    Advance(); // consume the '!'
    var notOperand = ParseExpr(BindingPower.UnaryPrefix);
    return new UnaryOp(UnaryOperator.Not, notOperand, bangSpan)
    {
        Span = SpanOf(bangSpan, notOperand),
    };
```

> `CanStartArgument` is intentionally NOT changed: `!` never starts a function
> argument (matching unary `-`, which only does so for known builtins / in-chain
> callers). A construct like `f !x` is not in scope for this slice and would be a
> parse error at the trailing `!` — acceptable and consistent.

#### Tests to Write FIRST (RED phase) — `ParserTests.cs`
```csharp
// P1-008: logical operators

[Theory]
[InlineData("true && false", BinaryOperator.And)]
[InlineData("true || false", BinaryOperator.Or)]
public void Parse_LogicalInfix_ProducesBinaryOp(string src, BinaryOperator op)
{
    var bin = Assert.IsType<BinaryOp>(Parse(src));
    Assert.Equal(op, bin.Op);
}

[Fact]
public void Parse_Not_ProducesUnaryOp()
{
    var un = Assert.IsType<UnaryOp>(Parse("!true"));
    Assert.Equal(UnaryOperator.Not, un.Op);
    Assert.IsType<BooleanLiteral>(un.Operand);
}

[Fact]
public void Parse_NotParenthesised_OperandIsTheParenExpr()
{
    // "!(3 > 5)" => Not( (3 > 5) )
    var un = Assert.IsType<UnaryOp>(Parse("!(3 > 5)"));
    Assert.Equal(UnaryOperator.Not, un.Op);
    Assert.Equal(BinaryOperator.Gt, Assert.IsType<BinaryOp>(un.Operand).Op);
}

[Fact]
public void Parse_And_BindsLooserThanEquality()
{
    // "1 < 2 && 2 < 3" => (1 < 2) && (2 < 3)
    var bin = Assert.IsType<BinaryOp>(Parse("1 < 2 && 2 < 3"));
    Assert.Equal(BinaryOperator.And, bin.Op);
    Assert.Equal(BinaryOperator.Lt, Assert.IsType<BinaryOp>(bin.Left).Op);
    Assert.Equal(BinaryOperator.Lt, Assert.IsType<BinaryOp>(bin.Right).Op);
}

[Fact]
public void Parse_Or_BindsLooserThanAnd()
{
    // "true || false && false" => true || (false && false)
    var bin = Assert.IsType<BinaryOp>(Parse("true || false && false"));
    Assert.Equal(BinaryOperator.Or, bin.Op);
    Assert.IsType<BooleanLiteral>(bin.Left);
    Assert.Equal(BinaryOperator.And, Assert.IsType<BinaryOp>(bin.Right).Op);
}

[Fact]
public void Parse_And_IsLeftAssociative()
{
    // "a && b && c" => (a && b) && c
    var bin = Assert.IsType<BinaryOp>(Parse("true && false && true"));
    Assert.Equal(BinaryOperator.And, bin.Op);
    Assert.Equal(BinaryOperator.And, Assert.IsType<BinaryOp>(bin.Left).Op);
}

[Fact]
public void Parse_Not_BindsTighterThanAnd()
{
    // "!true && false" => (!true) && false
    var bin = Assert.IsType<BinaryOp>(Parse("!true && false"));
    Assert.Equal(BinaryOperator.And, bin.Op);
    Assert.IsType<UnaryOp>(bin.Left);
}

[Fact]
public void Parse_LogicalFeedsIfCondition()
{
    // "if a && b then 1 else 0" => condition is (a && b)
    var ife = Assert.IsType<IfExpr>(Parse("if true && false then 1 else 0"));
    Assert.Equal(BinaryOperator.And, Assert.IsType<BinaryOp>(ife.Condition).Op);
}

[Fact]
public void Parse_Not_CapturesOperatorSpan()
{
    var un = Assert.IsType<UnaryOp>(Parse("!true"));
    Assert.Equal(1, un.OperatorSpan.Column);
}
```

#### Impact on Existing Tests
None — `PeekInfix` and `ParsePrefix` changes are additive. The `Conditional`
re-number from Step 3 does not alter any existing parse shape (it stays loosest).

---

### Step 5: Short-circuit evaluation + boolean type-checking

**Rationale:** The capstone — turns parsed nodes into observable results. Depends
on all prior steps. The short-circuit branch must run *before* the eager
`Evaluate(node.Right)` at the top of `EvaluateBinary`, so it is added as the very
first check.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Short-circuit And/Or branch; `Not` arm in `EvaluateUnary` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | New eval + short-circuit + type-error tests |

#### Current Code (`EvaluateBinary`, top)
```csharp
private CalcValue EvaluateBinary(BinaryOp node, Environment env)
{
    var left = Evaluate(node.Left, env);
    var right = Evaluate(node.Right, env);

    // Relational operators yield a boolean and short-circuit the arithmetic
    // paths below. ...
    if (node.Op is BinaryOperator.Eq or BinaryOperator.Ne
        ...
```

#### New Code (insert a short-circuit branch BEFORE evaluating both operands)
```csharp
private CalcValue EvaluateBinary(BinaryOp node, Environment env)
{
    // Logical operators short-circuit: the right operand is evaluated only when
    // the left does not already decide the result. This must run before the eager
    // evaluation below so `false && (1/0 == 0)` never touches the division.
    if (node.Op is BinaryOperator.And or BinaryOperator.Or)
    {
        return EvaluateLogical(node, env);
    }

    var left = Evaluate(node.Left, env);
    var right = Evaluate(node.Right, env);
    ...
}

// && / ||: evaluate the left operand (must be boolean), then short-circuit.
//   false && _  => false      true  || _  => true
// Otherwise the result is the right operand, which must also be a boolean.
private CalcValue EvaluateLogical(BinaryOp node, Environment env)
{
    var left = RequireBoolean(Evaluate(node.Left, env), node.OperatorSpan);

    // Short-circuit: && stops on a false left; || stops on a true left.
    if (node.Op == BinaryOperator.And && !left)
    {
        return new BooleanValue(false);
    }

    if (node.Op == BinaryOperator.Or && left)
    {
        return new BooleanValue(true);
    }

    // The result is decided by the right operand (also a boolean).
    var right = RequireBoolean(Evaluate(node.Right, env), node.OperatorSpan);
    return new BooleanValue(right);
}

// Coerce a logical operand to bool, or raise a type error at the operator span.
private static bool RequireBoolean(CalcValue value, SourceSpan operatorSpan) => value switch
{
    BooleanValue b => b.Value,
    _ => throw new CalcError(
        ErrorKind.Type,
        operatorSpan,
        "logical operators require boolean operands",
        hint: "use a comparison (e.g. x > 0) or a true/false value"),
};
```

> Note on the right operand of `&&`/`||`: returning `new BooleanValue(right)` (the
> coerced bool) rather than the original `CalcValue` is fine because the operand is
> already known to be a `BooleanValue`. It keeps the result a freshly-constructed
> boolean and avoids leaking a non-boolean. Equivalent alternative:
> `return Evaluate(node.Right, env)` after a `RequireBoolean` check — but the
> chosen form type-checks and returns in one place.

#### Current Code (`EvaluateUnary`)
```csharp
return node.Op switch
{
    UnaryOperator.Negate => operand switch
    {
        IntegerValue i => NegateInteger(i.Value),
        ScalarValue s => new ScalarValue(-s.Value, s.IsFloat),
        BooleanValue => throw new CalcError(... "cannot negate a boolean" ...),
        _ => throw new InvalidOperationException(...),
    },
    _ => throw new InvalidOperationException($"unhandled unary operator {node.Op}"),
};
```

#### New Code (add a `Not` arm)
```csharp
return node.Op switch
{
    UnaryOperator.Negate => operand switch
    {
        IntegerValue i => NegateInteger(i.Value),
        ScalarValue s => new ScalarValue(-s.Value, s.IsFloat),
        BooleanValue => throw new CalcError(... "cannot negate a boolean" ...),
        _ => throw new InvalidOperationException(...),
    },
    UnaryOperator.Not => operand switch
    {
        BooleanValue b => new BooleanValue(!b.Value),
        _ => throw new CalcError(
            ErrorKind.Type,
            node.OperatorSpan,
            "logical not requires a boolean operand",
            hint: "'!' applies to true/false values, not numbers"),
    },
    _ => throw new InvalidOperationException($"unhandled unary operator {node.Op}"),
};
```

#### Tests to Write FIRST (RED phase) — `EvaluatorTests.cs`
```csharp
// P1-008: logical operators with short-circuit

[Theory]
[InlineData("true && false", false)]
[InlineData("true && true", true)]
[InlineData("false && true", false)]
[InlineData("true || false", true)]
[InlineData("false || false", false)]
[InlineData("false || true", true)]
[InlineData("!true", false)]
[InlineData("!false", true)]
[InlineData("!(3 > 5)", true)]
[InlineData("1 < 2 && 2 < 3", true)]        // idiomatic chained-comparison replacement
[InlineData("true || false && false", true)] // && binds tighter than ||
public void Eval_Logical_ReturnsBoolean(string src, bool expected)
{
    var value = Assert.IsType<BooleanValue>(Evaluate(src));
    Assert.Equal(expected, value.Value);
}

[Fact]
public void Eval_And_ShortCircuits_DoesNotEvaluateRight()
{
    // false && (1/0 == 0): right operand is never evaluated → no division error.
    var value = Assert.IsType<BooleanValue>(Evaluate("false && (1 / 0 == 0)"));
    Assert.False(value.Value);
}

[Fact]
public void Eval_Or_ShortCircuits_DoesNotEvaluateRight()
{
    // true || (1/0 == 0): right operand is never evaluated → no division error.
    var value = Assert.IsType<BooleanValue>(Evaluate("true || (1 / 0 == 0)"));
    Assert.True(value.Value);
}

[Theory]
[InlineData("1 && true")]   // non-boolean left operand
[InlineData("true && 1")]   // non-boolean right operand (left is true, no short-circuit)
[InlineData("0 || false")]  // non-boolean left operand
[InlineData("false || 2")]  // non-boolean right operand (left is false, no short-circuit)
public void Eval_LogicalOnNonBoolean_ThrowsType(string src)
{
    var error = Assert.Throws<CalcError>(() => Evaluate(src));
    Assert.Equal(ErrorKind.Type, error.Kind);
}

[Theory]
[InlineData("!5")]
[InlineData("!3.5")]
public void Eval_NotOnNonBoolean_ThrowsType(string src)
{
    var error = Assert.Throws<CalcError>(() => Evaluate(src));
    Assert.Equal(ErrorKind.Type, error.Kind);
}

[Fact]
public void Eval_AndShortCircuit_LeftFalse_DoesNotTypeCheckRight()
{
    // `false && 1`: left is false → short-circuit returns false WITHOUT
    // evaluating/ type-checking the (non-boolean) right. Documents the lazy
    // semantics precisely.
    var value = Assert.IsType<BooleanValue>(Evaluate("false && 1"));
    Assert.False(value.Value);
}

[Fact]
public void Eval_OrShortCircuit_LeftTrue_DoesNotTypeCheckRight()
{
    var value = Assert.IsType<BooleanValue>(Evaluate("true || 1"));
    Assert.True(value.Value);
}
```

> **Decision (documented):** short-circuiting takes priority over right-operand
> type-checking. `false && 1` returns `false` (not a type error) because the right
> operand is never reached. This is the standard short-circuit contract and matches
> the spec's "`&&` short-circuits and the division by zero is never evaluated"
> behaviour (a type check on the right operand is exactly as skippable as a
> division). `1 && true` still errors because the *left* operand is always
> evaluated.

#### Impact on Existing Tests
None. The new branch is reached only for `And`/`Or`; existing arithmetic,
relational, and unary-minus paths are untouched. `Eval_ArithmeticOnBoolean_ThrowsType`
and `EvaluateUnary`'s `Negate`-on-boolean error are unaffected.

---

### Step 6: Property tests for logical algebra

**Rationale:** Mirrors the existing `RelationalIdentityTests` property-test
discipline (CLAUDE.md mandates property tests for logical identities). Pure
addition, no production change.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/LogicalIdentityTests.cs` | create | FsCheck properties over `&&`/`||`/`!` |

#### Tests to Write (build AST directly, like `RelationalIdentityTests`)
```csharp
using Calc.Core.Ast;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using FsCheck.Xunit;
using Environment = Calc.Core.Evaluation.Environment;

namespace Calc.Core.Tests;

public class LogicalIdentityTests
{
    // Double negation: !!a == a
    [Property]
    public bool Not_IsInvolutive(bool a) =>
        EvalBool(Not(Not(Lit(a)))) == a;

    // && is commutative for boolean operands: a && b == b && a
    [Property]
    public bool And_IsCommutative(bool a, bool b) =>
        EvalBool(Bin(Lit(a), BinaryOperator.And, Lit(b)))
            == EvalBool(Bin(Lit(b), BinaryOperator.And, Lit(a)));

    // || is commutative for boolean operands
    [Property]
    public bool Or_IsCommutative(bool a, bool b) =>
        EvalBool(Bin(Lit(a), BinaryOperator.Or, Lit(b)))
            == EvalBool(Bin(Lit(b), BinaryOperator.Or, Lit(a)));

    // De Morgan: !(a && b) == (!a) || (!b)
    [Property]
    public bool DeMorgan_AndOverOr(bool a, bool b) =>
        EvalBool(Not(Bin(Lit(a), BinaryOperator.And, Lit(b))))
            == EvalBool(Bin(Not(Lit(a)), BinaryOperator.Or, Not(Lit(b))));

    // Truth table for && matches C# &&
    [Property]
    public bool And_MatchesReference(bool a, bool b) =>
        EvalBool(Bin(Lit(a), BinaryOperator.And, Lit(b))) == (a && b);

    // Truth table for || matches C# ||
    [Property]
    public bool Or_MatchesReference(bool a, bool b) =>
        EvalBool(Bin(Lit(a), BinaryOperator.Or, Lit(b))) == (a || b);

    private static bool EvalBool(Expr expr) =>
        ((BooleanValue)new Evaluator().Evaluate(expr, Environment.Empty)).Value;

    private static Expr Lit(bool value) => new BooleanLiteral(value);
    private static Expr Not(Expr operand) => new UnaryOp(UnaryOperator.Not, operand, default);
    private static Expr Bin(Expr l, BinaryOperator op, Expr r) => new BinaryOp(l, op, r, default);
}
```

#### Impact on Existing Tests
None.

---

### Step 7: Golden corpus + spec/docs wiring

**Rationale:** CLAUDE.md requires "Golden test added for any new spec example."
The golden seeds for this slice already exist in a *plain* (unscanned) fence in
`docs/golden/examples.md` lines 148–151 — promote them into a `calc` fence and add
the task's observable examples, then regenerate the TSV.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | New `## Logical operators … — P1-008` `calc` fence; remove the two promoted lines from the plain-text "Not yet evaluable" fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` (never hand-edit) |

#### New `calc` fence (insert after the P1-007 section, before "Not yet evaluable")
```calc
true && false  #=> false
true || false  #=> true
!true          #=> false
!false         #=> true
1 < 2 && 2 < 3  #=> true
!(3 > 5)        #=> true
false && true  #=> false
true || false && false  #=> true
```

> Remove `true && false  #=> false` and `!false  #=> true` from the
> "Not yet evaluable" `text` fence (lines 149–150) — they are now evaluable. If
> that leaves the fence empty, leave a short placeholder note or delete the section
> heading; the gen-golden script ignores non-`calc` fences either way.

#### Regeneration command
```bash
python3 scripts/gen-golden.py    # rewrites golden-examples.tsv; CI runs --check
```

#### Impact on Existing Tests
The new rows are added to the corpus and run through `CalcRunner.Evaluate`
(= `Interpreter.Run`). `gen-golden.py --check` (pre-push + CI) will FAIL until the
TSV is regenerated — regenerating is part of this step.

---

### Step 8: Integration tests, smoke test, CHANGELOG

**Rationale:** The completeness contract requires at least one integration test
that exercises the real binary, including the short-circuit-avoids-division case
(explicit in the task's Definition of Done). Smoke + CHANGELOG keep the
always-runnable / docs contract.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | `-e` logical-operator theory + short-circuit + type-error cases |
| `smoke/run.sh` | modify | Add 2–3 logical-operator smoke assertions |
| `CHANGELOG.md` | modify | New "Added" entry under `[Unreleased]` |

#### Tests to Write FIRST — `CliTests.cs`
```csharp
// P1-008: logical operators

[Theory]
[InlineData("true && false", "false")]
[InlineData("true || false", "true")]
[InlineData("!(3 > 5)", "true")]
[InlineData("1 < 2 && 2 < 3", "true")]
[InlineData("true || false && false", "true")]
public void Cli_Logical_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_AndShortCircuits_AvoidsDivisionByZero_Exit0()
{
    // DoD: integration test that exercises short-circuit avoiding division by zero.
    var result = RunCli("-e", "false && (1 / 0 == 0)");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("false", result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_OrShortCircuits_AvoidsDivisionByZero_Exit0()
{
    var result = RunCli("-e", "true || (1 / 0 == 0)");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("true", result.Stdout.Trim());
}

[Fact]
public void Cli_LogicalOnNonBoolean_WritesTypeErrorExit3()
{
    var result = RunCli("-e", "1 && true");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[type]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_NotOnNonBoolean_WritesTypeErrorExit3()
{
    var result = RunCli("-e", "!5");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[type]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Smoke assertions (`smoke/run.sh`, after the P1-027 block)
```bash
# P1-008: logical operators with short-circuit
check "logical: true && false"   "false" "$(run -e 'true && false' | tr -d '[:space:]')"
check "logical: !(3 > 5)"        "true"  "$(run -e '!(3 > 5)' | tr -d '[:space:]')"
check "logical: short-circuit avoids 1/0" "false" \
  "$(run -e 'false && (1 / 0 == 0)' | tr -d '[:space:]')"
```

#### CHANGELOG entry (top of `### Added` under `[Unreleased]`)
```markdown
- **Logical operators `&&`, `||`, `!` with short-circuit (P1-008).** `&&`
  (logical-and) and `||` (logical-or) are infix operators that bind looser than
  comparisons and tighter than `if/then/else`; `!` is a prefix logical-not sharing
  the unary slot with `-`. Evaluation short-circuits: `false && (1 / 0 == 0)` →
  `false` and `true || (1 / 0 == 0)` → `true` without ever evaluating the
  division. Operands must be booleans — `1 && true` and `!5` raise `Error[type]`
  (exit 3). `1 < 2 && 2 < 3` is the idiomatic replacement for the unsupported
  comparison chain `1 < 2 < 3`.
```

#### Impact on Existing Tests
None — all additions.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_BareBang_IsUnexpectedCharacter` | breaks | replace with a test that `!` lexes to `TokenKind.Bang` |
| `tests/Calc.Core.Tests/LexerTests.cs` | (new) `Tokenize_LogicalOperator_*`, `Tokenize_BangEquals_StillProducesBangEqual_NotBang`, `Tokenize_SingleAmpOrPipe_*` | add | new cases |
| `tests/Calc.Core.Tests/ParserTests.cs` | (new) `Parse_LogicalInfix_*`, `Parse_Not_*`, precedence/assoc cases | add | new cases |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | (new) `Eval_Logical_*`, short-circuit, type-error cases | add | new cases |
| `tests/Calc.Core.Tests/LogicalIdentityTests.cs` | (new file) FsCheck properties | add | new file |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | corpus rows | regenerate | `python3 scripts/gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | (new) `Cli_Logical_*`, short-circuit, type-error | add | new cases |
| All other existing tests | — | none | — |

## Risks and Edge Cases

- **Risk:** binding-power renumber breaks existing precedence. → **Mitigation:**
  only `Conditional` changes (10 → 6) and it stays the loosest; every existing
  ordering is preserved. Existing `if/then/else` and precedence tests act as the
  regression net.
- **Risk:** `!=` accidentally splits into `Bang` + `=`. → **Mitigation:**
  `TwoCharKind` matches `('!','=')` before `SingleCharKind` ever sees the `!`
  (existing two-char-before-single-char order in `Tokenize`). Regression test
  `Tokenize_BangEquals_StillProducesBangEqual_NotBang`.
- **Edge case:** short-circuit vs right-operand type error
  (`false && 1`, `true || 1`). → **Handling:** short-circuit wins — the right
  operand is never evaluated or type-checked, so these return `false`/`true`. Only
  the *left* operand and the *taken* right operand are type-checked. Documented
  with explicit tests.
- **Edge case:** non-boolean left operand (`1 && true`, `0 || false`, `!5`). →
  **Handling:** `RequireBoolean` / the `Not` arm raise `ErrorKind.Type` at the
  operator span.
- **Edge case:** `!a && b` associativity. → **Handling:** `!` binds at
  `UnaryPrefix (21)`, far tighter than `And (10)`, so `(!a) && b`. Locked by
  `Parse_Not_BindsTighterThanAnd`.
- **Edge case:** division-by-zero / overflow inside a short-circuited branch. →
  **Handling:** never evaluated, so never raised — the defining property of the
  feature, covered by integration + unit tests.
- **Non-risk (NaN, units, empty collections, complex):** out of scope for this
  slice — no vector/matrix/NaN/unit value types are involved; logical operators
  are boolean-only.
- **Boundary:** `Calc.Core` stays I/O-free — all changes are in
  Lexing/Parsing/Ast/Evaluation. No new dependencies. `docs/`, `smoke/`, golden
  TSV, and integration tests live outside `Calc.Core`.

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
dotnet run --project src/Calc.Cli -- -e "true && false"   # => false
dotnet run --project src/Calc.Cli -- -e "1 < 2 && 2 < 3"  # => true
dotnet run --project src/Calc.Cli -- -e "!(3 > 5)"        # => true
```
