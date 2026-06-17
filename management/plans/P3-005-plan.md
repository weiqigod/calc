# Implementation Plan: P3-005

## Overview
Add 2-D matrices to calc: a `MatrixValue` type, `[1,2; 3,4]` literals (where `;` is a row separator inside brackets), 2-D indexing `M[i,j]`, the `transpose`/`shape` builtins, `length` (element count), matrix display, and the ragged-row / out-of-bounds errors. Vectors and scalars are unchanged.

## Task Details
- **ID:** P3-005
- **Title:** Matrix literals, indexing, transpose, and display
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 1
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-001 | Vector literals, indexing | done |

## Key Architectural Decisions

1. **`ErrorKind.DimensionMismatch` is added by this task.** The scope cites "Reuse `ErrorKind.DimensionMismatch` (P3-002)", but P3-002 is still `backlog` and the member does not exist (`src/Calc.Core/Errors/ErrorKind.cs` has `IndexOutOfBounds` at line 75 but no `DimensionMismatch`). P3-005 depends only on P3-001, so it must introduce the member itself. No string-mapping edit is needed — `ErrorFormatter.KindToken` derives kebab-case from the enum name, so `DimensionMismatch` → `dimension-mismatch`. P3-002 will reuse this member later (additive, no conflict).

2. **Flat row-major storage.** `MatrixValue` stores `ImmutableArray<CalcValue>` of `Rows*Cols` elements plus `int Rows`/`int Cols` (task scope, engineering §13.2). This intentionally diverges from the nested sketch in engineering §2.1 — the task scope is authoritative, and flat storage makes transpose/shape/indexing trivial and single-allocation.

3. **Vector-vs-matrix disambiguation by `;` presence.** A bracket literal with **no** `;` stays a `VectorLiteral`; a literal with **≥1** `;` becomes a `MatrixLiteral`. So `[1,2,3]`=vector, `[1,2;3,4]`=2×2 matrix, `[1;2;3]`=3×1 column matrix (spec §2153 grammar `matrix = '[' row { ';' row } ']'`), `[5]`=1-element vector, `[]`=empty vector. The row-`;` is consumed inside `ParseVectorLiteral`, so it never reaches `ParseProgram`'s statement-separator loop — this is what makes it unambiguous.

4. **Prefix application of `transpose`/`shape` over a bracket argument requires a `CanStartArgument` change.** Currently `CanStartArgument` (Parser.cs:561) does NOT list `TokenKind.LBracket`, so `transpose [1,2;3,4]` would not fold the bracket as an argument and the postfix index loop would (wrongly) try to index `transpose`. The fix adds an `LBracket` arm **gated on the callee being a known builtin** (mirroring the existing `Minus` rule). This preserves `v[0]` → `Indexing` (because `v` is not a builtin) and `[1,2,3][2]` → `Indexing` (callee is a literal, not an Identifier), while making `transpose [..]`/`shape [..]` → `FunctionApplication`. This correction was missing from the initial exploration and is verified against `Parse_Indexing_IdentifierBase`, `Parse_IndexOnLiteral`, and `Parse_ApplicationThenIndex_IndexBindsToApplication`.

5. **`transpose` is matrix-only** (non-matrix → `Type`). Vector-transpose orientation semantics are deferred to avoid pre-committing to a model that P3-007 (matmul) may revisit. `shape`/`length` accept vector and matrix; other types → `Type`.

6. **No negative indexing** for matrices, mirroring P3-001 vectors. A single index on a matrix and a 2-D index on a vector are both `Type` errors (row-slicing deferred).

## Implementation Steps

Ordered smallest-blast-radius first; each step compiles and keeps the suite green.

---

### Step 1: Add `ErrorKind.DimensionMismatch`
**Rationale:** A one-line additive enum member with no behavioral coupling; everything downstream references it.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add `DimensionMismatch` member |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Assert kebab rendering |

#### Current Code
```csharp
    /// <summary>An index outside a vector's valid range (0 ≤ i &lt; length), or a
    /// negative index (no negative indexing in v1). Renders as <c>index-out-of-bounds</c>.</summary>
    IndexOutOfBounds,
}
```

#### New Code
```csharp
    /// <summary>An index outside a vector's valid range (0 ≤ i &lt; length), or a
    /// negative index (no negative indexing in v1). Renders as <c>index-out-of-bounds</c>.</summary>
    IndexOutOfBounds,

    /// <summary>An operation on collections whose shapes are incompatible — ragged
    /// matrix-literal rows, or (later) mismatched operand dimensions. Renders as
    /// <c>dimension-mismatch</c>.</summary>
    DimensionMismatch,
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void KindToken_DimensionMismatch_RendersKebab() =>
    Assert.Equal("dimension-mismatch", ErrorFormatter.KindToken(ErrorKind.DimensionMismatch));
```

#### Impact on Existing Tests
- None — additive enum member.

---

### Step 2: Add `MatrixValue` type + `TypeName` arm
**Rationale:** Pure data + one switch arm; the foundation every other layer consumes.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Types/MatrixValue.cs` | create | Flat row-major matrix record |
| `src/Calc.Core/Types/TypeName.cs` | modify | Add `MatrixValue => "matrix"` |
| `tests/Calc.Core.Tests/MatrixValueTests.cs` | create | Equality, hash, `At` |
| `tests/Calc.Core.Tests/TypeNameTests.cs` | modify | `matrix` arm |

#### New Code (`MatrixValue.cs`, namespace `Calc.Core.Types`)
```csharp
using System.Collections.Immutable;

namespace Calc.Core.Types;

/// <summary>
/// A 2-D matrix stored row-major as a flat <see cref="ImmutableArray{T}"/> of
/// <c>Rows * Cols</c> elements (engineering §13.2). Structural equality over shape
/// and elements; the default <see cref="ImmutableArray{T}"/> equality is
/// reference-based, so <see cref="Equals"/>/<see cref="GetHashCode"/> are
/// overridden (mirrors <see cref="VectorValue"/>).
/// </summary>
public sealed record MatrixValue(int Rows, int Cols, ImmutableArray<CalcValue> Elements) : CalcValue
{
    /// <summary>The element at (<paramref name="row"/>, <paramref name="col"/>),
    /// 0-based, row-major.</summary>
    public CalcValue At(int row, int col) => Elements[(row * Cols) + col];

    /// <inheritdoc/>
    public bool Equals(MatrixValue? other) =>
        other is not null && Unit == other.Unit && Rows == other.Rows
        && Cols == other.Cols && Elements.SequenceEqual(other.Elements);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Unit);
        hash.Add(Rows);
        hash.Add(Cols);
        foreach (var element in Elements)
        {
            hash.Add(element);
        }
        return hash.ToHashCode();
    }
}
```

#### Current Code (`TypeName.cs`, line 24)
```csharp
        VectorValue => "vector",
```

#### New Code
```csharp
        VectorValue => "vector",
        MatrixValue => "matrix",
```

#### Tests to Write FIRST (RED phase)
```csharp
// MatrixValueTests.cs
private static MatrixValue M2x2(long a, long b, long c, long d) =>
    new(2, 2, [new IntegerValue(a), new IntegerValue(b), new IntegerValue(c), new IntegerValue(d)]);

[Fact] public void Equals_SameElements_AreStructurallyEqual() =>
    Assert.Equal(M2x2(1, 2, 3, 4), M2x2(1, 2, 3, 4));

[Fact] public void Equals_DifferentShape_AreNotEqual() =>
    Assert.NotEqual(M2x2(1, 2, 3, 4),
        new MatrixValue(1, 4, [new IntegerValue(1), new IntegerValue(2), new IntegerValue(3), new IntegerValue(4)]));

[Fact] public void GetHashCode_SameElements_Match() =>
    Assert.Equal(M2x2(1, 2, 3, 4).GetHashCode(), M2x2(1, 2, 3, 4).GetHashCode());

[Fact] public void At_ReturnsRowMajorElement() =>
    Assert.Equal(new IntegerValue(2), M2x2(1, 2, 3, 4).At(0, 1));
```
```csharp
// TypeNameTests.cs
[Fact]
public void Of_Matrix_ReturnsMatrix() =>
    Assert.Equal("matrix", TypeName.Of(new MatrixValue(2, 2,
        [new IntegerValue(1), new IntegerValue(2), new IntegerValue(3), new IntegerValue(4)])));
```

#### Impact on Existing Tests
- None — `TypeName.Of` gains an arm before its `throw` default.

---

### Step 3: Add matrix rendering to `ValueFormatter`
**Rationale:** Pure function over the new type; testable against a hand-built `MatrixValue` before any parser/evaluator wiring.

Display contract (observable): `[1, 2; 3, 4]` — `, ` between cells in a row, `; ` between rows, each cell via the standard `Format`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/ValueFormatter.cs` | modify | `MatrixValue` arm + `FormatMatrix` |
| `tests/Calc.Core.Tests/ValueFormatterTests.cs` | modify | Matrix render tests |

#### Current Code (`FormatMagnitude`, line 69)
```csharp
        VectorValue v => FormatVector(v, precision),
```

#### New Code
```csharp
        VectorValue v => FormatVector(v, precision),
        MatrixValue m => FormatMatrix(m, precision),
```

#### New Code (helper, after `FormatVector` ~line 84)
```csharp
    /// <summary>
    /// Renders a matrix as rows of comma-space-separated elements, rows joined by
    /// <c>"; "</c>, inside square brackets: <c>[1, 2; 3, 4]</c> (spec §7).
    /// </summary>
    private static string FormatMatrix(MatrixValue m, int precision)
    {
        var rows = new string[m.Rows];
        for (var r = 0; r < m.Rows; r++)
        {
            var cells = new string[m.Cols];
            for (var c = 0; c < m.Cols; c++)
            {
                cells[c] = Format(m.At(r, c), precision);
            }

            rows[r] = string.Join(", ", cells);
        }

        return "[" + string.Join("; ", rows) + "]";
    }
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Format_Matrix2x2_RowsSeparatedBySemicolonSpace() =>
    Assert.Equal("[1, 2; 3, 4]", ValueFormatter.Format(new MatrixValue(2, 2,
        [new IntegerValue(1), new IntegerValue(2), new IntegerValue(3), new IntegerValue(4)])));

[Fact]
public void Format_Matrix1x3_SingleRow() =>
    Assert.Equal("[1, 2, 3]", ValueFormatter.Format(new MatrixValue(1, 3,
        [new IntegerValue(1), new IntegerValue(2), new IntegerValue(3)])));
```

#### Impact on Existing Tests
- None — new switch arm before the `throw` default.

---

### Step 4: Parser — `;` as a row separator → `MatrixLiteral`
**Rationale:** Parser change is isolated and unit-testable via AST-shape assertions; nothing else depends on the new node until Step 5.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/MatrixLiteral.cs` | create | Rows-of-rows AST node |
| `src/Calc.Core/Parsing/Parser.cs` | modify | `ParseVectorLiteral` escalates to matrix on `;` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | Matrix-literal parse tests |

#### New Code (`MatrixLiteral.cs`, namespace `Calc.Core.Ast`)
```csharp
using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A matrix literal <c>[r1; r2; …]</c> where each row is a list of element
/// expressions (spec §7, grammar §2153). Distinct from <see cref="VectorLiteral"/>:
/// the parser produces a <see cref="MatrixLiteral"/> only when a <c>;</c> row
/// separator appears inside the brackets. Ragged rows are a runtime
/// dimension-mismatch error, not a parse error.
/// </summary>
public sealed record MatrixLiteral(ImmutableArray<ImmutableArray<Expr>> RowsExprs) : Expr;
```

#### Current Code (`ParseVectorLiteral`, lines 708-731)
```csharp
    private Expr ParseVectorLiteral()
    {
        var openToken = Advance(); // consume '['
        var elements = ImmutableArray.CreateBuilder<Expr>();

        if (Current.Kind != TokenKind.RBracket)
        {
            elements.Add(ParseExpr(0));
            while (Current.Kind == TokenKind.Comma)
            {
                Advance(); // consume ','
                elements.Add(ParseExpr(0));
            }
        }

        var closeToken = Current;
        Expect(TokenKind.RBracket, "expected ']' to close the vector literal");
        return new VectorLiteral(elements.ToImmutable())
        {
            Span = new SourceSpan(openToken.Span.Line, openToken.Span.Column,
                closeToken.Span.Column + closeToken.Span.Length - openToken.Span.Column,
                openToken.Span.FileName),
        };
    }
```

#### New Code
```csharp
    private Expr ParseVectorLiteral()
    {
        var openToken = Advance(); // consume '['

        // Empty '[]' is always an empty vector (never a matrix).
        if (Current.Kind == TokenKind.RBracket)
        {
            var closeEmpty = Current;
            Advance();
            return new VectorLiteral(ImmutableArray<Expr>.Empty)
            {
                Span = BracketSpan(openToken, closeEmpty),
            };
        }

        // Parse the first row of comma-separated element expressions.
        var firstRow = ImmutableArray.CreateBuilder<Expr>();
        firstRow.Add(ParseExpr(0));
        while (Current.Kind == TokenKind.Comma)
        {
            Advance(); // consume ','
            firstRow.Add(ParseExpr(0));
        }

        // A ';' inside the brackets is a ROW separator → matrix literal. This is
        // unambiguous against the statement-separator ';' because it occurs only
        // within the matrix-literal bracket context (it is consumed here, never
        // reaching ParseProgram's statement loop).
        if (Current.Kind == TokenKind.Semicolon)
        {
            var rows = ImmutableArray.CreateBuilder<ImmutableArray<Expr>>();
            rows.Add(firstRow.ToImmutable());
            while (Current.Kind == TokenKind.Semicolon)
            {
                Advance(); // consume ';'
                var row = ImmutableArray.CreateBuilder<Expr>();
                row.Add(ParseExpr(0));
                while (Current.Kind == TokenKind.Comma)
                {
                    Advance(); // consume ','
                    row.Add(ParseExpr(0));
                }

                rows.Add(row.ToImmutable());
            }

            var closeMatrix = Current;
            Expect(TokenKind.RBracket, "expected ']' to close the matrix literal");
            return new MatrixLiteral(rows.ToImmutable())
            {
                Span = BracketSpan(openToken, closeMatrix),
            };
        }

        var closeToken = Current;
        Expect(TokenKind.RBracket, "expected ']' to close the vector literal");
        return new VectorLiteral(firstRow.ToImmutable())
        {
            Span = BracketSpan(openToken, closeToken),
        };
    }

    // Span from an opening '[' token to a closing ']' token.
    private static SourceSpan BracketSpan(Token open, Token close) =>
        new(open.Span.Line, open.Span.Column,
            close.Span.Column + close.Span.Length - open.Span.Column, open.Span.FileName);
```

#### Tests to Write FIRST (RED phase)
```csharp
[Fact]
public void Parse_MatrixLiteral_TwoRows()
{
    var m = Assert.IsType<MatrixLiteral>(Parse("[1, 2; 3, 4]"));
    Assert.Equal(2, m.RowsExprs.Length);
    Assert.Equal(2, m.RowsExprs[0].Length);
}

[Fact]
public void Parse_NoSemicolon_StaysVector() =>
    Assert.IsType<VectorLiteral>(Parse("[1, 2, 3]"));

[Fact]
public void Parse_ColumnMatrix_ThreeRowsOfOne()
{
    var m = Assert.IsType<MatrixLiteral>(Parse("[1; 2; 3]"));
    Assert.Equal(3, m.RowsExprs.Length);
    Assert.Single(m.RowsExprs[0]);
}

[Fact]
public void Parse_RaggedRows_StillParses() // dimension check is runtime, not parse
{
    var m = Assert.IsType<MatrixLiteral>(Parse("[1, 2; 3, 4, 5]"));
    Assert.Equal(3, m.RowsExprs[1].Length);
}
```

#### Impact on Existing Tests
- None — `[..]` with no `;` still returns `VectorLiteral`; the empty-`[]` and single-row vector paths are preserved. `BracketSpan` reproduces the exact span arithmetic previously inlined.

---

### Step 5: Evaluator — build `MatrixValue` + ragged-row check
**Rationale:** Depends on Steps 1, 2, 4; first end-to-end matrix literal.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Dispatch arm + `EvalMatrix` |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Literal + ragged tests |

#### Current Code (dispatch, lines 176-177)
```csharp
        VectorLiteral vec => EvalVector(vec, env),
        Indexing idx => EvalIndexing(idx, env),
```

#### New Code
```csharp
        VectorLiteral vec => EvalVector(vec, env),
        MatrixLiteral mat => EvalMatrix(mat, env),
        Indexing idx => EvalIndexing(idx, env),
```

#### New Code (method, next to `EvalVector` ~line 1469)
```csharp
    // Build a MatrixValue by evaluating each element row-major. All rows must have
    // the same length; a ragged literal raises DimensionMismatch (spec §7).
    private CalcValue EvalMatrix(MatrixLiteral node, Environment env)
    {
        var rows = node.RowsExprs.Length;
        var cols = node.RowsExprs[0].Length; // ParseVectorLiteral guarantees ≥ 1 row, each ≥ 1 element
        var builder = ImmutableArray.CreateBuilder<CalcValue>(rows * cols);

        for (var r = 0; r < rows; r++)
        {
            var rowExprs = node.RowsExprs[r];
            if (rowExprs.Length != cols)
            {
                throw new CalcError(
                    ErrorKind.DimensionMismatch,
                    node.Span,
                    $"matrix rows must all have the same length; row 1 has {cols} but row {r + 1} has {rowExprs.Length}",
                    hint: "every row in a matrix literal must contain the same number of elements");
            }

            foreach (var element in rowExprs)
            {
                builder.Add(Evaluate(element, env));
            }
        }

        return new MatrixValue(rows, cols, builder.MoveToImmutable());
    }
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("[1, 2; 3, 4]", "[1, 2; 3, 4]")]
[InlineData("[1; 2; 3]", "[1; 2; 3]")]          // 3×1 column matrix
public void Evaluate_MatrixLiteral_Displays(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

[Fact]
public void Evaluate_MatrixLiteral_ProducesMatrixValueWithShape()
{
    var m = Assert.IsType<MatrixValue>(Evaluate("[1, 2; 3, 4]"));
    Assert.Equal((2, 2), (m.Rows, m.Cols));
}

[Fact]
public void Evaluate_RaggedRows_RaisesDimensionMismatch() =>
    Assert.Equal(ErrorKind.DimensionMismatch,
        Assert.Throws<CalcError>(() => Evaluate("[1, 2; 3, 4, 5]")).Kind);
```
(Use the existing `Evaluate(...)` test helper in `EvaluatorTests.cs`; confirm its exact name during execution and match it.)

#### Impact on Existing Tests
- None — additive dispatch arm.

---

### Step 6: 2-D indexing `M[i, j]`
**Rationale:** Depends on the matrix value existing; touches the shared `Indexing` node so done after literals are stable.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/Indexing.cs` | modify | Add optional `SecondIndex` |
| `src/Calc.Core/Parsing/Parser.cs` | modify | Index loop accepts a 2nd index |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | `EvalIndexing` matrix path + `RequireIndex` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | **Replace** `Parse_MultiIndex_IsParseError`; add 2-D parse tests |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | Matrix index + bounds + mixed-rank tests |

#### Current Code (`Indexing.cs`)
```csharp
public sealed record Indexing(Expr Collection, Expr Index) : Expr;
```

#### New Code
```csharp
/// <summary>
/// A postfix index <c>collection[index]</c> (0-based, spec §7). For matrices a
/// second index is supplied (<c>M[row, col]</c>); <see cref="SecondIndex"/> is
/// <see langword="null"/> for ordinary 1-D vector indexing.
/// </summary>
public sealed record Indexing(Expr Collection, Expr Index, Expr? SecondIndex = null) : Expr;
```

#### Current Code (`ParseExpr` index loop, lines 450-464)
```csharp
        while (BindingPower.Indexing >= minBp && Current.Kind == TokenKind.LBracket)
        {
            Advance(); // consume '['
            var indexExpr = ParseExpr(0);
            // Reject a trailing comma (multi-index is a matrix feature, deferred).
            // The Expect below will error if the next token is not ']'.
            var closeToken = Current;
            Expect(TokenKind.RBracket, "expected ']' after index (multi-dimensional indexing is not supported)");
            left = new Indexing(left, indexExpr)
            {
                Span = new SourceSpan(left.Span.Line, left.Span.Column,
                    closeToken.Span.Column + closeToken.Span.Length - left.Span.Column,
                    left.Span.FileName),
            };
        }
```

#### New Code
```csharp
        while (BindingPower.Indexing >= minBp && Current.Kind == TokenKind.LBracket)
        {
            Advance(); // consume '['
            var indexExpr = ParseExpr(0);

            // Optional second index for 2-D matrix indexing: M[i, j]. At most two
            // indices are supported; a third (M[i, j, k]) is a parse error because
            // after the second index the Expect below sees ',' instead of ']'.
            Expr? secondIndex = null;
            if (Current.Kind == TokenKind.Comma)
            {
                Advance(); // consume ','
                secondIndex = ParseExpr(0);
            }

            var closeToken = Current;
            Expect(TokenKind.RBracket, "expected ']' after index (matrices use at most two indices, M[i, j])");
            left = new Indexing(left, indexExpr, secondIndex)
            {
                Span = new SourceSpan(left.Span.Line, left.Span.Column,
                    closeToken.Span.Column + closeToken.Span.Length - left.Span.Column,
                    left.Span.FileName),
            };
        }
```

#### Current Code (`CanStartArgument`, lines 561-572) — REQUIRED for `transpose [..]`/`shape [..]`
```csharp
    private bool CanStartArgument(Expr callee) => Current.Kind switch
    {
        TokenKind.Minus =>
            (callee is Identifier id && BuiltinFunctions.IsBuiltin(id.Name))
            || callee is FunctionApplication,
        TokenKind.Identifier => _units.Resolve(Current.Lexeme) is null,
        _ => Current.Kind is
            TokenKind.Integer or TokenKind.Float or TokenKind.Complex or
            TokenKind.LParen or
            TokenKind.True or TokenKind.False or TokenKind.If or TokenKind.NaN or
            TokenKind.String,
    };
```

#### New Code
```csharp
    private bool CanStartArgument(Expr callee) => Current.Kind switch
    {
        TokenKind.Minus =>
            (callee is Identifier id && BuiltinFunctions.IsBuiltin(id.Name))
            || callee is FunctionApplication,
        // A bracket literal is an argument only when the callee is a known builtin
        // (e.g. `transpose [1,2;3,4]`, `shape [1,2,3]`). For a non-builtin callee
        // (`v[0]`) or a literal callee (`[1,2,3][0]`) the '[' stays a postfix index,
        // handled by the index loop in ParseExpr. This mirrors the Minus rule.
        TokenKind.LBracket =>
            (callee is Identifier bracketCallee && BuiltinFunctions.IsBuiltin(bracketCallee.Name))
            || callee is FunctionApplication,
        TokenKind.Identifier => _units.Resolve(Current.Lexeme) is null,
        _ => Current.Kind is
            TokenKind.Integer or TokenKind.Float or TokenKind.Complex or
            TokenKind.LParen or
            TokenKind.True or TokenKind.False or TokenKind.If or TokenKind.NaN or
            TokenKind.String,
    };
```

#### Current Code (`EvalIndexing`, lines 1474-1509)
```csharp
    private CalcValue EvalIndexing(Indexing node, Environment env)
    {
        var target = Evaluate(node.Collection, env);
        if (target is not VectorValue vector)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.Collection.Span,
                $"cannot index a {TypeName.Of(target)}; indexing requires a vector",
                hint: "indexing is defined for vectors, e.g. [1, 2, 3][0]");
        }

        var indexValue = Evaluate(node.Index, env);
        if (indexValue is not IntegerValue integer)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.Index.Span,
                "vector index must be a non-negative integer",
                hint: "use a whole-number index, e.g. v[0]");
        }

        var i = integer.Value;
        if (i < 0 || i >= vector.Elements.Length)
        {
            throw new CalcError(
                ErrorKind.IndexOutOfBounds,
                node.Index.Span,
                $"index {i} is out of bounds for a vector of length {vector.Elements.Length}",
                hint: vector.Elements.IsEmpty
                    ? "the vector is empty"
                    : $"valid indices are 0 to {vector.Elements.Length - 1}");
        }

        return vector.Elements[(int)i];
    }
```

#### New Code
```csharp
    // Evaluate a postfix indexing expression: collection[index] for a vector, or
    // collection[row, col] for a matrix. Rejects mismatched rank (Type), non-integer
    // indices (Type), and out-of-range/negative indices (IndexOutOfBounds).
    private CalcValue EvalIndexing(Indexing node, Environment env)
    {
        var target = Evaluate(node.Collection, env);

        // Two indices supplied → matrix indexing M[i, j].
        if (node.SecondIndex is { } secondExpr)
        {
            if (target is not MatrixValue matrix)
            {
                throw new CalcError(
                    ErrorKind.Type,
                    node.Collection.Span,
                    $"cannot use 2-D indexing on a {TypeName.Of(target)}; M[i, j] requires a matrix",
                    hint: "use a single index for vectors, e.g. v[0]");
            }

            var row = RequireIndex(node.Index, env);
            var col = RequireIndex(secondExpr, env);

            if (row < 0 || row >= matrix.Rows)
            {
                throw new CalcError(
                    ErrorKind.IndexOutOfBounds, node.Index.Span,
                    $"row index {row} is out of bounds for a {matrix.Rows}×{matrix.Cols} matrix",
                    hint: $"valid row indices are 0 to {matrix.Rows - 1}");
            }

            if (col < 0 || col >= matrix.Cols)
            {
                throw new CalcError(
                    ErrorKind.IndexOutOfBounds, secondExpr.Span,
                    $"column index {col} is out of bounds for a {matrix.Rows}×{matrix.Cols} matrix",
                    hint: $"valid column indices are 0 to {matrix.Cols - 1}");
            }

            return matrix.At((int)row, (int)col);
        }

        // Single index → vector indexing (P3-001 path, unchanged behaviour). A single
        // index on a matrix is a type error in this slice (row-slicing is deferred).
        if (target is MatrixValue)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.Collection.Span,
                "a matrix requires two indices, M[i, j]",
                hint: "use M[row, col] to index a matrix element");
        }

        if (target is not VectorValue vector)
        {
            throw new CalcError(
                ErrorKind.Type,
                node.Collection.Span,
                $"cannot index a {TypeName.Of(target)}; indexing requires a vector",
                hint: "indexing is defined for vectors, e.g. [1, 2, 3][0]");
        }

        var i = RequireIndex(node.Index, env);
        if (i < 0 || i >= vector.Elements.Length)
        {
            throw new CalcError(
                ErrorKind.IndexOutOfBounds,
                node.Index.Span,
                $"index {i} is out of bounds for a vector of length {vector.Elements.Length}",
                hint: vector.Elements.IsEmpty
                    ? "the vector is empty"
                    : $"valid indices are 0 to {vector.Elements.Length - 1}");
        }

        return vector.Elements[(int)i];
    }

    // Evaluate an index sub-expression and require an IntegerValue. A non-integer
    // index is a Type error (spec §7: index must be a whole number).
    private long RequireIndex(Expr indexExpr, Environment env)
    {
        var value = Evaluate(indexExpr, env);
        if (value is not IntegerValue integer)
        {
            throw new CalcError(
                ErrorKind.Type,
                indexExpr.Span,
                "index must be a non-negative integer",
                hint: "use a whole-number index, e.g. v[0] or M[0, 1]");
        }

        return integer.Value;
    }
```

#### Tests to Write FIRST (RED phase)
```csharp
// ParserTests.cs — REPLACE Parse_MultiIndex_IsParseError (lines 1317-1322) with:
[Fact]
public void Parse_TwoDimensionalIndex_HasBothIndices()
{
    var idx = Assert.IsType<Indexing>(Parse("M[0, 1]"));
    Assert.NotNull(idx.SecondIndex);
}

[Fact]
public void Parse_SingleIndex_HasNoSecondIndex()
{
    var idx = Assert.IsType<Indexing>(Parse("v[0]"));
    Assert.Null(idx.SecondIndex);
}

[Fact]
public void Parse_ThreeIndices_IsParseError() // M[i, j, k] not supported
{
    var err = Assert.Throws<CalcError>(() => Parse("m[0, 1, 2]"));
    Assert.Equal(ErrorKind.Parse, err.Kind);
}

[Fact]
public void Parse_TransposeBracketArg_IsApplication() // CanStartArgument LBracket rule
{
    var app = Assert.IsType<FunctionApplication>(Parse("transpose [1, 2; 3, 4]"));
    Assert.IsType<MatrixLiteral>(app.Argument);  // confirm member name during execution
}
```
```csharp
// EvaluatorTests.cs
[Theory]
[InlineData("[1, 2; 3, 4][0, 1]", "2")]
[InlineData("[1, 2; 3, 4][1, 0]", "3")]
[InlineData("[1, 2; 3, 4][0, 0]", "1")]
public void Evaluate_MatrixIndex_ReturnsElement(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

[Theory]
[InlineData("[1, 2; 3, 4][2, 0]")]   // row out of range
[InlineData("[1, 2; 3, 4][0, 5]")]   // col out of range
[InlineData("[1, 2; 3, 4][-1, 0]")]  // negative (no negative indexing)
public void Evaluate_MatrixIndexOutOfBounds_RaisesIndexOutOfBounds(string input) =>
    Assert.Equal(ErrorKind.IndexOutOfBounds,
        Assert.Throws<CalcError>(() => Evaluate(input)).Kind);

[Fact]
public void Evaluate_TwoDIndexOnVector_RaisesType() => // [1,2,3][0,1]
    Assert.Equal(ErrorKind.Type, Assert.Throws<CalcError>(() => Evaluate("[1, 2, 3][0, 1]")).Kind);

[Fact]
public void Evaluate_OneDIndexOnMatrix_RaisesType() => // [1,2;3,4][0]
    Assert.Equal(ErrorKind.Type, Assert.Throws<CalcError>(() => Evaluate("[1, 2; 3, 4][0]")).Kind);
```

#### Impact on Existing Tests
- **BREAKS:** `tests/Calc.Core.Tests/ParserTests.cs:1317` `Parse_MultiIndex_IsParseError` — `v[0, 1]` is no longer a parse error. **Replace** with the positive 2-D-index tests above.
- **Safe:** `Parse_Indexing_IdentifierBase` (`v[0]`, `v` not a builtin → `LBracket` arm false → postfix index), `Parse_IndexOnLiteral` (`[1,2,3][2]`, literal callee → not Identifier/FunctionApplication → loop not entered → postfix index), `Parse_ApplicationThenIndex_IndexBindsToApplication` (`f v[0]`, `f` not a builtin), `Parse_ChainedIndex_Nests`. The `Indexing` record gains an optional `SecondIndex = null`, so existing `new Indexing(left, indexExpr)` call sites and `idx.Index` accessors keep compiling.
- **Safe:** existing vector index error tests assert `.Kind` only, so the message-string change ("vector index must be..." → "index must be...") is harmless. (Verify no test asserts that substring during execution.)

---

### Step 7: Builtins — `transpose`, `shape`, `length`
**Rationale:** Depends on `MatrixValue` and the formatter; pure additions to the registry. `Unary` enforces arity 1; the inner signature is `Func<CalcValue, SourceSpan, CalcValue>` (matches the helpers below). Registering the names makes `BuiltinFunctions.IsBuiltin("transpose")` true, which is what the Step-6 `CanStartArgument` rule keys on.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Register `transpose`/`shape`/`length` in `Table` + `Info`; add 3 helpers |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Transpose/shape/length tests + property test |

#### Semantics (spec §7, §525, §537-538)
- `transpose [1,2;3,4]` → `[1,3;2,4]` (matrix-only; non-matrix → `Type`).
- `shape [1,2,3]` → `[3]`; `shape [1,2;3,4]` → `[2, 2]`; other → `Type`.
- `length [1,2,3]` → `3`; `length [1,2;3,4]` → `4` (= Rows*Cols); `length []` → `0`; other → `Type`.

#### Current Code (`Table`, lines 59-60)
```csharp
            ["toFahrenheit"] = Unary("toFahrenheit", ToFahrenheit),
        };
```

#### New Code
```csharp
            ["toFahrenheit"] = Unary("toFahrenheit", ToFahrenheit),
            // P3-005: matrix / collection functions
            ["transpose"] = Unary("transpose", Transpose),
            ["shape"] = Unary("shape", Shape),
            ["length"] = Unary("length", Length),
        };
```

#### Current Code (`Info`, lines 104-105)
```csharp
            ["toFahrenheit"] = new("1", "Convert an absolute temperature (K, degC, or degF) to degrees Fahrenheit."),
        };
```

#### New Code
```csharp
            ["toFahrenheit"] = new("1", "Convert an absolute temperature (K, degC, or degF) to degrees Fahrenheit."),
            ["transpose"] = new("1", "Transpose a matrix (swap rows and columns)."),
            ["shape"] = new("1", "Dimensions of a collection: [n] for a vector, [rows, cols] for a matrix."),
            ["length"] = new("1", "Total number of elements (vector length, or rows×cols for a matrix)."),
        };
```

#### New Code (helpers; `using Calc.Core.Types;` and `System.Collections.Immutable` already imported)
```csharp
    // -------------------------------------------------------------------------
    // P3-005: matrix / collection functions
    // -------------------------------------------------------------------------

    /// <summary>Transpose a matrix: result[j, i] = source[i, j] (spec §7).</summary>
    private static CalcValue Transpose(CalcValue arg, SourceSpan span)
    {
        if (arg is not MatrixValue m)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"transpose requires a matrix, not a {TypeName.Of(arg)}",
                hint: "transpose is defined for matrices, e.g. transpose [1, 2; 3, 4]");
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(m.Rows * m.Cols);
        for (var c = 0; c < m.Cols; c++)
        {
            for (var r = 0; r < m.Rows; r++)
            {
                builder.Add(m.At(r, c));
            }
        }

        return new MatrixValue(m.Cols, m.Rows, builder.MoveToImmutable());
    }

    /// <summary>shape: [n] for a vector, [rows, cols] for a matrix (spec §7).</summary>
    private static CalcValue Shape(CalcValue arg, SourceSpan span) => arg switch
    {
        VectorValue v => new VectorValue([new IntegerValue(v.Elements.Length)]),
        MatrixValue m => new VectorValue([new IntegerValue(m.Rows), new IntegerValue(m.Cols)]),
        _ => throw new CalcError(
            ErrorKind.Type, span,
            $"shape requires a vector or matrix, not a {TypeName.Of(arg)}",
            hint: "shape is defined for collections, e.g. shape [1, 2; 3, 4]"),
    };

    /// <summary>length: element count (vector length, or rows×cols for a matrix; spec §7).</summary>
    private static CalcValue Length(CalcValue arg, SourceSpan span) => arg switch
    {
        VectorValue v => new IntegerValue(v.Elements.Length),
        MatrixValue m => new IntegerValue(m.Rows * m.Cols),
        _ => throw new CalcError(
            ErrorKind.Type, span,
            $"length requires a vector or matrix, not a {TypeName.Of(arg)}",
            hint: "length is defined for collections, e.g. length [1, 2, 3]"),
    };
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("transpose [1, 2; 3, 4]", "[1, 3; 2, 4]")]
[InlineData("transpose [1, 2, 3; 4, 5, 6]", "[1, 4; 2, 5; 3, 6]")]  // 2×3 → 3×2
public void Transpose_Matrix_SwapsRowsAndCols(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

[Theory]
[InlineData("shape [1, 2; 3, 4]", "[2, 2]")]
[InlineData("shape [1, 2, 3]", "[3]")]
public void Shape_Collection_ReturnsDimensionVector(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

[Theory]
[InlineData("length [1, 2; 3, 4]", "4")]
[InlineData("length [1, 2, 3]", "3")]
[InlineData("length []", "0")]
public void Length_Collection_ReturnsElementCount(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

[Theory]
[InlineData("transpose [1, 2, 3]")]      // vector → Type
[InlineData("transpose 5")]              // scalar → Type
public void Transpose_NonMatrix_RaisesType(string input) =>
    Assert.Equal(ErrorKind.Type, Assert.Throws<CalcError>(() => Evaluate(input)).Kind);
```
Property test (FsCheck.Xunit) — transpose-of-transpose is identity. Constrain the generator so the literal always has ≥ 2 rows (otherwise a 1×n literal parses as a vector):
```csharp
[Property]
public bool Transpose_Twice_IsIdentity(PositiveInt rows, PositiveInt cols)
{
    var r = (rows.Get % 3) + 2;  // 2..4 rows → always a matrix
    var c = (cols.Get % 3) + 1;  // 1..3 cols
    var rowsTxt = Enumerable.Range(0, r).Select(i =>
        string.Join(", ", Enumerable.Range(0, c)
            .Select(j => (i * c + j).ToString(CultureInfo.InvariantCulture))));
    var literal = "[" + string.Join("; ", rowsTxt) + "]";
    return ValueFormatter.Format(Evaluate($"transpose transpose {literal}"))
        == ValueFormatter.Format(Evaluate(literal));
}
```
(Use whatever evaluate/interpret helper `BuiltinFunctionsTests` already uses; match its name and the existing `[Property]` import pattern during execution.)

#### Impact on Existing Tests
- None — purely additive registry entries and helpers. Registering `length`/`shape`/`transpose` means `WarnIfShadowsBuiltin` will warn if a user binds them (consistent with all builtins; no special handling).

---

### Step 8: Golden + integration + help text
**Rationale:** Locks the observable end-to-end; done last so all behavior exists.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Matrix `#=>` examples |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Matrix CLI tests + ragged exit 3 |
| `src/Calc.Cli/Program.cs` | modify (optional) | Add a "Matrices:" help line |

#### New golden block (`docs/golden/examples.md`, after the Vectors section ~line 405)
````markdown
## Matrices (spec §7) — P3-005

2-D literals (';' separates rows), 2-D indexing, transpose, shape, and length.

```calc
[1, 2; 3, 4]            #=> [1, 2; 3, 4]
[1, 2; 3, 4][0, 1]      #=> 2
[1, 2; 3, 4][1, 0]      #=> 3
transpose [1, 2; 3, 4]  #=> [1, 3; 2, 4]
shape [1, 2; 3, 4]      #=> [2, 2]
shape [1, 2, 3]         #=> [3]
length [1, 2; 3, 4]     #=> 4
```
````
Then regenerate the corpus: `python3 scripts/gen-golden.py` (CI runs `gen-golden.py --check`, so the committed `golden-examples.tsv` must be regenerated, not hand-edited). `SpecGoldenTests` `[MemberData]` picks up the new rows automatically.

#### New integration tests (`tests/Calc.Integration.Tests/CliTests.cs`, end of file ~line 1789)
```csharp
// ─── P3-005: matrix literals, indexing, transpose, shape ──────────────────

[Theory]
[InlineData("[1, 2; 3, 4]", "[1, 2; 3, 4]")]
[InlineData("[1, 2; 3, 4][0, 1]", "2")]
[InlineData("transpose [1, 2; 3, 4]", "[1, 3; 2, 4]")]
[InlineData("shape [1, 2; 3, 4]", "[2, 2]")]
public void Cli_MatrixOps_PrintsResultExit0(string input, string expected)
{
    var result = RunCli("-e", input);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_RaggedRows_Exit3()
{
    var result = RunCli("-e", "[1, 2; 3, 4, 5]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[dimension-mismatch]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_MatrixRowOutOfBounds_Exit3()
{
    var result = RunCli("-e", "[1, 2; 3, 4][2, 0]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[index-out-of-bounds]", result.Stderr);
}
```

#### Help text (optional, matches the P3-001 precedent)
Extend the "Vectors:" blurb in `HelpText()`/`Program.cs` with:
`Matrices: [1, 2; 3, 4] (';' separates rows); index with [i, j]; transpose, shape, length.`
Only add a help-content assertion if one is desired; the existing help tests do not require it.

#### Impact on Existing Tests
- None new. The golden regenerate is mandatory for CI's `--check` gate.

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_MultiIndex_IsParseError` | breaks | Replace with positive 2-D-index parse tests (Step 6) |
| `tests/Calc.Core.Tests/ParserTests.cs` | `Parse_Indexing_IdentifierBase`, `Parse_IndexOnLiteral`, `Parse_ApplicationThenIndex_*`, `Parse_ChainedIndex_Nests` | none | verified unaffected by the `LBracket` builtin-gated rule |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | vector index error tests | none | assert `.Kind` only; message-string change is safe |
| `tests/Calc.Core.Tests/*` | all other vector/scalar tests | none | `MatrixValue`/`MatrixLiteral` arms are additive |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | generated corpus | regenerate | run `gen-golden.py` after editing `examples.md` |

## Risks and Edge Cases
- **Risk:** `transpose [..]`/`shape [..]` won't parse without the `CanStartArgument` change. → **Mitigation:** Step 6 adds a builtin-gated `LBracket` arm; covered by `Parse_TransposeBracketArg_IsApplication` and the CLI integration tests.
- **Risk:** `LBracket` arm accidentally breaks `v[0]` / `[1,2,3][0]`. → **Mitigation:** the arm fires only when the callee is a builtin Identifier or a FunctionApplication; `v` is a user identifier and `[1,2,3]` is a literal, so both fall through to the postfix index loop. Explicitly tested.
- **Edge case:** ragged rows `[1,2; 3,4,5]`. → **Handling:** parse succeeds; `EvalMatrix` raises `DimensionMismatch` (runtime, exit 3) — matches the observable.
- **Edge case:** `[1;2;3]` (column matrix) vs `[1,2,3]` (vector). → **Handling:** `;` presence is the sole discriminator; `[1;2;3]` → 3×1 matrix, `[1,2,3]` → vector. Tested.
- **Edge case:** `[]` empty / `[5]` single element. → **Handling:** both are vectors (no `;`); empty handled explicitly first. No empty/1×1 matrix value is reachable via syntax (out of scope).
- **Edge case:** negative / out-of-bounds row vs col, 2-D index on a vector, 1-D index on a matrix, `M[i,j,k]`. → **Handling:** `IndexOutOfBounds` for bounds (distinct row/col messages and spans), `Type` for rank mismatch, `Parse` for 3 indices. All tested.
- **Edge case:** `transpose`/`shape`/`length` of a scalar. → **Handling:** `Type` error (collections only).
- **Risk:** golden corpus staleness fails CI. → **Mitigation:** regenerate `golden-examples.tsv` via `gen-golden.py` in Step 8.

## Verification

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
./smoke/run.sh
python3 scripts/gen-golden.py --check
```

Observable verification:
```bash
dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4]"          # [1, 2; 3, 4]
dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4][0,1]"     # 2
dotnet run --project src/Calc.Cli -- -e "transpose [1,2; 3,4]"# [1, 3; 2, 4]
dotnet run --project src/Calc.Cli -- -e "shape [1,2; 3,4]"    # [2, 2]
dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4,5]"; echo "exit=$?"  # Error[dimension-mismatch], exit=3
```
