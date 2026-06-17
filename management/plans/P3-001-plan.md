# Implementation Plan: P3-001

## Overview

Deliver 1-D vector literals (`[1, 2, 3]`, `[]`), 0-based postfix indexing (`v[i]`),
vector display (`[1, 2, 3]`), and the sad-path errors (`index-out-of-bounds`, `type`)
as a vertical slice through lexer → parser → evaluator → formatter, exposed via the
real CLI with the correct exit codes.

## Task Details

- **ID:** P3-001
- **Title:** Vector literals, indexing, display, and empty-vector semantics
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| — | (none) | — |

P3-001 has no dependencies. It is the first slice of the P3 `vectors` capability.

## Key Architectural Decisions (resolving ambiguity)

1. **AST node name `Indexing`** (not `Index`). Engineering §2.4 reserves `Indexing` and it
   avoids colliding with `System.Index`. The task text's "`Index` AST node" is honoured by
   the same node; only the C# identifier differs. Single index field (`Expr Index`), not the
   `ImmutableArray<Expr> Indices` matrix form — matrices are deferred, so `v[0,1]` is a parse
   error for now.
2. **Exit codes need no CLI change.** `Program.cs:77` maps `error.Kind == ErrorKind.Parse ? 2 : 3`.
   Both `IndexOutOfBounds` and `Type` are non-Parse → exit 3 automatically. (Verified.)
3. **`ErrorFormatter` needs no change.** `KindToken` (`ErrorFormatter.cs:57-69`) auto-derives
   kebab-case from the enum name, so `IndexOutOfBounds` → `index-out-of-bounds` for free. (Verified.)
4. **PREREQUISITE the task scope under-specified: there is no `Comma` token.** The lexer's
   `SingleCharKind` (`Lexer.cs:754-770`) does not handle `,` (it is currently an "unexpected
   character"). A vector literal grammar `'[' [expr {',' expr}] ']'` requires commas, so
   **`TokenKind.Comma` + `',' => TokenKind.Comma` must be added** alongside the brackets. (Verified.)
5. **`ImmutableArray` equality trap.** `VectorValue` over `ImmutableArray<CalcValue>` would get
   reference-based equality from the struct's default `Equals`/`GetHashCode`. We override both with
   `SequenceEqual` semantics so structurally-equal vectors compare equal (needed for tests and the
   value model).
6. **Float-index rule = type, not value.** Any index that is not an `IntegerValue` (including an
   integral `1.0`, which evaluates to `ScalarValue`) is a `Type` error. The spec only gives
   `[1.5]`→Type; treating "non-`IntegerValue`" as the rule is the simplest defensible reading and
   matches the behavior "index must be a non-negative integer".
7. **Negative index = IndexOutOfBounds, not Type.** `-1` is a valid `IntegerValue`; the bounds check
   (`i < 0 || i >= length`) rejects it as out-of-bounds, matching the behavior statement.
8. **Nested vectors `[[1,2],[3,4]]` parse and evaluate** as a vector-of-vectors (`VectorValue` whose
   elements are `VectorValue`), displaying `[[1, 2], [3, 4]]`. This is still a 1-D `VectorValue` — we
   add no guard. Matrix semantics (`[1,2;3,4]` with `;`) remain a parse error and are deferred.
9. **`[` is not an argument-starter.** `CanStartArgument` (`Parser.cs:542-553`) excludes `LBracket`,
   so `f [1,2,3]` does not parse as "call f with a vector arg" — `f` parses as a reference and is then
   indexed. Vector-valued arguments need parens and are out of scope. No ambiguity with application.

## Implementation Steps

Ordered by smallest blast radius first. Under strict TDD, each step's RED test precedes its GREEN code;
the order below is dependency order.

### Step 1: `VectorValue` record

**Rationale:** A leaf type with zero dependents — defines the value everything else references; lowest risk.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Types/VectorValue.cs` | create | New `CalcValue` DU variant with structural equality |
| `tests/Calc.Core.Tests/VectorValueTests.cs` | create | Equality / hashcode / empty tests |

#### New Code
```csharp
using System.Collections.Immutable;

namespace Calc.Core.Types;

/// <summary>A 1-D vector of values (engineering §2.1, spec §7). Immutable via
/// <see cref="ImmutableArray{T}"/>. Structural equality over elements — the default
/// ImmutableArray equality is reference-based, so Equals/GetHashCode are overridden.</summary>
public sealed record VectorValue(ImmutableArray<CalcValue> Elements) : CalcValue
{
    public bool Equals(VectorValue? other) =>
        other is not null && Unit == other.Unit && Elements.SequenceEqual(other.Elements);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Unit);
        foreach (var element in Elements)
        {
            hash.Add(element);
        }
        return hash.ToHashCode();
    }
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Equals_SameElements_AreStructurallyEqual()
{
    var a = new VectorValue([new IntegerValue(1), new IntegerValue(2)]);
    var b = new VectorValue([new IntegerValue(1), new IntegerValue(2)]);
    Assert.Equal(a, b);                 // fails without the override
}

[Fact]
public void Equals_DifferentElements_AreNotEqual() { /* [1,2] != [1,3] */ }

[Fact]
public void GetHashCode_SameElements_Match() { /* a.GetHashCode() == b.GetHashCode() */ }

[Fact]
public void Empty_HasNoElements()
{
    Assert.True(new VectorValue([]).Elements.IsEmpty);
}
```

#### Impact on Existing Tests
- None — new type.

### Step 2: `TypeName.Of` vector arm

**Rationale:** One line; unblocks `:type`/`:vars` recognition and keeps the value-DU switch exhaustive. Satisfies a DoD item early.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Types/TypeName.cs` | modify | Add `VectorValue => "vector"` arm |
| `tests/Calc.Core.Tests/TypeNameTests.cs` | modify | `Of_Vector_ReturnsVector` |

#### Current Code (`TypeName.cs:16-27`, the `switch` with `_ => throw`)
```csharp
StringValue => "string",
NaNValue => "NaN",
FunctionValue fn => ...
```

#### New Code
```csharp
StringValue => "string",
NaNValue => "NaN",
VectorValue => "vector",
FunctionValue fn => ...
```

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void Of_Vector_ReturnsVector() =>
    Assert.Equal("vector", TypeName.Of(new VectorValue([new IntegerValue(1)])));

[Fact]
public void Of_EmptyVector_ReturnsVector() =>
    Assert.Equal("vector", TypeName.Of(new VectorValue([])));
```

#### Impact on Existing Tests
- None — additive arm.

### Step 3: `ErrorKind.IndexOutOfBounds`

**Rationale:** One enum member needed by the evaluator step; no dependents break, and `KindToken` kebab-cases it automatically.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add `IndexOutOfBounds` member |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Assert kebab token |

#### New Code (add a member to the enum)
```csharp
/// <summary>An index outside a vector's valid range (0 ≤ i &lt; length), or a
/// negative index (no negative indexing in v1). Renders as <c>index-out-of-bounds</c>.</summary>
IndexOutOfBounds,
```

#### Tests to Write FIRST (RED)
```csharp
[Fact]
public void KindToken_IndexOutOfBounds_IsKebabCase() =>
    Assert.Equal("index-out-of-bounds", ErrorFormatter.KindToken(ErrorKind.IndexOutOfBounds));
```

#### Impact on Existing Tests
- None — additive. No `switch` over `ErrorKind` exists in `ErrorFormatter` or `Program.cs` (both generic).

### Step 4: `ValueFormatter` vector arm

**Rationale:** Pure function of `VectorValue`, independent of parse/eval, directly unit-testable; needed before output is observable.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | Add `VectorValue` arm + `FormatVector` helper |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | Bracket / empty / mixed / single tests |

#### Current Code (`ValueFormatter.cs:58-74`, `FormatMagnitude` switch with `_ => throw`)
```csharp
StringValue s => s.Value,
Types.ComplexValue c => FormatComplex(c, precision),
Types.FunctionValue => throw ...
```

#### New Code
```csharp
StringValue s => s.Value,
Types.ComplexValue c => FormatComplex(c, precision),
VectorValue v => FormatVector(v, precision),
Types.FunctionValue => throw ...
```
```csharp
/// <summary>Renders a vector as comma-space-separated elements inside square
/// brackets, each element via the standard per-value formatter. Empty → "[]".</summary>
private static string FormatVector(VectorValue value, int precision) =>
    "[" + string.Join(", ", value.Elements.Select(element => Format(element, precision))) + "]";
```

#### Tests to Write FIRST (RED)
```csharp
[Theory]
[InlineData(new long[] { 1, 2, 3 }, "[1, 2, 3]")]
[InlineData(new long[] { 1 }, "[1]")]
[InlineData(new long[] { }, "[]")]
public void Format_IntegerVector_BracketsCommaSpace(long[] xs, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(
        new VectorValue([.. xs.Select(x => (CalcValue)new IntegerValue(x))])));

[Fact]
public void Format_MixedVector_RetainsMagnitudeRules() =>
    Assert.Equal("[1.5, 2, 3]", ValueFormatter.Format(new VectorValue(
        [new ScalarValue(1.5m, IsFloat: true), new IntegerValue(2), new IntegerValue(3)])));
```

#### Impact on Existing Tests
- None — additive arm.

### Step 5: Lexer tokens `LBracket`, `RBracket`, `Comma`

**Rationale:** Token plumbing; no parser consumes them yet (a bare `[`/`,` still errors in the nud, keeping the build green). Additive.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `LBracket`, `RBracket`, `Comma` |
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Add the three chars to `SingleCharKind` (`:754-770`) |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | Single-char token cases + vector sequence |

#### Current Code (`Lexer.cs:762`, `SingleCharKind`)
```csharp
'(' => TokenKind.LParen,
')' => TokenKind.RParen,
```

#### New Code
```csharp
'(' => TokenKind.LParen,
')' => TokenKind.RParen,
'[' => TokenKind.LBracket,
']' => TokenKind.RBracket,
',' => TokenKind.Comma,
```
And in `TokenKind.cs`:
```csharp
/// <summary>The opening bracket <c>[</c> (vector literal / indexing).</summary>
LBracket,
/// <summary>The closing bracket <c>]</c>.</summary>
RBracket,
/// <summary>The element separator <c>,</c> in vector literals.</summary>
Comma,
```

#### Tests to Write FIRST (RED)
```csharp
[Theory]
[InlineData("[", TokenKind.LBracket)]
[InlineData("]", TokenKind.RBracket)]
[InlineData(",", TokenKind.Comma)]
public void Tokenize_SingleChar_ProducesKind(string src, TokenKind kind) =>
    Assert.Equal(kind, Tokenize(src)[0].Kind);

[Fact]
public void Tokenize_Vector_ProducesBracketCommaSequence()
{
    var kinds = Tokenize("[1, 2, 3]").Select(t => t.Kind).ToArray();
    Assert.Equal(
        [TokenKind.LBracket, TokenKind.Integer, TokenKind.Comma, TokenKind.Integer,
         TokenKind.Comma, TokenKind.Integer, TokenKind.RBracket, TokenKind.Eof],
        kinds);
}
```
(Match the existing `LexerTests` helper/fixture conventions; integer literals may surface as
`TokenKind.Integer`/`Number` — confirm the exact kind name when writing the test.)

#### Impact on Existing Tests
- None. `,` was previously an "unexpected character" parse error; no existing test asserts that a lone
  comma errors (verified). `[`/`]` were likewise unhandled.

### Step 6: AST nodes `VectorLiteral`, `Indexing`

**Rationale:** Records with no behaviour; the parser and evaluator depend on them.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/VectorLiteral.cs` | create | Vector-literal node |
| `src/Calc.Core/Ast/Indexing.cs` | create | Postfix-index node |

#### New Code
```csharp
// VectorLiteral.cs
using System.Collections.Immutable;
namespace Calc.Core.Ast;
/// <summary>A vector literal <c>[e1, e2, …]</c> (spec §7). Empty for <c>[]</c>.</summary>
public sealed record VectorLiteral(ImmutableArray<Expr> Elements) : Expr;

// Indexing.cs
namespace Calc.Core.Ast;
/// <summary>A postfix index <c>collection[index]</c> (0-based, spec §7). Single index in
/// this slice; matrix multi-index (<c>M[0,1]</c>) is deferred.</summary>
public sealed record Indexing(Expr Collection, Expr Index) : Expr;
```
Mirror the `Span { get; init; }` convention used by sibling nodes (see `NumberLiteral.cs`, `Expr.cs`).

#### Impact on Existing Tests
- None — new nodes, reachable only after the parser wires them.

### Step 7: `BindingPower.Indexing = 26`

**Rationale:** One constant the parser step needs; placed between `UnitAttachment` (24) and `Application` (30).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/BindingPower.cs` | modify | Add `Indexing` rung |

#### New Code
```csharp
/// <summary>Postfix indexing <c>v[i]</c> (spec §5 level 2). Binds looser than function
/// application (30) and tighter than unit attachment (24).</summary>
public const int Indexing = 26;
```

#### Impact on Existing Tests
- None — new constant.

### Step 8: Parser — `ParseVectorLiteral` (nud) + postfix `[` (led)

**Rationale:** Wires syntax to AST; after this, parsing works end-to-end (still no eval).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | nud case for `LBracket`; postfix index loop in `ParseExpr` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Literal / empty / index / trailing-comma / unclosed cases |

#### New Code — nud (in `ParsePrefix` switch, after the `LParen` case `:608`)
```csharp
case TokenKind.LBracket:
    return ParseVectorLiteral();
```
```csharp
// vector = '[' [ expr { ',' expr } ] ']'  (spec §7, grammar §20). No trailing comma.
// Empty '[]' is a valid empty vector. Ranges/comprehensions deferred (P3-002+).
private Expr ParseVectorLiteral()
{
    var open = Advance();                                   // consume '['
    var elements = ImmutableArray.CreateBuilder<Expr>();
    if (Current.Kind != TokenKind.RBracket)
    {
        elements.Add(ParseExpr(0));
        while (Current.Kind == TokenKind.Comma)
        {
            Advance();
            elements.Add(ParseExpr(0));
        }
    }
    var close = Current;
    Expect(TokenKind.RBracket, "expected ']' to close the vector");
    return new VectorLiteral(elements.ToImmutable()) { Span = /* open..close span */ };
}
```

#### New Code — led (postfix loop in `ParseExpr`, just before the unit-attachment block `:456`)
```csharp
var left = ParseApplication();

// Postfix indexing (spec §5 level 2): v[i]. Left-assoc so v[0][1] nests.
while (BindingPower.Indexing >= minBp && Current.Kind == TokenKind.LBracket)
{
    Advance();                                  // consume '['
    var index = ParseExpr(0);
    var close = Current;
    Expect(TokenKind.RBracket, "expected ']' after index");
    left = new Indexing(left, index) { Span = /* left..close span */ };
}
// existing unit-attachment 'if' and infix loop follow unchanged
```
Use the existing `Expect`/`SpanOf` helpers (`:822-848`) for spans; mirror the `LParen`/unit-attachment style exactly.

#### Tests to Write FIRST (RED)
```csharp
[Fact] public void Parse_VectorLiteral_ThreeElements()
    => Assert.Equal(3, Assert.IsType<VectorLiteral>(Parse("[1, 2, 3]")).Elements.Length);

[Fact] public void Parse_EmptyVector_HasNoElements()
    => Assert.True(Assert.IsType<VectorLiteral>(Parse("[]")).Elements.IsEmpty);

[Fact] public void Parse_SingleElement() { /* length 1 */ }

[Fact] public void Parse_Indexing_IdentifierBase()
{
    var idx = Assert.IsType<Indexing>(Parse("v[0]"));
    Assert.IsType<Identifier>(idx.Collection);
}

[Fact] public void Parse_IndexOnLiteral()
    => Assert.IsType<VectorLiteral>(Assert.IsType<Indexing>(Parse("[1,2,3][2]")).Collection);

[Fact] public void Parse_ComputedIndexExpr()
    => Assert.IsType<BinaryOp>(Assert.IsType<Indexing>(Parse("v[1+1]")).Index);

[Fact] public void Parse_ChainedIndex_Nests()
{
    var outer = Assert.IsType<Indexing>(Parse("v[0][1]"));
    Assert.IsType<Indexing>(outer.Collection);
}

[Fact] public void Parse_TrailingComma_IsParseError()
    => Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("[1,2,]")).Kind);

[Fact] public void Parse_UnclosedBracket_IsParseError()
    => Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("[1, 2")).Kind);

[Fact] public void Parse_MultiIndex_IsParseError()   // v[0,1] deferred (matrices)
    => Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("v[0,1]")).Kind);
```
(Confirm the existing `ParserTests` failure convention — `Throws<CalcError>` vs a `TryParse`/result type — and match it.)

#### Impact on Existing Tests
- None — new syntax reachable only via `[`/`]`/`,`.

### Step 9: Evaluator — `EvalVector` + `EvalIndexing`

**Rationale:** The semantic core (literal build, bounds/type checks); completes input→output so `-e "[1,2,3][0]"` works.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Dispatch arms + two helpers |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Literal / index / bounds / type / computed cases |

#### Current Code (`Evaluator.cs:150-198`, the `Evaluate` switch over `Expr` ending in `_ => throw`)
```csharp
_ => throw new InvalidOperationException($"unhandled expression node {expr.GetType().Name}")
```

#### New Code — dispatch arms (before the `_ => throw`)
```csharp
VectorLiteral vec => EvalVector(vec, env),
Indexing idx => EvalIndexing(idx, env),
```
#### New Code — helpers
```csharp
private CalcValue EvalVector(VectorLiteral node, Environment env)
{
    var builder = ImmutableArray.CreateBuilder<CalcValue>(node.Elements.Length);
    foreach (var element in node.Elements)
    {
        builder.Add(Evaluate(element, env));
    }
    return new VectorValue(builder.MoveToImmutable());
}

private CalcValue EvalIndexing(Indexing node, Environment env)
{
    var target = Evaluate(node.Collection, env);
    if (target is not VectorValue vector)
    {
        throw new CalcError(ErrorKind.Type, node.Span,
            $"cannot index a {TypeName.Of(target)}; indexing requires a vector",
            hint: "indexing is defined for vectors, e.g. [1, 2, 3][0]");
    }

    var indexValue = Evaluate(node.Index, env);
    if (indexValue is not IntegerValue integer)
    {
        throw new CalcError(ErrorKind.Type, node.Index.Span,
            "vector index must be a non-negative integer",
            hint: "use a whole-number index, e.g. v[0]");
    }

    var i = integer.Value;
    if (i < 0 || i >= vector.Elements.Length)
    {
        throw new CalcError(ErrorKind.IndexOutOfBounds, node.Index.Span,
            $"index {i} is out of bounds for a vector of length {vector.Elements.Length}",
            hint: vector.Elements.IsEmpty
                ? "the vector is empty"
                : $"valid indices are 0 to {vector.Elements.Length - 1}");
    }

    return vector.Elements[(int)i];
}
```
Match the exact `CalcError` constructor signature and the error-raising convention (throw vs return)
used by `EvaluateUnitConversion` (`:256-297`) and `EvaluateApplication` (`:452-495`).

#### Tests to Write FIRST (RED)
```csharp
[Theory]
[InlineData("[1, 2, 3][0]", "1")]
[InlineData("[1, 2, 3][2]", "3")]
[InlineData("[10, 20, 30][1+1]", "30")]
public void Evaluate_Index_ReturnsElement(string input, string expected)
    => Assert.Equal(expected, EvalToString(input));

[Theory]
[InlineData("[1, 2, 3]", "[1, 2, 3]")]
[InlineData("[]", "[]")]
[InlineData("[1.5, 2, 3]", "[1.5, 2, 3]")]
public void Evaluate_VectorLiteral_Displays(string input, string expected)
    => Assert.Equal(expected, EvalToString(input));

[Theory]
[InlineData("[1, 2, 3][5]")]
[InlineData("[1, 2, 3][-1]")]
[InlineData("[][0]")]
public void Evaluate_OutOfBounds_RaisesIndexOutOfBounds(string input)
    => Assert.Equal(ErrorKind.IndexOutOfBounds, Assert.Throws<CalcError>(() => Eval(input)).Kind);

[Theory]
[InlineData("[1, 2, 3][1.5]")]
[InlineData("5[0]")]
public void Evaluate_BadIndex_RaisesType(string input)
    => Assert.Equal(ErrorKind.Type, Assert.Throws<CalcError>(() => Eval(input)).Kind);

[Fact]
public void Evaluate_MixedVector_RetainsElementTypes()
{
    var v = Assert.IsType<VectorValue>(Eval("[1.5, 2, 3]"));
    Assert.IsType<ScalarValue>(v.Elements[0]);
    Assert.IsType<IntegerValue>(v.Elements[1]);
}
```
(Add a property test if the suite has FsCheck wiring: for a literal `[a, b, c]` of integers,
`[a,b,c][i]` round-trips to the i-th element for valid `i`.)

#### Impact on Existing Tests
- None — additive dispatch arms before the existing default.

### Step 10: CLI help text (polish)

**Rationale:** Completeness contract — the binary's self-description stays accurate. Not strictly DoD-required but cheap.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Add a vectors line to `HelpText()` (~`:135`) |

#### New Code (append near the existing capability blocks)
```
Vectors: [1, 2, 3] is a vector; index with [i] (0-based): [1, 2, 3][0] is 1.
The empty vector is []. An out-of-range or non-integer index is an error (exit 3).
```

#### Impact on Existing Tests
- A help-text snapshot/contains integration test, if any, may need a new `Assert.Contains("Vectors", …)`;
  otherwise none. Check `CliTests` for an existing help assertion before editing.

### Step 11: Golden corpus

**Rationale:** Locks behaviour in the unfakeable corpus; done after outputs are confirmed real so the TSV is correct.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `calc`-tagged §7 vector fence |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Via `scripts/gen-golden.py` |

#### New Code (new section in `examples.md`)
````
## Vectors (spec §7) — P3-001

```calc
[1, 2, 3]       #=> [1, 2, 3]
[1, 2, 3][0]    #=> 1
[1, 2, 3][2]    #=> 3
[]              #=> []
[1.5, 2, 3]     #=> [1.5, 2, 3]
[1, 2, 3][1+1]  #=> 3
```
````
Then:
```bash
python3 scripts/gen-golden.py            # rewrites golden-examples.tsv
python3 scripts/gen-golden.py --check    # must print fresh
```
Error cases (`[5]`, `[-1]`, `[1.5]`) are NOT golden — the corpus models only `#=>` success output;
they live in `EvaluatorTests` + `CliTests`.

#### Impact on Existing Tests
- Existing golden rows untouched; the TSV grows. CI `gen-golden.py --check` enforces freshness.

### Step 12: Integration tests (real binary)

**Rationale:** Catches wiring and exit-code mapping end-to-end. Written before wiring (TDD) but the gate runs last.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Literal / index / error + exit-code cases |

#### Tests to Write FIRST (RED)
```csharp
[Theory]
[InlineData("[1, 2, 3]", "[1, 2, 3]")]
[InlineData("[]", "[]")]
[InlineData("[1.5, 2, 3]", "[1.5, 2, 3]")]
[InlineData("[1, 2, 3][0]", "1")]
[InlineData("[1, 2, 3][2]", "3")]
public void Cli_VectorAndIndex_PrintsResultExit0(string input, string expected)
{
    var result = RunCli("-e", input);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
}

[Fact]
public void Cli_IndexOutOfBounds_Exit3()
{
    var result = RunCli("-e", "[1, 2, 3][5]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[index-out-of-bounds]", result.Stderr);
}

[Fact]
public void Cli_NegativeIndex_Exit3() { /* "[1, 2, 3][-1]" → index-out-of-bounds, exit 3 */ }

[Fact]
public void Cli_FloatIndex_Exit3()
{
    var result = RunCli("-e", "[1, 2, 3][1.5]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[type]", result.Stderr);
}
```
(Match the existing `CliTests` runner helper — `RunCli`/`CalcRunner` — and its result shape.)

#### Impact on Existing Tests
- None — additive.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/VectorValueTests.cs` | new | new | create |
| `tests/Calc.Core.Tests/TypeNameTests.cs` | `Of_Vector_*` | add | new cases |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | `KindToken_IndexOutOfBounds_*` | add | new case |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | `Format_*Vector*` | add | new cases |
| `tests/Calc.Core.Tests/LexerTests.cs` | bracket/comma cases | add | new cases |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_Vector*`, `Parse_Index*` | add | new cases |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `Evaluate_Vector*`, `Evaluate_Index*` | add | new cases |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | (generated) | grows | regenerate via script |
| `tests/Calc.Integration.Tests/CliTests.cs` | `Cli_Vector*` | add | new cases |
| — | any existing test | none | verified additive |

No existing test is expected to break (all changes are additive; `,`/`[`/`]` were previously parse errors
with no test asserting that behaviour).

## Risks and Edge Cases

- **Risk: `ImmutableArray` reference equality.** → **Mitigation:** override `Equals`/`GetHashCode` with
  `SequenceEqual` (Step 1); RED test fails without it.
- **Risk: missing `Comma` token (scope gap).** → **Mitigation:** add `TokenKind.Comma` + lexer dispatch in
  Step 5; vector grammar depends on it. (Verified absent.)
- **Risk: golden corpus staleness fails CI.** → **Mitigation:** run `gen-golden.py` then `--check` and commit
  the regenerated TSV (Step 11).
- **Risk: new DU arms forgotten (runtime `_ => throw`).** → **Mitigation:** the three switches needing arms are
  enumerated — `TypeName.Of` (Step 2), `ValueFormatter.FormatMagnitude` (Step 4), `Evaluator.Evaluate` (Step 9).
- **Edge case: trailing comma `[1,2,]`** → parse error (loop requires an expr after each comma).
- **Edge case: `v[0,1]` (multi-index)** → parse error; matrices deferred. `Expect(RBracket)` rejects the comma.
- **Edge case: nested `[[1,2],[3,4]]`** → allowed as vector-of-vectors, displays `[[1, 2], [3, 4]]`; no guard added.
- **Edge case: integral float index `1.0`** → `Type` error (it is `ScalarValue`, not `IntegerValue`).
- **Edge case: negative index `-1`** → `IndexOutOfBounds` (valid `IntegerValue`, fails `i < 0`).
- **Edge case: index on non-vector `5[0]`** → `Type` error.
- **Edge case: NaN/complex/boolean index** → not `IntegerValue` → `Type`.
- **Edge case: very large index** → `long` bounds check (`i >= Length`) precedes the `(int)i` cast → no overflow.
- **Edge case: `[][0]` (index into empty)** → `IndexOutOfBounds` with the empty-vector hint.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
python3 scripts/gen-golden.py --check
./smoke/run.sh
./scripts/ci-local.sh
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "[1, 2, 3]"      # [1, 2, 3]
dotnet run --project src/Calc.Cli -- -e "[1, 2, 3][0]"   # 1
dotnet run --project src/Calc.Cli -- -e "[1, 2, 3][2]"   # 3
dotnet run --project src/Calc.Cli -- -e "[]"             # []
dotnet run --project src/Calc.Cli -- -e "[1, 2, 3][5]"; echo "exit=$?"   # Error[index-out-of-bounds], exit=3
```
