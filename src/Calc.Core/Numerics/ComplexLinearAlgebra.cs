using System.Collections.Immutable;
using System.Numerics;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Numerics;

/// <summary>
/// Phase 8 slice P8-005: complex matrix linear algebra — conjugate transpose
/// (<c>conjTranspose</c> / <c>ctranspose</c>) and complex Gaussian elimination for
/// <c>det</c>, <c>inv</c>, and <c>solve</c>. Zero I/O, pure C#, NativeAOT-safe.
/// </summary>
public static class ComplexLinearAlgebra
{
    /// <summary>
    /// Computes the conjugate transpose (Hermitian transpose, <c>M^H</c>) of a matrix.
    /// Real entries are transposed unchanged; complex entries are conjugated. Preserves unit.
    /// </summary>
    /// <param name="arg">The input matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <returns>The conjugate-transposed <see cref="MatrixValue"/>.</returns>
    public static CalcValue ConjTranspose(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        if (arg is not MatrixValue m)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"conjTranspose requires a matrix, not {NumericsHelpers.DescribeType(arg)}",
                hint: "pass a matrix, e.g. conjTranspose [1+2i, 3; 4, 5-i]");
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(m.Rows * m.Cols);
        for (var c = 0; c < m.Cols; c++)
        {
            for (var r = 0; r < m.Rows; r++)
            {
                var elem = m.At(r, c);
                CalcValue conjugated = elem switch
                {
                    ComplexValue { Binary64Real: { } re, Binary64Imaginary: { } im } when useFloat64 =>
                        NumericsHelpers.FromComplex(new Complex(re, -im), span, useFloat64: true, collapseReal: false),
                    ComplexValue z when useFloat64 =>
                        NumericsHelpers.FromComplex(new Complex((double)z.Real, -(double)z.Imaginary), span, useFloat64: true, collapseReal: false),
                    ComplexValue z =>
                        new ComplexValue(z.Real, -z.Imaginary),
                    _ => elem,
                };
                builder.Add(conjugated);
            }
        }

        return new MatrixValue(m.Cols, m.Rows, builder.MoveToImmutable()) { Unit = m.Unit };
    }

    /// <summary>
    /// Computes the determinant of a square complex matrix via Gaussian elimination with
    /// partial pivoting on <c>|z|</c>. Preserves unit raised to the matrix dimension <c>n</c>.
    /// </summary>
    /// <param name="arg">The square complex matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>The complex (or collapsed real) determinant with unit <c>M.Unit^n</c>.</returns>
    public static CalcValue Det(
        CalcValue arg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var a = NumericsHelpers.RequireSquareComplexMatrix(arg, "det", span, out var matrix);
        var n = matrix.Rows;
        var scale = MaxComplexMagnitude(a);
        var det = Complex.One;

        if (scale == 0d)
        {
            det = Complex.Zero;
        }
        else
        {
            var pivotTol = 1e-14 * scale;
            for (var col = 0; col < n; col++)
            {
                cancellation.ThrowIfCancellationRequested();
                var pivotRow = FindPivot(a, n, col);
                var pivotMag = Complex.Abs(a[pivotRow, col]);
                if (pivotMag <= pivotTol)
                {
                    det = Complex.Zero;
                    break;
                }

                if (pivotRow != col)
                {
                    SwapRows(a, n, col, pivotRow);
                    det = -det;
                }

                var pivot = a[col, col];
                det *= pivot;

                for (var row = col + 1; row < n; row++)
                {
                    var factor = a[row, col] / pivot;
                    a[row, col] = Complex.Zero;
                    for (var c = col + 1; c < n; c++)
                    {
                        a[row, c] -= factor * a[col, c];
                    }
                }
            }
        }

        var mag = Complex.Abs(det);
        var snap = 1e-13 * Math.Max(1d, mag);
        var value = NumericsHelpers.FromComplex(det, span, useFloat64, zeroSnapTol: snap, imagSnapTol: snap, collapseReal: true, isFloat: true);
        var unit = UnitArithmetic.CombinePower(matrix.Unit, exponentUnit: null, exponentValue: n, span);
        return NumericsHelpers.AttachUnit(value, unit, 1m, span);
    }

    /// <summary>
    /// Computes the inverse of a non-singular square complex matrix via Gauss-Jordan
    /// elimination with partial pivoting on <c>|z|</c>. Carries unit <c>M.Unit^-1</c>.
    /// </summary>
    /// <param name="arg">The square complex matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>The inverse <see cref="MatrixValue"/>.</returns>
    public static CalcValue Inv(
        CalcValue arg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var a = NumericsHelpers.RequireSquareComplexMatrix(arg, "inv", span, out var matrix);
        var n = matrix.Rows;
        var scale = MaxComplexMagnitude(a);
        if (scale == 0d)
        {
            throw new CalcError(
                ErrorKind.SingularMatrix, span,
                "cannot invert a singular matrix (zero determinant)",
                hint: "check det M before calling inv M");
        }

        var aug = new Complex[n, 2 * n];
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                aug[r, c] = a[r, c];
            }

            aug[r, n + r] = Complex.One;
        }

        var pivotTol = 1e-13 * scale;
        for (var col = 0; col < n; col++)
        {
            cancellation.ThrowIfCancellationRequested();
            var pivotRow = FindPivot(aug, n, col);
            if (Complex.Abs(aug[pivotRow, col]) <= pivotTol)
            {
                throw new CalcError(
                    ErrorKind.SingularMatrix, span,
                    "cannot invert a singular matrix (zero determinant)",
                    hint: "check det M before calling inv M");
            }

            if (pivotRow != col)
            {
                SwapRows(aug, 2 * n, col, pivotRow);
            }

            var pivot = aug[col, col];
            for (var c = 0; c < 2 * n; c++)
            {
                aug[col, c] /= pivot;
            }

            for (var row = 0; row < n; row++)
            {
                if (row == col)
                {
                    continue;
                }

                var factor = aug[row, col];
                if (factor == Complex.Zero)
                {
                    continue;
                }

                for (var c = 0; c < 2 * n; c++)
                {
                    aug[row, c] -= factor * aug[col, c];
                }
            }
        }

        var inv = new Complex[n, n];
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                inv[r, c] = aug[r, n + c];
            }
        }

        var invScale = Math.Max(1d, MaxComplexMagnitude(inv));
        var snap = 1e-12 * invScale;
        var result = NumericsHelpers.MatrixFromComplexes(inv, span, useFloat64, zeroSnapTol: snap, imagSnapTol: snap, collapseReal: true);
        var unit = UnitArithmetic.CombinePower(matrix.Unit, exponentUnit: null, exponentValue: -1m, span);
        return NumericsHelpers.AttachUnit(result, unit, 1m, span);
    }

    /// <summary>
    /// Solves the complex linear system <c>A x = b</c> by Gaussian elimination with partial
    /// pivoting on <c>|z|</c>. Carries unit <c>b.Unit / A.Unit</c>.
    /// </summary>
    /// <param name="aArg">Square coefficient matrix <c>A</c>.</param>
    /// <param name="bArg">Right-hand vector <c>b</c>.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <param name="registry">Unit registry for derived-unit normalization.</param>
    /// <returns>The complex solution <see cref="VectorValue"/>.</returns>
    public static CalcValue Solve(
        CalcValue aArg,
        CalcValue bArg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default,
        UnitRegistry? registry = null)
    {
        var b = NumericsHelpers.RequireComplexVector(bArg, "solve", span, out var bVec);
        var a = NumericsHelpers.RequireSquareComplexMatrix(aArg, "solve", span, out var matrixA);
        var n = matrixA.Rows;

        if (b.Length != n)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"solve requires b length {n} to match A's {n} rows, got {b.Length}");
        }

        var scale = MaxComplexMagnitude(a);
        if (scale == 0d)
        {
            throw new CalcError(
                ErrorKind.SingularMatrix, span,
                "cannot solve a linear system with a singular matrix",
                hint: "check det A before calling solve A b");
        }

        var rhs = (Complex[])b.Clone();
        var pivotTol = 1e-13 * scale;

        for (var col = 0; col < n; col++)
        {
            cancellation.ThrowIfCancellationRequested();
            var pivotRow = FindPivot(a, n, col);
            if (Complex.Abs(a[pivotRow, col]) <= pivotTol)
            {
                throw new CalcError(
                    ErrorKind.SingularMatrix, span,
                    "cannot solve a linear system with a singular matrix",
                    hint: "check det A before calling solve A b");
            }

            if (pivotRow != col)
            {
                SwapRows(a, n, col, pivotRow);
                (rhs[col], rhs[pivotRow]) = (rhs[pivotRow], rhs[col]);
            }

            var pivot = a[col, col];
            for (var row = col + 1; row < n; row++)
            {
                var factor = a[row, col] / pivot;
                a[row, col] = Complex.Zero;
                for (var c = col + 1; c < n; c++)
                {
                    a[row, c] -= factor * a[col, c];
                }

                rhs[row] -= factor * rhs[col];
            }
        }

        var x = new Complex[n];
        for (var row = n - 1; row >= 0; row--)
        {
            var sum = rhs[row];
            for (var col = row + 1; col < n; col++)
            {
                sum -= a[row, col] * x[col];
            }

            x[row] = sum / a[row, row];
        }

        var xScale = 0d;
        for (var i = 0; i < n; i++)
        {
            var mag = Complex.Abs(x[i]);
            if (mag > xScale)
            {
                xScale = mag;
            }
        }

        var snap = 1e-12 * Math.Max(1d, xScale);
        var result = NumericsHelpers.VectorFromComplexes(x, span, useFloat64, zeroSnapTol: snap, collapseReal: true);
        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(
            bVec.Unit, matrixA.Unit, sign: -1, span, registry);
        return NumericsHelpers.AttachUnit(result, unit, fixup, span);
    }

    private static int FindPivot(Complex[,] a, int rows, int col)
    {
        var best = col;
        var bestMag = Complex.Abs(a[col, col]);
        for (var r = col + 1; r < rows; r++)
        {
            var mag = Complex.Abs(a[r, col]);
            if (mag > bestMag)
            {
                best = r;
                bestMag = mag;
            }
        }

        return best;
    }

    private static void SwapRows(Complex[,] a, int cols, int r1, int r2)
    {
        for (var c = 0; c < cols; c++)
        {
            (a[r1, c], a[r2, c]) = (a[r2, c], a[r1, c]);
        }
    }

    private static double MaxComplexMagnitude(Complex[,] a)
    {
        var max = 0d;
        var rows = a.GetLength(0);
        var cols = a.GetLength(1);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var mag = Complex.Abs(a[r, c]);
                if (mag > max)
                {
                    max = mag;
                }
            }
        }

        return max;
    }
}
