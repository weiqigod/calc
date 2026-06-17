# Implementation Plan: P3-003

## Overview
Add integer ranges (`[1..5]`) and step ranges (`[0..2..10]`), plus the bare infix form (`1..5`), that materialise to a `VectorValue` of `IntegerValue` elements — with ascending/descending support, empty results, a zero-step `Domain` error, and a 1,000,000-element `Overflow` guard.

## Task Details
- **ID:** P3-003
- **Title:** Ranges and step ranges ([1..5], [0..2..10])
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 2
- **Complexity:** medium

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-001 | Vector literals and indexing | done |

## Key Architectural Decisions

1. **`..` is a single two-char token `DotDot`.** Added to `Lexer.TwoCharKind`. The digit scanner already only consumes a `.` as a decimal point when a *digit* follows (`Lexer.cs:138-139`), so `1.5` lexes as one `Float` while `1..5` lexes as `Integer DotDot Integer`. A lone `.` remains an unknown character (clean parse error, never a crash).
2. **AST node is `RangeLiteral(Expr Start, Expr? Step, Expr End)`** — following the engineering design's prescribed shape and the existing `*Literal` naming convention (`VectorLiteral`, `MatrixLiteral`). `Step` is the optional **middle** operand (null for the two-operand form). The task prose says `(start, end, step?)`; we follow the engineering doc's `(Start, Step, End)` ctor order and document the divergence in the XML comment. **Decision rationale:** the engineering doc is authoritative for implementation strategy, and middle-operand-as-step matches the surface syntax `a..s..b`.
3. **`..` precedence = `(L=2, R=3)`** — the loosest value operator, below `Conversion` (L=4) and below the `Conditional` recursion floor (6). This makes `1..n+1` parse as `1..(n+1)` (additive L=16 binds tighter). The step form `a..s..b` is parsed *specially* (a second `..` folds into one `RangeLiteral` with `Step = s`) rather than as nested binaries — handled by a shared `ParseRangeTail` helper used by both the bracketed and bare-infix paths.
4. **Integer ranges only** in this slice. Float endpoints/step raise `ErrorKind.Domain` (float ranges deferred to `linspace`, P3-004). The parser must not crash on `1.5..5` — it lexes/parses fine and the evaluator rejects it.
5. **`MaxCollectionElements = 1_000_000`** (spec §17) is a new private const on `Evaluator` (first §17 limit in the codebase). The element count is computed *without allocating* using `checked` arithmetic; an oversize range raises `ErrorKind.Overflow` before any allocation.
6. **No new I/O dependency** — all changes stay in `Calc.Core`. No changes to `VectorValue`, `IntegerValue`, `ValueFormatter`, `CalcError`, or `ErrorKind` (`Domain`/`Overflow` already exist; `IntegerValue` already formats bare inside vectors, so `[1, 2, 3, 4, 5]` and `[]` print correctly with no formatter change).

## Implementation Steps

### Step 1: Lex `..` as `DotDot`
**Rationale:** A new token with no consumers is the smallest possible change and cannot break existing behaviour.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `DotDot` enum member |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Add `('.', '.') => DotDot` arm to `TwoCharKind` |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | Add range-lexing tests (RED) |

#### Current Code
`src/Calc.Core/Lexing/Lexer.cs` (`TwoCharKind`, lines 752-763):
```csharp
    private static TokenKind? TwoCharKind(char c, char next) => (c, next) switch
    {
        ('=', '=') => TokenKind.EqualEqual,
        ('=', '>') => TokenKind.FatArrow,    // unit conversion (spec §6); probed before bare '='
        ('-', '>') => TokenKind.Arrow,        // lambda arrow (spec §8a); probed before bare '-'
        ('!', '=') => TokenKind.BangEqual,   // keep '!=' ahead of bare '!' in SingleCharKind
        ('<', '=') => TokenKind.LessEqual,
        ('>', '=') => TokenKind.GreaterEqual,
        ('&', '&') => TokenKind.AmpAmp,
        ('|', '|') => TokenKind.PipePipe,
        _ => null,
    };
```

#### New Code
```csharp
    private static TokenKind? TwoCharKind(char c, char next) => (c, next) switch
    {
        ('=', '=') => TokenKind.EqualEqual,
        ('=', '>') => TokenKind.FatArrow,    // unit conversion (spec §6); probed before bare '='
        ('-', '>') => TokenKind.Arrow,        // lambda arrow (spec §8a); probed before bare '-'
        ('!', '=') => TokenKind.BangEqual,   // keep '!=' ahead of bare '!' in SingleCharKind
        ('<', '=') => TokenKind.LessEqual,
        ('>', '=') => TokenKind.GreaterEqual,
        ('&', '&') => TokenKind.AmpAmp,
        ('|', '|') => TokenKind.PipePipe,
        ('.', '.') => TokenKind.DotDot,      // range operator (spec §7); a lone '.' is not a token
        _ => null,
    };
```

`src/Calc.Core/Lexing/TokenKind.cs` — add a `DotDot` member with an XML doc comment explaining the decimal-vs-range disambiguation.

#### Tests to Write FIRST (RED phase)
In `tests/Calc.Core.Tests/LexerTests.cs`:
```csharp
[Fact]
public void Tokenize_DotDot_ProducesDotDotKind()        // "1..5" -> Integer, DotDot, Integer, Eof

[Fact]
public void Tokenize_DecimalNotConfusedWithRange()      // "1.5" -> Float, Eof (regression guard)

[Fact]
public void Tokenize_StepRange_ProducesTwoDotDots()     // "0..2..10" -> Integer, DotDot, Integer, DotDot, Integer, Eof

[Fact]
public void Tokenize_LoneDot_IsParseError()             // "." -> throws CalcError, ErrorKind.Parse
```

#### Impact on Existing Tests
- None. `..` previously errored ("unexpected character '.'"); no current test feeds `..`. The `1.5` decimal path is untouched.

---

### Step 2: Add the `RangeLiteral` AST node
**Rationale:** A pure data record with no producers or consumers; compiles independently with zero behavioural impact.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/RangeLiteral.cs` | create | New `RangeLiteral` record |

#### New Code
```csharp
namespace Calc.Core.Ast;

/// <summary>
/// A range expression <c>start..end</c> or step range <c>start..step..end</c>
/// (spec §7, §20; engineering §AST). <see cref="Step"/> is the optional MIDDLE
/// operand (null for the two-operand form, defaulting to step 1 at evaluation).
/// Produced both inside brackets (<c>[1..5]</c>) and as the bare infix form
/// (<c>1..5</c>); the evaluator materialises it to a <see cref="Types.VectorValue"/>.
/// Note: the constructor order is (Start, Step, End) — the step is the middle
/// operand, matching the surface syntax <c>a..s..b</c>.
/// </summary>
public sealed record RangeLiteral(Expr Start, Expr? Step, Expr End) : Expr;
```

#### Tests to Write FIRST (RED phase)
- None of its own; exercised through the parser in Step 3.

#### Impact on Existing Tests
- None (additive).

---

### Step 3: Parse ranges (bracketed and bare infix)
**Rationale:** Parsing changes are riskier than lexing/AST; isolating them lets the parser suite catch regressions before evaluation exists.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/BindingPower.cs` | modify | Add `Range = (2, 3)` rung |
| `src/Calc.Core/Parsing/Parser.cs` | modify | Range branch in `ParseVectorLiteral`, infix branch in `ParseExpr`, new `ParseRangeTail` helper |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Add range-parsing tests (RED) |

#### New Code
`src/Calc.Core/Parsing/BindingPower.cs` — add after `Conversion` (line 59):
```csharp
    /// <summary>
    /// <c>..</c> range operator (spec §7). Lowest-binding value operator — below
    /// additive/multiplicative so <c>1..n+1</c> parses as <c>1..(n+1)</c>, and below
    /// <c>=&gt;</c> so a range never participates in unit conversion. The step form
    /// <c>a..s..b</c> is parsed specially (a second <c>..</c> after the first folds
    /// into a single RangeLiteral with Step = s) rather than as nested binaries.
    /// </summary>
    public static readonly (int L, int R) Range = (2, 3);
```

`src/Calc.Core/Parsing/Parser.cs` — in `ParseVectorLiteral`, immediately after `firstRow.Add(ParseExpr(0));` (line 845) and **before** the comma loop (line 846):
```csharp
        // Range literal inside brackets: [start..end] or [start..step..end] (spec §7).
        // Checked before the comma/semicolon split so a '..' wins over vector/matrix parsing.
        if (Current.Kind == TokenKind.DotDot)
        {
            var range = ParseRangeTail(firstRow[0]);
            var closeRange = Current;
            Expect(TokenKind.RBracket, "expected ']' to close the range");
            return range with { Span = BracketSpan(openToken, closeRange) };
        }
```

`src/Calc.Core/Parsing/Parser.cs` — new helper (place near `ParseVectorLiteral`):
```csharp
    // Parse the tail of a range given its already-parsed start expression, with the
    // current token positioned at the first '..'. Produces RangeLiteral(start, step?, end):
    //   start '..' end                 → two-operand range (step defaults to 1 at eval)
    //   start '..' middle '..' end     → step range (middle is the step)
    // Each operand is parsed at the Range right-binding power so a tighter operator
    // (+, *, etc.) binds into the operand: 1..n+1 → 1..(n+1).
    private RangeLiteral ParseRangeTail(Expr start)
    {
        Advance(); // consume the first '..'
        var second = ParseExpr(BindingPower.Range.R);
        if (Current.Kind == TokenKind.DotDot)
        {
            Advance(); // consume the second '..'
            var third = ParseExpr(BindingPower.Range.R);
            return new RangeLiteral(start, second, third) { Span = SpanOf(start, third) };
        }

        return new RangeLiteral(start, null, second) { Span = SpanOf(start, second) };
    }
```

`src/Calc.Core/Parsing/Parser.cs` — bare infix form in `ParseExpr`'s `while (true)` loop, after the `FatArrow` block (line 561) and **before** the `PeekInfix` block (line 563):
```csharp
            // Bare range '..' (spec §7): produces a RangeLiteral usable as a value or a
            // comprehension/construction source. Lowest value precedence; the step form
            // a..s..b folds into a single node via ParseRangeTail.
            if (Current.Kind == TokenKind.DotDot && BindingPower.Range.L >= minBp)
            {
                left = ParseRangeTail(left);
                continue;
            }
```

#### Tests to Write FIRST (RED phase)
In `tests/Calc.Core.Tests/ParserTests.cs`:
```csharp
[Fact] public void Parse_BracketRange_TwoOperands()       // "[1..5]" -> RangeLiteral, Step is null
[Fact] public void Parse_BracketStepRange_ThreeOperands() // "[0..2..10]" -> RangeLiteral, Step is not null
[Fact] public void Parse_BareInfixRange()                 // "1..5" -> RangeLiteral (Step null)
[Fact] public void Parse_BareStepRange()                  // "0..2..10" -> RangeLiteral with Step
[Fact] public void Parse_RangeOperandPrecedence()         // "1..n+1" -> End operand is BinaryOp(Add)
[Fact] public void Parse_NegativeStepRange()              // "[10..-2..0]" -> Step is UnaryOp(Negate)
[Fact] public void Parse_RangeUnterminated_ThrowsParse()  // "[1.." -> CalcError, ErrorKind.Parse
```

#### Impact on Existing Tests
- None. The bracket branch checks `Current.Kind == DotDot` right after the first element; for all existing inputs the next token is `,`, `;`, or `]`, so the branch is skipped. The infix-loop branch checks `DotDot`, which no existing input produces.

---

### Step 4: Evaluate ranges to a `VectorValue` with limit + zero-step guards
**Rationale:** The behavioural core; depends on the prior three steps and carries all domain/overflow logic, so it lands last and is the most heavily tested.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Dispatch arm + `MaxCollectionElements` const + `EvalRange`/`RangeLength`/`RequireRangeInteger` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Add range-evaluation tests (RED) |

#### Current Code
`src/Calc.Core/Evaluation/Evaluator.cs` (dispatch, lines 176-178):
```csharp
        VectorLiteral vec => EvalVector(vec, env),
        MatrixLiteral mat => EvalMatrix(mat, env),
        Indexing idx => EvalIndexing(idx, env),
```

#### New Code
Dispatch arm (after `MatrixLiteral`):
```csharp
        VectorLiteral vec => EvalVector(vec, env),
        MatrixLiteral mat => EvalMatrix(mat, env),
        RangeLiteral range => EvalRange(range, env),
        Indexing idx => EvalIndexing(idx, env),
```

New const (near other `Evaluator` consts):
```csharp
    // Spec §17: the maximum materialised vector/list size. A range whose length would
    // exceed this raises ErrorKind.Overflow (system-limit) before any allocation.
    private const long MaxCollectionElements = 1_000_000;
```

New methods:
```csharp
    // Materialise a range to a VectorValue of IntegerValue elements (spec §7).
    // Integer endpoints/step only in this slice (float ranges deferred to linspace,
    // P3-004). Semantics: default step 1; zero step → Domain; positive step with
    // start > end (or negative step with start < end) → empty []; inclusive of end
    // when hit exactly, else stops at the last value within the bound; length over
    // MaxCollectionElements → Overflow.
    private CalcValue EvalRange(RangeLiteral node, Environment env)
    {
        var start = RequireRangeInteger(node.Start, env, "range start");
        var end = RequireRangeInteger(node.End, env, "range end");
        var step = node.Step is null ? 1L : RequireRangeInteger(node.Step, env, "range step");

        if (step == 0)
        {
            throw new CalcError(
                ErrorKind.Domain, node.Span,
                "range step must not be zero",
                hint: "a zero step would never reach the end; use a non-zero step");
        }

        var count = RangeLength(start, end, step);
        if (count > MaxCollectionElements)
        {
            throw new CalcError(
                ErrorKind.Overflow, node.Span,
                $"range would produce {count} elements, exceeding the maximum of {MaxCollectionElements}",
                hint: "narrow the range or increase the step");
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>((int)count);
        var value = start;
        for (var k = 0L; k < count; k++)
        {
            builder.Add(new IntegerValue(value));
            value += step; // within [start, end] bounds; cannot overflow
        }

        return new VectorValue(builder.MoveToImmutable());
    }

    // Number of integer values in [start..end] stepping by non-zero `step`, inclusive
    // of the endpoint when hit. Returns 0 when step direction disagrees with the
    // start→end direction. Uses checked arithmetic so a pathological span surfaces as
    // Overflow (via the > MaxCollectionElements guard) rather than wrapping.
    private static long RangeLength(long start, long end, long step)
    {
        if (step > 0 && start > end)
        {
            return 0;
        }

        if (step < 0 && start < end)
        {
            return 0;
        }

        try
        {
            checked
            {
                var span = step > 0 ? end - start : start - end;
                var magnitude = step > 0 ? step : -step;
                return (span / magnitude) + 1;
            }
        }
        catch (OverflowException)
        {
            return long.MaxValue; // forces the > MaxCollectionElements guard to fire
        }
    }

    // Evaluate a range endpoint/step and require an IntegerValue (integer ranges only
    // in this slice; float endpoints are deferred to linspace, P3-004). A non-integer
    // is a Domain error naming which operand failed.
    private long RequireRangeInteger(Expr expr, Environment env, string role)
    {
        var value = Evaluate(expr, env);
        if (value is not IntegerValue integer)
        {
            throw new CalcError(
                ErrorKind.Domain, expr.Span,
                $"{role} must be an integer",
                hint: "integer ranges only in this release; use linspace for fractional steps");
        }

        return integer.Value;
    }
```

#### Tests to Write FIRST (RED phase)
In `tests/Calc.Core.Tests/EvaluatorTests.cs` (reuse the existing `Evaluate` helper + `ValueFormatter.Format`):
```csharp
[Theory]
[InlineData("[1..5]", "[1, 2, 3, 4, 5]")]
[InlineData("[0..2..10]", "[0, 2, 4, 6, 8, 10]")]
[InlineData("1..5", "[1, 2, 3, 4, 5]")]
[InlineData("[5..1]", "[]")]
[InlineData("[1..2..10]", "[1, 3, 5, 7, 9]")]
[InlineData("[10..-2..0]", "[10, 8, 6, 4, 2, 0]")]
[InlineData("[3..3]", "[3]")]           // single element
[InlineData("[1..-1..5]", "[]")]        // negative step, ascending bounds → empty
public void Eval_Range_ProducesExpectedVector(string input, string expected)

[Fact] public void Eval_ZeroStepRange_ThrowsDomain()        // "[0..0..10]" -> ErrorKind.Domain
[Fact] public void Eval_RangeExceedingLimit_ThrowsOverflow() // "[1..2000000]" -> ErrorKind.Overflow
[Fact] public void Eval_Range_ElementsAreIntegerValue()      // "[1..3]" -> first element is IntegerValue
[Fact] public void Eval_FloatRangeEndpoint_ThrowsDomain()    // "[1.5..5]" -> ErrorKind.Domain (no crash)
```

#### Impact on Existing Tests
- None. One dispatch arm is added; `EvalRange` is reached only for `RangeLiteral`. The `_ =>` fallthrough in `Evaluate` and `ValueFormatter` is unaffected (a range produces a `VectorValue`, already handled).

---

### Step 5: Golden cases + corpus regeneration
**Rationale:** Golden source lives in a doc; adding it after eval is green guarantees the expectations are real.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | New ```calc fence with §7 range examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Run `python3 scripts/gen-golden.py` (do NOT hand-edit) |

#### New Code
Append a section to `docs/golden/examples.md` (e.g. after the Matrices section):
```
## Ranges and step ranges (spec §7) — P3-003

Inclusive integer ranges, step ranges, the bare infix form, empty ranges, descending step.

` ``calc
[1..5]          #=> [1, 2, 3, 4, 5]
[0..2..10]      #=> [0, 2, 4, 6, 8, 10]
1..5            #=> [1, 2, 3, 4, 5]
[5..1]          #=> []
[1..2..10]      #=> [1, 3, 5, 7, 9]
[10..-2..0]     #=> [10, 8, 6, 4, 2, 0]
[3..3]          #=> [3]
` ``
```
(The fence tag is the literal ```calc — shown spaced here to avoid nesting in this plan.) These rows flow automatically into the golden `[MemberData]` test via the regenerated `.tsv`. Note: the spec §7 range block uses descriptive `#` comments (not `#=>`), so it is read-only; encoding the same examples in `docs/golden/examples.md` is the established pattern (P3-001/P3-002 goldens live there too).

#### Impact on Existing Tests
- None; the corpus addition is append-only. CI's `gen-golden.py --check` passes once the regenerated `.tsv` is committed.

---

### Step 6: Integration tests + help text
**Rationale:** Completeness contract — exercise the real binary and keep the binary's self-description accurate.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Range CLI tests (literal + zero-step error + overflow) |
| `src/Calc.Cli/Program.cs` | modify | Add a "Ranges" line to `HelpText()` |

#### New Code
Integration tests (mirroring the existing `RunCli`/`ExitCode`/`Stdout`/`Stderr` patterns):
```csharp
[Theory]
[InlineData("[1..5]", "[1, 2, 3, 4, 5]")]
[InlineData("[0..2..10]", "[0, 2, 4, 6, 8, 10]")]
[InlineData("1..5", "[1, 2, 3, 4, 5]")]
[InlineData("[5..1]", "[]")]
public void Cli_Range_PrintsResultExit0(string expr, string expected)  // exit 0, stdout==expected, empty stderr

[Fact]
public void Cli_ZeroStepRange_WritesStderrExit3()  // "[0..0..10]" -> exit 3, stderr contains "Error[domain]", empty stdout

[Fact]
public void Cli_RangeOverLimit_WritesStderrExit3() // "[1..2000000]" -> exit 3, stderr contains "Error[overflow]"
```
(Note: `Domain`/`Overflow` render lowercased to `domain`/`overflow` per `ErrorFormatter`. Both map to exit code 3 — runtime.)

Help text — add a "Ranges" line near the Vectors paragraph in `HelpText()`. The existing help tests use `Assert.Contains`, so adding a line is safe.

#### Impact on Existing Tests
- None. Help tests use `Assert.Contains`, not exact-match; adding a line does not break them.

---

### Step 7 (optional polish): REPL continuation on trailing `..`
**Rationale:** Consistency with other infix operators in multiline REPL input; not required by the DoD.

If `src/Calc.Core/Parsing/InputCompleteness.cs` has an `IsTrailingOperator`-style check, add `TokenKind.DotDot => true` so a trailing `..` triggers `ContinueExpression`. Low risk; only affects REPL multiline. Include only if the existing structure makes it a one-line addition.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | new range/decimal tests | add | write new (RED) |
| `tests/Calc.Core.Tests/ParserTests.cs` | new range-parse tests | add | write new (RED) |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new range-eval tests | add | write new (RED) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | spec §7 range rows | regenerate | run `gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | new range CLI tests | add | write new (RED) |
| (all existing tests) | — | none | no changes |

## Risks and Edge Cases

- **Risk:** `1.5` mis-lexed as `1 . .5`. → **Mitigation:** the digit scanner consumes `.` only when a digit follows (`Lexer.cs:138-139`); `..` is matched as a unit in `TwoCharKind`. Explicit regression test `Tokenize_DecimalNotConfusedWithRange`.
- **Risk:** Length overflow for a pathological span (e.g. `long.MinValue..long.MaxValue`). → **Mitigation:** `RangeLength` uses `checked` arithmetic and returns `long.MaxValue` on overflow, forcing the `> MaxCollectionElements` guard → `Overflow`. Never allocates.
- **Risk:** `(int)count` cast in the builder pre-size. → **Mitigation:** guarded — `count <= 1_000_000` before the cast, well within `int` range.
- **Edge case:** `[0..0..10]` zero step. → **Handling:** explicit `step == 0` → `Domain` check *before* `RangeLength` (which would divide by zero). Ordering is load-bearing.
- **Edge case:** `[5..1]` (positive step, start > end) and `[1..-1..5]` (negative step, ascending). → **Handling:** `RangeLength` returns 0 → `[]`.
- **Edge case:** `[3..3]` single element. → **Handling:** `(0 / 1) + 1 = 1` → `[3]`.
- **Edge case:** `[1..2..10]` endpoint not hit. → **Handling:** `(9 / 2) + 1 = 5` → `[1, 3, 5, 7, 9]`.
- **Edge case:** `[10..-2..0]` descending. → **Handling:** `span = 10`, `magnitude = 2`, `(10/2)+1 = 6` → `[10, 8, 6, 4, 2, 0]`.
- **Edge case:** float endpoint `[1.5..5]`. → **Handling:** `RequireRangeInteger` raises `Domain` (floats deferred). Parser does not crash — `1.5` lexes as `Float` and parses as a `NumberLiteral` operand.
- **Open question (resolved):** bare `1..5 + 1`. With `..` at L=2 and `+` at L=16, after building `RangeLiteral(1, _, 5)` the loop sees `+` and forms `BinaryOp(range, Add, 1)` → vector + scalar broadcast (P3-002), a defensible result, not a crash. The spec gives no example forbidding this; left as-is.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "[1..5]"      # → [1, 2, 3, 4, 5]
dotnet run --project src/Calc.Cli -- -e "[0..2..10]"  # → [0, 2, 4, 6, 8, 10]
dotnet run --project src/Calc.Cli -- -e "1..5"        # → [1, 2, 3, 4, 5]
dotnet run --project src/Calc.Cli -- -e "[5..1]"      # → []
```
