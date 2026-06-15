# Implementation Plan: P1-007

## Overview
Adds the equality (`== !=`) and comparison (`< <= > >=`) operators to calc. They lex
as new token kinds, parse at two new (left-associative) precedence rungs below
addition, and evaluate to a `BooleanValue`. Numeric operands compare by `decimal`
value (so `5 == 5.0` is `true`); ordering a boolean — the `(1 < 2) < 3` chaining
case — raises `Error[type]`.

## Task Details
- **ID:** P1-007
- **Title:** Comparison and equality operators (== != < <= > >=)
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-006 | Boolean literals and if/then/else | done |

P1-006 introduced `BooleanValue`, the `true`/`false` literals, and `IfExpr`. This
slice produces booleans from comparisons and feeds them into `if` conditions, which
already accept a `BooleanValue`. No change to `IfExpr` or its evaluation is needed.

## Architecture & Key Decisions

The codebase is a thin vertical pipeline: `Lexer` → `Parser` (Pratt) → `Evaluator`
→ `ValueFormatter`, all in `Calc.Core` (zero I/O). The feature slots cleanly into
each stage by following the exact pattern the six arithmetic operators already use.

Decisions made during planning (open questions resolved with best judgment, per
spec §5, §1467–1474, EBNF §2123–2124):

1. **Two new precedence rungs, both left-associative** (spec §5 levels 6/7). Using
   the existing spaced `BindingPower` scheme (Additive = `(16,17)`), comparison goes
   *below* additive and equality *below* comparison, so both bind looser than all
   arithmetic and tighter than `if/then/else` (Conditional = `10`):
   - `Comparison = (14, 15)` — `< <= > >=`
   - `Equality   = (12, 13)` — `== !=`
   Comparison binds tighter than equality, so `2 < 3 == true` parses as
   `(2 < 3) == true` (behavior bullet 5). Left-assoc (`R = L + 1`) makes `1 < 2 < 3`
   parse as `(1 < 2) < 3` (behavior bullet 4 / spec §1474).

2. **Numeric comparison is by `decimal` value.** Both `==`/`!=` and the ordering
   operators coerce numeric operands (`IntegerValue` or `ScalarValue`) to `decimal`
   and compare. So `5 == 5.0` → `true` (behavior bullet 6) and `IsFloat` is ignored
   for comparison. Record structural `==` is **not** used — `IntegerValue(5)` and
   `ScalarValue(5m)` are different runtime types and would never be record-equal.

3. **Equality requires both operands in the same category.** Both numeric → compare
   by decimal; both boolean → compare `bool`. A boolean-vs-number `==`/`!=` is
   `Error[type]` (the spec gives no coercion rule and type-safety is the house
   style). This keeps `true == 1` an error rather than silently `false`.

4. **Ordering operators reject booleans outright.** `< <= > >=` on any boolean
   operand → `Error[type]` ("a boolean has no ordering"). This is the mechanism that
   makes `1 < 2 < 3` → `(true) < 3` → `Error[type]` (behavior bullet 4, spec §1474).

5. **NaN comparison semantics (spec §1509) are out of scope.** No `NaNValue` type
   exists yet (it lands with CSV import in P1-016). This slice only handles
   `IntegerValue`, `ScalarValue`, and `BooleanValue`. The `NaN == NaN → false` rule
   is deferred and will be added when the type exists.

6. **String comparison (spec §1684) is out of scope** — no `StringValue` yet.

7. **Lexer two-char lookahead.** `==`, `!=`, `<=`, `>=` are two-character operators
   recognised by peeking the next char; `<` and `>` are single-char. `==` must be
   checked *before* the existing single `=` (`Equals`, used by `let`). A bare `!`
   not followed by `=` is **not** part of this slice (logical-not `!` is P1-008), so
   it remains an "unexpected character" parse error — `!=` is the only `!` form
   introduced here.

## Implementation Steps

Steps are ordered by blast radius: AST enum first (additive, breaks nothing), then
lexer (additive token kinds), then parser (new rungs), then evaluator (new
behavior), then surface (formatter is already total; help text + golden corpus).
Each step is RED → GREEN.

---

### Step 1: Extend `BinaryOperator` with the six relational operators
**Rationale:** Pure additive enum change with zero existing call-site impact — the
evaluator's `switch` over `BinaryOperator` only matches the arithmetic members
explicitly and the parser only emits arithmetic ops today, so adding members can
break nothing. Everything downstream references these names, so they must exist
first.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/BinaryOperator.cs` | modify | Add `Eq, Ne, Lt, Le, Gt, Ge` |

#### Current Code
```csharp
    /// <summary>Floored modulo (<c>%</c>): result takes the sign of the divisor.</summary>
    Mod,
}
```

#### New Code
```csharp
    /// <summary>Floored modulo (<c>%</c>): result takes the sign of the divisor.</summary>
    Mod,

    /// <summary>Equality (<c>==</c>): true when both operands are equal.</summary>
    Eq,

    /// <summary>Inequality (<c>!=</c>): true when the operands differ.</summary>
    Ne,

    /// <summary>Less-than (<c>&lt;</c>).</summary>
    Lt,

    /// <summary>Less-than-or-equal (<c>&lt;=</c>).</summary>
    Le,

    /// <summary>Greater-than (<c>&gt;</c>).</summary>
    Gt,

    /// <summary>Greater-than-or-equal (<c>&gt;=</c>).</summary>
    Ge,
}
```

#### Tests to Write FIRST (RED phase)
No dedicated test — this enum extension is exercised by the parser and evaluator
tests in Steps 3–4. (Adding members in isolation has no observable behavior to
assert.)

#### Impact on Existing Tests
- None. The evaluator's `IntegerArithmetic`/`DecimalArithmetic` switches throw
  `InvalidOperationException` on unknown operators, but they are only ever reached
  for `Add/Sub/Mul` (with the early returns for Div/Mod/Pow). The new members never
  flow there because Step 4 returns early for them.

---

### Step 2: Lex the six relational operators
**Rationale:** The parser cannot emit relational nodes until the tokens exist. This
is additive (new `TokenKind` members + new scan logic) and only touches the lexer,
whose only consumers are the parser and the lexer tests.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `EqualEqual, BangEqual, Less, LessEqual, Greater, GreaterEqual` |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Two-char lookahead before single-char dispatch |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | New `[Theory]` cases |

#### Current Code (`Lexer.Tokenize`, the single-char tail)
```csharp
            var singleKind = SingleCharKind(c);
            if (singleKind is null)
            {
                throw new CalcError(
                    ErrorKind.Parse,
                    new SourceSpan(line, column, 1),
                    $"unexpected character '{c}'");
            }

            tokens.Add(new Token(singleKind.Value, c.ToString(), new SourceSpan(line, column, 1), null));
            column++;
            i++;
```

#### New Code
Insert a two-char operator probe *before* the single-char dispatch. It returns the
kind and consumes two columns when the lookahead matches; otherwise falls through.

```csharp
            // Two-character relational/equality operators take priority over their
            // single-char prefixes: '==' before '=' (let assignment), '<=' before
            // '<', '>=' before '>', and '!=' (the only '!' form in this slice).
            var next = i + 1 < _source.Length ? _source[i + 1] : '\0';
            var twoCharKind = TwoCharKind(c, next);
            if (twoCharKind is not null)
            {
                var lexeme = _source.Substring(i, 2);
                tokens.Add(new Token(twoCharKind.Value, lexeme, new SourceSpan(line, column, 2), null));
                column += 2;
                i += 2;
                continue;
            }

            var singleKind = SingleCharKind(c);
            // ... unchanged ...
```

New helper (`'!'` only matches when followed by `'='`; a bare `'!'` falls through
to `SingleCharKind`, which returns null → "unexpected character", correct for this
slice):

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

Extend `SingleCharKind` with `<` and `>`:
```csharp
        '<' => TokenKind.Less,
        '>' => TokenKind.Greater,
```

`TokenKind` gains:
```csharp
    /// <summary>The <c>==</c> equality operator.</summary>
    EqualEqual,
    /// <summary>The <c>!=</c> inequality operator.</summary>
    BangEqual,
    /// <summary>The <c>&lt;</c> less-than operator.</summary>
    Less,
    /// <summary>The <c>&lt;=</c> less-than-or-equal operator.</summary>
    LessEqual,
    /// <summary>The <c>&gt;</c> greater-than operator.</summary>
    Greater,
    /// <summary>The <c>&gt;=</c> greater-than-or-equal operator.</summary>
    GreaterEqual,
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("==", TokenKind.EqualEqual)]
[InlineData("!=", TokenKind.BangEqual)]
[InlineData("<", TokenKind.Less)]
[InlineData("<=", TokenKind.LessEqual)]
[InlineData(">", TokenKind.Greater)]
[InlineData(">=", TokenKind.GreaterEqual)]
public void Tokenize_RelationalOperator_ProducesExpectedKind(string src, TokenKind kind)
{
    var tokens = new Lexer(src).Tokenize();
    Assert.Equal(kind, tokens[0].Kind);
    Assert.Equal(src, tokens[0].Lexeme);
    Assert.Equal(2, tokens.Count); // operator + Eof
}

[Fact]
public void Tokenize_SingleEquals_StillProducesEqualsForLet()
{
    // Regression: '==' must not swallow the single '=' used by `let x = 5`.
    var tokens = new Lexer("x = 5").Tokenize();
    Assert.Equal(TokenKind.Equals, tokens[1].Kind);
}

[Fact]
public void Tokenize_EqualEquals_HasLengthTwoAndCorrectColumn()
{
    var tokens = new Lexer("2 == 2").Tokenize();
    Assert.Equal(TokenKind.EqualEqual, tokens[1].Kind);
    Assert.Equal(3, tokens[1].Span.Column);
    Assert.Equal(2, tokens[1].Span.Length);
}

[Fact]
public void Tokenize_BareBang_IsUnexpectedCharacter()
{
    // Logical-not '!' arrives in P1-008; a lone '!' is still a parse error here.
    var error = Assert.Throws<CalcError>(() => new Lexer("!5").Tokenize());
    Assert.Equal(ErrorKind.Parse, error.Kind);
}
```

#### Impact on Existing Tests
- None. `Tokenize_Operator_ProducesExpectedKind` and the `let` lexer tests keep
  passing — `=` alone still lexes as `Equals` because `==` only matches with a
  following `=`.

---

### Step 3: Parse the relational operators at the two new rungs
**Rationale:** With tokens and the AST enum present, the parser can fold relational
infixes. The change is confined to `BindingPower` (new constants) and the
`PeekInfix` table in `Parser`, both small and well-isolated. Parsing must work
before the evaluator can be tested end-to-end.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/BindingPower.cs` | modify | Add `Comparison = (14,15)`, `Equality = (12,13)` |
| `src/Calc.Core/Parsing/Parser.cs` | modify | Six new arms in `PeekInfix` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Precedence/associativity tests |

#### Current Code (`BindingPower`, additive rung)
```csharp
    /// <summary><c>+</c> and <c>-</c> (left-associative).</summary>
    public static readonly (int L, int R) Additive = (16, 17);
```

#### New Code (insert below `Additive`)
```csharp
    /// <summary><c>+</c> and <c>-</c> (left-associative).</summary>
    public static readonly (int L, int R) Additive = (16, 17);

    /// <summary>
    /// <c>&lt; &lt;= &gt; &gt;=</c> (left-associative, spec §5 level 7). Looser than
    /// additive and tighter than equality, so <c>2 &lt; 3 == true</c> parses as
    /// <c>(2 &lt; 3) == true</c>. Left-assoc (<c>R = L + 1</c>) makes
    /// <c>1 &lt; 2 &lt; 3</c> parse as <c>(1 &lt; 2) &lt; 3</c> — the chaining type
    /// error documented in spec §1474.
    /// </summary>
    public static readonly (int L, int R) Comparison = (14, 15);

    /// <summary>
    /// <c>== !=</c> (left-associative, spec §5 level 7 equality tier). Loosest of the
    /// operators in this slice, still tighter than <c>if/then/else</c> (Conditional),
    /// so a comparison can feed an <c>if</c> condition directly.
    /// </summary>
    public static readonly (int L, int R) Equality = (12, 13);
```

#### Current Code (`Parser.PeekInfix`)
```csharp
        TokenKind.Caret => (BindingPower.Power.L, BindingPower.Power.R, BinaryOperator.Pow),
        _ => null,
    };
```

#### New Code
```csharp
        TokenKind.Caret => (BindingPower.Power.L, BindingPower.Power.R, BinaryOperator.Pow),
        TokenKind.Less => (BindingPower.Comparison.L, BindingPower.Comparison.R, BinaryOperator.Lt),
        TokenKind.LessEqual => (BindingPower.Comparison.L, BindingPower.Comparison.R, BinaryOperator.Le),
        TokenKind.Greater => (BindingPower.Comparison.L, BindingPower.Comparison.R, BinaryOperator.Gt),
        TokenKind.GreaterEqual => (BindingPower.Comparison.L, BindingPower.Comparison.R, BinaryOperator.Ge),
        TokenKind.EqualEqual => (BindingPower.Equality.L, BindingPower.Equality.R, BinaryOperator.Eq),
        TokenKind.BangEqual => (BindingPower.Equality.L, BindingPower.Equality.R, BinaryOperator.Ne),
        _ => null,
    };
```

No change to `CanStartArgument`: a relational operator never begins a function
argument, so `f < 3`-style inputs (none in this slice) are unaffected, and
`abs -42 < 0` would fold the `<` at the infix loop as expected.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("3 < 5", BinaryOperator.Lt)]
[InlineData("5 <= 5", BinaryOperator.Le)]
[InlineData("5 > 3", BinaryOperator.Gt)]
[InlineData("5 >= 6", BinaryOperator.Ge)]
[InlineData("2 == 2", BinaryOperator.Eq)]
[InlineData("2 != 3", BinaryOperator.Ne)]
public void Parse_RelationalOperator_ProducesBinaryOp(string src, BinaryOperator op)
{
    var bin = Assert.IsType<BinaryOp>(Parse(src));
    Assert.Equal(op, bin.Op);
}

[Fact]
public void Parse_Comparison_BindsLooserThanAddition()
{
    // "1 + 2 < 4" => (1 + 2) < 4
    var bin = Assert.IsType<BinaryOp>(Parse("1 + 2 < 4"));
    Assert.Equal(BinaryOperator.Lt, bin.Op);
    var left = Assert.IsType<BinaryOp>(bin.Left);
    Assert.Equal(BinaryOperator.Add, left.Op);
}

[Fact]
public void Parse_Equality_BindsLooserThanComparison()
{
    // "2 < 3 == true" => (2 < 3) == true
    var bin = Assert.IsType<BinaryOp>(Parse("2 < 3 == true"));
    Assert.Equal(BinaryOperator.Eq, bin.Op);
    var left = Assert.IsType<BinaryOp>(bin.Left);
    Assert.Equal(BinaryOperator.Lt, left.Op);
    Assert.IsType<BooleanLiteral>(bin.Right);
}

[Fact]
public void Parse_ChainedComparison_IsLeftAssociative()
{
    // "1 < 2 < 3" => (1 < 2) < 3  (spec §1474 — produces a type error at eval time)
    var bin = Assert.IsType<BinaryOp>(Parse("1 < 2 < 3"));
    Assert.Equal(BinaryOperator.Lt, bin.Op);
    var left = Assert.IsType<BinaryOp>(bin.Left);
    Assert.Equal(BinaryOperator.Lt, left.Op);
    AssertInteger(3, bin.Right);
}

[Fact]
public void Parse_ComparisonInsideIfCondition_ParsesAsCondition()
{
    // "if 3 < 5 then 1 else 0" => condition is (3 < 5)
    var ife = Assert.IsType<IfExpr>(Parse("if 3 < 5 then 1 else 0"));
    var cond = Assert.IsType<BinaryOp>(ife.Condition);
    Assert.Equal(BinaryOperator.Lt, cond.Op);
}
```

#### Impact on Existing Tests
- None. `PeekInfix` previously returned `null` for `<`, `>`, `==`, etc.; now it
  returns a rung. No existing test feeds those tokens. All arithmetic precedence
  tests are unaffected because the new rungs are looser than additive.

---

### Step 4: Evaluate relational operators to `BooleanValue`
**Rationale:** The terminal step that produces observable behavior. It adds a
dedicated relational branch to `EvaluateBinary` that returns early (like Div/Mod/Pow
do) before the arithmetic paths, so booleans and numbers are routed correctly and
never reach `ToDecimalOperand` for arithmetic.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Relational branch + `CompareValues` helper |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Result + type-error tests |

#### Current Code (top of `EvaluateBinary`, after operands are evaluated)
```csharp
    private CalcValue EvaluateBinary(BinaryOp node, Environment env)
    {
        var left = Evaluate(node.Left, env);
        var right = Evaluate(node.Right, env);

        // Division is never integer division: it always yields a decimal scalar.
        if (node.Op == BinaryOperator.Div)
        {
```

#### New Code (insert the relational branch immediately after the two `Evaluate`
calls, before the Div branch)
```csharp
    private CalcValue EvaluateBinary(BinaryOp node, Environment env)
    {
        var left = Evaluate(node.Left, env);
        var right = Evaluate(node.Right, env);

        // Relational operators yield a boolean and short-circuit the arithmetic
        // paths below. Equality (==/!=) compares numbers by value and booleans by
        // value; ordering (< <= > >=) is numbers-only. Type mismatches raise
        // ErrorKind.Type — this is what turns the chained `(1 < 2) < 3` into the
        // documented comparison-chaining error (spec §1474).
        if (node.Op is BinaryOperator.Eq or BinaryOperator.Ne
            or BinaryOperator.Lt or BinaryOperator.Le
            or BinaryOperator.Gt or BinaryOperator.Ge)
        {
            return EvaluateRelational(node.Op, left, right, node.OperatorSpan);
        }

        // Division is never integer division: it always yields a decimal scalar.
        if (node.Op == BinaryOperator.Div)
        {
```

New methods (placed near `ToDecimalOperand`):
```csharp
    // Evaluate a relational operator to a BooleanValue. Equality (==/!=) is defined
    // for two numbers (compared by decimal value, so 5 == 5.0 is true) and for two
    // booleans; a number-vs-boolean equality is a type error. Ordering
    // (< <= > >=) is numbers-only — any boolean operand is a type error, which is
    // exactly how `(1 < 2) < 3` fails (spec §1474).
    private static CalcValue EvaluateRelational(
        BinaryOperator op, CalcValue left, CalcValue right, SourceSpan operatorSpan)
    {
        // Equality is the only relation defined over booleans.
        if (op is BinaryOperator.Eq or BinaryOperator.Ne)
        {
            if (left is BooleanValue lb && right is BooleanValue rb)
            {
                var equal = lb.Value == rb.Value;
                return new BooleanValue(op == BinaryOperator.Eq ? equal : !equal);
            }

            if (left is BooleanValue || right is BooleanValue)
            {
                throw new CalcError(
                    ErrorKind.Type,
                    operatorSpan,
                    "cannot compare a boolean to a number",
                    hint: "== and != require both operands to be numbers or both booleans");
            }

            var numericEqual = ToComparable(left, operatorSpan) == ToComparable(right, operatorSpan);
            return new BooleanValue(op == BinaryOperator.Eq ? numericEqual : !numericEqual);
        }

        // Ordering operators are numbers-only. A boolean operand here is the
        // chained-comparison type error (spec §1474): `(1 < 2) < 3` reaches this
        // with a boolean left operand.
        var a = ToComparable(left, operatorSpan);
        var b = ToComparable(right, operatorSpan);
        var result = op switch
        {
            BinaryOperator.Lt => a < b,
            BinaryOperator.Le => a <= b,
            BinaryOperator.Gt => a > b,
            BinaryOperator.Ge => a >= b,
            _ => throw new InvalidOperationException($"non-relational operator {op}"),
        };
        return new BooleanValue(result);
    }

    // Coerce a numeric operand to decimal for comparison. A boolean operand has no
    // ordering and raises a type error anchored at the operator — this is the
    // chained-comparison failure (spec §1474). Any other variant is an
    // impossible-state programmer bug.
    private static decimal ToComparable(CalcValue value, SourceSpan operatorSpan) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        BooleanValue => throw new CalcError(
            ErrorKind.Type,
            operatorSpan,
            "a boolean has no ordering",
            hint: "comparison chaining is unsupported; use `a < b && b < c` instead"),
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };
```

#### Tests to Write FIRST (RED phase)
```csharp
// P1-007: comparison and equality evaluator tests

[Theory]
[InlineData("3 < 5", true)]
[InlineData("5 <= 5", true)]
[InlineData("5 > 3", true)]
[InlineData("5 >= 6", false)]
[InlineData("2 == 2", true)]
[InlineData("2 != 3", true)]
[InlineData("2 == 3", false)]
[InlineData("3 < 3", false)]
public void Eval_Relational_ReturnsBoolean(string src, bool expected)
{
    var value = Assert.IsType<BooleanValue>(Evaluate(src));
    Assert.Equal(expected, value.Value);
}

[Fact]
public void Eval_IntegerFloatEquality_ComparesByValue()
{
    // 5 == 5.0 — an IntegerValue and a (float) ScalarValue compare equal by value.
    var value = Assert.IsType<BooleanValue>(Evaluate("5 == 5.0"));
    Assert.True(value.Value);
}

[Fact]
public void Eval_BooleanEquality_ComparesByValue()
{
    // "2 < 3 == true" => (2 < 3) == true => true == true => true
    var value = Assert.IsType<BooleanValue>(Evaluate("2 < 3 == true"));
    Assert.True(value.Value);
}

[Fact]
public void Eval_ChainedComparison_ThrowsType()
{
    // "1 < 2 < 3" => (1 < 2) < 3 => (true) < 3 => Error[type] (spec §1474)
    var error = Assert.Throws<CalcError>(() => Evaluate("1 < 2 < 3"));
    Assert.Equal(ErrorKind.Type, error.Kind);
}

[Fact]
public void Eval_BooleanVsNumberEquality_ThrowsType()
{
    // true == 1 — mixed boolean/number equality is a type error.
    var error = Assert.Throws<CalcError>(() => Evaluate("true == 1"));
    Assert.Equal(ErrorKind.Type, error.Kind);
}

[Theory]
[InlineData("if 3 < 5 then 1 else 0", 1L)]
[InlineData("if 5 < 3 then 1 else 0", 0L)]
public void Eval_ComparisonFeedsIfCondition(string src, long expected)
{
    var value = Assert.IsType<IntegerValue>(Evaluate(src));
    Assert.Equal(expected, value.Value);
}
```

#### Impact on Existing Tests
- None. `EvaluateBinary`'s arithmetic switches are unreachable for the relational
  operators because of the early return. Existing arithmetic, if/then/else, and
  boolean-literal tests are untouched. The `Eval_ArithmeticOnBoolean_ThrowsType`
  tests (`true + 1`, etc.) still hit `ToDecimalOperand` as before.

---

### Step 5: Surface — help text + golden corpus
**Rationale:** Completeness contract: the feature must be discoverable in `--help`
and locked by golden examples. Lowest blast radius last; no code-path change.
`ValueFormatter` already renders `BooleanValue` (`"true"`/`"false"`) totally, so no
formatter change is needed.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Move staged comparison examples into a `calc` fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `src/Calc.Cli/Program.cs` | modify | One help-text line advertising comparison operators |

#### Current Code (`docs/golden/examples.md`, the staged plain fence)
```text
3 < 5          #=> true     # comparison — booleans_logic (P1-007)
3 == 3         #=> true     # comparison — booleans_logic (P1-007)
2 + 2 == 5     #=> false    # comparison — booleans_logic (P1-007)
true && false  #=> false    # boolean logic — booleans_logic (P1-008)
!false         #=> true     # boolean logic — booleans_logic (P1-008)
```

#### New Code
Add a new scanned section for the comparison examples this slice lands, and leave
the P1-008 logic examples in the plain (unscanned) fence:

````markdown
## Comparison and equality operators (spec §5, §1467) — P1-007

```calc
3 < 5          #=> true
5 <= 5         #=> true
5 > 3          #=> true
5 >= 6         #=> false
2 == 2         #=> true
2 != 3         #=> true
2 + 2 == 5     #=> false
5 == 5.0       #=> true
2 < 3 == true  #=> true
if 3 < 5 then 1 else 0 #=> 1
```

## Not yet evaluable (land in later slices)
...
```text
true && false  #=> false    # boolean logic — booleans_logic (P1-008)
!false         #=> true     # boolean logic — booleans_logic (P1-008)
```
````

Note: the chaining example `1 < 2 < 3 → Error[type]` is **not** added to the golden
corpus — golden cases assert formatted stdout, and the chaining case is an error
(stderr + exit 3). It is covered by the evaluator unit test (Step 4) and the
integration test (Step 6) instead.

Then regenerate the corpus:
```bash
python3 scripts/gen-golden.py
```

#### Current Code (`Program.cs`, help text)
```csharp
    Constants:  pi  tau  e  phi
    Functions:  sqrt  cbrt  abs  sign  floor  ceil
    (Function application: f x  or  f(x) — binds tighter than operators)
```

#### New Code
```csharp
    Comparisons: ==  !=  <  <=  >  >=  (yield true/false; feed an 'if' condition)
    Constants:  pi  tau  e  phi
    Functions:  sqrt  cbrt  abs  sign  floor  ceil
    (Function application: f x  or  f(x) — binds tighter than operators)
```

And add an example line to the `Examples:` block:
```csharp
      calc -e "3 < 5"                 # prints true (comparison operator)
```

#### Tests to Write FIRST (RED phase)
The golden corpus regeneration *is* the RED step — the new `calc`-fence lines become
`[MemberData]` golden tests that fail until Steps 1–4 land. No new hand-written
golden test code (the harness is generic). A help-text assertion is optional; the
existing `Cli_Help_AdvertisesEFlag` test already guards `--help` exit 0.

#### Impact on Existing Tests
- `gen-golden.py --check` (pre-push + CI gate) will now require the regenerated
  TSV to be committed. The plan regenerates it in this step.
- No existing golden case changes value.

---

### Step 6: Integration tests (real binary)
**Rationale:** Completeness contract requires at least one test that exercises the
real binary, including the sad path. Covers the observable commands and the chaining
type error / exit code 3.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Comparison results + chaining error |

#### Tests to Write FIRST (RED phase)
```csharp
// P1-007: comparison and equality integration tests

[Theory]
[InlineData("3 < 5", "true")]
[InlineData("5 <= 5", "true")]
[InlineData("5 > 3", "true")]
[InlineData("5 >= 6", "false")]
[InlineData("2 == 2", "true")]
[InlineData("2 != 3", "true")]
[InlineData("5 == 5.0", "true")]
[InlineData("2 < 3 == true", "true")]
[InlineData("if 3 < 5 then 1 else 0", "1")]
public void Cli_Comparison_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_ChainedComparison_WritesTypeErrorExit3()
{
    // "1 < 2 < 3" => (1 < 2) < 3 => Error[type], exit 3 (spec §1474, observable bullet 3).
    var result = RunCli("-e", "1 < 2 < 3");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[type]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- None. New test methods only.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | new relational + `=`-regression cases | new | add |
| `tests/Calc.Core.Tests/ParserTests.cs` | new precedence/associativity cases | new | add |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new relational + type-error cases | new | add |
| `tests/Calc.Integration.Tests/CliTests.cs` | new comparison + chaining-error cases | new | add |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated corpus | regen | `gen-golden.py` |
| — | any existing test | none | — |

No existing test changes value or breaks. Every change is additive.

## Risks and Edge Cases
- **Risk:** `==` swallows the single `=` used by `let`. → **Mitigation:** the
  two-char probe only matches `==` when the next char is also `=`; `x = 5` keeps a
  lone `=` → `Equals`. Explicit regression test in Step 2.
- **Risk:** A bare `!` (intended for P1-008 logical-not) accidentally lexes. →
  **Mitigation:** `TwoCharKind` matches `!` only as `!=`; a lone `!` falls through to
  `SingleCharKind` → null → "unexpected character" parse error. Tested in Step 2.
- **Edge case:** integer-vs-float equality `5 == 5.0`. → **Handling:** both coerce to
  `decimal` via `ToComparable`; record equality is never used (different runtime
  types). `decimal` equality is exact (no float epsilon issues), so `5m == 5.0m` is
  `true`.
- **Edge case:** chained comparison `1 < 2 < 3`. → **Handling:** parses left-assoc to
  `(1 < 2) < 3`; the outer `<` calls `ToComparable` on a `BooleanValue` → `Error[type]`.
  Matches spec §1474 and observable bullet 3 (exit 3).
- **Edge case:** boolean equality from a folded comparison `2 < 3 == true`. →
  **Handling:** `(2 < 3)` → `BooleanValue(true)`; `true == true` handled by the
  boolean-vs-boolean branch → `true`.
- **Edge case:** mixed `true == 1`. → **Handling:** one operand boolean, one numeric →
  `Error[type]` (no silent coercion). Tested in Step 4.
- **Out of scope (documented):** NaN comparison semantics (spec §1509) and string
  comparison (spec §1684) — the `NaNValue`/`StringValue` types do not exist yet
  (P1-016 / later). Unit-aware comparison (spec §1469) is P2. These are deferred, not
  forgotten.
- **Precision/overflow:** comparison never overflows (no arithmetic on the operands,
  just a `decimal` relational compare), so the overflow paths are untouched.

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
dotnet run --project src/Calc.Cli -- -e "3 < 5"        # prints: true
dotnet run --project src/Calc.Cli -- -e "2 == 2"       # prints: true
dotnet run --project src/Calc.Cli -- -e "1 < 2 < 3"    # Error[type] on stderr, exit 3
echo "exit: $?"
```

Authoritative gate before `/verify`:
```bash
./scripts/ci-local.sh
```
