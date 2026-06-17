# Implementation Plan: P3-006

## Overview
Adds six linear-algebra builtins — `det`, `inv`, `dot`, `cross`, `norm`, `solve` — to
`BuiltinFunctions`, plus a new `ErrorKind.SingularMatrix`. All arithmetic is `decimal`,
naive O(n³) Gaussian elimination, with squareness/3-vector validation via
`ErrorKind.DimensionMismatch` and singular-matrix detection via `ErrorKind.SingularMatrix`.

## Task Details
- **ID:** P3-006
- **Title:** Linear algebra: det, inv, dot, cross, norm, solve
- **Phase:** P3: Functions, Collections, and Linear Algebra
- **Priority:** 2
- **Complexity:** high

## Dependencies

| Task | Title | Status |
|------|-------|--------|
| P3-005 | Matrix literals (transpose/shape/length) | done |

## Key Architectural Decisions

1. **No grammar/parser/evaluator changes are needed.** Multi-arg juxtaposition
   (`dot [1,2,3] [4,5,6]`, `solve A b`) already parses — `Parser.CanStartArgument`
   continues an argument chain after `[` *only when the callee is a known builtin*
   (`BuiltinFunctions.IsBuiltin`). Registering the six names in `BuiltinFunctions.Table`
   is itself the gating mechanism. (Confirmed: `transpose [..]` from P3-005 uses the
   same path.)

2. **`MatrixValue` is row-major flat**, not jagged: `sealed record MatrixValue(int Rows,
   int Cols, ImmutableArray<CalcValue> Elements)` with `At(int r, int c) =>
   Elements[(r * Cols) + c]`. (The engineering doc's jagged snippet is stale.)
   `VectorValue(ImmutableArray<CalcValue> Elements)` holds mixed `IntegerValue`/`ScalarValue`.

3. **Float-promotion display contract** (observable strings are authoritative):
   - `det`/`norm` return scalars that must always print with a decimal point
     (`-2.0`, `5.0`) → build `new ScalarValue(value, IsFloat: true)` **directly**, do
     NOT route through `FromRoot`/`FromDecimal` (those re-tighten `5.0` → `5`).
   - `dot` returns a scalar that must print `32` for all-integer inputs → route through
     the existing `FromDecimal` (re-tightens exact integers to `IntegerValue`).
   - `inv`/`cross`/`solve` return vectors/matrices whose elements format *independently*;
     each component goes through `FromDecimal` so whole values print bare (`[-3, 6, -3]`,
     `[5, -6]`, `[-2, 1; 1.5, -0.5]`) and fractions print as `1.5`/`-0.5`.

4. **`solve` is Gaussian elimination on the augmented `[A|b]`** (spec §7 prefers `solve`
   over `inv(A)*b`). `inv` is Gauss-Jordan on `[A|I]`. `det` is product of pivots × sign
   of row swaps. All O(n³), decimal, partial pivoting.

5. **Singular detection tolerance:** `Math.Abs(pivot) < 1e-12m`. The exact test case
   `[1,2;2,4]` reaches a true-zero pivot; the small epsilon also guards near-singular
   float-derived inputs. Only `inv`/`solve` raise `SingularMatrix`; `det` of a singular
   matrix legitimately returns `0.0`.

6. **Error conventions:** wrong *shape* (non-square for det/inv/solve, unequal dot
   lengths, non-3 cross) → `DimensionMismatch`. Wrong *type* (scalar passed where a
   matrix/vector is required, vector passed to `det`) → `ErrorKind.Type`, mirroring the
   existing `Transpose`/`Shape` wording. Singular `inv`/`solve` → `SingularMatrix`.
   NaN/boolean/complex/string elements fall through `ToDecimal` to `ErrorKind.Type`
   (NaN-in-matrix propagation is explicitly NOT built here — out of scope).

7. **No new types, no new files** in `src/`. All functions and helpers are
   `private static` members of `Calc.Core.Functions.BuiltinFunctions`. The only new
   public surface is `ErrorKind.SingularMatrix`. `Calc.Core` stays I/O-free.

## Implementation Steps

### Step 1: Add `ErrorKind.SingularMatrix`
**Rationale:** A leaf enum addition with zero behavioural coupling; everything downstream
can reference it. Smallest possible blast radius.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Errors/ErrorKind.cs` | modify | Add `SingularMatrix` member after `DimensionMismatch` |
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | modify | Add kind→token mapping case |

#### Current Code
```csharp
    /// <summary>An operation on collections whose shapes are incompatible — ragged
    /// matrix-literal rows, or (later) mismatched operand dimensions. Renders as
    /// <c>dimension-mismatch</c>.</summary>
    DimensionMismatch,

    /// <summary>A lambda used where a value is required ...</summary>
    LambdaNotValue,
}
```

#### New Code
```csharp
    /// <summary>An operation on collections whose shapes are incompatible — ragged
    /// matrix-literal rows, or (later) mismatched operand dimensions. Renders as
    /// <c>dimension-mismatch</c>.</summary>
    DimensionMismatch,

    /// <summary>An operation requiring a non-singular matrix was given one whose
    /// determinant is zero (e.g. <c>inv</c> / <c>solve</c> of a singular system).
    /// Renders as <c>singular-matrix</c>.</summary>
    SingularMatrix,

    /// <summary>A lambda used where a value is required ...</summary>
    LambdaNotValue,
}
```
> Note: `ErrorFormatter.KindToken` kebab-cases enum names char-by-char, so
> `SingularMatrix` → `singular-matrix` automatically (no formatter change).

#### Tests to Write FIRST (RED phase)
In `tests/Calc.Core.Tests/ErrorFormatterTests.cs`, add to the existing kind→token `[Theory]`:
```csharp
[InlineData(ErrorKind.SingularMatrix, "singular-matrix")]
```
(If no such theory exists, add a `Fact`: `Assert.Equal("singular-matrix",
ErrorFormatter.KindToken(ErrorKind.SingularMatrix));` — confirm the exact public API of
`ErrorFormatter` during execution.)

#### Impact on Existing Tests
- None. Enum members here are append-only; no test asserts the full set of `ErrorKind`.

---

### Step 2: Implement and register the six functions in `BuiltinFunctions`
**Rationale:** Registering the names is what makes the call syntax parse, and the math is
self-contained in one file — this is the core vertical slice (lexer→parser→evaluator
already support the syntax; only the registry + math is missing).

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Core/Functions/BuiltinFunctions.cs` | modify | Add 6 `Table` entries, 6 `Info` entries, 6 impls + helpers |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | modify | Add `// P3-006` region of unit tests |

#### Current Code (`Table`, after line 63)
```csharp
            // P3-005: matrix / collection functions
            ["transpose"] = Unary("transpose", Transpose),
            ["shape"] = Unary("shape", Shape),
            ["length"] = Unary("length", Length),
        };
```

#### New Code (`Table`)
```csharp
            // P3-005: matrix / collection functions
            ["transpose"] = Unary("transpose", Transpose),
            ["shape"] = Unary("shape", Shape),
            ["length"] = Unary("length", Length),
            // P3-006: linear algebra (spec §7, engineering §12)
            ["det"] = Unary("det", Det),
            ["inv"] = Unary("inv", Inv),
            ["norm"] = Unary("norm", Norm),
            ["dot"] = Binary("dot", Dot),
            ["cross"] = Binary("cross", Cross),
            ["solve"] = Binary("solve", Solve),
        };
```

#### Current Code (`Info`, after line 111)
```csharp
            ["transpose"] = new("1", "Transpose a matrix (swap rows and columns)."),
            ["shape"] = new("1", "Dimensions of a collection: [n] for a vector, [rows, cols] for a matrix."),
            ["length"] = new("1", "Total number of elements (vector length, or rows×cols for a matrix)."),
        };
```

#### New Code (`Info`)
```csharp
            ["transpose"] = new("1", "Transpose a matrix (swap rows and columns)."),
            ["shape"] = new("1", "Dimensions of a collection: [n] for a vector, [rows, cols] for a matrix."),
            ["length"] = new("1", "Total number of elements (vector length, or rows×cols for a matrix)."),
            // P3-006: linear algebra
            ["det"] = new("1", "Determinant of a square matrix (float-promoted)."),
            ["inv"] = new("1", "Inverse of a non-singular square matrix."),
            ["norm"] = new("1", "Euclidean (L2) norm of a vector (float-promoted)."),
            ["dot"] = new("2", "Dot product of two equal-length vectors."),
            ["cross"] = new("2", "Cross product of two 3-vectors."),
            ["solve"] = new("2", "Solve the linear system A x = b by Gaussian elimination."),
        };
```

#### New impl + helpers (append near the P3-005 region, ~line 929+)
```csharp
    // -------------------------------------------------------------------------
    // P3-006: linear algebra (spec §7, engineering §12 — naive O(n³))
    // -------------------------------------------------------------------------

    private const decimal SingularPivotTolerance = 1e-12m;

    /// <summary>Determinant of a square matrix via Gaussian elimination with partial
    /// pivoting (spec §7). Always float-promoted for display (det [1,2;3,4] → -2.0).</summary>
    private static CalcValue Det(CalcValue arg, SourceSpan span)
    {
        var a = ToSquareDecimalMatrix(arg, "det", span, out var n);
        var det = DeterminantByElimination(a, n);          // 0 for singular — allowed for det
        return new ScalarValue(det, IsFloat: true);        // always print with a decimal point
    }

    /// <summary>Inverse of a non-singular square matrix via Gauss-Jordan on [A | I].
    /// A singular matrix raises <see cref="ErrorKind.SingularMatrix"/>.</summary>
    private static CalcValue Inv(CalcValue arg, SourceSpan span)
    {
        var a = ToSquareDecimalMatrix(arg, "inv", span, out var n);
        var inv = InvertByGaussJordan(a, n, span);          // throws SingularMatrix
        return MatrixFromDecimals(inv, n, n);               // per-element re-tighten
    }

    /// <summary>Euclidean (L2) norm of a vector. Float-promoted (norm [3,4] → 5.0).</summary>
    private static CalcValue Norm(CalcValue arg, SourceSpan span)
    {
        var v = ToDecimalVector(arg, "norm", span);
        decimal sumSq = 0m;
        foreach (var x in v)
        {
            sumSq += x * x;
        }

        var value = (decimal)Math.Sqrt((double)sumSq);
        return new ScalarValue(value, IsFloat: true);       // always print with a decimal point
    }

    /// <summary>Dot product of two equal-length vectors (dot [1,2,3] [4,5,6] → 32).</summary>
    private static CalcValue Dot(CalcValue aArg, CalcValue bArg, SourceSpan span)
    {
        var a = ToDecimalVector(aArg, "dot", span);
        var b = ToDecimalVector(bArg, "dot", span);
        if (a.Length != b.Length)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                $"dot requires vectors of equal length, got {a.Length} and {b.Length}");
        }

        decimal sum = 0m;
        for (var i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return FromDecimal(sum);                            // exact integers print bare (32)
    }

    /// <summary>Cross product of two 3-vectors (cross [1,2,3] [4,5,6] → [-3, 6, -3]).</summary>
    private static CalcValue Cross(CalcValue aArg, CalcValue bArg, SourceSpan span)
    {
        var a = ToDecimalVector(aArg, "cross", span);
        var b = ToDecimalVector(bArg, "cross", span);
        if (a.Length != 3 || b.Length != 3)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                "cross requires two 3-vectors",
                hint: "cross is defined only for length-3 vectors, e.g. cross [1,2,3] [4,5,6]");
        }

        var r = new[]
        {
            (a[1] * b[2]) - (a[2] * b[1]),
            (a[2] * b[0]) - (a[0] * b[2]),
            (a[0] * b[1]) - (a[1] * b[0]),
        };
        return VectorFromDecimals(r);                       // exact integers print bare
    }

    /// <summary>Solve A x = b by Gaussian elimination with partial pivoting (spec §7).
    /// Preferred over inv(A)*b. Singular A raises <see cref="ErrorKind.SingularMatrix"/>.</summary>
    private static CalcValue Solve(CalcValue aArg, CalcValue bArg, SourceSpan span)
    {
        var a = ToSquareDecimalMatrix(aArg, "solve", span, out var n);
        var b = ToDecimalVector(bArg, "solve", span);
        if (b.Length != n)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                $"solve requires b length {n} to match A's {n} rows, got {b.Length}");
        }

        var x = SolveByElimination(a, b, n, span);          // throws SingularMatrix
        return VectorFromDecimals(x);                       // whole solutions print bare ([5, -6])
    }

    // ── shape coercion helpers ──────────────────────────────────────────────

    // Coerce a MatrixValue to a square decimal[,]; non-matrix → Type, non-square → DimensionMismatch.
    private static decimal[,] ToSquareDecimalMatrix(CalcValue arg, string fn, SourceSpan span, out int n)
    {
        if (arg is not MatrixValue m)
        {
            throw new CalcError(ErrorKind.Type, span,
                $"{fn} requires a matrix, not a {TypeName.Of(arg)}",
                hint: $"{fn} is defined for square matrices, e.g. {fn} [1, 2; 3, 4]");
        }

        if (m.Rows != m.Cols || m.Rows == 0)
        {
            throw new CalcError(ErrorKind.DimensionMismatch, span,
                $"{fn} requires a square matrix, got {m.Rows}×{m.Cols}");
        }

        n = m.Rows;
        var a = new decimal[n, n];
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                a[r, c] = ToDecimal(m.At(r, c), span);
            }
        }

        return a;
    }

    // Coerce a VectorValue to decimal[]; non-vector → Type.
    private static decimal[] ToDecimalVector(CalcValue arg, string fn, SourceSpan span)
    {
        if (arg is not VectorValue v)
        {
            throw new CalcError(ErrorKind.Type, span,
                $"{fn} requires a vector, not a {TypeName.Of(arg)}",
                hint: $"{fn} is defined for vectors, e.g. {fn} [1, 2, 3]");
        }

        var result = new decimal[v.Elements.Length];
        for (var i = 0; i < v.Elements.Length; i++)
        {
            result[i] = ToDecimal(v.Elements[i], span);
        }

        return result;
    }

    private static MatrixValue MatrixFromDecimals(decimal[,] data, int rows, int cols)
    {
        var builder = ImmutableArray.CreateBuilder<CalcValue>(rows * cols);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                builder.Add(FromDecimal(data[r, c]));
            }
        }

        return new MatrixValue(rows, cols, builder.MoveToImmutable());
    }

    private static VectorValue VectorFromDecimals(decimal[] data)
    {
        var builder = ImmutableArray.CreateBuilder<CalcValue>(data.Length);
        foreach (var x in data)
        {
            builder.Add(FromDecimal(x));
        }

        return new VectorValue(builder.MoveToImmutable());
    }

    // ── elimination kernels (decimal, partial pivoting, O(n³)) ───────────────

    // Determinant via forward elimination; returns 0 for a singular matrix.
    private static decimal DeterminantByElimination(decimal[,] source, int n)
    {
        var a = (decimal[,])source.Clone();
        decimal det = 1m;
        for (var col = 0; col < n; col++)
        {
            var pivotRow = FindPivot(a, n, col);
            if (Math.Abs(a[pivotRow, col]) < SingularPivotTolerance)
            {
                return 0m;
            }

            if (pivotRow != col)
            {
                SwapRows(a, n, pivotRow, col);
                det = -det;
            }

            det *= a[col, col];
            for (var r = col + 1; r < n; r++)
            {
                var factor = a[r, col] / a[col, col];
                for (var c = col; c < n; c++)
                {
                    a[r, c] -= factor * a[col, c];
                }
            }
        }

        return det;
    }

    private static decimal[,] InvertByGaussJordan(decimal[,] source, int n, SourceSpan span)
    {
        // Augmented [A | I].
        var aug = new decimal[n, 2 * n];
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                aug[r, c] = source[r, c];
            }

            aug[r, n + r] = 1m;
        }

        for (var col = 0; col < n; col++)
        {
            var pivotRow = FindPivot(aug, n, col);
            if (Math.Abs(aug[pivotRow, col]) < SingularPivotTolerance)
            {
                throw SingularError("inv", span);
            }

            if (pivotRow != col)
            {
                SwapRows(aug, 2 * n, pivotRow, col);
            }

            var pivot = aug[col, col];
            for (var c = 0; c < 2 * n; c++)
            {
                aug[col, c] /= pivot;
            }

            for (var r = 0; r < n; r++)
            {
                if (r == col)
                {
                    continue;
                }

                var factor = aug[r, col];
                for (var c = 0; c < 2 * n; c++)
                {
                    aug[r, c] -= factor * aug[col, c];
                }
            }
        }

        var inv = new decimal[n, n];
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                inv[r, c] = aug[r, n + c];
            }
        }

        return inv;
    }

    private static decimal[] SolveByElimination(decimal[,] source, decimal[] b, int n, SourceSpan span)
    {
        // Augmented [A | b].
        var a = new decimal[n, n + 1];
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                a[r, c] = source[r, c];
            }

            a[r, n] = b[r];
        }

        for (var col = 0; col < n; col++)
        {
            var pivotRow = FindPivot(a, n, col);
            if (Math.Abs(a[pivotRow, col]) < SingularPivotTolerance)
            {
                throw SingularError("solve", span);
            }

            if (pivotRow != col)
            {
                SwapRows(a, n + 1, pivotRow, col);
            }

            for (var r = col + 1; r < n; r++)
            {
                var factor = a[r, col] / a[col, col];
                for (var c = col; c <= n; c++)
                {
                    a[r, c] -= factor * a[col, c];
                }
            }
        }

        // Back-substitution.
        var x = new decimal[n];
        for (var r = n - 1; r >= 0; r--)
        {
            var sum = a[r, n];
            for (var c = r + 1; c < n; c++)
            {
                sum -= a[r, c] * x[c];
            }

            x[r] = sum / a[r, r];
        }

        return x;
    }

    // Partial-pivot row selection: row (≥ col) with the largest absolute entry in `col`.
    private static int FindPivot(decimal[,] a, int rows, int col)
    {
        var best = col;
        var bestMag = Math.Abs(a[col, col]);
        for (var r = col + 1; r < rows; r++)
        {
            var mag = Math.Abs(a[r, col]);
            if (mag > bestMag)
            {
                bestMag = mag;
                best = r;
            }
        }

        return best;
    }

    private static void SwapRows(decimal[,] a, int width, int r1, int r2)
    {
        for (var c = 0; c < width; c++)
        {
            (a[r1, c], a[r2, c]) = (a[r2, c], a[r1, c]);
        }
    }

    private static CalcError SingularError(string fn, SourceSpan span) => new(
        ErrorKind.SingularMatrix, span,
        $"matrix is singular (determinant is 0); cannot {(fn == "inv" ? "invert" : "solve")}",
        hint: "a singular matrix has no inverse / unique solution");
```
> The executor should confirm `TypeName.Of(...)` is the helper used by `Transpose`
> (it is, per `BuiltinFunctions.cs:915`) and that `ImmutableArray` is already imported
> (it is, line 1). Wrap pivot arithmetic in `try/catch (OverflowException)` →
> `ErrorKind.Overflow` only if a test surfaces overflow at supported sizes (defensive;
> not required for the listed cases).

#### Tests to Write FIRST (RED phase)
In `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs`, add a `// ─── P3-006: linear algebra ───`
region. Happy-path theories use `Interpreter.Run(input)` (returns formatted string);
sad-path use `Interpreter.TryRun(input).Error!.Kind`.

```csharp
[Theory]
[InlineData("det [1, 2; 3, 4]", "-2.0")]
[InlineData("det [2, 0; 0, 3]", "6.0")]
[InlineData("det [1, 2; 2, 4]", "0.0")]       // singular det is allowed → 0.0
public void Det_Square_ReturnsFloatPromoted(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("inv [1, 2; 3, 4]", "[-2, 1; 1.5, -0.5]")]
[InlineData("inv [2, 0; 0, 4]", "[0.5, 0; 0, 0.25]")]
public void Inv_Square_ReturnsInverse(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("dot [1, 2, 3] [4, 5, 6]", "32")]
[InlineData("dot [1, 0] [0, 1]", "0")]
[InlineData("dot [] []", "0")]
public void Dot_EqualLength_ReturnsScalar(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("norm [3, 4]", "5.0")]
[InlineData("norm [0, 0]", "0.0")]            // verify: FormatFloat(0) — pin exact output
public void Norm_Vector_ReturnsFloatPromoted(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("cross [1, 2, 3] [4, 5, 6]", "[-3, 6, -3]")]
[InlineData("cross [1, 0, 0] [0, 1, 0]", "[0, 0, 1]")]
public void Cross_ThreeVectors_ReturnsVector(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("solve [2, 1; 5, 3] [4, 7]", "[5, -6]")]
[InlineData("solve [1, 0; 0, 1] [3, 4]", "[3, 4]")]
public void Solve_System_ReturnsSolution(string input, string expected) =>
    Assert.Equal(expected, Interpreter.Run(input));

[Theory]
[InlineData("inv [1, 2; 2, 4]")]
[InlineData("solve [1, 2; 2, 4] [1, 2]")]
public void Inv_Solve_Singular_RaisesSingularMatrix(string input) =>
    Assert.Equal(ErrorKind.SingularMatrix, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("det [1, 2, 3; 4, 5, 6]")]        // non-square
[InlineData("inv [1, 2, 3; 4, 5, 6]")]        // non-square
[InlineData("cross [1, 2] [3, 4]")]           // not length-3
[InlineData("cross [1, 2, 3] [4, 5]")]        // not length-3
[InlineData("dot [1, 2] [1, 2, 3]")]          // unequal length
[InlineData("solve [1, 2; 3, 4] [1, 2, 3]")]  // b length ≠ rows
[InlineData("solve [1, 2, 3; 4, 5, 6] [1, 2]")] // non-square A
public void LinearAlgebra_BadShape_RaisesDimensionMismatch(string input) =>
    Assert.Equal(ErrorKind.DimensionMismatch, Interpreter.TryRun(input).Error!.Kind);

[Theory]
[InlineData("det [1, 2, 3]")]                 // vector, not matrix
[InlineData("det 5")]
[InlineData("norm 5")]                         // scalar, not vector
[InlineData("norm [1, 2; 3, 4]")]             // matrix, not vector
[InlineData("dot 5 [1, 2]")]
public void LinearAlgebra_WrongType_RaisesType(string input) =>
    Assert.Equal(ErrorKind.Type, Interpreter.TryRun(input).Error!.Kind);
```
Plus FsCheck property tests (best-effort, skip brittle ones):
```csharp
[Property] // det of random small-int 2×2 == ad - bc (float-promoted)
[Property] // solve [1,0;0,1] [x,y] == [x, y]
[Property] // dot v w == dot w v for equal-length integer vectors
```

> **Pin caveat for executor:** the expected string for `norm [0,0]` and any zero-valued
> float depends on `FormatFloat`. Before locking the test, run
> `dotnet run --project src/Calc.Cli -- -e "norm [0, 0]"` and use the verbatim output.
> The plan agent's read suggests `FormatFloat(0)` may emit `"0"`; if so, change the
> expected to `"0"`.

#### Impact on Existing Tests
- `BuiltinFunctions.Names` now contains six more names. Confirmed no test asserts the
  exact full set (existing tests use `Contains`/`IsBuiltin`). No break expected.
- No name collisions (`det`/`inv`/`dot`/`cross`/`norm`/`solve` are new).

---

### Step 3: Add `:help` / `--help` text
**Rationale:** Pure string edit required by DoD and asserted by an integration test; no
logic risk, so it follows the implementation.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `src/Calc.Cli/Program.cs` | modify | Extend the Matrices help block with the linear-algebra builtins |
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Assert help documents the new builtins (in Step 5) |

#### Current Code (`src/Calc.Cli/Program.cs:200-201`)
```text
    Matrices: [1, 2; 3, 4] is a 2×2 matrix (';' separates rows); index with [i, j];
    transpose, shape, length.
```

#### New Code
```text
    Matrices: [1, 2; 3, 4] is a 2×2 matrix (';' separates rows); index with [i, j];
    transpose, shape, length.
    Linear algebra: det M, inv M (square matrices), norm v (Euclidean), dot v w,
    cross v w (3-vectors), solve A b (solves A x = b). A singular matrix is an error.
```
> Confirm exact whitespace/indentation of the surrounding raw-string block during
> execution so the help text stays aligned.

#### Impact on Existing Tests
- Existing help-text assertions use `Contains`, so additive lines do not break them.

---

### Step 4: Add golden examples for spec §7 / §16
**Rationale:** Locks the spec's linear-algebra examples to real formatter output;
isolated doc edit + regeneration, done after the behaviour is in place so the `#=>`
strings can be verified against the real binary.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `docs/golden/examples.md` | modify | Add a `## Linear algebra (spec §7) — P3-006` ` ```calc ` block |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | regenerate | Via `python3 scripts/gen-golden.py` |

#### New golden block (append after the Matrices section)
````markdown
## Linear algebra (spec §7) — P3-006

```calc
det [1, 2; 3, 4]            #=> -2.0
inv [1, 2; 3, 4]           #=> [-2, 1; 1.5, -0.5]
dot [1, 2, 3] [4, 5, 6]    #=> 32
norm [3, 4]                #=> 5.0
cross [1, 2, 3] [4, 5, 6]  #=> [-3, 6, -3]
solve [2, 1; 5, 3] [4, 7]  #=> [5, -6]
```
````
Then run `python3 scripts/gen-golden.py` to regenerate the tsv (CI runs `--check`).

> **Critical:** verify each `#=>` against `dotnet run --project src/Calc.Cli -- -e "<expr>"`
> and copy the output verbatim before committing. If real output differs (e.g. `inv`
> shows `-2.0` instead of `-2`), reconcile code and golden so they agree. The design's
> per-element `FromDecimal` re-tighten produces `[-2, 1; 1.5, -0.5]`.

#### Impact on Existing Tests
- Additive golden rows only; the freshness check passes once the tsv is regenerated.

---

### Step 5: Integration tests against the real binary
**Rationale:** DoD requires exercising the real binary including exit codes; depends on
Steps 2–3 being in place. Largest blast radius (spawns the binary), so it comes last.

#### Files to Modify

| File | Action | Description |
|------|--------|-------------|
| `tests/Calc.Integration.Tests/CliTests.cs` | modify | Add a `// ─── P3-006: linear algebra ───` region |

#### Tests to Write FIRST (RED phase)
Use the existing `RunCli(params string[] args)` helper and exit-code conventions
(0 success, 2 parse error, 3 runtime/eval error).
```csharp
[Theory]
[InlineData("det [1,2; 3,4]", "-2.0")]
[InlineData("dot [1,2,3] [4,5,6]", "32")]
[InlineData("norm [3, 4]", "5.0")]
[InlineData("cross [1,2,3] [4,5,6]", "[-3, 6, -3]")]
[InlineData("solve [2,1; 5,3] [4, 7]", "[5, -6]")]
[InlineData("inv [1,2; 3,4]", "[-2, 1; 1.5, -0.5]")]
public void Cli_LinearAlgebra_PrintsResultExit0(string expr, string expected)
{
    var result = RunCli("-e", expr);
    Assert.Equal(0, result.ExitCode);
    Assert.Equal(expected, result.Stdout.Trim());
    Assert.Equal(string.Empty, result.Stderr.Trim());
}

[Fact]
public void Cli_InvSingular_WritesStderrExit3()
{
    var result = RunCli("-e", "inv [1,2; 2,4]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[singular-matrix]", result.Stderr);
    Assert.Equal(string.Empty, result.Stdout.Trim());
}

[Fact]
public void Cli_CrossNonThreeVector_WritesDimensionMismatchExit3()
{
    var result = RunCli("-e", "cross [1,2] [3,4]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[dimension-mismatch]", result.Stderr);
}

[Fact]
public void Cli_DetNonSquare_WritesDimensionMismatchExit3()
{
    var result = RunCli("-e", "det [1,2,3; 4,5,6]");
    Assert.Equal(3, result.ExitCode);
    Assert.Contains("Error[dimension-mismatch]", result.Stderr);
}

[Fact]
public void Cli_Help_DocumentsLinearAlgebra()
{
    var result = RunCli("--help");
    Assert.Contains("det", result.Stdout);
    Assert.Contains("solve", result.Stdout);
}
```
> Confirm the exact `RunCli` signature and `CliResult` property names
> (`Stdout`/`Stderr`/`ExitCode`) during execution; the plan agent observed `RunCli` at
> `CliTests.cs:1612` and `.Stdout.Trim()` usage. Exit-code value for runtime errors must
> match the observable (exit 3).

---

## Test Impact Summary

| Test File | Test Method | Impact | Action Required |
|-----------|-------------|--------|----------------|
| `tests/Calc.Core.Tests/ErrorFormatterTests.cs` | kind→token theory | extend | add `singular-matrix` case |
| `tests/Calc.Core.Tests/BuiltinFunctionsTests.cs` | new P3-006 region | add | ~9 new theories/facts |
| `tests/Calc.Integration.Tests/CliTests.cs` | new P3-006 region | add | ~5 new tests |
| `tests/Calc.Golden.Tests/golden-examples.tsv` | spec golden | regenerate | run `gen-golden.py` after editing `examples.md` |
| (all existing tests) | — | none | full suite re-run to confirm |

## Risks and Edge Cases
- **Risk: `det`/`norm` re-tightening strips the required `.0`.** → **Mitigation:** build
  `ScalarValue(value, IsFloat: true)` directly; do NOT route through `FromRoot`/`FromDecimal`.
- **Risk: `solve` "float-promoted" wording vs literal `[5, -6]`.** → **Mitigation:**
  observable wins; per-component `FromDecimal` so whole solutions render bare; document
  with a comment citing the observable.
- **Risk: singular-detection tolerance too tight/loose.** → **Mitigation:** `1e-12m`
  catches the exact-zero pivot of `[1,2;2,4]` and near-singular float inputs; add explicit
  singular tests.
- **Edge case: non-square for det/inv/solve** → `DimensionMismatch` (guard `Rows != Cols`
  early, also `n == 0`). **Handling:** `ToSquareDecimalMatrix` enforces it.
- **Edge case: cross non-3-vector / dot unequal length / solve b≠rows** →
  `DimensionMismatch`. **Handling:** explicit length guards per function.
- **Edge case: wrong type (scalar→matrix, vector→det, matrix→norm)** → `ErrorKind.Type`
  via `ToSquareDecimalMatrix`/`ToDecimalVector` (mirrors `Transpose`). The task only
  mandates `DimensionMismatch`/`SingularMatrix`; `Type` for wrong-shape args is the
  existing convention.
- **Edge case: NaN/boolean/complex/string element** → falls through `ToDecimal` to
  `ErrorKind.Type`. NaN-in-matrix propagation is explicitly OUT of scope.
- **Edge case: empty vectors** → `norm []` = `0.0`, `dot [] []` = `0`; `det`/`inv`/`solve`
  on empty/1×1 guard via `n == 0` → `DimensionMismatch` (no literal syntax for a 1×1
  matrix exists, so that path is unreachable from input).
- **Edge case: decimal overflow during elimination** → low likelihood at supported
  sizes; add `try/catch (OverflowException)` → `ErrorKind.Overflow` only if a test
  surfaces it.
- **Risk: units on matrices/vectors** → explicitly deferred (task OUT). Leave unit
  handling untouched; results are dimensionless.
- **Boundary: `Calc.Core` stays I/O-free** — confirmed; all new code is pure arithmetic.

## Proposed C# Signatures
All `private static` members of `Calc.Core.Functions.BuiltinFunctions`:
```csharp
private static CalcValue Det(CalcValue arg, SourceSpan span);
private static CalcValue Inv(CalcValue arg, SourceSpan span);
private static CalcValue Norm(CalcValue arg, SourceSpan span);
private static CalcValue Dot(CalcValue aArg, CalcValue bArg, SourceSpan span);
private static CalcValue Cross(CalcValue aArg, CalcValue bArg, SourceSpan span);
private static CalcValue Solve(CalcValue aArg, CalcValue bArg, SourceSpan span);

private static decimal[,] ToSquareDecimalMatrix(CalcValue arg, string fn, SourceSpan span, out int n);
private static decimal[] ToDecimalVector(CalcValue arg, string fn, SourceSpan span);
private static MatrixValue MatrixFromDecimals(decimal[,] data, int rows, int cols);
private static VectorValue VectorFromDecimals(decimal[] data);
private static decimal DeterminantByElimination(decimal[,] source, int n);
private static decimal[,] InvertByGaussJordan(decimal[,] source, int n, SourceSpan span);
private static decimal[] SolveByElimination(decimal[,] source, decimal[] b, int n, SourceSpan span);
private static int FindPivot(decimal[,] a, int rows, int col);
private static void SwapRows(decimal[,] a, int width, int r1, int r2);
private static CalcError SingularError(string fn, SourceSpan span);
private const decimal SingularPivotTolerance = 1e-12m;
```
Reuses existing private helpers `ToDecimal` (line 855) and `FromDecimal` (line 870) in the
same class, and `TypeName.Of` (used by `Transpose`).

New public surface: `Calc.Core.Errors.ErrorKind.SingularMatrix`.

No new files, no new public types.

## Deviations from Plan

### 1. Parser change required (Medium correction)

**Plan said:** "No grammar/parser/evaluator changes are needed."

**Reality:** `Parser.CanStartArgument` had a gap: the `LBracket` case only allowed a
bracket literal as an argument when the *callee* was a bare `Identifier`. For a binary
builtin like `dot [v1] [v2]`, after consuming the first argument the callee becomes a
`FunctionApplication`, not an `Identifier`. The second `[` was therefore parsed as a
postfix matrix index rather than the second argument, producing an arity error.

**Fix:** Added `HeadIsBuiltin(Expr callee)` helper (mirrors `HeadIsHigherOrder`) and
extended the `LBracket` case in `CanStartArgument` to also return `true` when the callee
chain head is a known builtin. This affects `src/Calc.Core/Parsing/Parser.cs`.

P3-005's `transpose` (unary) was never affected because the callee is always a bare
`Identifier` for a one-arg call.

### 2. Decimal arithmetic rounding (Small correction)

**Plan said:** `FromDecimal` re-tightens per-element results from `inv`/`solve`/`cross`.

**Reality:** Decimal arithmetic in Gauss-Jordan leaves near-integer values like
`-1.9999999999999999999999999998` (scale=28), which `FromDecimal`'s exact equality check
does not snap. Added `RoundEliminationResult(decimal)` that rounds to 14 decimal places,
applied in `MatrixFromDecimals` and `VectorFromDecimals`.

### 3. `det [1,2;2,4]` displays `"0"` not `"0.0"` (Small correction)

**Plan test:** `[InlineData("det [1,2;2,4]", "0.0")]`

**Reality:** `FormatFloat(0m)` returns `"0"` (not `"0.0"`) — the early-exit branch in
`ValueFormatter.FormatFloat` handles the zero case specially. The test was corrected to
`"0"`. The `norm [0,0]` test was likewise corrected.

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
dotnet run --project src/Calc.Cli -- -e "det [1,2; 3,4]"      # -2.0
dotnet run --project src/Calc.Cli -- -e "dot [1,2,3] [4,5,6]" # 32
dotnet run --project src/Calc.Cli -- -e "norm [3, 4]"         # 5.0
dotnet run --project src/Calc.Cli -- -e "cross [1,2,3] [4,5,6]" # [-3, 6, -3]
dotnet run --project src/Calc.Cli -- -e "solve [2,1; 5,3] [4, 7]" # [5, -6]
dotnet run --project src/Calc.Cli -- -e "inv [1,2; 2,4]"; echo "exit=$?" # Error[singular-matrix], exit 3
```
