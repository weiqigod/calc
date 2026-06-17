# Implementation Plan: P3-007

## Overview
Add matrix multiply via `*` (matrix×matrix matmul, plus matrix/scalar broadcast) and the five
dotted elementwise operators `.* ./ .^ .+ .-` (for matrices and vectors, with scalar broadcast and
shape-checking), reusing `ErrorKind.DimensionMismatch` for shape failures.

## Task Details
- **ID:** P3-007
- **Title:** Matrix multiply (*) and elementwise operators (.* ./ .^ .+ .-)
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-005 | Matrix literals | done |

(P3-002 vector arithmetic and P3-006 linear algebra are also already `done` and provide reused infrastructure.)

## Key Decisions

1. **Matrix×vector `*` is a `DimensionMismatch`, not auto-promoted.** Engineering design §5.3 lists matmul
   only for `(Matrix, Matrix)` and scalar broadcast only for `(Vector/Matrix, Scalar)`; there is no
   `(Matrix, Vector)` rule. The observable `[1,2; 3,4] * [1,2,3]` must be `Error[dimension-mismatch]` and
   exit 3, so a vector is never reshaped into a column/row matrix. `*` does matmul only matrix×matrix.

2. **Matrix×scalar and scalar×matrix for `*` = scalar broadcast** (design §5.3). This is brand-new
   capability (there is no current matrix binary path), so it adds rather than regresses behaviour.
   Branch order in `EvaluateMatrixBinary`: matrix×matrix → matmul; otherwise (scalar present) → broadcast.

3. **Dotted-operator precedence/associativity (spec §5)** reuse existing `BindingPower` rungs — no new rungs:
   - `.^` → `BindingPower.Power = (22, 21)` (right-associative, matches `^`).
   - `.* ./` → `BindingPower.Multiplicative = (18, 19)` (left-assoc).
   - `.+ .-` → `BindingPower.Additive = (16, 17)` (left-assoc).
   (The spec §20 grammar sketch omits `.+ .-` from the addition rule — a drafting gap; the §5 precedence
   table and §4 operator list include them, and the task requires them, so the precedence table wins.)

4. **Dotted operators apply to vectors AND matrices, with scalar broadcast on either side.** Both-collection
   requires identical shape (vector length, or matrix `Rows`/`Cols`), else `DimensionMismatch`. A scalar on
   one side broadcasts (preserving operand order for the non-commutative `./ .- .^`). A matrix mixed with a
   vector in a dotted op is a `DimensionMismatch`.

5. **Plain `*` and `/` between two vectors stay a `Type` error** (P3-002 behaviour, unchanged). Only the
   dotted forms are added for vectors. **Plain `+ - ^ %` on a matrix** are modelled `Type` errors that
   steer the user to the dotted forms (keeps the always-runnable contract instead of crashing in
   `ToDecimalOperand`). **Plain `/` with a matrix and a scalar** is treated as a `Type` error steering to
   `./` (not in the observable; a deliberate, documented decision to avoid an ambiguous matrix-division
   semantics this slice).

6. **Per-element semantics reuse scalar arithmetic exactly:** NaN propagates per element (NaN-dominance
   check first), `./`/`/`-by-zero raises `DivisionByZero` per element, non-numeric elements raise `Type`,
   integer matrices stay exact integers, decimal stays decimal, overflow surfaces via the existing checked path.

7. **`Calc.Core` stays I/O-free** — every change is in the Lexer/Parser/AST-enums/Evaluator language layers.

## Implementation Steps

### Step 1: Add dotted-operator token kinds
**Rationale:** Leaf enum with zero behaviour change; nothing depends on its current shape, so smallest blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/TokenKind.cs` | modify | Add `DotStar, DotSlash, DotCaret, DotPlus, DotMinus` after `DotDot` |
| `tests/Calc.Core.Tests/LexerTests.cs` | modify | RED tests for the five tokens + float/range regression guards |

#### New Code
```csharp
/// <summary>The <c>.*</c> elementwise multiply operator (spec §5).</summary>
DotStar,
/// <summary>The <c>./</c> elementwise divide operator (spec §5).</summary>
DotSlash,
/// <summary>The <c>.^</c> elementwise power operator (right-associative, spec §5).</summary>
DotCaret,
/// <summary>The <c>.+</c> elementwise add operator (spec §5).</summary>
DotPlus,
/// <summary>The <c>.-</c> elementwise subtract operator (spec §5).</summary>
DotMinus,
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData(".*", TokenKind.DotStar)]
[InlineData("./", TokenKind.DotSlash)]
[InlineData(".^", TokenKind.DotCaret)]
[InlineData(".+", TokenKind.DotPlus)]
[InlineData(".-", TokenKind.DotMinus)]
public void Tokenize_DottedOperator_ProducesExpectedKind(string src, TokenKind kind) { /* single-token assert */ }

// Regression guards — these MUST still hold after adding the dotted operators:
//   "3.5"       → single Float (decimal point, not DotStar etc.)
//   "1..5"      → Integer DotDot Integer
//   "[1,2,3].*2"→ ... RBracket DotStar Integer
```

#### Impact on Existing Tests
- None. No existing test asserts that `.* ./ .^ .+ .-` are parse errors.

### Step 2: Lex the dotted operators
**Rationale:** Pure additive scanning rule; floats/ranges/complex are already proven safe because the
number scanner consumes a decimal point only when a digit follows, before control reaches `TwoCharKind`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Lexing/Lexer.cs` | modify | Add five arms to `TwoCharKind` |

#### Current Code
```csharp
private static TokenKind? TwoCharKind(char c, char next) => (c, next) switch
{
    ('=', '=') => TokenKind.EqualEqual,
    ('=', '>') => TokenKind.FatArrow,
    ('-', '>') => TokenKind.Arrow,
    ('!', '=') => TokenKind.BangEqual,
    ('<', '=') => TokenKind.LessEqual,
    ('>', '=') => TokenKind.GreaterEqual,
    ('&', '&') => TokenKind.AmpAmp,
    ('|', '|') => TokenKind.PipePipe,
    ('.', '.') => TokenKind.DotDot,
    _ => null,
};
```

#### New Code
```csharp
private static TokenKind? TwoCharKind(char c, char next) => (c, next) switch
{
    ('=', '=') => TokenKind.EqualEqual,
    ('=', '>') => TokenKind.FatArrow,
    ('-', '>') => TokenKind.Arrow,
    ('!', '=') => TokenKind.BangEqual,
    ('<', '=') => TokenKind.LessEqual,
    ('>', '=') => TokenKind.GreaterEqual,
    ('&', '&') => TokenKind.AmpAmp,
    ('|', '|') => TokenKind.PipePipe,
    ('.', '.') => TokenKind.DotDot,      // range operator (spec §7)
    ('.', '*') => TokenKind.DotStar,     // elementwise multiply (spec §5)
    ('.', '/') => TokenKind.DotSlash,    // elementwise divide (spec §5)
    ('.', '^') => TokenKind.DotCaret,    // elementwise power (spec §5)
    ('.', '+') => TokenKind.DotPlus,     // elementwise add (spec §5)
    ('.', '-') => TokenKind.DotMinus,    // elementwise subtract (spec §5)
    _ => null,
};
```

#### Tests to Write FIRST (RED phase)
- Covered by the Step 1 Lexer `[Theory]` + regression guards.

#### Impact on Existing Tests
- None.

### Step 3: Add dotted `BinaryOperator` members + display text
**Rationale:** Leaf AST enum; only the evaluator's switches reference it, and adding members does not change
existing arms, so all current call sites compile unchanged.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Ast/BinaryOperator.cs` | modify | Add `DotMul, DotDiv, DotPow, DotAdd, DotSub` |
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add five arms to `OperatorText` for error messages |

#### New Code (BinaryOperator)
```csharp
/// <summary>Elementwise multiply (<c>.*</c>).</summary>
DotMul,
/// <summary>Elementwise divide (<c>./</c>).</summary>
DotDiv,
/// <summary>Elementwise power (<c>.^</c>, right-associative).</summary>
DotPow,
/// <summary>Elementwise add (<c>.+</c>).</summary>
DotAdd,
/// <summary>Elementwise subtract (<c>.-</c>).</summary>
DotSub,
```

#### New Code (OperatorText, append before the `_ =>` fallback)
```csharp
BinaryOperator.DotMul => ".*",
BinaryOperator.DotDiv => "./",
BinaryOperator.DotPow => ".^",
BinaryOperator.DotAdd => ".+",
BinaryOperator.DotSub => ".-",
```

#### Impact on Existing Tests
- None.

### Step 4: Parse the dotted operators (PeekInfix)
**Rationale:** Single localized addition that reuses existing precedence constants and the existing fold
loop in `ParseExpr`; right-associativity of `.^` comes free from `BindingPower.Power`.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Parsing/Parser.cs` | modify | Add five arms to `PeekInfix` |
| `tests/Calc.Core.Tests/ParserTests.cs` | modify | RED precedence/associativity tests |

#### Current Code (PeekInfix, relevant tail)
```csharp
TokenKind.Caret => (BindingPower.Power.L, BindingPower.Power.R, BinaryOperator.Pow),
...
TokenKind.PipePipe => (BindingPower.Or.L, BindingPower.Or.R, BinaryOperator.Or),
_ => null,
```

#### New Code (insert before `_ => null`)
```csharp
TokenKind.DotStar => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.DotMul),
TokenKind.DotSlash => (BindingPower.Multiplicative.L, BindingPower.Multiplicative.R, BinaryOperator.DotDiv),
TokenKind.DotPlus => (BindingPower.Additive.L, BindingPower.Additive.R, BinaryOperator.DotAdd),
TokenKind.DotMinus => (BindingPower.Additive.L, BindingPower.Additive.R, BinaryOperator.DotSub),
TokenKind.DotCaret => (BindingPower.Power.L, BindingPower.Power.R, BinaryOperator.DotPow),
```

#### Tests to Write FIRST (RED phase)
```csharp
// Right-assoc for .^ : a .^ b .^ c parses as a .^ (b .^ c)
// .* tighter than .+ : a .* b .+ c parses as (a .* b) .+ c
// .+ vs plain * mixing: a .+ b * c parses as a .+ (b * c)
[Theory]
[InlineData("a .^ b .^ c", "(a .^ (b .^ c))")]
[InlineData("a .* b .+ c", "((a .* b) .+ c)")]
[InlineData("a .+ b * c",  "(a .+ (b * c))")]
public void Parse_DottedOperatorPrecedence_NestsCorrectly(string input, string sexpr) { /* assert AST shape */ }
```
(Use whatever AST-shape assertion convention the existing `ParserTests` use; the s-expression strings above are illustrative.)

#### Impact on Existing Tests
- None.

### Step 5: Evaluate matrix `*` (matmul + scalar broadcast + matrix×vector mismatch)
**Rationale:** Introduces the matrix binary path — the largest new logic — isolated behind a single
type guard inserted before the vector guard, so a matrix operand never falls through to the scalar/vector
paths or the `ToDecimalOperand` crash.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Insert matrix branch in `EvaluateBinary`; add matrix/elementwise helpers |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | RED matmul + broadcast + mismatch tests |

#### Current Code (EvaluateBinary, after Relational dispatch at ~line 957, before vector guard at ~965)
```csharp
        // Vector arithmetic: + - * / are elementwise ...
        if (left is VectorValue || right is VectorValue)
        {
            if (node.Op is BinaryOperator.Add or BinaryOperator.Sub
                or BinaryOperator.Mul or BinaryOperator.Div)
            {
                return EvaluateVectorBinary(left, right, node.Op, node.OperatorSpan);
            }

            throw new CalcError(
                ErrorKind.Type,
                node.OperatorSpan,
                $"operator '{OperatorText(node.Op)}' is not defined on vectors",
                hint: "vectors support elementwise + - and scalar broadcasting for + - * /");
        }
```

#### New Code (insert the matrix branch BEFORE the vector guard)
```csharp
        // Matrix arithmetic (engineering §5.3): M * M = matmul; M * scalar / scalar * M and
        // M / scalar = broadcast; dotted ops are shape-checked elementwise. A matrix combined
        // with a vector under '*' is a DimensionMismatch (no auto-promotion). Routed before the
        // vector guard so a MatrixValue never falls through to the scalar/ToDecimalOperand path.
        if (left is MatrixValue || right is MatrixValue)
        {
            return EvaluateMatrixBinary(left, right, node.Op, node.OperatorSpan);
        }
```

#### New helper methods (in `Evaluator`)
```csharp
private CalcValue EvaluateMatrixBinary(
    CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
{
    // Dotted operators: shape-checked elementwise with scalar broadcast.
    if (op is BinaryOperator.DotMul or BinaryOperator.DotDiv or BinaryOperator.DotPow
            or BinaryOperator.DotAdd or BinaryOperator.DotSub)
    {
        return EvaluateElementwise(left, right, op, operatorSpan);
    }

    if (op == BinaryOperator.Mul)
    {
        if (left is MatrixValue lm && right is MatrixValue rm)
        {
            return MatrixMultiply(lm, rm, operatorSpan);
        }

        if (left is VectorValue || right is VectorValue)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch,
                operatorSpan,
                "'*' is matrix multiply; a matrix and a vector have incompatible shapes",
                hint: "use '.*' for elementwise, or reshape the vector into a matrix");
        }

        // M * scalar or scalar * M → broadcast.
        return BroadcastMatrixScalar(left, right, op, operatorSpan);
    }

    if (op == BinaryOperator.Div
        && left is MatrixValue && right is not (MatrixValue or VectorValue))
    {
        // M / scalar → broadcast (scalar / M is undefined).
        return BroadcastMatrixScalar(left, right, op, operatorSpan);
    }

    throw new CalcError(
        ErrorKind.Type,
        operatorSpan,
        $"operator '{OperatorText(op)}' is not defined on matrices",
        hint: "matrices support '*' (matmul) and elementwise '.* ./ .^ .+ .-'");
}

private static CalcValue MatrixMultiply(MatrixValue a, MatrixValue b, SourceSpan operatorSpan)
{
    if (a.Cols != b.Rows)
    {
        throw new CalcError(
            ErrorKind.DimensionMismatch,
            operatorSpan,
            $"cannot multiply a {a.Rows}×{a.Cols} matrix by a {b.Rows}×{b.Cols} matrix",
            hint: "the left matrix's column count must equal the right matrix's row count");
    }

    var elems = ImmutableArray.CreateBuilder<CalcValue>(a.Rows * b.Cols);
    for (var i = 0; i < a.Rows; i++)
    {
        for (var j = 0; j < b.Cols; j++)
        {
            CalcValue acc = new IntegerValue(0);
            for (var k = 0; k < a.Cols; k++)
            {
                var prod = ApplyElementBinary(a.At(i, k), b.At(k, j), BinaryOperator.Mul, operatorSpan);
                acc = ApplyElementBinary(acc, prod, BinaryOperator.Add, operatorSpan);
            }

            elems.Add(acc);
        }
    }

    return new MatrixValue(a.Rows, b.Cols, elems.MoveToImmutable());
}

private static CalcValue BroadcastMatrixScalar(
    CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
{
    var (matrix, scalar, matrixOnLeft) = left is MatrixValue m
        ? (m, right, true)
        : ((MatrixValue)right, left, false);

    var builder = ImmutableArray.CreateBuilder<CalcValue>(matrix.Elements.Length);
    foreach (var element in matrix.Elements)
    {
        var (l, r) = matrixOnLeft ? (element, scalar) : (scalar, element);
        builder.Add(ApplyElementBinary(l, r, op, operatorSpan));
    }

    return new MatrixValue(matrix.Rows, matrix.Cols, builder.MoveToImmutable());
}
```

The per-element applicator generalizes `ApplyScalarBinary` to also handle `Pow`/dotted ops; matmul,
matrix broadcast, and the dotted paths all funnel through it so int/float typing, NaN, division-by-zero,
overflow and the non-numeric `Type` error are identical to scalar arithmetic:
```csharp
private static CalcValue ApplyElementBinary(
    CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
{
    if (left is NaNValue || right is NaNValue)
    {
        return new NaNValue();
    }

    return op switch
    {
        BinaryOperator.Add or BinaryOperator.DotAdd
            or BinaryOperator.Sub or BinaryOperator.DotSub
            or BinaryOperator.Mul or BinaryOperator.DotMul
            => IntegerOrDecimalArithmetic(left, right, ToPlain(op), operatorSpan),
        BinaryOperator.Div or BinaryOperator.DotDiv
            => DivideScalars(left, right, operatorSpan),
        BinaryOperator.Pow or BinaryOperator.DotPow
            => PowerElement(left, right, operatorSpan),
        _ => throw new InvalidOperationException($"operator {op} is not an elementwise operator"),
    };
}

// Map a dotted operator to its plain numeric counterpart for IntegerOrDecimalArithmetic.
private static BinaryOperator ToPlain(BinaryOperator op) => op switch
{
    BinaryOperator.DotAdd => BinaryOperator.Add,
    BinaryOperator.DotSub => BinaryOperator.Sub,
    BinaryOperator.DotMul => BinaryOperator.Mul,
    _ => op, // Add/Sub/Mul pass through unchanged
};

// Per-element power with a numeric-operand guard (Power's ToDecimal throws on non-numerics,
// so validate here to surface a modelled Type error instead of a programmer-bug exception).
private static CalcValue PowerElement(CalcValue left, CalcValue right, SourceSpan operatorSpan)
{
    ToDecimalOperand(left, operatorSpan);   // raises ErrorKind.Type on boolean/string
    ToDecimalOperand(right, operatorSpan);
    return Power(left, right);
}
```

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("[1,2; 3,4] * [5,6; 7,8]", "[19, 22; 43, 50]")]      // observable 1
[InlineData("[1,2; 3,4] * [5,6,7; 8,9,10]", "[21, 24, 27; 47, 54, 61]")] // observable 4 (2×2·2×3)
[InlineData("[1,1; 1,1] * [1,0; 0,1]", "[1, 1; 1, 1]")]
[InlineData("[2] * [3]", "[6]")]                                  // 1×1
[InlineData("[1,2; 3,4] * 2", "[2, 4; 6, 8]")]                    // matrix × scalar broadcast
[InlineData("2 * [1,2; 3,4]", "[2, 4; 6, 8]")]                    // scalar × matrix broadcast
public void Evaluate_MatrixMul_ReturnsExpected(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

[Theory]
[InlineData("[1,2; 3,4] * [1,2,3]")]                              // observable 5: matrix × vector
[InlineData("[1,2; 3,4] * [1,2,3; 4,5,6; 7,8,9]")]                // 2×2 * 3×3 inner-dim mismatch
public void Evaluate_MatrixMulShapeMismatch_RaisesDimensionMismatch(string input) =>
    Assert.Equal(ErrorKind.DimensionMismatch,
        Assert.Throws<CalcError>(() => Evaluate(input)).Kind);
```
(Confirm the exact formatter name — `ValueFormatter.Format` per the spec runner — and the local
`Evaluate(...)` helper convention already used in `EvaluatorTests`.)

#### Impact on Existing Tests
- None. There is currently no matrix binary-operator path, so no existing test performs a matrix binary op.

### Step 6: Evaluate dotted operators for vectors and matrices
**Rationale:** Depends on `ApplyElementBinary` from Step 5; finishes the elementwise surface by routing
dotted ops through a shape-checked helper and extending the vector guard's dispatch.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Evaluation/Evaluator.cs` | modify | Add `EvaluateElementwise`; extend the vector guard to route dotted ops |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | modify | RED elementwise + mismatch + NaN + div-by-zero tests |

#### Current Code (vector guard, ~line 965)
```csharp
        if (left is VectorValue || right is VectorValue)
        {
            if (node.Op is BinaryOperator.Add or BinaryOperator.Sub
                or BinaryOperator.Mul or BinaryOperator.Div)
            {
                return EvaluateVectorBinary(left, right, node.Op, node.OperatorSpan);
            }

            throw new CalcError(
                ErrorKind.Type,
                node.OperatorSpan,
                $"operator '{OperatorText(node.Op)}' is not defined on vectors",
                hint: "vectors support elementwise + - and scalar broadcasting for + - * /");
        }
```

#### New Code (vector guard)
```csharp
        if (left is VectorValue || right is VectorValue)
        {
            if (node.Op is BinaryOperator.Add or BinaryOperator.Sub
                or BinaryOperator.Mul or BinaryOperator.Div)
            {
                return EvaluateVectorBinary(left, right, node.Op, node.OperatorSpan);
            }

            if (node.Op is BinaryOperator.DotMul or BinaryOperator.DotDiv or BinaryOperator.DotPow
                or BinaryOperator.DotAdd or BinaryOperator.DotSub)
            {
                return EvaluateElementwise(left, right, node.Op, node.OperatorSpan);
            }

            throw new CalcError(
                ErrorKind.Type,
                node.OperatorSpan,
                $"operator '{OperatorText(node.Op)}' is not defined on vectors",
                hint: "vectors support elementwise + - and scalar broadcasting for + - * /");
        }
```
Note: the matrix branch from Step 5 is positioned BEFORE this vector guard, so a dotted op with one
matrix operand is handled by `EvaluateMatrixBinary` → `EvaluateElementwise`; a dotted op with vector
operands (no matrix) is handled here. Both call the same `EvaluateElementwise`.

#### New helper method (in `Evaluator`)
```csharp
// Shape-checked elementwise ops for the dotted operators (.* ./ .^ .+ .-), over matrices and
// vectors, with scalar broadcast. Both-collection requires identical shape; a matrix mixed with a
// vector is a DimensionMismatch. Each element pair flows through ApplyElementBinary, so per-element
// typing, NaN, division-by-zero, and overflow match scalar arithmetic exactly.
private static CalcValue EvaluateElementwise(
    CalcValue left, CalcValue right, BinaryOperator op, SourceSpan operatorSpan)
{
    switch (left, right)
    {
        case (MatrixValue lm, MatrixValue rm):
            if (lm.Rows != rm.Rows || lm.Cols != rm.Cols)
            {
                throw new CalcError(
                    ErrorKind.DimensionMismatch, operatorSpan,
                    $"cannot apply '{OperatorText(op)}' to a {lm.Rows}×{lm.Cols} and a {rm.Rows}×{rm.Cols} matrix",
                    hint: "elementwise operations require matrices of the same shape");
            }

            return MapElementwise(lm, rm.Elements, (l, r) => ApplyElementBinary(l, r, op, operatorSpan));

        case (VectorValue lv, VectorValue rv):
            if (lv.Elements.Length != rv.Elements.Length)
            {
                throw new CalcError(
                    ErrorKind.DimensionMismatch, operatorSpan,
                    $"cannot apply '{OperatorText(op)}' to vectors of length {lv.Elements.Length} and {rv.Elements.Length}",
                    hint: "elementwise operations require vectors of the same length");
            }

            return ZipVectors(lv, rv, (l, r) => ApplyElementBinary(l, r, op, operatorSpan));

        case (MatrixValue m, _) when right is not VectorValue:
            return BroadcastMatrixScalar(left, right, op, operatorSpan);   // M .op scalar

        case (_, MatrixValue m) when left is not VectorValue:
            return BroadcastMatrixScalar(left, right, op, operatorSpan);   // scalar .op M

        case (VectorValue v, _) when right is not MatrixValue:
            return BroadcastVectorScalar(left, right, op, operatorSpan);   // V .op scalar

        case (_, VectorValue v) when left is not MatrixValue:
            return BroadcastVectorScalar(left, right, op, operatorSpan);   // scalar .op V

        default:
            // Matrix mixed with vector under a dotted op → shape mismatch.
            throw new CalcError(
                ErrorKind.DimensionMismatch, operatorSpan,
                $"cannot apply '{OperatorText(op)}' to a {TypeName.Of(left)} and a {TypeName.Of(right)}",
                hint: "elementwise operations require matching collection shapes");
    }
}
```
Implementation note for the executor: `MapElementwise`/`ZipVectors`/`BroadcastVectorScalar` are thin
builders; the executor may inline them or factor small private helpers (mirroring the existing
`EvaluateVectorBinary` builder loops and the `map`-style matrix loop at Evaluator ~line 641). Preserve
operand order for the non-commutative `./ .- .^`. Confirm the exact `TypeName.Of` helper name during
execution (a `TypeName`/`TypeNames` helper is used in existing error messages); fall back to inline
type names if the helper differs.

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("[1,2; 3,4] .* [5,6; 7,8]", "[5, 12; 21, 32]")]      // observable 2
[InlineData("[1,2; 3,4] .+ [10,20; 30,40]", "[11, 22; 33, 44]")] // behavior
[InlineData("[1,2; 3,4] .- [1,1; 1,1]", "[0, 1; 2, 3]")]
[InlineData("[2,4; 6,8] ./ [2,2; 2,2]", "[1.0, 2.0; 3.0, 4.0]")] // div → float cells
[InlineData("[1,2; 3,4] .^ 2", "[1, 4; 9, 16]")]                 // scalar broadcast on matrix
[InlineData("[1,2,3] .* [4,5,6]", "[4, 10, 18]")]                // vectors
[InlineData("[1,2,3] .^ 2", "[1, 4, 9]")]                        // observable 3
[InlineData("[1,2,3] .+ [10,20,30]", "[11, 22, 33]")]
[InlineData("[1, NaN, 3] .* [1,1,1]", "[1, NaN, 3]")]            // NaN per element
public void Evaluate_Elementwise_ReturnsExpected(string input, string expected) =>
    Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

[Theory]
[InlineData("[1,2; 3,4] .* [1,2,3; 4,5,6]")]                     // observable 7: matrix shape mismatch
[InlineData("[1,2] .* [1,2,3]")]                                 // vector length mismatch
[InlineData("[1,2; 3,4] .* [1,2,3]")]                            // matrix vs vector
public void Evaluate_ElementwiseShapeMismatch_RaisesDimensionMismatch(string input) =>
    Assert.Equal(ErrorKind.DimensionMismatch,
        Assert.Throws<CalcError>(() => Evaluate(input)).Kind);

[Fact]
public void Evaluate_ElementwiseDivByZero_RaisesDivisionByZero() =>
    Assert.Equal(ErrorKind.DivisionByZero,
        Assert.Throws<CalcError>(() => Evaluate("[1,2] ./ [1,0]")).Kind);
```
Confirm the `./` formatting of `[2,4;6,8] ./ [2,2;2,2]` against the actual `ValueFormatter` output during
RED (`DivideScalars` always returns a float `ScalarValue`, so cells should print as `1.0, 2.0, …`); adjust
the expected string to match the formatter rather than guessing.

Property test (mirror the existing arithmetic property tests): for two equal-shape integer matrices,
`A .* B` equals `B .* A` (elementwise multiply is commutative).

#### Impact on Existing Tests
- `EvaluatorTests` lines 1744-1745 (`[1,2] * [1,2]` and `[1,2] / [1,2]` → `Type`) **remain correct and
  must still pass** — plain `*`/`/` between two vectors is unchanged; only dotted forms are added.

### Step 7: Golden examples for spec §7/§16 matmul + elementwise
**Rationale:** Locks the spec examples as the unfakeable oracle; depends on a working evaluator.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `## ... — P3-007` section with a `calc` fence of `#=>` lines |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | `python3 scripts/gen-golden.py` |

#### New section (append, mirroring the P3-006 block)
````markdown
## Matrix multiply and elementwise operators (spec §7, §16) — P3-007

```calc
[1,2; 3,4] * [5,6; 7,8]        #=> [19, 22; 43, 50]
[1,2; 3,4] * [5,6,7; 8,9,10]   #=> [21, 24, 27; 47, 54, 61]
[1,2; 3,4] .* [5,6; 7,8]       #=> [5, 12; 21, 32]
[1,2,3] .^ 2                   #=> [1, 4, 9]
[1,2; 3,4] .+ [10,20; 30,40]   #=> [11, 22; 33, 44]
[1,2,3] .* [4,5,6]             #=> [4, 10, 18]
```
````
Then run `python3 scripts/gen-golden.py` to refresh the committed TSV (CI `--check` enforces freshness).
The authoritative `calc-unified-spec.md` §16 fence uses plain `#` comments, not `#=>`, so we add the
golden cases in `docs/golden/examples.md` rather than editing the spec's markers.

#### Impact on Existing Tests
- The committed `golden-examples.tsv` changes (additive). CI `--check` passes once regenerated; existing
  golden cases are untouched.

### Step 8: Integration tests against the real binary
**Rationale:** Lowest risk, but required by the DoD (real binary: matmul + dotted op + dimension-mismatch
error + exit code). Written FIRST per TDD but listed last as it exercises the assembled feature.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a P3-007 region using `RunCli("-e", …)` |

#### Tests to Write FIRST (RED phase)
```csharp
[Theory]
[InlineData("[1,2; 3,4] * [5,6; 7,8]", "[19, 22; 43, 50]")]
[InlineData("[1,2; 3,4] .* [5,6; 7,8]", "[5, 12; 21, 32]")]
[InlineData("[1,2,3] .^ 2", "[1, 4, 9]")]
[InlineData("[1,2; 3,4] * [5,6,7; 8,9,10]", "[21, 24, 27; 47, 54, 61]")]
public void Cli_MatmulAndElementwise_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_MatmulDimensionMismatch_WritesStderrExit3()
{
    var result = RunCli("-e", "[1,2; 3,4] * [1,2,3]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[dimension-mismatch]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}
```

#### Impact on Existing Tests
- None.

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|-----------------|
| `tests/Calc.Core.Tests/LexerTests.cs` | new dotted-token theory + regression guards | new | add |
| `tests/Calc.Core.Tests/ParserTests.cs` | new dotted-precedence/assoc tests | new | add |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | new matmul/broadcast/elementwise/mismatch/NaN/div-by-zero tests + property test | new | add |
| `tests/Calc.Core.Tests/EvaluatorTests.cs` | `[1,2] * [1,2]` / `[1,2] / [1,2]` → `Type` (lines 1744-1745) | none | must still pass (verify) |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerated TSV | additive | regenerate via `gen-golden.py` |
| `tests/Calc.Integration.Tests/CliTests.cs` | new P3-007 CLI tests | new | add |

## Risks and Edge Cases
- **Risk:** Float-literal regression (`3.5`, `1.23e-4`). → **Mitigation:** the number scanner consumes a
  decimal point only when a digit follows, before `TwoCharKind` runs; add explicit Lexer regression tests
  for `3.5`, `1..5`, `[1,2,3].*2`.
- **Risk:** `.^` parses left-associative. → **Mitigation:** reuse `BindingPower.Power`; ParserTests assert
  `a .^ b .^ c` nests right.
- **Risk:** `matrix * scalar` mis-routed to matmul. → **Mitigation:** explicit branch order in
  `EvaluateMatrixBinary` (matrix×matrix → matmul; otherwise scalar broadcast); test `[1,2;3,4] * 2`.
- **Risk:** `matrix * vector` crashes instead of erroring. → **Mitigation:** explicit
  `DimensionMismatch` branch covering observable 5.
- **Edge case:** 1×1 matrices (`[2] * [3]` → `[6]`) and empty vectors (`[] .* []` → `[]`, length 0 == 0
  passes the shape check). → **Handling:** covered by the generic loops; add `[2]*[3]` test. (`[]` always
  lexes as an empty *vector*, never an empty matrix, so empty-matrix matmul is unreachable.)
- **Edge case:** NaN element. → **Handling:** `ApplyElementBinary` NaN-dominance check first; `Power`
  never reached with NaN.
- **Edge case:** `./` or per-element `/` by zero. → **Handling:** reuse `DivideScalars` → `DivisionByZero`.
- **Edge case:** non-numeric element (boolean/string). → **Handling:** routed through
  `IntegerOrDecimalArithmetic`/`PowerElement` → `Type` error.
- **Precision:** integer matmul stays exact integer (`IntegerOrDecimalArithmetic` int path); decimal stays
  decimal; overflow via `DecimalArithmeticChecked`.
- **Boundary:** `Calc.Core` purity preserved — no new I/O dependency introduced.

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
dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4] * [5,6; 7,8]"        # [19, 22; 43, 50]
dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4] .* [5,6; 7,8]"       # [5, 12; 21, 32]
dotnet run --project src/Calc.Cli -- -e "[1,2,3] .^ 2"                   # [1, 4, 9]
dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4] * [5,6,7; 8,9,10]"   # [21, 24, 27; 47, 54, 61]
dotnet run --project src/Calc.Cli -- -e "[1,2; 3,4] * [1,2,3]"           # Error[dimension-mismatch], exit 3
```
