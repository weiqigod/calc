# Implementation Plan: P1-016

## Overview

Harden calc's numeric edge cases: confirm/lock division-and-modulo-by-zero
errors, integer-overflow→float promotion, and `0^0 == 1` (all already
implemented), and add the two genuinely missing pieces — **large-magnitude
scientific notation** in the formatter (so `9223372036854775807 + 1` prints
`9.22337e18` instead of the bare 19-digit integer) and a **float-overflow error**
for products that exceed the decimal engine's representable range (so
`1e308 * 10` raises `Error[overflow]` at exit 3 instead of failing to lex).

## Task Details

- **ID:** P1-016
- **Title:** Division-by-zero error, integer-overflow promotion, float-overflow error, power edge cases
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-014 | Complex numbers | done |

## Code Exploration Findings

### What already works (verified by running the binary on this branch)

| Observable | Current output | Verdict |
|------------|----------------|---------|
| `1 / 0` | `Error[division-by-zero] at col 3` exit 3 | ✅ already correct |
| `0 / 0` | `Error[division-by-zero] at col 3` exit 3 | ✅ already correct |
| `0 ^ 0` | `1` (IntegerValue) | ✅ already correct |
| `5 / 2` | `2.5` | ✅ already correct |
| `7 / 1` | `7.0` | ✅ correct per spec §10 (see decision D2) |
| `2 + 3.0` | `5` | ✅ already correct |
| `5 % 0` | `Error[division-by-zero]` exit 3 | ✅ already correct |

The existing machinery lives in `src/Calc.Core/Evaluation/Evaluator.cs`:

- **Division/modulo by zero** → `ErrorKind.DivisionByZero`, anchored at the
  operator span, with the hint `check that the divisor is non-zero`
  (`EvaluateBinary`, the `Div`/`Mod` guards, lines ~445-468). Already covered by
  `EvaluatorTests.Eval_DivisionByZero_*` and `Eval_ModuloByZero_*` plus
  `CliTests.Cli_DivisionByZero_*` / `Cli_ModuloByZero_*`.
- **Integer overflow → scalar promotion** via `checked(...)` in
  `IntegerArithmetic` (lines ~502-519) and `NegateInteger` (lines ~358-368). The
  promoted result is a `ScalarValue` with `IsFloat = false` (integer-origin), so
  the formatter prints it bare. Covered by
  `EvaluatorTests.Eval_IntegerOverflow_PromotesToScalar`.
- **`0^0 == 1`** via the empty-product `IntegerPow` (returns `1m` for `exp == 0`),
  covered by `EvaluatorTests.Eval_Power_IntegerResult("0 ^ 0", 1L)`.

### The two real gaps

**Gap 1 — scientific notation for large magnitudes.**
`9223372036854775807 + 1` overflows `long`, promotes to a
`ScalarValue(9223372036854775808m, IsFloat: false)`, and the formatter
(`ValueFormatter.FormatIntegerOriginScalar`) prints it bare as
`9223372036854775808`. The observable requires `9.22337e18`. The formatter has
**no scientific-notation path** at all — `ValueFormatterTests` lines 86-104 are
explicit characterization tests stating the auto→scientific switch is a *future
slice*. There is **no other P1 task** that owns notation modes (P1-015 is NaN,
P1-017 is strings), so this slice must implement the large-magnitude switch.

**Gap 2 — `1e308 * 10` → `Error[overflow]`.**
The decimal engine's range is `decimal.MaxValue ≈ 7.92e28`. The literal `1e308`
is itself out of decimal range, so `Lexer.MakeNumberToken`'s
`decimal.TryParse` fails and raises `ErrorKind.Parse "number literal is out of
range"` at exit 2 — never reaching evaluation. The observable wants
`Error[overflow]` at exit 3. See decision D3 for how this is resolved within the
decimal engine without an invasive AST change.

### Module-boundary check

All changes are in `Calc.Core` (`Evaluator`, `ValueFormatter`, optionally
`MathHelpers`) and `Lexer`. None introduce I/O — the `Calc.Core` zero-I/O
boundary is preserved. Errors are modelled as `CalcError` with the existing
`ErrorKind.Overflow` and `ErrorKind.DivisionByZero` members (no enum change
needed). Exit-code mapping is already correct: `Program.RunSource` maps any
non-`Parse` `CalcError` to exit 3, so a new `ErrorKind.Overflow` automatically
exits 3.

## Key Decisions (open questions resolved)

- **D1 — Scientific notation is in scope.** The observable `9.22337e18` forces a
  formatter change and no other backlog task owns it. Implement the
  large-magnitude branch of the spec's `auto` notation (§10). The small-magnitude
  (`< 10^-4`) branch is **out of scope** for this slice — it is not in any P1-016
  behavior, and the existing `Format_SmallDecimalFloat_InterimFixed_Characterization`
  tests deliberately lock the interim fixed-point behavior. Leaving them
  untouched keeps the slice tightly scoped.

- **D2 — `7 / 1` prints `7.0`, not `7`.** The task observable line says `7`, but
  the spec (§10, line 1543: `7 / 1  # 7.0`), the existing golden corpus
  (`7 / 1 #=> 7.0`), and the `Eval_Division_ReturnsScalarValue` /
  `Cli_NumericLiterals` tests all say `7.0`. Per CLAUDE.md ("if the two disagree
  on behaviour, the product spec wins") the observable bullet is a typo; we keep
  `7.0`. No code change — already correct.

- **D3 — Float overflow detection point.** With a decimal engine there is no
  IEEE `Inf`; the representable ceiling *is* `decimal.MaxValue`. Two sub-cases:
  - **A literal beyond decimal range** (`1e308`, `8e28`) currently raises
    `ErrorKind.Parse` at lex time. We change the lexer so an out-of-decimal-range
    *float* literal is no longer a hard parse error: it is lexed as an
    **overflow-sentinel float token** that, when evaluated, raises
    `ErrorKind.Overflow` ("result exceeds representable range", spec §1779).
    This makes `1e308 * 10` (and the bare `1e308`) report overflow at exit 3,
    matching the observable, while still rejecting genuinely malformed literals
    (`1e`, `0xG1`) as parse errors. *(See D3-impl for the concrete mechanism and
    the lighter-touch alternative considered.)*
  - **An arithmetic product that overflows decimal** (e.g. `1e28 * 1e28`) raises
    `ErrorKind.Overflow` by wrapping the `*`/`+`/`-` decimal operations in a
    `try/catch (OverflowException)` in `DecimalArithmetic`. This is the
    general-case guard; D3's literal handling funnels the `1e308 * 10` observable
    through the same `ErrorKind.Overflow` outcome.

- **D3-impl — Mechanism for the out-of-range literal.** The minimal, surgical
  choice: in `Lexer.MakeNumberToken`, when a float lexeme fails
  `decimal.TryParse` due to range (but is otherwise a well-formed numeric
  literal — digits, optional `.`, optional `e[+/-]digits`), emit a
  `TokenKind.Float` token carrying a dedicated **overflow sentinel**
  (`ScalarOverflow` marker) rather than throwing. The parser already turns a
  `Float` token into a `NumberLiteral`; we add an `IsOverflow` flag to
  `NumberLiteral` (default `false`). The evaluator's `NumberLiteral` arm raises
  `ErrorKind.Overflow` when `IsOverflow` is set. This keeps the overflow as a
  *runtime* (exit 3) failure, exactly as the observable requires, and confines
  the change to four well-understood files. Malformed literals (`1e`, `0xGG`)
  still throw `ErrorKind.Parse` because they never reach the range check.

- **D4 — Scientific mantissa shows 6 significant figures.** Every scientific
  example in the spec (`1.23457e9`, `1.23e-3`, `1.23456e4`) and the task
  observable (`9.22337e18`) use ≤ 6 significant figures, with `1.23457e9` and
  `9.22337e18` both being exactly 6. The default precision is 12, but rendering
  12 sig figs would give `9.22337203685e18`, contradicting the observable.
  Resolution: the scientific path rounds the mantissa to **6 significant
  figures** (trailing zeros trimmed, decimal point dropped if the mantissa is a
  whole number). This is documented as a deliberate, observable-driven choice; a
  later `--precision`-aware notation task may generalise it. (Fixed-point output
  is unchanged and keeps its 12-sig-fig behavior.)

- **D5 — Scientific switch threshold.** Spec §10: `auto` switches when
  `magnitude > 10^precision` (with precision 12 → magnitude > 12, i.e. ≥ 13
  integer digits). This must NOT fire for the locked goldens
  `100000000000 / 1 #=> 100000000000.0` (magnitude 11) or the
  `Format_LargeWholeFloat_KeepsDecimalPoint` cases up to `1000000000000.0`
  (magnitude 12). Using a strict `> 12` threshold keeps all of those in
  fixed-point and switches `9223372036854775808` (magnitude 18) to scientific.
  Applies to both `FormatFloat` (IsFloat scalars) and
  `FormatIntegerOriginScalar` (integer-overflow-origin scalars). It does **not**
  apply to `IntegerValue` (those are ≤ `long.MaxValue`, magnitude ≤ 18, and the
  observable's switch happens only after the overflow promotes to a *scalar*) —
  but see Risk R3.

## Implementation Steps

Ordered by blast radius: formatter scientific path first (self-contained, no
caller changes), then the decimal-arithmetic overflow guard (one method), then
the lexer/AST/evaluator overflow-literal path (cross-file), then the
golden/integration locks.

---

### Step 1: Scientific notation in `ValueFormatter` (Gap 1)

**Rationale:** Smallest blast radius — the formatter is a leaf with one public
entry (`Format`), no other module depends on its internals, and the change is
guarded by a magnitude threshold so existing fixed-point output is untouched.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | Add a shared `FormatScientific` helper and a magnitude-threshold branch in `FormatFloat` and `FormatIntegerOriginScalar`. |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | Add scientific-notation theory cases (RED first). |

#### Current Code (`FormatIntegerOriginScalar`, lines 116-133)

```csharp
private static string FormatIntegerOriginScalar(decimal value, int precision)
{
    if (value == 0m)
    {
        return "0";
    }

    var magnitude = (int)Math.Floor(Math.Log10((double)Math.Abs(value)));
    var places = Math.Max(0, precision - magnitude - 1);
    var text = value.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    if (text.Contains('.'))
    {
        text = text.TrimEnd('0').TrimEnd('.');
    }

    return text;
}
```

#### New Code (add threshold branch; mirror in `FormatFloat`)

```csharp
// Spec §10 `auto`: switch to scientific when the integer magnitude exceeds
// 10^precision (with the default precision 12 this is magnitude > 12, i.e.
// ≥ 13 integer digits). Below the threshold we keep the existing fixed-point
// rendering so every locked golden (100000000000.0, etc.) is unchanged.
private const int ScientificSignificantDigits = 6; // D4: matches spec & observable examples

private static string FormatIntegerOriginScalar(decimal value, int precision)
{
    if (value == 0m)
    {
        return "0";
    }

    var magnitude = (int)Math.Floor(Math.Log10((double)Math.Abs(value)));
    if (magnitude > precision)
    {
        return FormatScientific(value, magnitude);
    }

    var places = Math.Max(0, precision - magnitude - 1);
    var text = value.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    if (text.Contains('.'))
    {
        text = text.TrimEnd('0').TrimEnd('.');
    }

    return text;
}

// Render `value` in `auto`/scientific form: one digit before the point, a
// mantissa rounded to ScientificSignificantDigits significant figures with
// trailing zeros trimmed, and a bare integer exponent — e.g.
// 9223372036854775808 → "9.22337e18". The decimal point is dropped when the
// rounded mantissa is whole (so 1e20 → "1e20", not "1.0e20").
private static string FormatScientific(decimal value, int magnitude)
{
    var mantissa = value / Pow10(magnitude);                 // exact decimal scaling
    var rounded = Math.Round(mantissa, ScientificSignificantDigits - 1,
        MidpointRounding.ToEven);                            // 6 sig figs ⇒ 5 decimals
    var text = rounded.ToString(
        "F" + (ScientificSignificantDigits - 1).ToString(CultureInfo.InvariantCulture),
        CultureInfo.InvariantCulture);
    if (text.Contains('.'))
    {
        text = text.TrimEnd('0').TrimEnd('.');
    }

    return $"{text}e{magnitude.ToString(CultureInfo.InvariantCulture)}";
}

// 10^n as an exact decimal for |n| within decimal's range. n here is the
// magnitude of an in-range decimal, so it is always ≤ 28.
private static decimal Pow10(int n)
{
    var result = 1m;
    for (var i = 0; i < n; i++)
    {
        result *= 10m;
    }

    return result;
}
```

`FormatFloat` (IsFloat scalars, lines 85-110) gets the identical
`if (magnitude > precision) return FormatScientific(value, magnitude);` guard
inserted right after the `value == 0m` check, before the fixed-point path.

#### Tests to Write FIRST (RED phase) — `ValueFormatterTests.cs`

```csharp
[Theory]
// Integer-overflow-origin scalars (IsFloat: false) at magnitude > precision.
[InlineData("9223372036854775808", "9.22337e18")] // long.MaxValue + 1 (observable)
[InlineData("10000000000000",      "1e13")]        // exactly magnitude 13 (boundary: switches)
[InlineData("12345678901234567",   "1.23457e16")]  // mantissa rounds to 6 sig figs
public void Format_LargeIntegerOriginScalar_UsesScientific(string input, string expected)
{
    var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: false);
    Assert.Equal(expected, ValueFormatter.Format(value));
}

[Theory]
// IsFloat: true (division-origin) scalars switch on the same threshold.
[InlineData("10000000000000", "1e13")]
public void Format_LargeFloatScalar_UsesScientific(string input, string expected)
{
    var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: true);
    Assert.Equal(expected, ValueFormatter.Format(value));
}

[Theory]
// Below the threshold must stay fixed-point (regression guard for the locked goldens).
[InlineData("1000000000000")] // magnitude 12 → fixed-point, NOT scientific
public void Format_AtThreshold_StaysFixedPoint(string input)
{
    var value = new ScalarValue(decimal.Parse(input, CultureInfo.InvariantCulture), IsFloat: false);
    Assert.DoesNotContain("e", ValueFormatter.Format(value));
}
```

#### Impact on Existing Tests

- `Format_LargeWholeFloat_KeepsDecimalPoint` (`1000000000000.0`, magnitude 12) —
  **must still pass**: threshold is strict `> precision` (> 12), magnitude 12
  stays fixed-point. Verify it is green after the change.
- `Format_SmallDecimalFloat_InterimFixed_Characterization` — unaffected (small
  magnitudes, no threshold crossing). Left intentionally untouched (D1).
- Golden `100000000000 / 1 #=> 100000000000.0` (magnitude 11) — unaffected.

---

### Step 2: Decimal-arithmetic overflow guard (Gap 2, general case)

**Rationale:** One self-contained method (`DecimalArithmetic`) plus its
integer-fallback caller; converts a would-be `OverflowException` (a programmer
bug today) into a modelled `ErrorKind.Overflow`. No signature change visible
outside the evaluator.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Wrap `DecimalArithmetic` in overflow handling; thread the operator span so the error anchors correctly. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add an overflowing-product test (RED first). |

#### Current Code (`Evaluator.cs`)

`DecimalArithmetic` (lines 521-530) is a static helper with no span; the two
call sites are `IntegerArithmetic`'s catch block (line 517) and the scalar path
(line 496-499). The decimal `+ - *` can throw `OverflowException` for products
near `decimal.MaxValue`.

```csharp
// Any scalar operand promotes both to decimal. Booleans raise a type error here.
return new ScalarValue(DecimalArithmetic(
    ToDecimalOperand(left, node.OperatorSpan),
    ToDecimalOperand(right, node.OperatorSpan),
    node.Op));
```

```csharp
private static decimal DecimalArithmetic(decimal left, decimal right, BinaryOperator op) => op switch
{
    BinaryOperator.Add => left + right,
    BinaryOperator.Sub => left - right,
    BinaryOperator.Mul => left * right,
    _ => throw new InvalidOperationException($"unhandled operator {op}"),
};
```

#### New Code

Add a span-aware wrapper and route both call sites through it:

```csharp
// Decimal +, -, * with overflow modelled as a user-facing error. Exceeding
// decimal's range (≈ 7.92e28) is calc's float-overflow point — there is no
// IEEE Inf in the decimal engine (spec §1494, §1529).
private static decimal DecimalArithmeticChecked(
    decimal left, decimal right, BinaryOperator op, SourceSpan operatorSpan)
{
    try
    {
        return DecimalArithmetic(left, right, op);
    }
    catch (OverflowException)
    {
        throw new CalcError(
            ErrorKind.Overflow,
            operatorSpan,
            "result exceeds representable range",
            hint: "the decimal engine caps magnitudes near 7.9e28");
    }
}
```

- Scalar path (line ~496): call `DecimalArithmeticChecked(..., node.OperatorSpan)`.
- `IntegerArithmetic` fallback (line ~517): this catch already only runs for
  `Add/Sub/Mul` on two `long`s, whose decimal sum/product is ≤ ~3.4e38 in the
  worst case (`long.MinValue * long.MinValue ≈ 8.5e37`) which **exceeds decimal
  range** — so this path can also overflow. Thread a span in: change
  `IntegerArithmetic` to accept `SourceSpan operatorSpan` and call
  `DecimalArithmeticChecked`. Caller at line ~492 passes `node.OperatorSpan`.

#### Tests to Write FIRST (RED phase) — `EvaluatorTests.cs`

```csharp
[Theory]
[InlineData("1e28 * 1e28")]   // product ≈ 1e56, far past decimal max → overflow
[InlineData("7e28 * 7e28")]   // both operands in range, product overflows
public void Eval_DecimalProductOverflow_ThrowsOverflow(string src)
{
    var error = Assert.Throws<CalcError>(() => Evaluate(src));
    Assert.Equal(ErrorKind.Overflow, error.Kind);
}
```

#### Impact on Existing Tests

- `Eval_IntegerOverflow_PromotesToScalar` (`long.MaxValue + 1`) — **must still
  pass**: `9223372036854775807 + 1 = 9223372036854775808m` is well within decimal
  range, so the `checked` long-overflow still falls through to a successful
  decimal add (no `OverflowException`). Verify green.
- `Eval_OversizedLiteral_ReturnsScalarValue` — unaffected (no arithmetic).

---

### Step 3: Out-of-decimal-range float literal → runtime overflow (Gap 2, `1e308`)

**Rationale:** Cross-file (lexer → AST node → evaluator), so it comes after the
self-contained steps. Turns the lex-time `Error[parse]` for `1e308` into a
runtime `Error[overflow]` (exit 3), satisfying the `1e308 * 10` observable while
preserving parse errors for genuinely malformed literals.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/NumberLiteral.cs` | modify | Add `bool IsOverflow = false`. |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | In `MakeNumberToken`, emit an overflow-sentinel `Float` token instead of throwing when an otherwise-valid float lexeme is out of decimal range. |
| `src/Calc.Core/Parsing/Parser.cs` | modify | Propagate the overflow flag from the float token into `NumberLiteral`. |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | The `NumberLiteral` arm raises `ErrorKind.Overflow` when `IsOverflow`. |
| `tests/Calc.Core.Tests/EvaluatorTests.cs`, `LexerTests.cs`, `ParserTests.cs` | modify | RED tests for each layer. |

#### Current Code

`Lexer.MakeNumberToken` (lines 556-575):

```csharp
if (!decimal.TryParse(lexeme, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
{
    throw new CalcError(ErrorKind.Parse, span, "number literal is out of range");
}
```

`NumberLiteral` (Ast):

```csharp
public sealed record NumberLiteral(decimal Value, bool IsInteger, bool IsFloat = false) : Expr;
```

`Evaluator.Evaluate` NumberLiteral arms (lines 97-101):

```csharp
NumberLiteral { IsInteger: true } n => new IntegerValue((long)n.Value),
NumberLiteral n => new ScalarValue(n.Value, IsFloat: n.IsFloat),
```

#### New Code

`NumberLiteral`:

```csharp
public sealed record NumberLiteral(decimal Value, bool IsInteger, bool IsFloat = false, bool IsOverflow = false) : Expr;
```

`Lexer.MakeNumberToken` — distinguish range-overflow from malformed. The lexeme
reaching `MakeNumberToken` with `couldBeFloat == true` has *already* passed the
exponent-syntax scan (`ScanExponent` throws `Parse` on a missing exponent
digit), so a `decimal.TryParse` failure here is **always** a magnitude-overflow,
not a syntax error. Emit a sentinel token instead of throwing:

```csharp
if (!decimal.TryParse(lexeme, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
{
    // Well-formed but beyond decimal's ≈7.9e28 range (e.g. 1e308). This is a
    // *runtime* float-overflow (exit 3), not a parse error: carry a sentinel
    // value (decimal.Zero) and mark the token so the evaluator raises
    // ErrorKind.Overflow. Malformed literals never reach here — ScanExponent /
    // the digit scan reject them as ErrorKind.Parse upstream.
    return new Token(TokenKind.Float, lexeme, span, OverflowSentinel);
}
```

The token payload uses a dedicated marker the parser recognises. The simplest
encoding that does not perturb the existing `(decimal value)` payload contract:
box a distinct sentinel type, e.g.

```csharp
internal readonly record struct ScalarOverflow; // marker payload for an out-of-range float literal
private static readonly object OverflowSentinel = new ScalarOverflow();
```

`Parser` — where a `Float` token becomes a `NumberLiteral`, check the payload:

```csharp
// Existing: var value = (decimal)token.Value; new NumberLiteral(value, IsInteger: false, IsFloat: true)
NumberLiteral node = token.Value is ScalarOverflow
    ? new NumberLiteral(decimal.Zero, IsInteger: false, IsFloat: true, IsOverflow: true)
    : new NumberLiteral((decimal)token.Value, IsInteger: false, IsFloat: true);
```

`Evaluator.Evaluate` — overflow arm before the normal scalar arm:

```csharp
NumberLiteral { IsOverflow: true } n => throw new CalcError(
    ErrorKind.Overflow, n.Span,
    "result exceeds representable range",
    hint: "the decimal engine caps magnitudes near 7.9e28"),
NumberLiteral { IsInteger: true } n => new IntegerValue((long)n.Value),
NumberLiteral n => new ScalarValue(n.Value, IsFloat: n.IsFloat),
```

> **Note on `1e308 * 10`:** with this change, `1e308` evaluates to
> `Error[overflow]` on its own; in a binary `*`, the left operand is evaluated
> first (`Evaluator.EvaluateBinary` calls `Evaluate(node.Left, env)` at line
> 415) and raises before the multiply. The error anchors at the literal's span.
> The observable only checks the kind/exit, so the anchor column is not asserted.

#### Tests to Write FIRST (RED phase)

`LexerTests.cs` — an out-of-range float lexes to a `Float` token (no throw):

```csharp
[Fact]
public void Tokenize_OutOfRangeFloatLiteral_ProducesFloatTokenNotParseError()
{
    var tokens = new Lexer("1e308").Tokenize();
    Assert.Equal(TokenKind.Float, tokens[0].Kind);   // sentinel float, not a thrown Parse error
}
```

`EvaluatorTests.cs`:

```csharp
[Theory]
[InlineData("1e308")]
[InlineData("1e308 * 10")]
public void Eval_OutOfRangeFloatLiteral_ThrowsOverflow(string src)
{
    var error = Assert.Throws<CalcError>(() => Evaluate(src));
    Assert.Equal(ErrorKind.Overflow, error.Kind);
}
```

#### Impact on Existing Tests

- `Cli_MalformedLiteral_WritesParseErrorExit2` — cases `1e`, `0xG1`, `0b102`
  must **still** be `Error[parse]` exit 2. They fail upstream (`ScanExponent` /
  radix-digit validation) before `MakeNumberToken`'s range check, so they are
  unaffected. **Verify green** — this is the key regression risk for Step 3.
- `Eval_OversizedLiteral_ReturnsScalarValue` (`99999999999999999999999999`,
  ~1e26, in decimal range) — unaffected; it parses to a real decimal, not the
  sentinel.
- Any `ParserTests` asserting on `NumberLiteral` construction — the added
  optional `IsOverflow = false` parameter is source-compatible; record equality
  in existing tests still holds (defaults match). **Verify green.**

---

### Step 4: Golden + integration locks (Definition of Done)

**Rationale:** Last — locks the now-correct behavior in the unfakeable corpus and
the real-binary integration suite. Depends on Steps 1-3 being green.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `calc`-tagged P1-016 section with `#=>` assertions. |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` (CI runs `--check`). |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add division-by-zero (lock), overflow, and promotion integration tests. |

#### New Golden Cases (`docs/golden/examples.md`)

```calc
## Numeric edge cases (spec §12) — P1-016

9223372036854775807 + 1   #=> 9.22337e18
0 ^ 0                       #=> 1
5 / 2                       #=> 2.5
7 / 1                       #=> 7.0
2 + 3.0                     #=> 5
```

> Error-producing examples (`1 / 0`, `1e308 * 10`) are **not** added as goldens —
> the golden runner (`Interpreter.Run`) throws on error and the corpus format
> only captures successful `input #=> output` pairs. Those are covered by the
> integration tests below (which assert on stderr + exit code) and the unit tests.
> After editing the spec/examples, run `python3 scripts/gen-golden.py` and commit
> the regenerated `.tsv` (pre-push + CI run `--check`).

#### New Integration Tests (`CliTests.cs`)

```csharp
// --- P1-016: numeric edge cases (overflow, promotion) ---

[Fact]
public void Cli_IntegerOverflow_PromotesToScientificFloat_Exit0()
{
    var result = RunCli("-e", "9223372036854775807 + 1");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("9.22337e18", result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_FloatOverflow_WritesOverflowErrorExit3()
{
    var result = RunCli("-e", "1e308 * 10");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[overflow]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_ZeroPowZero_PrintsOne_Exit0()
{
    var result = RunCli("-e", "0 ^ 0");
    Assert.Equal(0, result.ExitCode);
    Assert.Equal("1", result.Stdout.Trim());
}

[Theory]
[InlineData("1 / 0")]
[InlineData("0 / 0")]
public void Cli_DivisionByZero_AlwaysErrorsExit3(string expr)
{
    var result = RunCli("-e", expr);
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[division-by-zero]", result.Stderr);
}
```

#### Impact on Existing Tests

- No existing integration test is removed or changed; only additions. The new
  golden block adds rows; `gen-golden.py --check` will pass once the `.tsv` is
  regenerated and committed.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `ValueFormatterTests.cs` | `Format_LargeWholeFloat_KeepsDecimalPoint` | none (threshold strict `>12`) | verify green |
| `ValueFormatterTests.cs` | `Format_SmallDecimalFloat_InterimFixed_Characterization` | none | verify green; leave untouched (D1) |
| `ValueFormatterTests.cs` | new scientific theories | added | write first (RED) |
| `EvaluatorTests.cs` | `Eval_IntegerOverflow_PromotesToScalar` | none (in decimal range) | verify green |
| `EvaluatorTests.cs` | `Eval_Power_IntegerResult("0 ^ 0")` | none | verify green |
| `EvaluatorTests.cs` | new overflow theories | added | write first (RED) |
| `LexerTests.cs` | `1e` malformed cases | none (rejected upstream) | verify green |
| `LexerTests.cs` | new out-of-range-float test | added | write first (RED) |
| `ParserTests.cs` | NumberLiteral construction | none (optional param) | verify green |
| `CliTests.cs` | `Cli_MalformedLiteral_WritesParseErrorExit2` | none (rejected upstream) | **verify green (key risk)** |
| `CliTests.cs` | `Cli_DivisionByZero_*`, `Cli_NumericLiterals_*` | none | verify green |
| `CliTests.cs` | new P1-016 integration tests | added | write first (RED) |
| `golden-examples.tsv` | (generated) | regenerated | `gen-golden.py`, commit |

## Risks and Edge Cases

- **R1 — Malformed-literal regression (Step 3).** Making `MakeNumberToken` emit a
  token instead of throwing could accidentally swallow a real parse error.
  → **Mitigation:** the range-overflow branch is reached only *after*
  `ScanExponent` and the digit scans have validated syntax; `1e`, `0xG1`,
  `0b102` throw `ErrorKind.Parse` before it. The `Cli_MalformedLiteral_*` theory
  is the explicit regression guard — it must stay green.

- **R2 — `decimal.Round` / `Pow10` for the scientific mantissa.** Scaling
  `value / 10^magnitude` for a 19-digit decimal must not itself lose precision or
  overflow. → **Mitigation:** `value` is in-range decimal (≤ ~7.9e28, magnitude
  ≤ 28), `Pow10(magnitude)` is exact, and the quotient is in `[1, 10)`. Rounding
  to 5 decimals (6 sig figs) is safe. Add the boundary case
  `12345678901234567 → 1.23457e16` to lock mantissa rounding.

- **R3 — `IntegerValue` is never rendered in scientific notation.** A bare
  19-digit `IntegerValue` (e.g. `9223372036854775807` itself, magnitude 18 ≤
  long range) still prints in full. This is correct for the observable, which
  switches to scientific only after the value *overflows* into a `ScalarValue`.
  We deliberately do **not** add a scientific path to `IntegerValue.Format`
  (no behavior or observable requires it; it would change `Cli_OversizedLiteral`
  expectations). → Documented, no action.

- **R4 — `0^0` for non-integer operands.** `0.0 ^ 0` (scalar base) currently
  yields `1` via the empty-product `IntegerPow` returning `1m` → `ScalarValue(1)`
  → prints `1`. Spec convention holds for both integer and float zero. → Add a
  defensive unit case `0.0 ^ 0 #=> 1` if not already covered.

- **Edge case — `5 / (3 - 3)` (computed zero divisor).** Already handled and
  tested (`Eval_DivisionByZero_ThrowsCalcError`); no change.

- **Edge case — negative-overflow literal `-1e308`.** Parses as unary minus over
  the overflow-sentinel literal; the literal raises `ErrorKind.Overflow` before
  negation. Add a unit case to confirm exit 3.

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
dotnet run --project src/Calc.Cli -- -e "1 / 0"                       # Error[division-by-zero], exit 3
dotnet run --project src/Calc.Cli -- -e "9223372036854775807 + 1"     # 9.22337e18, exit 0
dotnet run --project src/Calc.Cli -- -e "0 ^ 0"                       # 1, exit 0
dotnet run --project src/Calc.Cli -- -e "1e308 * 10"                  # Error[overflow], exit 3
dotnet run --project src/Calc.Cli -- -e "5 / 2"                       # 2.5
dotnet run --project src/Calc.Cli -- -e "7 / 1"                       # 7.0  (spec wins over observable typo, D2)
dotnet run --project src/Calc.Cli -- -e "2 + 3.0"                     # 5
```
