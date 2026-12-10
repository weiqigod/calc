using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Numerics;

/// <summary>
/// Phase 8 slice P8-002: Householder QR decomposition, Cholesky factorization, and
/// QR/SVD-backed linear least-squares solver. Zero I/O, pure C#, NativeAOT-safe.
/// </summary>
public static class MatrixDecompositions
{
    /// <summary>
    /// Computes the reduced (thin) Householder QR decomposition of an <c>m×n</c> real matrix.
    /// For <c>m &gt;= n</c>, <c>q</c> is <c>m×n</c> with orthonormal columns and <c>r</c> is
    /// <c>n×n</c> upper triangular; for <c>m &lt; n</c>, <c>q</c> is <c>m×m</c> orthogonal and
    /// <c>r</c> is <c>m×n</c> upper trapezoidal. Always satisfies <c>q * r ≈ M</c>.
    /// Returns record <c>{ q, r }</c> with dimensionless <c>q</c> and <c>M.Unit</c> on <c>r</c>.
    /// </summary>
    /// <param name="arg">The input real matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>A <see cref="RecordValue"/> with fields <c>q</c> and <c>r</c>.</returns>
    public static CalcValue Qr(
        CalcValue arg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var a = NumericsHelpers.RequireRealMatrix(arg, "qr", span, out var matrix);
        var (q, r) = ComputeQr(a, cancellation);
        var scale = Math.Max(1d, NumericsHelpers.MaxAbs(a));
        var snap = 1e-13 * scale;

        var qMat = NumericsHelpers.MatrixFromDoubles(q, span, useFloat64, zeroSnapTol: 1e-13, unit: null);
        var rMat = NumericsHelpers.MatrixFromDoubles(r, span, useFloat64, zeroSnapTol: snap, unit: matrix.Unit);

        return new RecordValue(
        [
            ("q", qMat),
            ("r", rMat),
        ]);
    }

    /// <summary>
    /// Computes the lower-triangular Cholesky factor <c>L</c> such that <c>M = L * L^T</c>
    /// for a square symmetric positive-definite real matrix. Roots the matrix unit by 2.
    /// </summary>
    /// <param name="arg">The square symmetric positive-definite matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <param name="registry">Unit registry for unit-root normalization.</param>
    /// <returns>Lower-triangular <see cref="MatrixValue"/> <c>L</c>.</returns>
    public static CalcValue Chol(
        CalcValue arg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default,
        UnitRegistry? registry = null)
    {
        var a = NumericsHelpers.RequireSquareRealMatrix(arg, "chol", span, out var matrix);
        var n = matrix.Rows;
        var (rootUnit, fixup) = UnitArithmetic.CombineRoot(matrix.Unit, 2, span, registry);

        var scale = Math.Max(1d, NumericsHelpers.MaxAbs(a));
        var symTol = 1e-10 * scale;
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                if (Math.Abs(a[i, j] - a[j, i]) > symTol)
                {
                    throw new CalcError(
                        ErrorKind.Domain, span,
                        "chol requires a symmetric positive-definite matrix (matrix is not symmetric)",
                        hint: "ensure M == transpose M and all eigenvalues are strictly positive");
                }
            }
        }

        var l = new double[n, n];
        var pdTol = 1e-14 * scale;

        for (var i = 0; i < n; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var j = 0; j <= i; j++)
            {
                var sum = 0.5d * (a[i, j] + a[j, i]);
                for (var k = 0; k < j; k++)
                {
                    sum -= l[i, k] * l[j, k];
                }

                if (i == j)
                {
                    if (sum <= pdTol)
                    {
                        throw new CalcError(
                            ErrorKind.Domain, span,
                            "chol requires a symmetric positive-definite matrix (non-positive pivot encountered)",
                            hint: "all eigenvalues must be strictly positive");
                    }

                    l[i, j] = Math.Sqrt(sum);
                }
                else
                {
                    l[i, j] = sum / l[j, j];
                }
            }
        }

        var lMat = NumericsHelpers.MatrixFromDoubles(l, span, useFloat64, zeroSnapTol: 1e-13 * Math.Sqrt(scale));
        return NumericsHelpers.AttachUnit(lMat, rootUnit, fixup, span);
    }

    /// <summary>
    /// Solves the linear least-squares problem <c>min_x ||A x - b||_2</c> using Householder QR
    /// for full-rank overdetermined/square systems and SVD minimum-norm least squares for
    /// underdetermined or rank-deficient systems. Accepts a right-hand vector <c>b</c> or
    /// multi-column matrix <c>B</c>. Carries unit <c>b.Unit / A.Unit</c>.
    /// </summary>
    /// <param name="aArg">Coefficient matrix <c>A</c> (<c>m×n</c>).</param>
    /// <param name="bArg">Right-hand vector (length <c>m</c>) or matrix (<c>m×p</c>).</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <param name="registry">Unit registry for unit normalization.</param>
    /// <returns>Least-squares solution vector or matrix.</returns>
    public static CalcValue Lstsq(
        CalcValue aArg,
        CalcValue bArg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default,
        UnitRegistry? registry = null)
    {
        var a = NumericsHelpers.RequireRealMatrix(aArg, "lstsq", span, out var matrixA);
        var m = matrixA.Rows;
        var n = matrixA.Cols;

        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(
            bArg.Unit, matrixA.Unit, sign: -1, span, registry);

        if (bArg is VectorValue)
        {
            var b = NumericsHelpers.RequireRealVector(bArg, "lstsq", span, out _);
            if (b.Length != m)
            {
                throw new CalcError(
                    ErrorKind.DimensionMismatch, span,
                    $"lstsq requires b length {m} to match A's {m} rows, got {b.Length}");
            }

            var x = SolveLeastSquaresVector(a, b, cancellation);
            var vec = NumericsHelpers.VectorFromDoubles(x, span, useFloat64, zeroSnapTol: ComputeSnapTol(x));
            return NumericsHelpers.AttachUnit(vec, unit, fixup, span);
        }

        if (bArg is MatrixValue)
        {
            var bMat = NumericsHelpers.RequireRealMatrix(bArg, "lstsq", span, out var matrixB);
            if (matrixB.Rows != m)
            {
                throw new CalcError(
                    ErrorKind.DimensionMismatch, span,
                    $"lstsq requires B row count {m} to match A's {m} rows, got {matrixB.Rows}");
            }

            var p = matrixB.Cols;
            var xMat = SolveLeastSquaresMatrix(a, bMat, cancellation);
            var scale = Math.Max(1d, NumericsHelpers.MaxAbs(xMat));
            var mat = NumericsHelpers.MatrixFromDoubles(xMat, span, useFloat64, zeroSnapTol: 1e-13 * scale);
            return NumericsHelpers.AttachUnit(mat, unit, fixup, span);
        }

        throw new CalcError(
            ErrorKind.Type, span,
            $"lstsq requires a vector or matrix as its second argument, not {NumericsHelpers.DescribeType(bArg)}");
    }

    /// <summary>
    /// Internal Householder QR kernel producing thin <c>Q</c> (<c>m×k</c>) and <c>R</c> (<c>k×n</c>)
    /// where <c>k = min(m, n)</c> and the diagonal entries of <c>R</c> are non-negative.
    /// </summary>
    internal static (double[,] Q, double[,] R) ComputeQr(double[,] a, CancellationToken cancellation = default)
    {
        var m = a.GetLength(0);
        var n = a.GetLength(1);
        var k = Math.Min(m, n);

        var r = (double[,])a.Clone();
        var qFull = new double[m, m];
        for (var i = 0; i < m; i++)
        {
            qFull[i, i] = 1d;
        }

        var v = new double[m];

        for (var j = 0; j < k; j++)
        {
            cancellation.ThrowIfCancellationRequested();

            // Compute scaled 2-norm of column tail r[j..m, j]
            var scale = 0d;
            for (var i = j; i < m; i++)
            {
                var abs = Math.Abs(r[i, j]);
                if (abs > scale)
                {
                    scale = abs;
                }
            }

            if (scale == 0d)
            {
                continue;
            }

            var sumSq = 0d;
            for (var i = j; i < m; i++)
            {
                var s = r[i, j] / scale;
                v[i] = s;
                sumSq += s * s;
            }

            var norm = Math.Sqrt(sumSq);
            var alpha = v[j] >= 0d ? -norm : norm;
            v[j] -= alpha;

            var vNormSq = 0d;
            for (var i = j; i < m; i++)
            {
                vNormSq += v[i] * v[i];
            }

            if (vNormSq == 0d)
            {
                continue;
            }

            var beta = 2d / vNormSq;

            // Apply H = I - beta * v * v^T from the left to R[j..m, j..n]
            r[j, j] = alpha * scale;
            for (var i = j + 1; i < m; i++)
            {
                r[i, j] = 0d;
            }

            for (var col = j + 1; col < n; col++)
            {
                var dot = 0d;
                for (var i = j; i < m; i++)
                {
                    dot += v[i] * r[i, col];
                }

                var factor = beta * dot;
                for (var i = j; i < m; i++)
                {
                    r[i, col] -= factor * v[i];
                }
            }

            // Accumulate Q <- Q * H on columns j..m
            for (var row = 0; row < m; row++)
            {
                var dot = 0d;
                for (var i = j; i < m; i++)
                {
                    dot += qFull[row, i] * v[i];
                }

                var factor = beta * dot;
                for (var i = j; i < m; i++)
                {
                    qFull[row, i] -= factor * v[i];
                }
            }
        }

        // Canonicalize diagonal of R to be non-negative (flip column j of Q and row j of R)
        var qOut = new double[m, k];
        var rOut = new double[k, n];
        for (var j = 0; j < k; j++)
        {
            var sign = r[j, j] < 0d ? -1d : 1d;
            for (var i = 0; i < m; i++)
            {
                qOut[i, j] = sign * qFull[i, j];
            }

            for (var col = j; col < n; col++)
            {
                rOut[j, col] = sign * r[j, col];
            }
        }

        return (qOut, rOut);
    }

    /// <summary>
    /// Internal least-squares solver for <c>A * x ≈ b</c> (vector <c>b</c>), shared by
    /// <see cref="Lstsq"/> and <see cref="Polynomials.Polyfit"/>.
    /// </summary>
    internal static double[] SolveLeastSquaresVector(
        double[,] a, double[] b, CancellationToken cancellation = default)
    {
        var m = a.GetLength(0);
        var n = a.GetLength(1);

        if (m >= n)
        {
            var (q, r) = ComputeQr(a, cancellation);
            var maxDiag = 0d;
            var minDiag = double.PositiveInfinity;
            for (var i = 0; i < n; i++)
            {
                var abs = Math.Abs(r[i, i]);
                if (abs > maxDiag)
                {
                    maxDiag = abs;
                }

                if (abs < minDiag)
                {
                    minDiag = abs;
                }
            }

            if (maxDiag > 0d && minDiag > Math.Max(m, n) * 1e-12 * maxDiag)
            {
                // Full-rank overdetermined/square: solve R * x = Q^T * b
                var qtb = new double[n];
                for (var j = 0; j < n; j++)
                {
                    var sum = 0d;
                    for (var i = 0; i < m; i++)
                    {
                        sum += q[i, j] * b[i];
                    }

                    qtb[j] = sum;
                }

                var x = new double[n];
                for (var i = n - 1; i >= 0; i--)
                {
                    var sum = qtb[i];
                    for (var j = i + 1; j < n; j++)
                    {
                        sum -= r[i, j] * x[j];
                    }

                    x[i] = sum / r[i, i];
                }

                return x;
            }
        }

        // Underdetermined (m < n) or rank-deficient: minimum-norm SVD least squares x = V * Sigma^+ * U^T * b
        var (u, s, vt) = EigenAndSvd.ComputeSvd(a, cancellation);
        var k = s.Length;
        var sigmaMax = k > 0 ? s[0] : 0d;
        var tol = Math.Max(m, n) * NumericsHelpers.MachineEpsilon * sigmaMax;

        var scaled = new double[k];
        for (var j = 0; j < k; j++)
        {
            if (s[j] <= tol)
            {
                continue;
            }

            var dot = 0d;
            for (var i = 0; i < m; i++)
            {
                dot += u[i, j] * b[i];
            }

            scaled[j] = dot / s[j];
        }

        var result = new double[n];
        for (var col = 0; col < n; col++)
        {
            var sum = 0d;
            for (var j = 0; j < k; j++)
            {
                sum += vt[j, col] * scaled[j];
            }

            result[col] = sum;
        }

        return result;
    }

    private static double[,] SolveLeastSquaresMatrix(
        double[,] a, double[,] b, CancellationToken cancellation)
    {
        var m = b.GetLength(0);
        var n = a.GetLength(1);
        var p = b.GetLength(1);
        var x = new double[n, p];

        for (var col = 0; col < p; col++)
        {
            cancellation.ThrowIfCancellationRequested();
            var bCol = new double[m];
            for (var row = 0; row < m; row++)
            {
                bCol[row] = b[row, col];
            }

            var xCol = SolveLeastSquaresVector(a, bCol, cancellation);
            for (var row = 0; row < n; row++)
            {
                x[row, col] = xCol[row];
            }
        }

        return x;
    }

    private static double ComputeSnapTol(double[] values)
    {
        var max = 0d;
        for (var i = 0; i < values.Length; i++)
        {
            var a = Math.Abs(values[i]);
            if (a > max)
            {
                max = a;
            }
        }

        return 1e-13 * Math.Max(1d, max);
    }
}
