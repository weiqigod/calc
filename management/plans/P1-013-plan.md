# Implementation Plan: P1-013

## Overview
Extend the `Calc.Core` lexer to recognise three new numeric literal forms —
scientific-notation floats (`1.23e-4`, `1.5e2`), hexadecimal integers (`0xFF`),
and binary integers (`0b1010`) — producing `IntegerValue`/`ScalarValue` as
appropriate, with malformed literals raising `ErrorKind.Parse` at an accurate
span. Display reuses the existing P1-001 precision-12 fixed-point formatter; no
formatter change is required to hit the observable.

## Task Details
- **ID:** P1-013
- **Title:** Scientific notation + hex/binary integer literals
- **Phase:** P1: Core Calculator
- **Priority:** 2
- **Complexity:** low

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P1-002 | Power, modulo, unary minus | done |

## Key Architectural Decisions

These decisions resolve the open questions surfaced during exploration. They are
documented here because they are load-bearing for the parser/evaluator contract.

1. **Hex and binary literals are always integers.** `0xFF`, `0xff`, and `0b1010`
   are whole numbers by construction. The lexer pre-parses them to a boxed
   `long` (or a boxed `decimal` when the magnitude exceeds `long.MaxValue`,
   mirroring the existing oversized-decimal-literal path at `Lexer.ParseInteger`).
   They keep `TokenKind.Integer`, so the parser's existing `long → IntegerValue`
   and `decimal → ScalarValue(IsFloat:false)` arms render them bare. Hex is
   case-insensitive in **both** the digits (`0xFF` == `0xff`) and the prefix is
   lowercase only (`0x`/`0b`); an uppercase `0X`/`0B` prefix is out of scope and
   left as a parse error (spec §4 shows only lowercase prefixes — this is the
   spec-faithful minimum; uppercase-prefix support is not in any behavior).

2. **Scientific-notation literals discriminate integer vs. float by VALUE, not
   by lexeme.** The behaviors are explicit and authoritative: `1.5e2` prints
   `150` (bare integer) and `2e3 * 2` prints `4000` (bare), while `1.23e-4`
   prints `0.000123` (float). The current parser discriminates float-ness via
   `token.Lexeme.Contains('.')` — this is **wrong** for scientific notation
   (`1.5e2` contains a `.` but is whole; `2e3` has no `.` but uses float syntax).
   Resolution: the lexer computes the literal's `decimal` value and chooses the
   boxed payload by value —
   - whole number within `long` range → boxed `long` → `IntegerValue` (bare),
   - otherwise → a new `TokenKind.Float` carrying a boxed `decimal` → the parser
     produces a true-float `NumberLiteral(IsFloat: true)` → `ScalarValue(IsFloat:
     true)`.

3. **Introduce `TokenKind.Float`** rather than overloading `TokenKind.Integer`
   with a lexeme sniff. The engineering design (§3.1, line 310) already names a
   `Float` token kind (`1.23, 1.23e-4`). Making the parser kind-driven removes
   the fragile `Contains('.')` check entirely and fixes the latent ambiguity for
   plain decimal-point literals too. **Migration of existing decimal-point
   literals (`3.7`) to `TokenKind.Float` is IN SCOPE** because the parser arm is
   shared; the two existing lexer tests that assert `TokenKind.Integer` for the
   `42`/`2x` whole-number cases are unaffected (those stay `Integer`). No test
   currently asserts the token *kind* of a decimal-point literal, so the
   migration breaks nothing in the lexer suite (verified: only whole-number
   `Integer` assertions exist).

4. **No formatter change.** Verified empirically against the current build:
   `5 / 40000` → `0.000125` and a `ScalarValue(0.000123m, IsFloat:true)` →
   `0.000123`. The auto→scientific notation switch (spec §10) is a *separate*
   slice and is NOT triggered by any P1-013 observable (all targets have
   magnitude ≥ 10^-4). `ValueFormatter` is untouched.

5. **Lexer ownership of the `e`/`E` exponent.** Today `2e3` lexes as
   `Integer(2)` + `Identifier(e3)`. The number scanner must consume `e`/`E` —
   plus an optional `+`/`-` sign and the mandatory exponent digits — as part of
   the number when it directly follows a digit run or fractional part. A bare
   `1e` (no exponent digits) is `ErrorKind.Parse`.

## Implementation Steps

Steps are ordered by blast radius: the AST/token vocabulary first (smallest,
additive), then the lexer (the bulk of the work), then the one parser arm that
consumes the new token kind, then docs/golden and integration.

---

### Step 1: Add `TokenKind.Float`
**Rationale:** A pure additive enum change with zero behavioural effect until the
lexer emits it. Lands the vocabulary the later steps depend on; nothing breaks.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | add the `Float` member + doc comment |

#### New Code
```csharp
    /// <summary>A run of decimal digits, e.g. <c>42</c>, or a hex/binary integer
    /// literal (<c>0xFF</c>, <c>0b1010</c>).</summary>
    Integer,

    /// <summary>A floating-point literal: a decimal-point form (<c>3.7</c>) or
    /// scientific notation (<c>1.23e-4</c>) whose value is not a whole number.</summary>
    Float,
```

#### Tests to Write FIRST (RED phase)
No standalone test for the enum member; it is exercised by Step 2's lexer tests
(`Tokenize_ScientificFloat_ProducesFloatToken`).

#### Impact on Existing Tests
- None. Additive enum value.

---

### Step 2: Teach the lexer the three new literal forms
**Rationale:** This is the heart of the slice. All token production lives here;
doing it before the parser change means the parser step has real tokens to
consume. The number-scanning branch in `Tokenize` is the only code path touched.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/Lexer.cs` | modify | hex/binary prefix scan; exponent scan; value-based Integer/Float emission; new error helpers |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | add scientific/hex/binary/ malformed test cases |

#### Current Code (the digit branch, `Lexer.Tokenize`, lines ~69-102)
```csharp
            if (char.IsAsciiDigit(c))
            {
                var start = i;
                var startColumn = column;
                while (i < _source.Length && char.IsAsciiDigit(_source[i]))
                {
                    i++;
                    column++;
                }

                // Optional fractional part: digits '.' digits makes a decimal literal.
                var hasDecimalPoint = i < _source.Length && _source[i] == '.'
                    && i + 1 < _source.Length && char.IsAsciiDigit(_source[i + 1]);
                if (hasDecimalPoint)
                {
                    i++; // consume '.'
                    column++;
                    while (i < _source.Length && char.IsAsciiDigit(_source[i]))
                    {
                        i++;
                        column++;
                    }

                    var decimalLexeme = _source[start..i];
                    var decimalSpan = new SourceSpan(line, startColumn, decimalLexeme.Length);
                    tokens.Add(new Token(TokenKind.Integer, decimalLexeme, decimalSpan, ParseDecimalLiteral(decimalLexeme, decimalSpan)));
                    continue;
                }

                var lexeme = _source[start..i];
                var span = new SourceSpan(line, startColumn, lexeme.Length);
                tokens.Add(new Token(TokenKind.Integer, lexeme, span, ParseInteger(lexeme, span)));
                continue;
            }
```

#### New Code (shape — the digit branch after the change)
```csharp
            if (char.IsAsciiDigit(c))
            {
                var start = i;
                var startColumn = column;

                // Radix-prefixed integer literals: 0x.. (hex) and 0b.. (binary).
                // The prefix is recognised only when '0' is immediately followed by
                // 'x'/'b'; otherwise '0' begins an ordinary decimal run.
                if (c == '0' && i + 1 < _source.Length
                    && (_source[i + 1] == 'x' || _source[i + 1] == 'b'))
                {
                    var radixToken = ScanRadixInteger(ref i, ref column, line, start, startColumn);
                    tokens.Add(radixToken);
                    continue;
                }

                while (i < _source.Length && char.IsAsciiDigit(_source[i]))
                {
                    i++;
                    column++;
                }

                // Optional fractional part: digits '.' digits.
                var hasFraction = i < _source.Length && _source[i] == '.'
                    && i + 1 < _source.Length && char.IsAsciiDigit(_source[i + 1]);
                if (hasFraction)
                {
                    i++; column++;                       // consume '.'
                    while (i < _source.Length && char.IsAsciiDigit(_source[i]))
                    {
                        i++; column++;
                    }
                }

                // Optional exponent: e/E, optional sign, mandatory digits.
                var hasExponent = i < _source.Length && (_source[i] == 'e' || _source[i] == 'E');
                if (hasExponent)
                {
                    ScanExponent(ref i, ref column, line, startColumn);  // throws on missing digits
                }

                var lexeme = _source[start..i];
                var span = new SourceSpan(line, startColumn, lexeme.Length);

                // A literal is FLOAT-valued only when its decimal value is not a
                // whole number representable as a long. Both '.' and 'e' forms are
                // routed through the same value-based decision so 1.5e2 → 150
                // (Integer) and 1.23e-4 → 0.000123 (Float).
                tokens.Add(MakeNumberToken(lexeme, span, hasFraction || hasExponent));
                continue;
            }
```

New private helpers (signatures):
```csharp
// Scan a 0x.. / 0b.. radix-prefixed integer starting at the '0'. Advances i/column
// past the whole literal. Throws ErrorKind.Parse for a missing/illegal digit.
private Token ScanRadixInteger(ref int i, ref int column, int line, int start, int startColumn);

// Scan an exponent suffix (e/E [sign] digits) starting at the 'e'/'E'. Advances
// i/column. Throws ErrorKind.Parse at the span start when no exponent digit follows.
private void ScanExponent(ref int i, ref int column, int line, int startColumn);

// Build an Integer or Float token from a decimal/scientific lexeme. When
// `couldBeFloat` is false the lexeme is a plain digit run (delegates to the
// existing ParseInteger). When true, parse the value and emit:
//   whole number within long range  → TokenKind.Integer, boxed long
//   otherwise                        → TokenKind.Float,   boxed decimal
private static Token MakeNumberToken(string lexeme, SourceSpan span, bool couldBeFloat);

// Parse the digits of a 0x/0b literal to a boxed long (or decimal if it overflows
// long but fits decimal). Throws ErrorKind.Parse if it exceeds decimal range or
// has no digits.
private static object ParseRadixDigits(ReadOnlySpan<char> digits, int radix, SourceSpan span);
```

Notes on `MakeNumberToken` value logic:
- Parse with `decimal.TryParse(lexeme, NumberStyles.Float, InvariantCulture, ...)`.
- `var isWhole = value == decimal.Truncate(value);`
- whole && `value` within `[long.MinValue, long.MaxValue]` → `Token(Integer, …, (long)value)`.
- else → `Token(Float, …, value)`.
- Out-of-decimal-range mantissa/exponent (`1e400`) → `ErrorKind.Parse`
  ("number literal is out of range") at the literal span.

#### Tests to Write FIRST (RED phase)
```csharp
// --- P1-013: scientific notation ---
[Theory]
[InlineData("1.5e2")]      // value 150 → whole → Integer token
[InlineData("2e3")]        // value 2000 → whole → Integer token
public void Tokenize_WholeValuedScientific_ProducesIntegerToken(string src)
{
    var tokens = new Lexer(src).Tokenize();
    Assert.Equal(TokenKind.Integer, tokens[0].Kind);
    Assert.Equal(src, tokens[0].Lexeme);
    Assert.IsType<long>(tokens[0].Value);
}

[Theory]
[InlineData("1.23e-4")]    // 0.000123 → Float token
[InlineData("1.5e-1")]     // 0.15     → Float token
public void Tokenize_FractionalScientific_ProducesFloatToken(string src)
{
    var tokens = new Lexer(src).Tokenize();
    Assert.Equal(TokenKind.Float, tokens[0].Kind);
    Assert.IsType<decimal>(tokens[0].Value);
}

[Fact]
public void Tokenize_DecimalPointLiteral_ProducesFloatToken()
{
    // Migration: 3.7 now lexes as Float (was Integer w/ boxed decimal).
    var tokens = new Lexer("3.7").Tokenize();
    Assert.Equal(TokenKind.Float, tokens[0].Kind);
}

[Theory]
[InlineData("1e")]         // no exponent digits
[InlineData("1e+")]        // sign but no digits
[InlineData("2.5e")]
public void Tokenize_ScientificMissingExponentDigits_ThrowsParse(string src)
{
    var error = Assert.Throws<CalcError>(() => new Lexer(src).Tokenize());
    Assert.Equal(ErrorKind.Parse, error.Kind);
}

// --- P1-013: hex literals ---
[Theory]
[InlineData("0xFF", 255L)]
[InlineData("0xff", 255L)]   // case-insensitive digits
[InlineData("0x0", 0L)]
[InlineData("0x10", 16L)]
public void Tokenize_HexLiteral_ProducesIntegerValue(string src, long expected)
{
    var tokens = new Lexer(src).Tokenize();
    Assert.Equal(TokenKind.Integer, tokens[0].Kind);
    Assert.Equal(expected, Assert.IsType<long>(tokens[0].Value));
}

// --- P1-013: binary literals ---
[Theory]
[InlineData("0b1010", 10L)]
[InlineData("0b0", 0L)]
[InlineData("0b1", 1L)]
public void Tokenize_BinaryLiteral_ProducesIntegerValue(string src, long expected)
{
    var tokens = new Lexer(src).Tokenize();
    Assert.Equal(TokenKind.Integer, tokens[0].Kind);
    Assert.Equal(expected, Assert.IsType<long>(tokens[0].Value));
}

// --- P1-013: malformed radix literals ---
[Theory]
[InlineData("0xG1")]   // illegal hex digit
[InlineData("0b102")]  // illegal binary digit
[InlineData("0x")]     // no digits after prefix
[InlineData("0b")]
public void Tokenize_MalformedRadixLiteral_ThrowsParse(string src)
{
    var error = Assert.Throws<CalcError>(() => new Lexer(src).Tokenize());
    Assert.Equal(ErrorKind.Parse, error.Kind);
    Assert.Equal(1, error.Span.Column);
}

[Fact]
public void Tokenize_HexLiteralOverflowingLong_CarriesDecimal()
{
    // 0xFFFFFFFFFFFFFFFF = 18446744073709551615 > long.MaxValue → decimal payload.
    var tokens = new Lexer("0xFFFFFFFFFFFFFFFF").Tokenize();
    Assert.Equal(TokenKind.Integer, tokens[0].Kind);
    Assert.IsType<decimal>(tokens[0].Value);
}
```

#### Impact on Existing Tests
- `LexerTests.Tokenize_PreParsesIntegerValue` (`42` → `long`) — unaffected
  (plain digit run still `Integer`/`long`).
- `LexerTests.Tokenize_OversizedLiteral_CarriesDecimalValue` — unaffected
  (plain digit run path unchanged).
- `LexerTests.Tokenize_IdentifierAdjacentToDigitRun_LexesIdentifierThenStops`
  (`2x` → Integer + Identifier) — **must stay green.** The radix branch only
  fires for `0x`/`0b` (leading `0`), so `2x` is still `Integer(2)` + `Ident(x)`.
  This is a guard test for the radix change; add an explicit case if absent.
- No existing lexer test asserts the *kind* of a decimal-point literal, so the
  `Integer → Float` migration for `3.7` breaks no current assertion.

---

### Step 3: Make the parser literal arm kind-driven
**Rationale:** Smallest possible parser change, done after the lexer can emit the
new kinds. Replaces the fragile `Lexeme.Contains('.')` sniff with a clean
`Integer`/`Float` dispatch and adds `Float` to the argument-start set.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | handle `TokenKind.Float`; drop lexeme sniff; add Float to `CanStartArgument` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | parse-level tests for new literals (optional but recommended) |

#### Current Code (`ParsePrefix`, lines 305-318)
```csharp
            case TokenKind.Integer:
                Advance();

                // The lexer attaches a boxed long, or a decimal for a literal too
                // large for long (overflow integer) or containing a decimal point
                // (float literal, e.g. 3.7). The lexeme tells us which case applies.
                return token.Value switch
                {
                    long l => new NumberLiteral(l, IsInteger: true) { Span = token.Span },
                    decimal d when token.Lexeme.Contains('.') =>
                        new NumberLiteral(d, IsInteger: false, IsFloat: true) { Span = token.Span },
                    decimal d => new NumberLiteral(d, IsInteger: false) { Span = token.Span },
                    _ => throw new InvalidOperationException("integer token without a numeric value"),
                };
```

#### New Code
```csharp
            case TokenKind.Integer:
                Advance();

                // Integer tokens carry a boxed long (fits long) or a boxed decimal
                // (oversized integer / hex / binary that overflows long). Both render
                // bare: long → integer value; decimal → integer-origin scalar.
                return token.Value switch
                {
                    long l => new NumberLiteral(l, IsInteger: true) { Span = token.Span },
                    decimal d => new NumberLiteral(d, IsInteger: false) { Span = token.Span },
                    _ => throw new InvalidOperationException("integer token without a numeric value"),
                };

            case TokenKind.Float:
                Advance();

                // Float tokens always carry a boxed decimal and render with a
                // decimal point (IsFloat: true), e.g. 3.7 and 1.23e-4.
                return token.Value switch
                {
                    decimal d => new NumberLiteral(d, IsInteger: false, IsFloat: true) { Span = token.Span },
                    _ => throw new InvalidOperationException("float token without a numeric value"),
                };
```

And in `CanStartArgument` (line 295-297):
```csharp
        _ => Current.Kind is
            TokenKind.Integer or TokenKind.Float or TokenKind.Identifier or TokenKind.LParen or
            TokenKind.True or TokenKind.False or TokenKind.If,
```

#### Tests to Write FIRST (RED phase)
```csharp
// ParserTests — value-level (uses Interpreter.Run for the end value, or the AST)
[Theory]
[InlineData("0xFF", "255")]
[InlineData("0b1010", "10")]
[InlineData("1.5e2", "150")]
[InlineData("2e3", "2000")]
[InlineData("1.23e-4", "0.000123")]
public void Parse_NewLiteral_EvaluatesToExpected(string src, string expected)
{
    Assert.Equal(expected, Interpreter.Run(src));
}
```
(If `ParserTests` asserts on AST shape rather than evaluation, mirror the existing
convention there; the evaluation-level coverage is also carried by the
EvaluatorTests/golden corpus below.)

#### Impact on Existing Tests
- Any `ParserTests`/`EvaluatorTests` covering `3.7`-style float literals continue
  to pass: the `Float` arm yields the identical `NumberLiteral(d, IsInteger:false,
  IsFloat:true)` the old `Contains('.')` arm produced. Verified there is no test
  asserting a decimal-point literal lexes as `TokenKind.Integer`.

---

### Step 4: Evaluator coverage (no production change expected)
**Rationale:** The evaluator already maps `NumberLiteral{IsInteger:true}` →
`IntegerValue`, and `NumberLiteral{IsFloat:true}` → `ScalarValue(IsFloat:true)`
(Evaluator.cs lines 97-101). New literals flow through unchanged. This step is
purely additive **tests** to lock arithmetic participation.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | arithmetic with new literals |

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("0xFF + 1", "256")]     // hex participates as integer
[InlineData("2e3 * 2", "4000")]     // scientific whole-valued stays integer
[InlineData("0b1010 * 2", "20")]
[InlineData("1.23e-4", "0.000123")]
[InlineData("1.5e2", "150")]
public void Evaluate_NewLiteral_Arithmetic(string src, string expected)
{
    Assert.Equal(expected, Interpreter.Run(src));
}
```

#### Impact on Existing Tests
- None expected. If a hidden assumption surfaces (e.g. an `IntegerValue` overflow
  in `0xFF...` arithmetic), the existing integer-overflow→scalar promotion path
  (Evaluator §14.7) absorbs it.

---

### Step 5: Golden corpus + spec example promotion
**Rationale:** DoD requires a golden test for any new spec example. The spec's
"Literals" block (§4, lines 137-139) lists `0xFF`, `0b1010`, `1.23e-4` as plain
descriptions (not `#=>` assertions). Add hand-verified assertions to the curated
seed `docs/golden/examples.md`, then regenerate the corpus. The spec block itself
is descriptive and stays untouched (its fence is not `calc`-tagged).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | add a `## Scientific notation + hex/binary literals — P1-013` `calc` fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |

#### New `calc` fence to add
```calc
0xFF           #=> 255
0xff           #=> 255
0b1010         #=> 10
1.23e-4        #=> 0.000123
1.5e2          #=> 150
2e3            #=> 2000
0xFF + 1       #=> 256
2e3 * 2        #=> 4000
```
Then run `python3 scripts/gen-golden.py` and commit the updated `.tsv`
(pre-push/CI runs `--check`).

#### Impact on Existing Tests
- Golden corpus grows by 8 cases; all must pass through `Interpreter.Run`.

---

### Step 6: Integration tests against the real binary
**Rationale:** DoD requires the slice exercise the real binary, including the
malformed-literal exit code (2). Smallest-blast-radius last.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | literal forms + malformed-literal exit 2 |

#### Tests to Write FIRST (RED phase)
```csharp
// --- P1-013: scientific notation + hex/binary literals ---
[Theory]
[InlineData("1.23e-4", "0.000123")]
[InlineData("1.5e2", "150")]
[InlineData("2e3", "2000")]
[InlineData("0xFF", "255")]
[InlineData("0xff", "255")]
[InlineData("0b1010", "10")]
[InlineData("0xFF + 1", "256")]
[InlineData("2e3 * 2", "4000")]
public void Cli_NumericLiterals_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Theory]
[InlineData("0xG1")]
[InlineData("0b102")]
[InlineData("1e")]
public void Cli_MalformedLiteral_WritesParseErrorExit2(string expr)
{
    var result = RunCli("-e", expr);
    Assert.Equal(2, result.ExitCode);
    Assert.Contains("Error[parse]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- None. Purely additive.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_IdentifierAdjacentToDigitRun_LexesIdentifierThenStops` | none (guard) | keep green; `2x` still Integer+Ident |
| `tests/Calc.Core.Tests/LexerTests.cs` | `Tokenize_PreParsesIntegerValue`, `Tokenize_OversizedLiteral_*` | none | plain digit-run path unchanged |
| `tests/Calc.Core.Tests/ParserTests.cs` | decimal-point literal cases (if any) | none | `Float` arm yields identical `NumberLiteral` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | float literal cases (if any) | none | value flow unchanged |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | generated corpus | grows by 8 | regenerate via gen-golden.py |
| (all suites) | — | additive | new P1-013 cases only |

## Risks and Edge Cases
- **Risk: `1.5e2` rendering `150.0` instead of `150`.** → **Mitigation:** the
  value-based Integer/Float decision in `MakeNumberToken` routes whole-valued
  scientific literals to `IntegerValue` (bare). Locked by golden + integration
  cases `1.5e2 #=> 150`, `2e3 #=> 2000`.
- **Edge case: `2x` vs `0x..`.** → **Handling:** the radix branch fires only when
  the digit run starts with `0` immediately followed by `x`/`b`. `2x` is
  untouched (Integer `2` + Identifier `x`); guard test retained.
- **Edge case: `0xFF` overflowing `long` (e.g. `0xFFFFFFFFFFFFFFFF`).** →
  **Handling:** `ParseRadixDigits` falls back to `decimal` when the value exceeds
  `long.MaxValue`, mirroring `ParseInteger`. Test
  `Tokenize_HexLiteralOverflowingLong_CarriesDecimal`.
- **Edge case: `1e` / `1e+` / `2.5e` (missing exponent digits).** →
  **Handling:** `ScanExponent` throws `ErrorKind.Parse` when no digit follows
  `e`/`E`(`+`/`-`). Span anchored at the literal start (column of the first
  digit) for a stable, user-meaningful pointer.
- **Edge case: malformed hex/binary digit (`0xG1`, `0b102`).** →
  **Handling:** `ScanRadixInteger`/`ParseRadixDigits` raise `ErrorKind.Parse`.
  Decision: a trailing illegal char such as the `2` in `0b102` is **part of the
  literal** error (the scanner consumes the contiguous alphanumeric run after the
  prefix and rejects it), not a separate token — this yields a clearer single
  "malformed binary literal" error than silently lexing `0b10` then `2`. Span at
  the literal start (column 1 in the test cases).
- **Edge case: out-of-range exponent (`1e400`).** → **Handling:**
  `decimal.TryParse` fails → `ErrorKind.Parse` "number literal is out of range".
- **Risk: auto→scientific formatter switch accidentally pulled in.** →
  **Mitigation:** explicitly out of scope; `ValueFormatter` is not modified. All
  observables verified achievable with the current fixed-point formatter.
- **Risk: `Calc.Core` I/O boundary.** → **Mitigation:** all changes are in
  `Lexing`/`Parsing` within `Calc.Core`; no I/O, console, or filesystem
  dependency added.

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
dotnet run --project src/Calc.Cli -- -e "1.23e-4"   # 0.000123
dotnet run --project src/Calc.Cli -- -e "0xFF"      # 255
dotnet run --project src/Calc.Cli -- -e "0b1010"    # 10
dotnet run --project src/Calc.Cli -- -e "0xFF + 1"  # 256
dotnet run --project src/Calc.Cli -- -e "2e3 * 2"   # 4000
dotnet run --project src/Calc.Cli -- -e "0xG1"; echo "exit $?"   # Error[parse], exit 2
```
