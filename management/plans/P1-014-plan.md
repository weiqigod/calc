# Implementation Plan: P1-014

## Overview
Add complex-number support to calc: complex literals (`3+4i`, `5i`) lexed per
spec §12, a `ComplexValue` runtime type, complex arithmetic with real→complex
promotion, `abs` of a complex magnitude, sqrt/`^` promotion of negative real
bases to complex in default mode, and `a+bi` text formatting that collapses a
zero-imaginary complex back to a real on display.

## Task Details
- **ID:** P1-014
- **Title:** Complex number literals, complex arithmetic, and complex promotion
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-013 | Scientific notation + hex/binary literals | done |
| P1-009 | Constants and built-in functions | done |

Both dependencies are `done` (verified in `management/backlog.yaml`).

## Architectural Decisions (resolved)

1. **`ComplexValue` shape — no `Unit` property.** The engineering design (§2.1)
   sketches a `Unit` property on the `CalcValue` base, but the *current*
   codebase does not carry units anywhere (units are Phase 2). To stay
   consistent with the existing `IntegerValue`/`ScalarValue`/`BooleanValue`
   records, `ComplexValue` is a plain `sealed record
   ComplexValue(decimal Real, decimal Imaginary) : CalcValue`. Complex-with-units
   (`(3+4i) Ohm`) is explicitly a Phase 2 concern (spec §2216).

2. **Lexing strategy — a new `TokenKind.Complex` carrying a boxed
   `(decimal Real, decimal Imaginary)`.** After scanning a number the lexer
   peeks for the complex forms with the whitespace sensitivity the spec requires
   (engineering §3.2 Challenge 1):
   - `NUMBERi` (no intervening space) → `Complex(0, NUMBER)` (purely imaginary,
     e.g. `5i`, `3e2i`).
   - `NUMBER[+-]NUMBERi` with **no whitespace** around the `+`/`-` →
     `Complex(real, ±imag)` (e.g. `3+4i`, `3-4i`, `1.5e2+3i`, `1+3e2i`).
   - `3 + 4i` (spaces) lexes as three tokens `Integer(3) Plus Complex(0,4)`; the
     parser/evaluator then performs real+complex addition, which promotes to
     `3+4i` anyway. This is why the whitespace sensitivity "does not leak into
     the parser" (engineering §3.2). The display collapse means `3 + 0i` still
     prints `3`.

   The `i` suffix is recognised only when it is **not** followed by another
   identifier character — `3i` is imaginary, but `3in` must remain
   `Integer(3)` followed by identifier `in` so this does not steal valid
   identifiers. (`in` is a reserved word in later phases; today it would be a
   bare identifier, but the rule must still hold.)

3. **Non-integer exponents in `^`.** The current `Evaluator.Power` truncates the
   exponent to a `long` (`(long)ToDecimal(right)`), so `(-1) ^ 0.5` currently
   returns `1` and `4 ^ 0.5` returns `1` — both **silently wrong**. P1-014's
   observable requires `(-1) ^ 0.5` → `0+1i`, which forces a real fractional-
   exponent path. The fix introduces a non-integer-exponent branch: for a
   **non-negative** base it computes `Math.Pow` (so `4 ^ 0.5` → `2`, fixing the
   latent bug as a natural side effect); for a **negative** base with a
   fractional exponent it promotes to complex via the polar form (so
   `(-1) ^ 0.5` → `0+1i`). Integer exponents keep the existing exact decimal
   path unchanged. This is the **domain-vs-complex branch point** the task scope
   calls for; the `--complex off` strict-error path is deferred to P5.

4. **`sqrt` of a negative → complex promotion.** `BuiltinFunctions.Sqrt`
   currently raises `Error[domain]` for negative input (with a hint that
   "complex results arrive in a later release"). P1-014 *is* that later release:
   `sqrt -1` now returns `0+1i`. The domain branch is replaced with a complex
   promotion. (The `--complex off`/strict path that restores the domain error is
   a P5 concern; the branch point is established here.)

5. **`abs` of a complex → real magnitude.** `abs (3+4i)` → `5` =
   `sqrt(re² + im²)`. Computed via `double.Hypot` for overflow safety, then
   integer-retightened (so `abs (3+4i)` prints `5`, not `5.0`) using the
   existing `FromRoot` re-tightening helper pattern.

6. **Display collapse.** A `ComplexValue` whose imaginary part is exactly `0`
   formats as its real part alone, using the existing real-number formatting
   rules (integer if integral, float otherwise). Otherwise it formats as
   `a+bi` / `a-bi`, with each part rendered by the existing real formatter and
   the imaginary sign chosen explicitly. A zero **real** part still prints
   (`0+5i`) per the observable for `5i`.

## Implementation Steps

Ordered by blast radius, smallest first: the value type and its formatter are
leaf additions (no existing call site changes), then the lexer (additive token),
then the parser (one new prefix arm), then the evaluator arithmetic/promotion
(the largest surface), then `abs`/`sqrt` in the builtin registry, then docs and
integration/golden tests.

### Step 1: Add the `ComplexValue` runtime type

**Rationale:** A pure leaf addition — a new sealed record under `CalcValue` that
nothing yet references. Establishing it first lets every later step refer to a
real type. No existing code changes, so zero blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Types/ComplexValue.cs` | create | New `sealed record ComplexValue(decimal Real, decimal Imaginary) : CalcValue`. |
| `src/Calc.Core/Types/CalcValue.cs` | modify | Update the XML doc summary to mention `ComplexValue` is now defined. |

#### New Code
```csharp
namespace Calc.Core.Types;

/// <summary>
/// A complex number carried as two <see cref="decimal"/> components (exact
/// base-10, matching the real value model). Produced by complex literals
/// (<c>3+4i</c>, <c>5i</c>), by promotion when a real operand meets a complex
/// one, and by sqrt/power promotion of a negative real base (spec §12).
/// A zero-imaginary complex collapses to a real on display (see
/// <see cref="Evaluation.ValueFormatter"/>).
/// </summary>
/// <param name="Real">The real component.</param>
/// <param name="Imaginary">The imaginary component (coefficient of <c>i</c>).</param>
public sealed record ComplexValue(decimal Real, decimal Imaginary) : CalcValue;
```

#### Tests to Write FIRST (RED phase)
`tests/Calc.Core.Tests/ComplexValueTests.cs` (new):
```csharp
[Fact]
public void ComplexValue_RecordEquality_ComparesComponents()
{
    Assert.Equal(new ComplexValue(3m, 4m), new ComplexValue(3m, 4m));
    Assert.NotEqual(new ComplexValue(3m, 4m), new ComplexValue(3m, -4m));
}
```

#### Impact on Existing Tests
- None — additive type.

### Step 2: Format `ComplexValue` (display collapse to real)

**Rationale:** The formatter is the other leaf: it consumes `ComplexValue`
(now defined) and is exercised by unit tests without touching the lexer/parser.
Doing it before the evaluator lets evaluator tests assert on formatted output.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | Add a `ComplexValue` arm to `Format`; add `FormatComplex` helper. |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | Add `[Theory]` cases for complex rendering. |

#### Current Code
```csharp
    public static string Format(CalcValue value, int precision = DefaultPrecision) => value switch
    {
        IntegerValue i => i.Value.ToString(CultureInfo.InvariantCulture),
        ScalarValue { IsFloat: true } s => FormatFloat(s.Value, precision),
        ScalarValue { IsFloat: false } s => FormatIntegerOriginScalar(s.Value, precision),
        BooleanValue b => b.Value ? "true" : "false",
        Types.FunctionValue => throw new InvalidOperationException(
            "a FunctionValue is not printable; a bare function reference must raise "
            + "an arity error before reaching the formatter"),
        _ => throw new InvalidOperationException($"unhandled value {value.GetType().Name}"),
    };
```

#### New Code
```csharp
    public static string Format(CalcValue value, int precision = DefaultPrecision) => value switch
    {
        IntegerValue i => i.Value.ToString(CultureInfo.InvariantCulture),
        ScalarValue { IsFloat: true } s => FormatFloat(s.Value, precision),
        ScalarValue { IsFloat: false } s => FormatIntegerOriginScalar(s.Value, precision),
        BooleanValue b => b.Value ? "true" : "false",
        ComplexValue c => FormatComplex(c, precision),
        Types.FunctionValue => throw new InvalidOperationException(
            "a FunctionValue is not printable; a bare function reference must raise "
            + "an arity error before reaching the formatter"),
        _ => throw new InvalidOperationException($"unhandled value {value.GetType().Name}"),
    };

    // Render a complex value as `a+bi` / `a-bi`. A zero imaginary part collapses
    // to the real part alone (spec §12: `3+0i` prints `3`). Each component is
    // rendered by the same real-number rules used elsewhere: an integral
    // component prints bare, a fractional one with a decimal point. The imaginary
    // sign is emitted explicitly, and the magnitude of the imaginary coefficient
    // is what follows it (so `3-4i`, not `3+-4i`).
    private static string FormatComplex(ComplexValue c, int precision)
    {
        if (c.Imaginary == 0m)
        {
            return FormatRealComponent(c.Real, precision);
        }

        var real = FormatRealComponent(c.Real, precision);
        var sign = c.Imaginary < 0m ? "-" : "+";
        var imag = FormatRealComponent(Math.Abs(c.Imaginary), precision);
        return $"{real}{sign}{imag}i";
    }

    // Render one real component of a complex value. Integral values print bare
    // (3, 0, 150); non-integral values use the float renderer so they keep a
    // decimal point. This mirrors how IntegerValue vs ScalarValue would render.
    private static string FormatRealComponent(decimal value, int precision) =>
        value == Math.Truncate(value)
            ? FormatIntegerOriginScalar(value, precision)
            : FormatFloat(value, precision);
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("3", "4", "3+4i")]
[InlineData("3", "-4", "3-4i")]
[InlineData("0", "5", "0+5i")]   // purely imaginary keeps the 0 real part
[InlineData("3", "0", "3")]      // zero imaginary collapses to a real
[InlineData("0", "0", "0")]      // 0+0i collapses to 0
[InlineData("150", "3", "150+3i")]
[InlineData("1", "300", "1+300i")]
[InlineData("-5", "10", "-5+10i")]
public void Format_Complex_RendersAndCollapses(string re, string im, string expected)
{
    var value = new ComplexValue(
        decimal.Parse(re, CultureInfo.InvariantCulture),
        decimal.Parse(im, CultureInfo.InvariantCulture));
    Assert.Equal(expected, ValueFormatter.Format(value));
}
```

#### Impact on Existing Tests
- None — additive switch arm; existing values render unchanged.

### Step 3: Add `TokenKind.Complex` and lex complex literals

**Rationale:** The lexer is the first place real ambiguity lives. It is additive
to the token enum and to the digit-scanning branch; existing tokenisation of
non-complex input is unchanged because the complex peek only fires when an `i`
suffix (or `[+-]NUMBERi` run) is actually present.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `Complex` member with XML doc. |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | After scanning a number, attempt the complex-suffix scan; emit a `Complex` token carrying a boxed `(decimal, decimal)`. |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | Add complex-literal lexing cases. |

#### Approach (Lexer.cs)
The number-scanning block currently builds `lexeme` and calls
`MakeNumberToken`. After computing the end index `i` of the real number's digit
run (post-fraction, post-exponent), insert a complex-suffix probe **before**
emitting the plain number token:

```
// (pseudocode, inside the digit branch after the exponent scan,
//  with `start`, `i`, `column`, `startColumn`, `line` in scope)
var complexToken = TryScanComplexSuffix(ref i, ref column, line, start, startColumn);
if (complexToken is { } ct) { tokens.Add(ct); continue; }
// else fall through to the existing MakeNumberToken path
```

`TryScanComplexSuffix` logic:
1. Parse the just-scanned real lexeme `_source[start..i]` to a `decimal` (reuse
   `decimal.TryParse(..., NumberStyles.Float, Invariant)`).
2. **Purely imaginary** (`5i`, `3e2i`): if `_source[i] == 'i'` **and** the char
   after the `i` is not an identifier continuation
   (`!IsAsciiLetterOrDigit && != '_'`), consume the `i` and return
   `Complex(0, real)`.
3. **Full complex** (`3+4i`): else if `_source[i]` is `'+'` or `'-'` **and the
   character before it (the real number) and after it are adjacent with no
   whitespace** — i.e. we are scanning a contiguous run — scan a second number
   immediately after the sign (digits, optional fraction, optional exponent),
   require a trailing `'i'` (again not followed by an identifier char). Return
   `Complex(real, sign * imag)`. If any of these fail (no number after the sign,
   or no `i`), **do not consume anything** — return null so the `+`/`-` is lexed
   as an operator (the `3 + 4i` and `3+4` cases).
4. Otherwise return null (plain number).

Whitespace sensitivity falls out naturally: because the probe runs only on
characters immediately at index `i` (no whitespace skipping inside it), `3 + 4i`
never enters the full-complex branch (there is a space at `i`), so `3` is a
plain integer; later `4i` is independently lexed as `Complex(0, 4)`.

The `Complex` token's `Value` is a boxed `ValueTuple<decimal, decimal>`.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("5i", 0, 5)]
[InlineData("3+4i", 3, 4)]
[InlineData("3-4i", 3, -4)]
[InlineData("1.5e2+3i", 150, 3)]
[InlineData("1+3e2i", 1, 300)]
[InlineData("0i", 0, 0)]
public void Tokenize_ComplexLiteral_ProducesComplexToken(string src, double re, double im)
{
    var tokens = new Lexer(src).Tokenize();
    Assert.Equal(TokenKind.Complex, tokens[0].Kind);
    var (real, imag) = ((decimal, decimal))tokens[0].Value!;
    Assert.Equal((decimal)re, real);
    Assert.Equal((decimal)im, imag);
    Assert.Equal(TokenKind.Eof, tokens[1].Kind);
}

[Fact]
public void Tokenize_SpacedComplex_LexesAsTermPlusImaginary()
{
    // "3 + 4i" must NOT be a single complex token: 3, +, then Complex(0,4).
    var tokens = new Lexer("3 + 4i").Tokenize();
    Assert.Equal(TokenKind.Integer, tokens[0].Kind);
    Assert.Equal(TokenKind.Plus, tokens[1].Kind);
    Assert.Equal(TokenKind.Complex, tokens[2].Kind);
}

[Fact]
public void Tokenize_IdentifierAfterDigit_NotMistakenForImaginary()
{
    // "3in" is Integer(3) then identifier "in", never Complex.
    var tokens = new Lexer("3in").Tokenize();
    Assert.Equal(TokenKind.Integer, tokens[0].Kind);
    Assert.Equal(TokenKind.Identifier, tokens[1].Kind);
    Assert.Equal("in", tokens[1].Lexeme);
}
```

#### Impact on Existing Tests
- None expected — no existing lexer test uses a trailing `i` after a number.
  (Verify: grep the test suite for `"...i"` numeric forms; none found.)

### Step 4: Parse a `Complex` token into a `ComplexLiteral` AST node

**Rationale:** One new prefix arm in the parser, fed by the new token. Additive;
no precedence change (a complex literal is an atom).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/ComplexLiteral.cs` | create | `sealed record ComplexLiteral(decimal Real, decimal Imaginary) : Expr`. |
| `src/Calc.Core/Parsing/Parser.cs` | modify | Add a `case TokenKind.Complex` arm to `ParsePrefix`; add `Complex` to `CanStartArgument` so `f 3+4i` / `abs 5i` work. |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add a parse test for a complex literal node. |

#### New Code (AST node)
```csharp
namespace Calc.Core.Ast;

/// <summary>
/// A complex-number literal (<c>3+4i</c>, <c>5i</c>). The real and imaginary
/// components are pre-parsed by the lexer (spec §12 "Complex Literal Parsing").
/// </summary>
/// <param name="Real">The real component.</param>
/// <param name="Imaginary">The imaginary component.</param>
public sealed record ComplexLiteral(decimal Real, decimal Imaginary) : Expr;
```

#### New Code (Parser.ParsePrefix arm)
```csharp
            case TokenKind.Complex:
                Advance();
                return token.Value switch
                {
                    ValueTuple<decimal, decimal> parts =>
                        new ComplexLiteral(parts.Item1, parts.Item2) { Span = token.Span },
                    _ => throw new InvalidOperationException(
                        "complex token without a (decimal, decimal) value"),
                };
```

`CanStartArgument` gains `TokenKind.Complex` in the default arm's token set so a
complex literal can be a function argument (`abs 5i`, `abs (3+4i)` already works
via the LParen arm).

#### Tests to Write FIRST (RED phase)
```csharp
// ParserTests already exposes a `private static Expr Parse(string source)` helper
// (returns the single statement's expression); reuse it.
[Fact]
public void Parse_ComplexLiteral_ProducesComplexLiteralNode()
{
    var node = Parse("3+4i");
    var complex = Assert.IsType<ComplexLiteral>(node);
    Assert.Equal(3m, complex.Real);
    Assert.Equal(4m, complex.Imaginary);
}
```

#### Impact on Existing Tests
- None — additive prefix arm and one extra token in `CanStartArgument`.

### Step 5: Evaluate `ComplexLiteral`, complex arithmetic, and real→complex promotion

**Rationale:** The largest surface. With the literal flowing through, the
evaluator must (a) produce a `ComplexValue` from a `ComplexLiteral`, (b) handle
`+ - *` (and `/`) when either operand is complex, promoting a real operand, and
(c) keep the negate path working for complex.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `ComplexLiteral` arm in `Evaluate`; complex dispatch in `EvaluateBinary` (before the integer/decimal real paths); complex negation in `EvaluateUnary`. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add complex arithmetic + promotion cases. |

#### Current Code (Evaluate switch — relevant arms)
```csharp
        NumberLiteral { IsInteger: true } n => new IntegerValue((long)n.Value),
        NumberLiteral n => new ScalarValue(n.Value, IsFloat: n.IsFloat),
        BooleanLiteral b => new BooleanValue(b.Value),
```

#### New Code (add an arm)
```csharp
        NumberLiteral { IsInteger: true } n => new IntegerValue((long)n.Value),
        NumberLiteral n => new ScalarValue(n.Value, IsFloat: n.IsFloat),
        ComplexLiteral c => new ComplexValue(c.Real, c.Imaginary),
        BooleanLiteral b => new BooleanValue(b.Value),
```

#### Complex arithmetic dispatch (EvaluateBinary)
Insert a complex branch in `EvaluateBinary` **after** the relational/division/
modulo/power guards and **before** the integer-only fast path, gated on "either
operand is complex":

```csharp
        // Complex arithmetic and promotion: if either operand is complex, run the
        // operation in the complex domain (the real operand is promoted to a+0i).
        // Covers + - * / for ComplexValue (spec §12, engineering §5.3).
        if (left is ComplexValue || right is ComplexValue)
        {
            return ComplexArithmetic(ToComplex(left, node.OperatorSpan),
                                     ToComplex(right, node.OperatorSpan),
                                     node.Op, node.OperatorSpan);
        }
```

with helpers:
```csharp
    // Promote any numeric value to a complex (a+0i). A boolean is a type error
    // anchored at the operator. (Division/modulo/power already validated their
    // operands before reaching here for the real paths; this guards the complex path.)
    private static ComplexValue ToComplex(CalcValue value, SourceSpan operatorSpan) => value switch
    {
        ComplexValue c => c,
        IntegerValue i => new ComplexValue(i.Value, 0m),
        ScalarValue s => new ComplexValue(s.Value, 0m),
        BooleanValue => throw new CalcError(
            ErrorKind.Type, operatorSpan,
            "arithmetic operands must be numbers, not booleans"),
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };

    // Complex +, -, *, /. Division by 0+0i is a division-by-zero error.
    private static CalcValue ComplexArithmetic(
        ComplexValue a, ComplexValue b, BinaryOperator op, SourceSpan operatorSpan) => op switch
    {
        BinaryOperator.Add => new ComplexValue(a.Real + b.Real, a.Imaginary + b.Imaginary),
        BinaryOperator.Sub => new ComplexValue(a.Real - b.Real, a.Imaginary - b.Imaginary),
        BinaryOperator.Mul => new ComplexValue(
            a.Real * b.Real - a.Imaginary * b.Imaginary,
            a.Real * b.Imaginary + a.Imaginary * b.Real),
        BinaryOperator.Div => ComplexDivide(a, b, operatorSpan),
        _ => throw new CalcError(
            ErrorKind.Domain, operatorSpan,
            $"operator '{OperatorText(op)}' is not defined on complex numbers",
            hint: "complex numbers support + - * / in this release"),
    };
```

`ComplexDivide` uses the conjugate: `(a·conj(b)) / |b|²`, raising
`ErrorKind.DivisionByZero` when `b.Real == 0 && b.Imaginary == 0`.

**Important ordering note:** the existing `Div`/`Mod`/`Pow` early-returns call
`ToDecimalOperand`, which throws on a `ComplexValue` (the `_` arm is an
"impossible state" today). To avoid that, the complex check must be hoisted
**above** the `Div`/`Mod`/`Pow` guards for the division case — OR
`ToDecimalOperand`/`Power`/`Modulo` must tolerate complex. The cleanest fix:
move the `left is ComplexValue || right is ComplexValue` test to the **top** of
`EvaluateBinary` (right after the logical short-circuit and the relational
guard, before division). Division-by-zero for complex is handled inside
`ComplexDivide`; `%` and `^` on complex raise the domain error above. This keeps
all complex handling in one place and the real paths untouched. (Relational
operators on complex are out of scope for this slice — `==`/`!=` on complex can
be a follow-up; for now a complex operand to a relational operator falls through
`ToComparable`'s `_` arm as a programmer-bug. To be safe, `ToComparable` gains a
`ComplexValue` arm raising `ErrorKind.Type` "complex numbers have no ordering"
so it is a clean user error, not an `InvalidOperationException`.)

#### Complex negation (EvaluateUnary)
```csharp
                IntegerValue i => NegateInteger(i.Value),
                ScalarValue s => new ScalarValue(-s.Value, s.IsFloat),
                ComplexValue c => new ComplexValue(-c.Real, -c.Imaginary),
                BooleanValue => throw new CalcError(...),
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("(3+4i) + (1+2i)", 4, 6)]
[InlineData("(3+4i) * (1+2i)", -5, 10)]
[InlineData("(3+4i) - (1+2i)", 2, 2)]
[InlineData("5 + 2i", 5, 2)]            // real promoted
[InlineData("2i * 2i", -4, 0)]          // i² = -1 → -4+0i (value), collapses on display
public void Eval_ComplexArithmetic_ReturnsComplexValue(string src, double re, double im)
{
    var value = Assert.IsType<ComplexValue>(Evaluate(src));
    Assert.Equal((decimal)re, value.Real);
    Assert.Equal((decimal)im, value.Imaginary);
}

[Fact]
public void Eval_ComplexDivisionByZero_Throws()
{
    var error = Assert.Throws<CalcError>(() => Evaluate("(1+1i) / (0+0i)"));
    Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
}
```

#### Impact on Existing Tests
- `EvaluatorTests` real-arithmetic tests: unaffected (complex branch only fires
  when a `ComplexValue` is present).
- Any test asserting `ToComparable`/`ToDecimalOperand`'s `_` arm throws
  `InvalidOperationException` for complex: none exist (complex did not exist).

### Step 6: `sqrt` and `^` promote negative real bases to complex; `abs` of complex

**Rationale:** Depends on `ComplexValue` (Step 1) and complex formatting
(Step 2). Touches the builtin registry and the evaluator power path.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | `Sqrt`: negative input → complex (replace the domain throw). `Abs`: `ComplexValue` arm → magnitude. |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `Power`: non-integer exponent path; negative base + fractional exponent → complex. |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | sqrt/abs complex cases. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | `(-1) ^ 0.5` case. |

#### Current Code (Sqrt)
```csharp
    private static CalcValue Sqrt(CalcValue arg, SourceSpan span)
    {
        var x = ToDecimal(arg, span);
        if (x < 0m)
        {
            throw new CalcError(
                ErrorKind.Domain, span,
                "sqrt of a negative number is not real",
                hint: "complex results arrive in a later release");
        }

        return FromRoot(Math.Sqrt((double)x));
    }
```

#### New Code (Sqrt)
```csharp
    private static CalcValue Sqrt(CalcValue arg, SourceSpan span)
    {
        // A complex argument takes the principal complex square root.
        if (arg is ComplexValue cx)
        {
            return ComplexSqrt(cx);
        }

        var x = ToDecimal(arg, span);
        if (x < 0m)
        {
            // Default mode: promote to complex (spec §12: sqrt -1 → 0+1i).
            // The --complex off / strict domain-error path is a P5 concern.
            return ComplexSqrt(new ComplexValue(x, 0m));
        }

        return FromRoot(Math.Sqrt((double)x));
    }

    // Principal complex square root via polar form, with integer/real
    // re-tightening of each component so 0+1i prints cleanly.
    private static CalcValue ComplexSqrt(ComplexValue z) { /* sqrt(|z|)·(cos(θ/2)+i·sin(θ/2)) */ }
```

`ComplexSqrt(-1+0i)` must yield exactly `0+1i`: compute `r = hypot(re,im)`,
`θ = atan2(im, re)`, `sr = sqrt(r)`, `re' = sr·cos(θ/2)`, `im' = sr·sin(θ/2)`,
then snap components that are within a tiny epsilon of an integer to that
integer (the same spirit as `FromRoot`) so floating noise like `6.1e-17` renders
as `0`. Return a `ComplexValue`; the formatter collapses it to a real when the
imaginary part is `0` (e.g. `sqrt 4` stays on the real path and never reaches
here, so no regression).

#### Current Code (Abs)
```csharp
    private static CalcValue Abs(CalcValue arg, SourceSpan span) => arg switch
    {
        IntegerValue i => AbsInteger(i, span),
        ScalarValue s => new ScalarValue(Math.Abs(s.Value), s.IsFloat),
        _ => throw DomainOrType(arg, span),
    };
```

#### New Code (Abs)
```csharp
    private static CalcValue Abs(CalcValue arg, SourceSpan span) => arg switch
    {
        IntegerValue i => AbsInteger(i, span),
        ScalarValue s => new ScalarValue(Math.Abs(s.Value), s.IsFloat),
        ComplexValue c => FromRoot(double.Hypot((double)c.Real, (double)c.Imaginary)),
        _ => throw DomainOrType(arg, span),
    };
```
`abs (3+4i)` → `double.Hypot(3,4)=5.0` → `FromRoot` re-tightens to
`IntegerValue(5)` → prints `5`.

#### Power non-integer exponent (Evaluator.Power)
Current `Power` does `var exp = (long)ToDecimal(right)`, silently truncating.
Add a non-integer guard before the integer path:

```csharp
    private static CalcValue Power(CalcValue left, CalcValue right)
    {
        var baseDec = ToDecimal(left);
        var expDec = ToDecimal(right);

        // Non-integer exponent: leave the exact-integer fast path and compute a
        // real (or complex, for a negative base) power.
        if (expDec != Math.Truncate(expDec))
        {
            if (baseDec < 0m)
            {
                // Negative base, fractional exponent → complex (spec §12:
                // (-1) ^ 0.5 → 0+1i). Default mode; strict/--complex off (domain
                // error) is a P5 concern.
                return ComplexPow(new ComplexValue(baseDec, 0m), (double)expDec);
            }

            return FromDoublePow(Math.Pow((double)baseDec, (double)expDec));
        }

        var exp = (long)expDec;
        // ... existing exact integer path unchanged ...
    }
```

`ComplexPow(z, p)` for the slice's needs uses polar form
`r^p · (cos(pθ)+i·sin(pθ))` with the same integer-snapping so `(-1)^0.5 → 0+1i`.
`FromDoublePow` re-tightens like `FromRoot` (so `4 ^ 0.5 → 2`, fixing the latent
truncation bug). `Power`'s callers in `EvaluateBinary` already validate operands
with `ToDecimalOperand`; for a complex base via `^` (e.g. `(3+4i) ^ 2`), the
complex branch hoisted to the top of `EvaluateBinary` in Step 5 raises the
"operator `^` not defined on complex" domain error — complex exponentiation of a
complex base is out of scope for this slice.

#### Tests to Write FIRST (RED phase)
```csharp
// EvaluatorTests
[Theory]
[InlineData("(-1) ^ 0.5", 0, 1)]
public void Eval_NegativeBaseFractionalExponent_PromotesToComplex(string src, double re, double im)
{
    var v = Assert.IsType<ComplexValue>(Evaluate(src));
    Assert.Equal((decimal)re, v.Real);
    Assert.Equal((decimal)im, v.Imaginary);
}

[Theory]
[InlineData("4 ^ 0.5", 2L)]   // latent-bug fix: was returning 1
[InlineData("9 ^ 0.5", 3L)]
public void Eval_PositiveBaseFractionalExponent_ReturnsRealRoot(string src, long expected)
{
    var v = Assert.IsType<IntegerValue>(Evaluate(src));
    Assert.Equal(expected, v.Value);
}

// BuiltinFunctionsTests
[Fact] public void Sqrt_NegativeOne_ReturnsImaginaryUnit() { /* sqrt -1 → 0+1i */ }
[Fact] public void Abs_Complex_ReturnsMagnitude() { /* abs (3+4i) → 5 */ }
```

#### Impact on Existing Tests
Three existing tests assert the **old** `sqrt -1 → Error[domain]` behaviour and
**break** — they must be rewritten to assert the new complex result (`0+1i`),
because the behaviour change is mandated by spec §12 and the task observable:
- `tests/Calc.Core.Tests/EvaluatorTests.cs:351` `Eval_SqrtNegative_ThrowsDomain`
  → rename to `Eval_SqrtNegative_PromotesToComplex`; assert
  `Evaluate("sqrt -1")` is `ComplexValue(0, 1)`.
- `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs:46` `Apply_SqrtNegative_ThrowsDomain`
  → rename to `Apply_SqrtNegative_ReturnsImaginaryUnit`; assert
  `Apply1("sqrt", new IntegerValue(-1))` is `ComplexValue(0, 1)`.
- `tests/Calc.Integration.Tests/CliTests.cs:260` `Cli_SqrtNegative_WritesDomainErrorExit3`
  → rename to `Cli_SqrtNegative_WritesComplexExit0`; assert exit `0`, stdout
  `0+1i`, empty stderr.
- **Golden corpus**: no line locks `4 ^ 0.5` or `(-1) ^ 0.5` today (grep
  confirms), so the latent `4 ^ 0.5 → 1` truncation bug is asserted nowhere; the
  new golden lines in Step 7 lock the corrected behaviour.

### Step 7: Docs, golden corpus, integration tests, CHANGELOG

**Rationale:** The completeness contract — help/REPL text, a golden example per
spec example in the slice, and at least one integration test against the real
binary.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `## Complex numbers — P1-014` ```calc fence with `#=>` lines for each behavior/observable example. Regenerate the corpus. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` (CI runs `--check`). |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add complex-literal, arithmetic, and promotion cases exercising the real binary. |
| `smoke/run.sh` | modify | Add a complex smoke assertion (`3+4i` → `3+4i`, `abs (3+4i)` → `5`, `(-1) ^ 0.5` → `0+1i`). |
| `CHANGELOG.md` | modify | Add a P1-014 entry under `[Unreleased] / Added`. |

#### Golden examples to add (docs/golden/examples.md)
```calc
3+4i             #=> 3+4i
5i               #=> 0+5i
3-4i             #=> 3-4i
1.5e2+3i         #=> 150+3i
1+3e2i           #=> 1+300i
(3+4i) + (1+2i)  #=> 4+6i
(3+4i) * (1+2i)  #=> -5+10i
abs (3+4i)       #=> 5
sqrt -1          #=> 0+1i
(-1) ^ 0.5       #=> 0+1i
```
(Every line is verified against the spec examples in §12 and the task
behaviors/observable.)

#### Integration tests (CliTests.cs)
- `-e "3+4i"` → stdout `3+4i`, exit 0.
- `-e "abs (3+4i)"` → `5`.
- `-e "(-1) ^ 0.5"` → `0+1i`.
- `-e "(3+0i)"` → `3` (display collapse).

#### Impact on Existing Tests
- The golden `--check` will fail until the corpus is regenerated — regenerate in
  this step.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs:351` | `Eval_SqrtNegative_ThrowsDomain` | breaks | Rewrite to assert `sqrt -1 → ComplexValue(0,1)`; rename `..._PromotesToComplex`. |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs:46` | `Apply_SqrtNegative_ThrowsDomain` | breaks | Rewrite to assert `ComplexValue(0,1)`; rename `..._ReturnsImaginaryUnit`. |
| `tests/Calc.Integration.Tests/CliTests.cs:260` | `Cli_SqrtNegative_WritesDomainErrorExit3` | breaks | Rewrite: exit 0, stdout `0+1i`; rename `..._WritesComplexExit0`. |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | new complex cases | additive | Add cases. |
| `tests/Calc.Core.Tests/LexerTests.cs` | new complex cases | additive | Add cases. |
| `tests/Calc.Core.Tests/ParserTests.cs` | new complex case | additive | Add case. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new complex/power cases | additive | Add cases. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | generated corpus | regenerate | `python3 scripts/gen-golden.py`. |
| `tests/Calc.Integration.Tests/CliTests.cs` | new complex cases | additive | Add cases. |
| All real-arithmetic tests | — | none | Complex branch only fires when a `ComplexValue` is present. |

## Risks and Edge Cases

- **Risk: lexer mis-classifies `3in` / `5e` / `2i3` as complex.** →
  **Mitigation:** the `i` suffix is accepted only when not followed by an
  identifier-continuation char; the imaginary-part scan requires a well-formed
  number then a terminating `i`; on any failure the probe consumes nothing and
  the `+`/`-` lexes as an operator. Tests: `3in`, `3 + 4i` (spaced), `3+4`
  (no `i`).
- **Risk: complex operand reaching a real-only path (`ToDecimalOperand`,
  `ToComparable`) throws `InvalidOperationException`.** → **Mitigation:** hoist
  the complex branch to the top of `EvaluateBinary` (before Div/Mod/Pow); add a
  `ComplexValue` arm to `ToComparable` raising a clean `ErrorKind.Type`
  ("complex numbers have no ordering"). `%` and `^` on a complex operand raise a
  clean `ErrorKind.Domain`.
- **Edge case: floating noise in complex sqrt/pow (`sqrt -1` → `6e-17+1i`).** →
  **Handling:** snap each component within a small epsilon of an integer to that
  integer before constructing the `ComplexValue`, so the formatter renders
  `0+1i` not `0.0000000000000001+1i`. (Mirrors the `FromRoot` re-tightening
  already used for real roots.)
- **Edge case: `2i * 2i` → `-4+0i`.** → **Handling:** the value is
  `ComplexValue(-4, 0)`; the formatter collapses it to `-4` on display. The
  evaluator returns the complex value (Step 5 test asserts the components).
- **Edge case: `(3+0i)` literal.** → **Handling:** lexes/evaluates to
  `ComplexValue(3, 0)`, formats as `3` (collapse). Observable in the task.
- **Risk: `decimal` ↔ `double` round-trip in sqrt/pow loses precision for large
  magnitudes.** → **Mitigation:** acceptable for this slice — the spec's complex
  examples are small integers; magnitude (`abs`) uses `double.Hypot` which is
  overflow-safe; document that complex transcendental precision is `double`-
  backed (consistent with the existing real sqrt/trig path).
- **Risk: golden `--check` / reconcile pre-push hooks fail.** → **Mitigation:**
  regenerate the corpus in Step 7 and run `./scripts/ci-local.sh` before `/verify`.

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
dotnet run --project src/Calc.Cli -- -e "3+4i"          # 3+4i
dotnet run --project src/Calc.Cli -- -e "abs (3+4i)"    # 5
dotnet run --project src/Calc.Cli -- -e "(-1) ^ 0.5"    # 0+1i
dotnet run --project src/Calc.Cli -- -e "(3+0i)"        # 3   (display collapse)
```
