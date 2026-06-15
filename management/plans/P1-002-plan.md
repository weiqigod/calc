# Implementation Plan: P1-002

## Overview

Extend the arithmetic slice with three operators: right-associative power (`^`),
floored modulo (`%`, sharing the multiplicative precedence level), and prefix
unary minus (`-`), wired all the way through lexer → parser → evaluator → CLI so
`calc -e "2 ^ 3 ^ 2"` prints `512`, `calc -e "-2^2"` prints `-4`, and
`calc -e "-7 % 3"` prints `2`. The sad path (`5 % 0` → `Error[division-by-zero]`,
exit 3) ships with the happy path.

## Task Details

- **ID:** P1-002
- **Title:** Power (right-assoc), floored modulo, unary minus, full arithmetic precedence
- **Phase:** P1: Core Calculator
- **Priority:** 1
- **Complexity:** medium
- **Estimated effort:** 3–6 hours

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-001 | Solution scaffold + additive/multiplicative arithmetic via `calc -e` | done |

P1-001 is verified and merged (recorded in `management/backlog.yaml` `completed`),
so all prerequisites are satisfied.

## Authoritative Facts (verified against spec/design)

These pin the behaviour; deviating breaks behavior-locked tests.

- **Precedence** (spec §5, tightest→loosest): `^` (level 4, **right**-assoc) binds
  tighter than unary minus, which binds tighter than `* / %` (level 5, left-assoc),
  which bind tighter than `+ -` (level 6). So `-2^2 = -(2^2) = -4`, `(-2)^2 = 4`.
- **Binding powers** (`calc-engineering-design.md` §4.2): `Multiplication = (18, 18)`
  for `* / %`; `Unary = 20` (prefix recursion floor); `Power = (22, 21)` right-assoc.
  These slot cleanly above the existing `Additive = (16, 17)` /
  `Multiplicative = (18, 19)` rungs in `BindingPower.cs` (already spaced for this).
  The existing left-assoc convention uses `R = L + 1`; I keep that — so
  `Multiplicative` stays `(18, 19)` (reused verbatim for `%`), `Power = (22, 21)`
  (right-assoc: `R < L`), and unary prefix recurses on a single floor `Unary = 21`
  so that a following `^` (L=22 ≥ 21) still binds before the negation applies.
  *(Rationale for `Unary = 21` not `20`: with `R = L + 1` spacing the existing
  multiplicative `R` is already 19; unary must sit strictly above multiplicative
  and strictly below power's left bp (22) yet at-or-below power's right bp (21) so
  that `-2^2` parses as `-(2^2)`. `21` satisfies `^.L (22) ≥ 21`, so `^` binds
  inside the unary operand. Any value in `[20, 21]` works; `21` is chosen to read
  as "just below power".)*
- **Floored modulo** (spec §5; engineering §14.6): `a % b = a - floor(a/b) * b`,
  result takes the **sign of the divisor**. C#'s built-in `%` is truncated
  remainder and does **not** match — a custom implementation is required.
  Golden: `7 % 3 = 1`, `-7 % 3 = 2`, `7 % -3 = -2`, `-7 % -3 = -1`. `% 0` is an error.
- **Power** (spec §5/§12): `2 ^ 3 ^ 2 = 512` (right-assoc), `0 ^ 0 = 1`,
  `5 ^ -1 = 0.2` (negative exponent → float). In this slice the lexer produces only
  integer literals (no `.`, no fractional exponents), so **both operands are always
  integers**. Therefore: non-negative integer exponent → exact `decimal` value via
  repeated multiplication, kept integer-typed when it fits `long`; negative integer
  exponent → reciprocal `1 / base^|exp|` → a **float** `ScalarValue(IsFloat: true)`.
  `Math.Pow` is rejected (it is `double` — violates the decimal-first rule and would
  make `2^3^2` imprecise at scale).
- **Division-by-zero error** (spec §12): anchored at the **operator** span with kind
  `ErrorKind.DivisionByZero` and the same hint string the existing `/` path uses
  (`"check that the divisor is non-zero"`), so the formatter/exit-code mapping
  (exit 3) is reused unchanged.
- **Numeric promotion / overflow** (spec §12): integer `^`/`%` results that overflow
  `long` promote to `ScalarValue` (integer-origin, prints bare), consistent with the
  existing `+ - *` overflow fallback.
- **Calc.Core boundary** (CLAUDE.md): zero I/O. All changes are in `Calc.Core`
  (AST, lexer, parser, evaluator) plus golden/integration docs; the CLI needs **no
  code change** — `Program.cs` already maps non-parse `CalcError` to exit 3 and
  prints `Interpreter` output.

## Implementation Steps

Ordered by blast radius, smallest first: AST/enum additions (no behaviour change) →
lexer tokens → parser wiring → evaluator semantics → integration/golden. Each step
is RED→GREEN→REFACTOR.

---

### Step 1: Extend the AST (operators + unary node)

**Rationale:** Pure additions with the smallest blast radius — new enum members and
a new record. Nothing references them yet, so existing tests stay green. The
evaluator's exhaustive `switch` will then force every later step to handle them.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/BinaryOperator.cs` | modify | add `Pow`, `Mod` members |
| `src/Calc.Core/Ast/UnaryOperator.cs` | create | new enum with `Negate` |
| `src/Calc.Core/Ast/UnaryOp.cs` | create | new `UnaryOp` AST record |

#### Current Code (`BinaryOperator.cs`)
```csharp
    /// <summary>Division (<c>/</c>).</summary>
    Div,
}
```

#### New Code (`BinaryOperator.cs`)
```csharp
    /// <summary>Division (<c>/</c>).</summary>
    Div,

    /// <summary>Exponentiation (<c>^</c>, right-associative).</summary>
    Pow,

    /// <summary>Floored modulo (<c>%</c>): result takes the sign of the divisor.</summary>
    Mod,
}
```

#### New Code (`UnaryOperator.cs`)
```csharp
namespace Calc.Core.Ast;

/// <summary>The prefix (unary) operators supported in this slice.</summary>
public enum UnaryOperator
{
    /// <summary>Arithmetic negation (prefix <c>-</c>).</summary>
    Negate,
}
```

#### New Code (`UnaryOp.cs`)
```csharp
namespace Calc.Core.Ast;

/// <summary>A unary (prefix) operation applied to one sub-expression.</summary>
/// <param name="Op">The prefix operator.</param>
/// <param name="Operand">The operand expression.</param>
/// <param name="OperatorSpan">
/// The source span of the operator token, for anchoring operator-level errors
/// (the node's own <see cref="Expr.Span"/> covers the whole sub-expression).
/// </param>
public sealed record UnaryOp(UnaryOperator Op, Expr Operand, SourceSpan OperatorSpan) : Expr;
```

#### Tests to Write FIRST (RED phase)
No dedicated unit test for the enum/record itself; coverage comes through the
parser and evaluator steps. (If a smoke check is wanted, an AST-shape assertion is
folded into Step 3's `ParserTests`.)

#### Impact on Existing Tests
- None. Additive changes only.

---

### Step 2: Lex `^` and `%`

**Rationale:** The parser cannot see operators the lexer doesn't emit. Tokens are
leaf additions with a localized blast radius (one `switch` arm each plus two enum
members), verifiable in isolation before any parsing changes.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | add `Caret`, `Percent` |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | map `^` → `Caret`, `%` → `Percent` in `SingleCharKind` |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | add `^`/`%` to the operator theory |

#### Current Code (`Lexer.cs` `SingleCharKind`)
```csharp
        '/' => TokenKind.Slash,
        '(' => TokenKind.LParen,
        ')' => TokenKind.RParen,
        _ => null,
```

#### New Code (`Lexer.cs` `SingleCharKind`)
```csharp
        '/' => TokenKind.Slash,
        '^' => TokenKind.Caret,
        '%' => TokenKind.Percent,
        '(' => TokenKind.LParen,
        ')' => TokenKind.RParen,
        _ => null,
```

#### Current Code (`TokenKind.cs`)
```csharp
    /// <summary>The <c>/</c> operator.</summary>
    Slash,

    /// <summary>The opening parenthesis <c>(</c>.</summary>
    LParen,
```

#### New Code (`TokenKind.cs`)
```csharp
    /// <summary>The <c>/</c> operator.</summary>
    Slash,

    /// <summary>The <c>^</c> (power) operator.</summary>
    Caret,

    /// <summary>The <c>%</c> (modulo) operator.</summary>
    Percent,

    /// <summary>The opening parenthesis <c>(</c>.</summary>
    LParen,
```

#### Tests to Write FIRST (RED phase)
```csharp
// Add to the existing Tokenize_Operator_ProducesExpectedKind theory:
[InlineData("^", TokenKind.Caret)]
[InlineData("%", TokenKind.Percent)]
```

#### Impact on Existing Tests
- None break. The existing operator theory is extended with two rows.

---

### Step 3: Parse `^` (right-assoc), `%` (multiplicative), and prefix unary `-`

**Rationale:** With tokens available, wire precedence. This is the keystone: the
binding-power table and prefix parselet are what make `-2^2 = -4` and `2^3^2 = 512`
parse correctly. Done before the evaluator so AST shape is locked by tests first.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/BindingPower.cs` | modify | add `Power = (22, 21)` and `UnaryPrefix = 21` |
| `src/Calc.Core/Parsing/Parser.cs` | modify | prefix `-` parselet in `ParsePrefix`; `^`/`%` in `PeekInfix` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | add power/modulo/unary AST-shape tests |

#### Current Code (`BindingPower.cs`)
```csharp
    /// <summary><c>+</c> and <c>-</c> (left-associative).</summary>
    public static readonly (int L, int R) Additive = (16, 17);

    /// <summary><c>*</c> and <c>/</c> (left-associative, binds tighter than additive).</summary>
    public static readonly (int L, int R) Multiplicative = (18, 19);
}
```

#### New Code (`BindingPower.cs`)
```csharp
    /// <summary><c>+</c> and <c>-</c> (left-associative).</summary>
    public static readonly (int L, int R) Additive = (16, 17);

    /// <summary><c>* / %</c> (left-associative, binds tighter than additive).</summary>
    public static readonly (int L, int R) Multiplicative = (18, 19);

    /// <summary>
    /// Prefix unary <c>-</c>. A single binding power used as the recursion floor for
    /// the operand. Sits above multiplicative and just below power's right binding
    /// power, so a trailing <c>^</c> binds before negation (<c>-2^2</c> is
    /// <c>-(2^2)</c>, spec §5).
    /// </summary>
    public const int UnaryPrefix = 21;

    /// <summary>
    /// <c>^</c> (power, right-associative, binds tightest of the arithmetic
    /// operators). Right-associativity is encoded as <c>R &lt; L</c>: recursing on
    /// <c>R = 21</c> lets a following <c>^</c> (<c>L = 22 ≥ 21</c>) bind, so
    /// <c>2 ^ 3 ^ 2</c> parses as <c>2 ^ (3 ^ 2)</c>.
    /// </summary>
    public static readonly (int L, int R) Power = (22, 21);
}
```

#### Current Code (`Parser.cs` `ParsePrefix`, the relevant arms)
```csharp
    private Expr ParsePrefix()
    {
        var token = Current;
        switch (token.Kind)
        {
            case TokenKind.Integer:
                Advance();
                // ... number literal ...

            case TokenKind.LParen:
                Advance();
                var inner = ParseExpr(0);
                Expect(TokenKind.RParen, "expected ')'");
                return inner;

            default:
                // ... parse error ...
        }
    }
```

#### New Code (`Parser.cs` `ParsePrefix` — add a `Minus` arm)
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
*(`SpanOf` is overloaded — see helper note below — to cover from the operator
column to the end of the operand. `--2` and `- 3 + 4` fall out naturally: the
operand of the first `-` is itself a prefix expression / the `^`-then-`+` chain.)*

#### Current Code (`Parser.cs` `PeekInfix`)
```csharp
    private (int L, int R, BinaryOperator Op)? PeekInfix() => Current.Kind switch
    {
        TokenKind.Plus => (BindingPower.Additive.L, BindingPower.Additive.R, BinaryOperator.Add),
        TokenKind.Minus => (BindingPower.Additive.L, BindingPower.Additive.R, BinaryOperator.Sub),
        TokenKind.Star => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.Mul),
        TokenKind.Slash => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.Div),
        _ => null,
    };
```

#### New Code (`Parser.cs` `PeekInfix`)
```csharp
    private (int L, int R, BinaryOperator Op)? PeekInfix() => Current.Kind switch
    {
        TokenKind.Plus => (BindingPower.Additive.L, BindingPower.Additive.R, BinaryOperator.Add),
        TokenKind.Minus => (BindingPower.Additive.L, BindingPower.Additive.R, BinaryOperator.Sub),
        TokenKind.Star => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.Mul),
        TokenKind.Slash => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.Div),
        TokenKind.Percent => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.Mod),
        TokenKind.Caret => (BindingPower.Power.L, BindingPower.Power.R, BinaryOperator.Pow),
        _ => null,
    };
```

#### Helper change (`Parser.cs` `SpanOf`)
Add an overload (or a small `SpanFrom`) that spans from an operator's span to an
operand's end, mirroring the existing left-to-right `SpanOf(Expr, Expr)`:
```csharp
// From an operator token's span to the end of its operand (prefix nodes).
private static SourceSpan SpanOf(SourceSpan start, Expr operand)
{
    var end = operand.Span;
    var length = end.Column + end.Length - start.Column;
    return new SourceSpan(start.Line, start.Column, length, start.FileName);
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Parse_Power_RightAssociative()
{
    // "2 ^ 3 ^ 2" => 2 Pow (3 Pow 2)
    var bin = Assert.IsType<BinaryOp>(Parse("2 ^ 3 ^ 2"));
    Assert.Equal(BinaryOperator.Pow, bin.Op);
    AssertInteger(2, bin.Left);
    var right = Assert.IsType<BinaryOp>(bin.Right);
    Assert.Equal(BinaryOperator.Pow, right.Op);
    AssertInteger(3, right.Left);
    AssertInteger(2, right.Right);
}

[Fact]
public void Parse_UnaryMinus_BindsLooserThanPower()
{
    // "-2^2" => Negate(2 Pow 2)
    var un = Assert.IsType<UnaryOp>(Parse("-2^2"));
    Assert.Equal(UnaryOperator.Negate, un.Op);
    var pow = Assert.IsType<BinaryOp>(un.Operand);
    Assert.Equal(BinaryOperator.Pow, pow.Op);
}

[Fact]
public void Parse_ParenNegateThenPower_NegatesFirst()
{
    // "(-2)^2" => (Negate 2) Pow 2
    var bin = Assert.IsType<BinaryOp>(Parse("(-2)^2"));
    Assert.Equal(BinaryOperator.Pow, bin.Op);
    Assert.IsType<UnaryOp>(bin.Left);
}

[Fact]
public void Parse_Modulo_SharesMultiplicativeLevelLeftAssoc()
{
    // "2 * 3 % 4" => (2 Mul 3) Mod 4
    var bin = Assert.IsType<BinaryOp>(Parse("2 * 3 % 4"));
    Assert.Equal(BinaryOperator.Mod, bin.Op);
    var left = Assert.IsType<BinaryOp>(bin.Left);
    Assert.Equal(BinaryOperator.Mul, left.Op);
}

[Fact]
public void Parse_DoubleUnaryMinus_Nests()
{
    // "--2" => Negate(Negate 2)
    var outer = Assert.IsType<UnaryOp>(Parse("--2"));
    var inner = Assert.IsType<UnaryOp>(outer.Operand);
    AssertInteger(2, inner.Operand);
}

[Fact]
public void Parse_UnaryMinus_CapturesOperatorSpan()
{
    var un = Assert.IsType<UnaryOp>(Parse("-2"));
    Assert.Equal(1, un.OperatorSpan.Column);
}
```

#### Impact on Existing Tests
- None break. `Minus` already had only the infix arm in `PeekInfix`; adding a
  `Minus` arm to `ParsePrefix` is reachable only in the nud position (start of an
  expression / after an operator), so `2 - 3` still parses as binary subtraction.
- `Parse_SubtractionLeftAssociative` (`10 - 2 - 3`) still parses as
  `(10 Sub 2) Sub 3`: the leading `10` is a number nud, the two `-` are infix.

---

### Step 4: Evaluate `^`, `%`, and unary negate

**Rationale:** Last because it depends on every earlier layer producing the right
AST. This is where floored-modulo and decimal-power semantics — and the `% 0`
error — land. Largest behavioural surface, so it goes last with the AST already
locked by Step 3.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | unary-negate dispatch; `Pow`/`Mod` arms with floored-modulo + decimal-power + `% 0` guard |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | value/type/error tests for power, modulo, negate |

#### Current Code (`Evaluator.cs` `Evaluate` dispatch)
```csharp
    public CalcValue Evaluate(Expr expr) => expr switch
    {
        NumberLiteral n => n.IsInteger ? new IntegerValue((long)n.Value) : new ScalarValue(n.Value),
        BinaryOp b => EvaluateBinary(b),
        _ => throw new InvalidOperationException($"unhandled expression node {expr.GetType().Name}"),
    };
```

#### New Code (`Evaluator.cs` `Evaluate` dispatch)
```csharp
    public CalcValue Evaluate(Expr expr) => expr switch
    {
        NumberLiteral n => n.IsInteger ? new IntegerValue((long)n.Value) : new ScalarValue(n.Value),
        UnaryOp u => EvaluateUnary(u),
        BinaryOp b => EvaluateBinary(b),
        _ => throw new InvalidOperationException($"unhandled expression node {expr.GetType().Name}"),
    };

    private CalcValue EvaluateUnary(UnaryOp node)
    {
        var operand = Evaluate(node.Operand);
        return node.Op switch
        {
            UnaryOperator.Negate => operand switch
            {
                IntegerValue i => NegateInteger(i.Value),                      // checked; long.MinValue → scalar
                ScalarValue s => new ScalarValue(-s.Value, s.IsFloat),
                _ => throw new InvalidOperationException($"non-numeric operand {operand.GetType().Name}"),
            },
            _ => throw new InvalidOperationException($"unhandled unary operator {node.Op}"),
        };
    }

    // Negation overflows only at long.MinValue (no positive counterpart); promote it
    // to a decimal scalar to match the integer-arithmetic overflow contract.
    private static CalcValue NegateInteger(long value)
    {
        try
        {
            return new IntegerValue(checked(-value));
        }
        catch (OverflowException)
        {
            return new ScalarValue(-(decimal)value);
        }
    }
```

#### New Code (`Evaluator.cs` `EvaluateBinary` — add `Mod` zero-guard + `Pow`)
Insert a `Mod` zero-guard alongside the existing `Div` guard, and route `Pow`/`Mod`
through dedicated helpers (they are not associative/commutative like `+ - *`, and
`Pow` can change type on a negative exponent):
```csharp
        // Modulo by zero is a division-by-zero error, anchored at the operator.
        if (node.Op == BinaryOperator.Mod && ToDecimal(right) == 0m)
        {
            throw new CalcError(
                ErrorKind.DivisionByZero,
                node.OperatorSpan,
                "modulo by zero",
                hint: "check that the divisor is non-zero");
        }

        // Power: a negative exponent yields a float; otherwise an exact integer
        // (promoted to a scalar on long overflow).
        if (node.Op == BinaryOperator.Pow)
        {
            return Power(left, right);
        }

        // Floored modulo: result takes the sign of the divisor (spec §5).
        if (node.Op == BinaryOperator.Mod)
        {
            return Modulo(left, right);
        }
```
Helpers (decimal-first; both operands are always integers in this slice but the
helpers are written against `decimal` so they extend cleanly):
```csharp
// Floored modulo: a - floor(a/b) * b. C#'s built-in % is truncated and does NOT
// match — result here takes the sign of the divisor (spec §5).
private static CalcValue Modulo(CalcValue left, CalcValue right)
{
    var a = ToDecimal(left);
    var b = ToDecimal(right);
    var result = a - Math.Floor(a / b) * b;
    return left is IntegerValue && right is IntegerValue
        ? new IntegerValue((long)result)
        : new ScalarValue(result);
}

// Exact integer-exponent power. Non-negative exponent → repeated multiplication on
// decimal (kept IntegerValue when it fits long, else a scalar on overflow); negative
// exponent → reciprocal 1 / base^|exp|, a float (spec §12: 5 ^ -1 = 0.2).
private static CalcValue Power(CalcValue left, CalcValue right)
{
    var baseDec = ToDecimal(left);
    var exp = (long)ToDecimal(right);          // exponents are always integral this slice

    if (exp < 0)
    {
        var denom = IntegerPow(baseDec, -exp); // base^|exp|
        // denom == 0 only if base == 0; 0 ^ negative is division by zero — but no
        // golden requires it this slice; guard defensively.
        return new ScalarValue(1m / denom, IsFloat: true);
    }

    var magnitude = IntegerPow(baseDec, exp);  // 0^0 == 1 by IntegerPow's empty product
    var bothIntegers = left is IntegerValue && right is IntegerValue;
    if (!bothIntegers)
    {
        return new ScalarValue(magnitude);
    }

    // Integer^non-negative-integer stays integer-typed unless it overflows long.
    return magnitude >= long.MinValue && magnitude <= long.MaxValue
        ? new IntegerValue((long)magnitude)
        : new ScalarValue(magnitude);
}

// base^exp for exp >= 0 via repeated multiplication (exact on decimal). 0^0 = 1.
private static decimal IntegerPow(decimal baseValue, long exp)
{
    var result = 1m;
    for (long i = 0; i < exp; i++)
    {
        result *= baseValue;
    }

    return result;
}
```
*(Decision: a simple `for`-loop power is correct and exact for the integer
exponents this slice produces; exponents are tiny in all goldens. Fast
exponentiation is an unneeded optimization — defer. A `0 ^ negative` divide-by-zero
is not in any behavior/golden for this slice; the reciprocal path would throw a
`DivideByZeroException` from `decimal` division, which the CLI's top-level catch
maps to a clean `Error[runtime]` exit 3 — acceptable, and a sharper error can be
added when fractional exponents arrive. Documented here as a known limitation.)*

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("2 ^ 3 ^ 2", 512L)]   // right-assoc: 2^(3^2) = 2^9
[InlineData("2 ^ 10", 1024L)]
[InlineData("0 ^ 0", 1L)]
[InlineData("(-2)^2", 4L)]
public void Eval_Power_IntegerResult(string src, long expected)
{
    var value = Assert.IsType<IntegerValue>(Evaluate(src));
    Assert.Equal(expected, value.Value);
}

[Fact]
public void Eval_UnaryMinusPower_IsNegativeOfPower()
{
    // -2^2 = -(2^2) = -4
    var value = Assert.IsType<IntegerValue>(Evaluate("-2^2"));
    Assert.Equal(-4L, value.Value);
}

[Theory]
[InlineData("5 ^ -1", "0.2")]      // negative exponent → float
public void Eval_NegativeExponent_ReturnsFloatScalar(string src, string expected)
{
    var value = Assert.IsType<ScalarValue>(Evaluate(src));
    Assert.True(value.IsFloat);
    Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), value.Value);
}

[Theory]
[InlineData("7 % 3", 1L)]
[InlineData("-7 % 3", 2L)]
[InlineData("7 % -3", -2L)]
[InlineData("-7 % -3", -1L)]
[InlineData("2 * 3 % 4", 2L)]      // precedence: (2*3) % 4
public void Eval_FlooredModulo_TakesSignOfDivisor(string src, long expected)
{
    var value = Assert.IsType<IntegerValue>(Evaluate(src));
    Assert.Equal(expected, value.Value);
}

[Theory]
[InlineData("5 % 0")]
[InlineData("7 % (3 - 3)")]
public void Eval_ModuloByZero_ThrowsDivisionByZero(string src)
{
    var error = Assert.Throws<CalcError>(() => Evaluate(src));
    Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
}

[Theory]
[InlineData("--2", 2L)]            // double unary minus
[InlineData("- 3 + 4", 1L)]        // unary minus then additive
public void Eval_UnaryMinus_Cases(string src, long expected)
{
    var value = Assert.IsType<IntegerValue>(Evaluate(src));
    Assert.Equal(expected, value.Value);
}
```

#### Impact on Existing Tests
- None break. The `Div` early-return and `IntegerArithmetic`/`DecimalArithmetic`
  paths are untouched; `Pow`/`Mod`/unary are handled before reaching them. The
  `_ => throw` arms in `DecimalArithmetic`/`IntegerArithmetic` are never reached for
  the new ops because `EvaluateBinary` returns early for `Pow`/`Mod`.

---

### Step 5: Promote golden examples + integration tests (real binary)

**Rationale:** The completeness contract requires the spec's `#=>` examples to lock
real output and at least one integration test through the real binary. The example
lines for `^` and `%` already sit in a *plain* (unscanned) fence in
`docs/golden/examples.md` awaiting this slice — move them into a `` ```calc `` fence
and regenerate the corpus.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | move `2 ^ 10`, `2 ^ 3 ^ 2`, `7 % 3` (and add `-2^2`, `5 ^ -1`, `-7 % 3`, `7 % -3`, `-7 % -3`) into a `calc` fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` (do not hand-edit) |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | add power/modulo/unary stdout cases + `% 0` exit-3 case |
| `CHANGELOG.md` | modify | note the new operators under Unreleased |

#### New golden fence (`docs/golden/examples.md`)
Add a section (and remove the corresponding lines from the "Not yet evaluable"
plain fence):
```calc
2 ^ 10         #=> 1024
2 ^ 3 ^ 2      #=> 512
-2^2           #=> -4
(-2)^2         #=> 4
5 ^ -1         #=> 0.2
7 % 3          #=> 1
-7 % 3         #=> 2
7 % -3         #=> -2
-7 % -3        #=> -1
2 * 3 % 4      #=> 2
```
Then run `python3 scripts/gen-golden.py` to refresh `golden-examples.tsv`
(the pre-push/CI `--check` guard enforces freshness).

#### Integration tests (`CliTests.cs`)
```csharp
// Add rows to Cli_EvalExpression_PrintsResultExit0:
[InlineData("2 ^ 3 ^ 2", "512")]
[InlineData("-2^2", "-4")]
[InlineData("-7 % 3", "2")]
[InlineData("5 ^ -1", "0.2")]

[Fact]
public void Cli_ModuloByZero_WritesStderrExit3()
{
    var result = RunCli("-e", "5 % 0");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[division-by-zero]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- The golden corpus grows; `SpecGoldenTests` runs the new rows automatically via
  `[MemberData]`. No existing golden row changes.
- `CHANGELOG.md` edit is documentation only.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_Operator_ProducesExpectedKind` | extend | add `^`/`%` `InlineData` rows |
| `tests/Calc.Core.Tests/ParserTests.cs` | (new) power/modulo/unary AST tests | add | 6 new tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | (new) power/modulo/negate tests | add | ~6 new theories/facts |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_SubtractionLeftAssociative` | none | still binary subtraction |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Eval_DivisionByZero_*` | none | `/` path untouched |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | `SpecExample_ProducesDocumentedOutput` | grows | regenerate via gen-golden.py |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_EvalExpression_PrintsResultExit0` (+new `% 0`) | extend | add rows + 1 new fact |
| `tests/Calc.Core.Tests/ArithmeticIdentityTests.cs` | all | none | uses only `+ - *` |

## Risks and Edge Cases

- **Right-associativity correctness** → `Power = (22, 21)` with `R < L`; locked by
  `Parse_Power_RightAssociative` (`2^3^2` must nest right) and the golden `512`.
- **Unary-vs-power precedence** (`-2^2 = -4`, `(-2)^2 = 4`) → unary recurses on
  `UnaryPrefix = 21 < Power.L = 22`, so `^` binds inside the negation operand.
  Locked by parser tests **and** goldens for both forms.
- **Floored vs truncated modulo** → C#'s `%` is truncated and would give
  `-7 % 3 = -1` (wrong; spec wants `2`). Custom `a - floor(a/b)*b` is mandatory;
  all four sign combinations are golden-locked.
- **`% 0` and `0 ^ negative`** → `% 0` raises `DivisionByZero` at the operator span
  (exit 3), tested at unit/integration. `0 ^ negative` is **not** in this slice's
  behaviors/goldens; the reciprocal path would surface as a clean `Error[runtime]`
  exit 3 via the CLI catch — documented as a known limitation, sharpened later.
- **Integer overflow on `^`/negate** → large `^` and `negate(long.MinValue)` promote
  to `ScalarValue` via the same checked/overflow contract as `+ - *`; covered by the
  existing promotion convention (a targeted test may be added if coverage requires).
- **`5 ^ -1` float formatting** → returns `ScalarValue(IsFloat: true)`; the existing
  `FormatFloat` trims to `0.2` (golden-locked).
- **`decimal` exponent cast** → `(long)ToDecimal(right)` is safe because exponents
  are integer literals in this slice (no fractional literals exist yet). A
  fractional exponent cannot be produced, so no domain/complex path is needed here.
- **`Calc.Core` boundary** → all logic stays in `Calc.Core`; no new I/O. The CLI is
  unchanged (exit-3 mapping already covers `DivisionByZero`).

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
dotnet run --project src/Calc.Cli -- -e "2 ^ 3 ^ 2"   # 512
dotnet run --project src/Calc.Cli -- -e "-2^2"        # -4
dotnet run --project src/Calc.Cli -- -e "-7 % 3"      # 2
dotnet run --project src/Calc.Cli -- -e "5 % 0"; echo "exit=$?"   # Error[division-by-zero] on stderr, exit=3
```
