using System.Collections.Immutable;
using System.Numerics;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Numerics;

/// <summary>
/// Phase 8 slices P8-003 and P8-004: eigenvalues/eigenvectors (<c>eigvals</c>, <c>eig</c>)
/// via symmetric cyclic Jacobi and general Householder-Hessenberg + Francis implicit
/// double-shift QR (Real Schur form), plus thin SVD (<c>svd</c>, <c>pinv</c>, <c>rank</c>,
/// <c>cond</c>) via one-sided Hestenes-Jacobi. Zero I/O, pure C#, NativeAOT-safe.
/// </summary>
public static class EigenAndSvd
{
    // -------------------------------------------------------------------------
    // P8-003: Eigenvalues & Eigenvectors
    // -------------------------------------------------------------------------

    /// <summary>
    /// Computes the eigenvalues of a square real matrix. Symmetric matrices use cyclic
    /// Jacobi (guaranteed real eigenvalues); general matrices use Householder Hessenberg
    /// reduction + Francis implicit double-shift QR (returning real scalars and complex
    /// conjugate pairs). Preserves the matrix unit.
    /// </summary>
    /// <param name="arg">The square real matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>A <see cref="VectorValue"/> of eigenvalues with <paramref name="arg"/>'s unit.</returns>
    public static CalcValue Eigvals(
        CalcValue arg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var a = NumericsHelpers.RequireSquareRealMatrix(arg, "eigvals", span, out var matrix);
        var (values, _) = ComputeEigen(a, computeVectors: false, span, cancellation);
        var scale = Math.Max(1d, NumericsHelpers.MaxAbs(a));
        return NumericsHelpers.VectorFromComplexes(
            values, span, useFloat64,
            zeroSnapTol: 1e-12 * scale,
            collapseReal: true,
            unit: matrix.Unit);
    }

    /// <summary>
    /// Computes the eigenvalues and unit-norm right eigenvectors of a square real matrix,
    /// returning record <c>{ values, vectors }</c> where column <c>k</c> of <c>vectors</c>
    /// satisfies <c>M * v_k ≈ values[k] * v_k</c>. <c>values</c> preserves the matrix unit
    /// and <c>vectors</c> is dimensionless.
    /// </summary>
    /// <param name="arg">The square real matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>A <see cref="RecordValue"/> with fields <c>values</c> and <c>vectors</c>.</returns>
    public static CalcValue Eig(
        CalcValue arg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var a = NumericsHelpers.RequireSquareRealMatrix(arg, "eig", span, out var matrix);
        var (values, vectors) = ComputeEigen(a, computeVectors: true, span, cancellation);
        var scale = Math.Max(1d, NumericsHelpers.MaxAbs(a));

        var valsVec = NumericsHelpers.VectorFromComplexes(
            values, span, useFloat64,
            zeroSnapTol: 1e-12 * scale,
            collapseReal: true,
            unit: matrix.Unit);
        var vecsMat = NumericsHelpers.MatrixFromComplexes(
            vectors!, span, useFloat64,
            zeroSnapTol: 1e-12,
            imagSnapTol: 1e-12,
            collapseReal: true,
            unit: null);

        return new RecordValue(
        [
            ("values", valsVec),
            ("vectors", vecsMat),
        ]);
    }

    // -------------------------------------------------------------------------
    // P8-004: SVD, pinv, rank, cond
    // -------------------------------------------------------------------------

    /// <summary>
    /// Computes the thin Singular Value Decomposition of an <c>m×n</c> real matrix
    /// (<c>k = min(m, n)</c>), returning record <c>{ u, s, vt }</c> with orthonormal
    /// columns in <c>u</c> (<c>m×k</c>), non-negative descending singular values <c>s</c>
    /// (length <c>k</c>, preserving <c>M.Unit</c>), and orthonormal rows in <c>vt</c>
    /// (<c>k×n</c>), satisfying <c>u * diag(s) * vt ≈ M</c>.
    /// </summary>
    /// <param name="arg">The input real matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>A <see cref="RecordValue"/> with fields <c>u</c>, <c>s</c>, and <c>vt</c>.</returns>
    public static CalcValue Svd(
        CalcValue arg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var a = NumericsHelpers.RequireRealMatrix(arg, "svd", span, out var matrix);
        var (u, s, vt) = ComputeSvd(a, cancellation);
        var sigmaMax = s.Length > 0 ? s[0] : 0d;

        var uMat = NumericsHelpers.MatrixFromDoubles(u, span, useFloat64, zeroSnapTol: 1e-13, unit: null);
        var sVec = NumericsHelpers.VectorFromDoubles(s, span, useFloat64, zeroSnapTol: 1e-13 * Math.Max(1d, sigmaMax), unit: matrix.Unit);
        var vtMat = NumericsHelpers.MatrixFromDoubles(vt, span, useFloat64, zeroSnapTol: 1e-13, unit: null);

        return new RecordValue(
        [
            ("u", uMat),
            ("s", sVec),
            ("vt", vtMat),
        ]);
    }

    /// <summary>
    /// Computes the Moore–Penrose pseudoinverse <c>M^+ = V * Sigma^+ * U^T</c> via thin SVD,
    /// inverting singular values above <c>max(m, n) * eps * sigma_max</c>.
    /// Carries unit <c>M.Unit^-1</c>.
    /// </summary>
    /// <param name="arg">The input real matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>The <c>n×m</c> pseudoinverse <see cref="MatrixValue"/>.</returns>
    public static CalcValue Pinv(
        CalcValue arg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var a = NumericsHelpers.RequireRealMatrix(arg, "pinv", span, out var matrix);
        var m = matrix.Rows;
        var n = matrix.Cols;
        var (u, s, vt) = ComputeSvd(a, cancellation);
        var k = s.Length;
        var sigmaMax = k > 0 ? s[0] : 0d;
        var tol = Math.Max(m, n) * NumericsHelpers.MachineEpsilon * sigmaMax;

        var result = new double[n, m];
        for (var i = 0; i < n; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var j = 0; j < m; j++)
            {
                var sum = 0d;
                for (var r = 0; r < k; r++)
                {
                    if (s[r] > tol)
                    {
                        sum += (vt[r, i] / s[r]) * u[j, r];
                    }
                }

                result[i, j] = sum;
            }
        }

        var scale = Math.Max(1d, NumericsHelpers.MaxAbs(result));
        var mat = NumericsHelpers.MatrixFromDoubles(result, span, useFloat64, zeroSnapTol: 1e-12 * scale);
        var unit = UnitArithmetic.CombinePower(matrix.Unit, exponentUnit: null, exponentValue: -1m, span);
        return NumericsHelpers.AttachUnit(mat, unit, 1m, span);
    }

    /// <summary>
    /// Computes the numerical rank of a real matrix as the count of singular values exceeding
    /// <c>max(m, n) * eps * sigma_max</c>. Always returns a dimensionless <see cref="IntegerValue"/>.
    /// </summary>
    /// <param name="arg">The input real matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>The dimensionless integer rank.</returns>
    public static CalcValue Rank(
        CalcValue arg,
        SourceSpan span,
        CancellationToken cancellation = default)
    {
        var a = NumericsHelpers.RequireRealMatrix(arg, "rank", span, out var matrix);
        var (_, s, _) = ComputeSvd(a, cancellation);
        if (s.Length == 0 || s[0] == 0d)
        {
            return new IntegerValue(0);
        }

        var tol = Math.Max(matrix.Rows, matrix.Cols) * NumericsHelpers.MachineEpsilon * s[0];
        var count = 0L;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] > tol)
            {
                count++;
            }
        }

        return new IntegerValue(count);
    }

    /// <summary>
    /// Computes the 2-norm condition number <c>sigma_max / sigma_min</c> of a real matrix.
    /// Dimensionless. Raises <see cref="ErrorKind.SingularMatrix"/> when the matrix is
    /// rank-deficient (<c>sigma_min &lt;= max(m, n) * eps * sigma_max</c>).
    /// </summary>
    /// <param name="arg">The input real matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="cancellation">Cancellation token for <c>--timeout</c>.</param>
    /// <returns>The dimensionless condition number.</returns>
    public static CalcValue Cond(
        CalcValue arg,
        SourceSpan span,
        bool useFloat64 = false,
        CancellationToken cancellation = default)
    {
        var a = NumericsHelpers.RequireRealMatrix(arg, "cond", span, out var matrix);
        var (_, s, _) = ComputeSvd(a, cancellation);
        var sigmaMax = s.Length > 0 ? s[0] : 0d;
        var sigmaMin = s.Length > 0 ? s[^1] : 0d;
        var tol = Math.Max(matrix.Rows, matrix.Cols) * NumericsHelpers.MachineEpsilon * sigmaMax;

        if (sigmaMax == 0d || sigmaMin <= tol)
        {
            throw new CalcError(
                ErrorKind.SingularMatrix, span,
                "cond is undefined (infinite) for a singular or rank-deficient matrix",
                hint: "check rank M or svd M to inspect singular values");
        }

        return NumericsHelpers.FromDouble(sigmaMax / sigmaMin, span, useFloat64, isFloat: true, tightenIntegral: true);
    }

    // -------------------------------------------------------------------------
    // Internal SVD kernel: One-Sided Hestenes-Jacobi SVD
    // -------------------------------------------------------------------------

    /// <summary>
    /// Computes thin SVD <c>A = U * diag(S) * Vt</c> where <c>U</c> is <c>m×k</c>,
    /// <c>S</c> is length <c>k = min(m, n)</c> descending, and <c>Vt</c> is <c>k×n</c>.
    /// </summary>
    internal static (double[,] U, double[] S, double[,] Vt) ComputeSvd(
        double[,] a, CancellationToken cancellation = default)
    {
        var m = a.GetLength(0);
        var n = a.GetLength(1);

        if (m < n)
        {
            // Compute SVD of A^T (n x m with rows >= cols), then swap U and V^T:
            // A^T = U' S V'^T  =>  A = V' S U'^T
            var at = new double[n, m];
            for (var r = 0; r < m; r++)
            {
                for (var c = 0; c < n; c++)
                {
                    at[c, r] = a[r, c];
                }
            }

            var (uPrime, sPrime, vtPrime) = ComputeSvdTall(at, cancellation);
            // V' = (Vt')^T is m x m; U'^T is m x n
            var uOut = new double[m, m];
            for (var r = 0; r < m; r++)
            {
                for (var c = 0; c < m; c++)
                {
                    uOut[r, c] = vtPrime[c, r];
                }
            }

            var vtOut = new double[m, n];
            for (var r = 0; r < m; r++)
            {
                for (var c = 0; c < n; c++)
                {
                    vtOut[r, c] = uPrime[c, r];
                }
            }

            return (uOut, sPrime, vtOut);
        }

        return ComputeSvdTall(a, cancellation);
    }

    private static (double[,] U, double[] S, double[,] Vt) ComputeSvdTall(
        double[,] a, CancellationToken cancellation)
    {
        var m = a.GetLength(0);
        var n = a.GetLength(1);
        var maxAbs = NumericsHelpers.MaxAbs(a);

        if (maxAbs == 0d)
        {
            var uZero = new double[m, n];
            var vtZero = new double[n, n];
            for (var i = 0; i < n; i++)
            {
                uZero[i, i] = 1d;
                vtZero[i, i] = 1d;
            }

            return (uZero, new double[n], vtZero);
        }

        // Work on scaled copy B = A / maxAbs to prevent intermediate overflow/underflow.
        var b = new double[m, n];
        for (var r = 0; r < m; r++)
        {
            for (var c = 0; c < n; c++)
            {
                b[r, c] = a[r, c] / maxAbs;
            }
        }

        var v = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            v[i, i] = 1d;
        }

        const int maxSweeps = 100;
        for (var sweep = 0; sweep < maxSweeps; sweep++)
        {
            cancellation.ThrowIfCancellationRequested();
            var converged = true;

            for (var p = 0; p < n - 1; p++)
            {
                for (var q = p + 1; q < n; q++)
                {
                    var alpha = 0d;
                    var beta = 0d;
                    var gamma = 0d;
                    for (var i = 0; i < m; i++)
                    {
                        var bp = b[i, p];
                        var bq = b[i, q];
                        alpha += bp * bp;
                        beta += bq * bq;
                        gamma += bp * bq;
                    }

                    var denom = Math.Sqrt(alpha * beta);
                    if (denom == 0d || Math.Abs(gamma) <= 1e-15 * denom)
                    {
                        continue;
                    }

                    converged = false;
                    var zeta = (beta - alpha) / (2d * gamma);
                    var t = zeta >= 0d
                        ? 1d / (zeta + Math.Sqrt(1d + (zeta * zeta)))
                        : -1d / (-zeta + Math.Sqrt(1d + (zeta * zeta)));
                    var cos = 1d / Math.Sqrt(1d + (t * t));
                    var sin = t * cos;

                    for (var i = 0; i < m; i++)
                    {
                        var bp = b[i, p];
                        var bq = b[i, q];
                        b[i, p] = (cos * bp) - (sin * bq);
                        b[i, q] = (sin * bp) + (cos * bq);
                    }

                    for (var i = 0; i < n; i++)
                    {
                        var vp = v[i, p];
                        var vq = v[i, q];
                        v[i, p] = (cos * vp) - (sin * vq);
                        v[i, q] = (sin * vp) + (cos * vq);
                    }
                }
            }

            if (converged)
            {
                break;
            }
        }

        var norms = new double[n];
        var order = new int[n];
        for (var j = 0; j < n; j++)
        {
            var sumSq = 0d;
            for (var i = 0; i < m; i++)
            {
                sumSq += b[i, j] * b[i, j];
            }

            norms[j] = Math.Sqrt(sumSq);
            order[j] = j;
        }

        Array.Sort(order, (i, j) => norms[j].CompareTo(norms[i]));

        var s = new double[n];
        var u = new double[m, n];
        var vt = new double[n, n];
        var validCols = 0;

        for (var idx = 0; idx < n; idx++)
        {
            var src = order[idx];
            var colNorm = norms[src];
            s[idx] = colNorm * maxAbs;

            for (var r = 0; r < n; r++)
            {
                vt[idx, r] = v[r, src];
            }

            if (colNorm > 1e-14)
            {
                for (var r = 0; r < m; r++)
                {
                    u[r, idx] = b[r, src] / colNorm;
                }

                validCols++;
            }
        }

        // Complete orthonormal columns of U for any zero/near-zero singular values via Modified Gram-Schmidt
        if (validCols < n)
        {
            var candidate = new double[m];
            var basisIdx = 0;
            for (var col = validCols; col < n; col++)
            {
                while (basisIdx < m)
                {
                    Array.Clear(candidate);
                    candidate[basisIdx++] = 1d;

                    // Twice-orthogonalized Modified Gram-Schmidt for full numerical orthogonality
                    for (var pass = 0; pass < 2; pass++)
                    {
                        for (var prev = 0; prev < col; prev++)
                        {
                            var dot = 0d;
                            for (var r = 0; r < m; r++)
                            {
                                dot += u[r, prev] * candidate[r];
                            }

                            for (var r = 0; r < m; r++)
                            {
                                candidate[r] -= dot * u[r, prev];
                            }
                        }
                    }

                    var normSq = 0d;
                    for (var r = 0; r < m; r++)
                    {
                        normSq += candidate[r] * candidate[r];
                    }

                    var cNorm = Math.Sqrt(normSq);
                    if (cNorm > 1e-7)
                    {
                        for (var r = 0; r < m; r++)
                        {
                            u[r, col] = candidate[r] / cNorm;
                        }

                        break;
                    }
                }
            }
        }

        return (u, s, vt);
    }

    // -------------------------------------------------------------------------
    // Internal Eigenvalue/Eigenvector Solvers
    // -------------------------------------------------------------------------

    private static (Complex[] Values, Complex[,]? Vectors) ComputeEigen(
        double[,] a, bool computeVectors, SourceSpan span, CancellationToken cancellation)
    {
        var n = a.GetLength(0);
        if (n == 1)
        {
            var val = new[] { new Complex(a[0, 0], 0d) };
            Complex[,]? vec = computeVectors ? new[,] { { Complex.One } } : null;
            return (val, vec);
        }

        if (IsSymmetric(a))
        {
            return ComputeSymmetricJacobi(a, computeVectors, cancellation);
        }

        return ComputeGeneralRealEigen(a, computeVectors, span, cancellation);
    }

    private static bool IsSymmetric(double[,] a)
    {
        var n = a.GetLength(0);
        var tol = 1e-12 * Math.Max(1d, NumericsHelpers.MaxAbs(a));
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                if (Math.Abs(a[i, j] - a[j, i]) > tol)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static (Complex[] Values, Complex[,]? Vectors) ComputeSymmetricJacobi(
        double[,] source, bool computeVectors, CancellationToken cancellation)
    {
        var n = source.GetLength(0);
        var a = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            a[i, i] = source[i, i];
            for (var j = i + 1; j < n; j++)
            {
                var avg = 0.5d * (source[i, j] + source[j, i]);
                a[i, j] = avg;
                a[j, i] = avg;
            }
        }

        var v = computeVectors ? new double[n, n] : null;
        if (v is not null)
        {
            for (var i = 0; i < n; i++)
            {
                v[i, i] = 1d;
            }
        }

        var normA = 0d;
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                normA += a[i, j] * a[i, j];
            }
        }

        normA = Math.Sqrt(normA);
        if (normA > 0d)
        {
            const int maxSweeps = 100;
            for (var sweep = 0; sweep < maxSweeps; sweep++)
            {
                cancellation.ThrowIfCancellationRequested();

                var offNormSq = 0d;
                for (var i = 0; i < n - 1; i++)
                {
                    for (var j = i + 1; j < n; j++)
                    {
                        offNormSq += a[i, j] * a[i, j];
                    }
                }

                if (Math.Sqrt(2d * offNormSq) <= 1e-15 * normA)
                {
                    break;
                }

                for (var p = 0; p < n - 1; p++)
                {
                    for (var q = p + 1; q < n; q++)
                    {
                        var apq = a[p, q];
                        if (Math.Abs(apq) <= 1e-16 * normA)
                        {
                            continue;
                        }

                        var app = a[p, p];
                        var aqq = a[q, q];
                        var tau = (aqq - app) / (2d * apq);
                        var t = tau >= 0d
                            ? 1d / (tau + Math.Sqrt(1d + (tau * tau)))
                            : -1d / (-tau + Math.Sqrt(1d + (tau * tau)));
                        var cos = 1d / Math.Sqrt(1d + (t * t));
                        var sin = t * cos;

                        a[p, p] = app - (t * apq);
                        a[q, q] = aqq + (t * apq);
                        a[p, q] = 0d;
                        a[q, p] = 0d;

                        for (var r = 0; r < n; r++)
                        {
                            if (r == p || r == q)
                            {
                                continue;
                            }

                            var arp = a[r, p];
                            var arq = a[r, q];
                            var newRp = (cos * arp) - (sin * arq);
                            var newRq = (sin * arp) + (cos * arq);
                            a[r, p] = newRp;
                            a[p, r] = newRp;
                            a[r, q] = newRq;
                            a[q, r] = newRq;
                        }

                        if (v is not null)
                        {
                            for (var r = 0; r < n; r++)
                            {
                                var vrp = v[r, p];
                                var vrq = v[r, q];
                                v[r, p] = (cos * vrp) - (sin * vrq);
                                v[r, q] = (sin * vrp) + (cos * vrq);
                            }
                        }
                    }
                }
            }
        }

        var order = Enumerable.Range(0, n).ToArray();
        Array.Sort(order, (i, j) => a[j, j].CompareTo(a[i, i]));

        var values = new Complex[n];
        var vectors = computeVectors ? new Complex[n, n] : null;
        for (var col = 0; col < n; col++)
        {
            var src = order[col];
            values[col] = new Complex(a[src, src], 0d);

            if (vectors is not null && v is not null)
            {
                // Canonical sign: make the largest-magnitude entry positive.
                var sign = 1d;
                var maxMag = 0d;
                for (var r = 0; r < n; r++)
                {
                    var abs = Math.Abs(v[r, src]);
                    if (abs > maxMag)
                    {
                        maxMag = abs;
                        sign = v[r, src] < 0d ? -1d : 1d;
                    }
                }

                for (var r = 0; r < n; r++)
                {
                    vectors[r, col] = new Complex(sign * v[r, src], 0d);
                }
            }
        }

        return (values, vectors);
    }

    // Householder reduction to Upper Hessenberg form + Francis implicit double-shift QR
    // to Real Schur form (EISPACK orthes/hqr2), followed by exact complex triangular
    // back-substitution on the Real Schur form when eigenvectors are requested.
    private static (Complex[] Values, Complex[,]? Vectors) ComputeGeneralRealEigen(
        double[,] source, bool computeVectors, SourceSpan span, CancellationToken cancellation)
    {
        var n = source.GetLength(0);
        var h = (double[,])source.Clone();
        var q = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            q[i, i] = 1d;
        }

        // Step 1: Householder reduction to Upper Hessenberg form: H = Q^T * A * Q
        var ort = new double[n];
        for (var m = 1; m <= n - 2; m++)
        {
            cancellation.ThrowIfCancellationRequested();
            var scale = 0d;
            for (var i = m; i < n; i++)
            {
                scale += Math.Abs(h[i, m - 1]);
            }

            if (scale == 0d)
            {
                continue;
            }

            var hh = 0d;
            for (var i = n - 1; i >= m; i--)
            {
                ort[i] = h[i, m - 1] / scale;
                hh += ort[i] * ort[i];
            }

            var g = Math.Sqrt(hh);
            if (ort[m] > 0d)
            {
                g = -g;
            }

            hh -= ort[m] * g;
            ort[m] -= g;

            // Left Householder similarity on H[m..n, m..n]
            for (var j = m; j < n; j++)
            {
                var f = 0d;
                for (var i = n - 1; i >= m; i--)
                {
                    f += ort[i] * h[i, j];
                }

                f /= hh;
                for (var i = m; i < n; i++)
                {
                    h[i, j] -= f * ort[i];
                }
            }

            // Right Householder similarity on H[0..n, m..n]
            for (var i = 0; i < n; i++)
            {
                var f = 0d;
                for (var j = n - 1; j >= m; j--)
                {
                    f += ort[j] * h[i, j];
                }

                f /= hh;
                for (var j = m; j < n; j++)
                {
                    h[i, j] -= f * ort[j];
                }
            }

            // Accumulate Q <- Q * (I - ort * ort^T / hh)
            if (computeVectors)
            {
                for (var i = 0; i < n; i++)
                {
                    var f = 0d;
                    for (var j = n - 1; j >= m; j--)
                    {
                        f += ort[j] * q[i, j];
                    }

                    f /= hh;
                    for (var j = m; j < n; j++)
                    {
                        q[i, j] -= f * ort[j];
                    }
                }
            }

            h[m, m - 1] = scale * g;
            for (var i = m + 1; i < n; i++)
            {
                h[i, m - 1] = 0d;
            }
        }

        // Step 2: Francis implicit double-shift QR to Real Schur form T = Z^T * H * Z
        var d = new double[n];
        var e = new double[n];
        var eps = NumericsHelpers.MachineEpsilon;

        var norm = 0d;
        for (var i = 0; i < n; i++)
        {
            for (var j = Math.Max(i - 1, 0); j < n; j++)
            {
                norm += Math.Abs(h[i, j]);
            }
        }

        var nn = n - 1;
        var exshift = 0d;
        var p = 0d;
        var qq = 0d;
        var r = 0d;
        var s = 0d;
        var z = 0d;
        var iter = 0;
        var totalIter = 0;
        var maxTotalIter = Math.Max(300, 60 * n);

        while (nn >= 0)
        {
            cancellation.ThrowIfCancellationRequested();

            // Locate single small sub-diagonal element
            var l = nn;
            while (l > 0)
            {
                s = Math.Abs(h[l - 1, l - 1]) + Math.Abs(h[l, l]);
                if (s == 0d)
                {
                    s = norm;
                }

                if (Math.Abs(h[l, l - 1]) < eps * s)
                {
                    h[l, l - 1] = 0d;
                    break;
                }

                l--;
            }

            if (l == nn)
            {
                // One real eigenvalue converged
                h[nn, nn] += exshift;
                d[nn] = h[nn, nn];
                e[nn] = 0d;
                nn--;
                iter = 0;
            }
            else if (l == nn - 1)
            {
                // Two eigenvalues (1x1 + 1x1 real or 2x2 complex conjugate pair) converged
                var w = h[nn, nn - 1] * h[nn - 1, nn];
                p = 0.5d * (h[nn - 1, nn - 1] - h[nn, nn]);
                qq = (p * p) + w;
                z = Math.Sqrt(Math.Abs(qq));
                h[nn, nn] += exshift;
                h[nn - 1, nn - 1] += exshift;
                var x = h[nn, nn];

                if (qq >= 0d)
                {
                    // Real pair: reduce 2x2 block to upper triangular form
                    z = p >= 0d ? p + z : p - z;
                    d[nn - 1] = x + z;
                    d[nn] = z != 0d ? x - (w / z) : d[nn - 1];
                    e[nn - 1] = 0d;
                    e[nn] = 0d;

                    x = h[nn, nn - 1];
                    s = Math.Abs(x) + Math.Abs(z);
                    p = x / s;
                    qq = z / s;
                    r = Math.Sqrt((p * p) + (qq * qq));
                    p /= r;
                    qq /= r;

                    // Row modification
                    for (var j = nn - 1; j < n; j++)
                    {
                        z = h[nn - 1, j];
                        h[nn - 1, j] = (qq * z) + (p * h[nn, j]);
                        h[nn, j] = (qq * h[nn, j]) - (p * z);
                    }

                    // Column modification
                    for (var i = 0; i <= nn; i++)
                    {
                        z = h[i, nn - 1];
                        h[i, nn - 1] = (qq * z) + (p * h[i, nn]);
                        h[i, nn] = (qq * h[i, nn]) - (p * z);
                    }

                    h[nn, nn - 1] = 0d;

                    // Accumulate orthogonal transform in Q
                    if (computeVectors)
                    {
                        for (var i = 0; i < n; i++)
                        {
                            z = q[i, nn - 1];
                            q[i, nn - 1] = (qq * z) + (p * q[i, nn]);
                            q[i, nn] = (qq * q[i, nn]) - (p * z);
                        }
                    }
                }
                else
                {
                    // Complex conjugate pair
                    d[nn - 1] = x + p;
                    d[nn] = x + p;
                    e[nn - 1] = z;
                    e[nn] = -z;
                }

                nn -= 2;
                iter = 0;
            }
            else
            {
                // Form shift
                var x = h[nn, nn];
                var y = 0d;
                var w = 0d;
                if (l < nn)
                {
                    y = h[nn - 1, nn - 1];
                    w = h[nn, nn - 1] * h[nn - 1, nn];
                }

                // Exceptional Wilkinson shifts to break stagnation/symmetry cycles
                if (iter == 10)
                {
                    exshift += x;
                    for (var i = 0; i <= nn; i++)
                    {
                        h[i, i] -= x;
                    }

                    s = Math.Abs(h[nn, nn - 1]) + Math.Abs(h[nn - 1, nn - 2]);
                    x = y = 0.75d * s;
                    w = -0.4375d * s * s;
                }

                if (iter == 30)
                {
                    s = (y - x) * 0.5d;
                    s = (s * s) + w;
                    if (s > 0d)
                    {
                        s = Math.Sqrt(s);
                        if (y < x)
                        {
                            s = -s;
                        }

                        s = x - (w / (((y - x) * 0.5d) + s));
                        for (var i = 0; i <= nn; i++)
                        {
                            h[i, i] -= s;
                        }

                        exshift += s;
                        x = y = w = 0.964d;
                    }
                }

                iter++;
                totalIter++;
                if (totalIter > maxTotalIter)
                {
                    throw new CalcError(
                        ErrorKind.Runtime, span,
                        "eigenvalue QR iteration did not converge within the maximum iteration limit");
                }

                // Look for two consecutive small sub-diagonal elements
                var m = nn - 2;
                while (m >= l)
                {
                    z = h[m, m];
                    r = x - z;
                    s = y - z;
                    p = (((r * s) - w) / h[m + 1, m]) + h[m, m + 1];
                    qq = h[m + 1, m + 1] - z - r - s;
                    r = h[m + 2, m + 1];
                    s = Math.Abs(p) + Math.Abs(qq) + Math.Abs(r);
                    p /= s;
                    qq /= s;
                    r /= s;
                    if (m == l)
                    {
                        break;
                    }

                    if (Math.Abs(h[m, m - 1]) * (Math.Abs(qq) + Math.Abs(r))
                        < eps * (Math.Abs(p) * (Math.Abs(h[m - 1, m - 1]) + Math.Abs(z) + Math.Abs(h[m + 1, m + 1]))))
                    {
                        break;
                    }

                    m--;
                }

                for (var i = m + 2; i <= nn; i++)
                {
                    h[i, i - 2] = 0d;
                    if (i > m + 2)
                    {
                        h[i, i - 3] = 0d;
                    }
                }

                // Double QR step involving rows l..nn and columns m..nn
                for (var k = m; k <= nn - 1; k++)
                {
                    var notLast = k != nn - 1;
                    if (k != m)
                    {
                        p = h[k, k - 1];
                        qq = h[k + 1, k - 1];
                        r = notLast ? h[k + 2, k - 1] : 0d;
                        x = Math.Abs(p) + Math.Abs(qq) + Math.Abs(r);
                        if (x == 0d)
                        {
                            continue;
                        }

                        p /= x;
                        qq /= x;
                        r /= x;
                    }

                    s = Math.Sqrt((p * p) + (qq * qq) + (r * r));
                    if (p < 0d)
                    {
                        s = -s;
                    }

                    if (s != 0d)
                    {
                        if (k != m)
                        {
                            h[k, k - 1] = -s * x;
                        }
                        else if (l != m)
                        {
                            h[k, k - 1] = -h[k, k - 1];
                        }

                        p += s;
                        x = p / s;
                        y = qq / s;
                        z = r / s;
                        qq /= p;
                        r /= p;

                        // Row modification
                        for (var j = k; j < n; j++)
                        {
                            p = h[k, j] + (qq * h[k + 1, j]);
                            if (notLast)
                            {
                                p += r * h[k + 2, j];
                                h[k + 2, j] -= p * z;
                            }

                            h[k, j] -= p * x;
                            h[k + 1, j] -= p * y;
                        }

                        // Column modification
                        var rowLimit = Math.Min(nn, k + 3);
                        for (var i = 0; i <= rowLimit; i++)
                        {
                            p = (x * h[i, k]) + (y * h[i, k + 1]);
                            if (notLast)
                            {
                                p += z * h[i, k + 2];
                                h[i, k + 2] -= p * r;
                            }

                            h[i, k] -= p;
                            h[i, k + 1] -= p * qq;
                        }

                        // Accumulate orthogonal similarity in Q
                        if (computeVectors)
                        {
                            for (var i = 0; i < n; i++)
                            {
                                p = (x * q[i, k]) + (y * q[i, k + 1]);
                                if (notLast)
                                {
                                    p += z * q[i, k + 2];
                                    q[i, k + 2] -= p * r;
                                }

                                q[i, k] -= p;
                                q[i, k + 1] -= p * qq;
                            }
                        }
                    }
                }
            }
        }

        // Step 3: Extract eigenvalues and (optionally) eigenvectors via Real Schur back-substitution
        var rawValues = new Complex[n];
        for (var i = 0; i < n; i++)
        {
            rawValues[i] = new Complex(d[i], e[i]);
        }

        Complex[,]? rawVectors = null;
        if (computeVectors)
        {
            rawVectors = ExtractSchurEigenvectors(h, q, d, e, norm);
        }

        // Sort deterministically: descending |lambda|, then descending Re, then descending Im
        var order = Enumerable.Range(0, n).ToArray();
        Array.Sort(order, (i, j) =>
        {
            var magCmp = Complex.Abs(rawValues[j]).CompareTo(Complex.Abs(rawValues[i]));
            if (Math.Abs(Complex.Abs(rawValues[j]) - Complex.Abs(rawValues[i])) > 1e-12 * Math.Max(1d, norm))
            {
                return magCmp;
            }

            var reCmp = rawValues[j].Real.CompareTo(rawValues[i].Real);
            if (Math.Abs(rawValues[j].Real - rawValues[i].Real) > 1e-12 * Math.Max(1d, norm))
            {
                return reCmp;
            }

            return rawValues[j].Imaginary.CompareTo(rawValues[i].Imaginary);
        });

        var sortedValues = new Complex[n];
        var sortedVectors = computeVectors ? new Complex[n, n] : null;
        for (var col = 0; col < n; col++)
        {
            var src = order[col];
            sortedValues[col] = rawValues[src];
            if (sortedVectors is not null && rawVectors is not null)
            {
                for (var row = 0; row < n; row++)
                {
                    sortedVectors[row, col] = rawVectors[row, src];
                }
            }
        }

        return (sortedValues, sortedVectors);
    }

    private static Complex[,] ExtractSchurEigenvectors(
        double[,] t, double[,] q, double[] d, double[] e, double norm)
    {
        var n = d.Length;
        var vectors = new Complex[n, n];
        var epsNorm = Math.Max(1e-30, NumericsHelpers.MachineEpsilon * Math.Max(1d, norm));

        var col = n - 1;
        while (col >= 0)
        {
            if (e[col] == 0d)
            {
                // Real eigenvalue at 1x1 block [col, col]
                var lambda = d[col];
                var y = new double[n];
                y[col] = 1d;

                var k = col - 1;
                while (k >= 0)
                {
                    if (k > 0 && e[k] < 0d)
                    {
                        // 2x2 Schur block occupying rows [k-1, k]
                        var r0 = 0d;
                        var r1 = 0d;
                        for (var j = k + 1; j <= col; j++)
                        {
                            r0 += t[k - 1, j] * y[j];
                            r1 += t[k, j] * y[j];
                        }

                        var a00 = t[k - 1, k - 1] - lambda;
                        var a01 = t[k - 1, k];
                        var a10 = t[k, k - 1];
                        var a11 = t[k, k] - lambda;
                        var det = (a00 * a11) - (a01 * a10);
                        if (Math.Abs(det) < epsNorm * epsNorm)
                        {
                            det = det >= 0d ? epsNorm * epsNorm : -epsNorm * epsNorm;
                        }

                        y[k - 1] = ((-r0 * a11) + (r1 * a01)) / det;
                        y[k] = ((-a00 * r1) + (a10 * r0)) / det;
                        k -= 2;
                    }
                    else
                    {
                        // 1x1 Schur block at row k
                        var rhs = 0d;
                        for (var j = k + 1; j <= col; j++)
                        {
                            rhs += t[k, j] * y[j];
                        }

                        var diag = t[k, k] - lambda;
                        if (Math.Abs(diag) < epsNorm)
                        {
                            diag = diag >= 0d ? epsNorm : -epsNorm;
                        }

                        y[k] = -rhs / diag;
                        k--;
                    }
                }

                // Back-transform v = Q * y and normalize
                var v = new double[n];
                var vNormSq = 0d;
                for (var i = 0; i < n; i++)
                {
                    var sum = 0d;
                    for (var j = 0; j <= col; j++)
                    {
                        sum += q[i, j] * y[j];
                    }

                    v[i] = sum;
                    vNormSq += sum * sum;
                }

                var vNorm = Math.Sqrt(vNormSq);
                if (vNorm > 0d)
                {
                    for (var i = 0; i < n; i++)
                    {
                        vectors[i, col] = new Complex(v[i] / vNorm, 0d);
                    }
                }

                col--;
            }
            else
            {
                // Complex conjugate pair at 2x2 Schur block [col-1, col]
                // d[col-1] + i*e[col-1] with e[col-1] > 0, and conjugate at col with e[col] < 0
                var lambda = new Complex(d[col - 1], e[col - 1]);
                var y = new Complex[n];

                if (Math.Abs(t[col - 1, col]) >= Math.Abs(t[col, col - 1]))
                {
                    y[col - 1] = Complex.One;
                    y[col] = (lambda - t[col - 1, col - 1]) / t[col - 1, col];
                }
                else
                {
                    y[col] = Complex.One;
                    y[col - 1] = (lambda - t[col, col]) / t[col, col - 1];
                }

                var k = col - 2;
                while (k >= 0)
                {
                    if (k > 0 && e[k] < 0d)
                    {
                        // 2x2 Schur block at [k-1, k]
                        var r0 = Complex.Zero;
                        var r1 = Complex.Zero;
                        for (var j = k + 1; j <= col; j++)
                        {
                            r0 += t[k - 1, j] * y[j];
                            r1 += t[k, j] * y[j];
                        }

                        var a00 = t[k - 1, k - 1] - lambda;
                        var a01 = new Complex(t[k - 1, k], 0d);
                        var a10 = new Complex(t[k, k - 1], 0d);
                        var a11 = t[k, k] - lambda;
                        var det = (a00 * a11) - (a01 * a10);
                        if (Complex.Abs(det) < epsNorm * epsNorm)
                        {
                            det = new Complex(epsNorm * epsNorm, 0d);
                        }

                        y[k - 1] = ((-r0 * a11) + (r1 * a01)) / det;
                        y[k] = ((-a00 * r1) + (a10 * r0)) / det;
                        k -= 2;
                    }
                    else
                    {
                        // 1x1 Schur block at k
                        var rhs = Complex.Zero;
                        for (var j = k + 1; j <= col; j++)
                        {
                            rhs += t[k, j] * y[j];
                        }

                        var diag = t[k, k] - lambda;
                        if (Complex.Abs(diag) < epsNorm)
                        {
                            diag = new Complex(epsNorm, 0d);
                        }

                        y[k] = -rhs / diag;
                        k--;
                    }
                }

                // Back-transform v+ = Q * y, normalize, and set v- = conj(v+)
                var v = new Complex[n];
                var vNormSq = 0d;
                for (var i = 0; i < n; i++)
                {
                    var sum = Complex.Zero;
                    for (var j = 0; j <= col; j++)
                    {
                        sum += q[i, j] * y[j];
                    }

                    v[i] = sum;
                    var mag = Complex.Abs(sum);
                    vNormSq += mag * mag;
                }

                var vNorm = Math.Sqrt(vNormSq);
                if (vNorm > 0d)
                {
                    for (var i = 0; i < n; i++)
                    {
                        var vi = v[i] / vNorm;
                        vectors[i, col - 1] = vi;
                        vectors[i, col] = Complex.Conjugate(vi);
                    }
                }

                col -= 2;
            }
        }

        return vectors;
    }
}
