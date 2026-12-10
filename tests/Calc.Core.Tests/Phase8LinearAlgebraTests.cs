using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Tests;

/// <summary>
/// Unit tests for Phase 8 linear algebra slices (P8-001 through P8-005):
/// matrix utilities, QR/Cholesky/least-squares, eigenvalues/eigenvectors,
/// SVD/pinv/rank/cond, and complex matrix algebra.
/// </summary>
public sealed class Phase8LinearAlgebraTests
{
    private sealed record EvalOutcome(CalcValue? Value, CalcError? Error);

    private static EvalOutcome Eval(string source, bool float64 = false)
    {
        try
        {
            var units = new UnitRegistry();
            var tokens = new Lexer(source).Tokenize();
            var program = new Parser(tokens, units).ParseProgram();
            var values = new Evaluator(units).WithFloat64(float64).EvaluateProgram(program);
            return new EvalOutcome(values.Length > 0 ? values[^1] : null, null);
        }
        catch (CalcError err)
        {
            return new EvalOutcome(null, err);
        }
    }

    private static double AsDouble(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue { Binary64Value: { } b } => b,
        ScalarValue s => (double)s.Value,
        ComplexValue { Binary64Real: { } re, Binary64Imaginary: { } im } when Math.Abs(im) < 1e-12 => re,
        ComplexValue c when Math.Abs((double)c.Imaginary) < 1e-12 => (double)c.Real,
        _ => throw new InvalidOperationException($"Expected real numeric value, got {value}"),
    };

    private static System.Numerics.Complex AsComplex(CalcValue value) => value switch
    {
        IntegerValue i => new System.Numerics.Complex(i.Value, 0),
        ScalarValue { Binary64Value: { } b } => new System.Numerics.Complex(b, 0),
        ScalarValue s => new System.Numerics.Complex((double)s.Value, 0),
        ComplexValue { Binary64Real: { } re, Binary64Imaginary: { } im } => new System.Numerics.Complex(re, im),
        ComplexValue c => new System.Numerics.Complex((double)c.Real, (double)c.Imaginary),
        _ => throw new InvalidOperationException($"Expected numeric value, got {value}"),
    };

    private static void AssertMatrixClose(MatrixValue expected, MatrixValue actual, double tol = 1e-9)
    {
        Assert.Equal(expected.Rows, actual.Rows);
        Assert.Equal(expected.Cols, actual.Cols);
        for (var r = 0; r < expected.Rows; r++)
        {
            for (var c = 0; c < expected.Cols; c++)
            {
                var diff = System.Numerics.Complex.Abs(AsComplex(expected.At(r, c)) - AsComplex(actual.At(r, c)));
                Assert.True(diff <= tol, $"Mismatch at [{r},{c}]: expected {expected.At(r, c)}, got {actual.At(r, c)} (diff={diff})");
            }
        }
    }

    private static void AssertVectorClose(VectorValue expected, VectorValue actual, double tol = 1e-9)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            var diff = System.Numerics.Complex.Abs(AsComplex(expected.ElementAt(i)) - AsComplex(actual.ElementAt(i)));
            Assert.True(diff <= tol, $"Mismatch at [{i}]: expected {expected.ElementAt(i)}, got {actual.ElementAt(i)} (diff={diff})");
        }
    }

    // -------------------------------------------------------------------------
    // P8-001: Matrix Utilities & Slicing
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Trace_SquareRealAndComplex_ComputesDiagonalSumAndPreservesUnit(bool float64)
    {
        var real = Eval("trace [1, 2, 3; 4, 5, 6; 7, 8, 9]", float64);
        Assert.Null(real.Error);
        Assert.Equal(15d, AsDouble(real.Value!), 12);

        var withUnit = Eval("trace ([1, 2; 3, 4] m)", float64);
        Assert.Null(withUnit.Error);
        Assert.Equal(5d, AsDouble(withUnit.Value!), 12);
        Assert.Equal("m", withUnit.Value!.Unit?.DisplayName);

        var complex = Eval("trace [1+2i, 3; 4, 5-6i]", float64);
        Assert.Null(complex.Error);
        var z = AsComplex(complex.Value!);
        Assert.Equal(6d, z.Real, 12);
        Assert.Equal(-4d, z.Imaginary, 12);
    }

    [Fact]
    public void Trace_NonSquare_RaisesDimensionMismatch()
    {
        var res = Eval("trace [1, 2, 3; 4, 5, 6]");
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.DimensionMismatch, res.Error.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Diag_VectorToMatrixAndMatrixToVector_PreservesUnit(bool float64)
    {
        var fromVec = Eval("diag ([2, 5, 8] m)", float64);
        Assert.Null(fromVec.Error);
        var mat = Assert.IsType<MatrixValue>(fromVec.Value);
        Assert.Equal(3, mat.Rows);
        Assert.Equal(3, mat.Cols);
        Assert.Equal("m", mat.Unit?.DisplayName);
        Assert.Equal(2d, AsDouble(mat.At(0, 0)), 12);
        Assert.Equal(0d, AsDouble(mat.At(0, 1)), 12);
        Assert.Equal(5d, AsDouble(mat.At(1, 1)), 12);
        Assert.Equal(8d, AsDouble(mat.At(2, 2)), 12);

        var fromRect = Eval("diag ([1, 2, 3; 4, 5, 6] s)", float64);
        Assert.Null(fromRect.Error);
        var vec = Assert.IsType<VectorValue>(fromRect.Value);
        Assert.Equal(2, vec.Length);
        Assert.Equal("s", vec.Unit?.DisplayName);
        Assert.Equal(1d, AsDouble(vec.ElementAt(0)), 12);
        Assert.Equal(5d, AsDouble(vec.ElementAt(1)), 12);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Outer_Vectors_ComputesOuterProductAndMultipliesUnits(bool float64)
    {
        var res = Eval("outer ([1, 2] N) ([3, 4, 5] m)", float64);
        Assert.Null(res.Error);
        var mat = Assert.IsType<MatrixValue>(res.Value);
        Assert.Equal(2, mat.Rows);
        Assert.Equal(3, mat.Cols);
        Assert.Equal(3d, AsDouble(mat.At(0, 0)), 12);
        Assert.Equal(4d, AsDouble(mat.At(0, 1)), 12);
        Assert.Equal(10d, AsDouble(mat.At(1, 2)), 12);
        Assert.NotNull(mat.Unit);
        // N*m normalizes to J
        Assert.Equal("J", mat.Unit?.DisplayName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HstackAndVstack_MatricesAndVectors_ReconcileCompatibleUnits(bool float64)
    {
        var h = Eval("hstack ([1, 2; 3, 4] m) ([500; 600] cm)", float64);
        Assert.Null(h.Error);
        var hm = Assert.IsType<MatrixValue>(h.Value);
        Assert.Equal(2, hm.Rows);
        Assert.Equal(3, hm.Cols);
        Assert.Equal("m", hm.Unit?.DisplayName);
        Assert.Equal(5d, AsDouble(hm.At(0, 2)), 12);
        Assert.Equal(6d, AsDouble(hm.At(1, 2)), 12);

        var hv = Eval("hstack [1, 2; 3, 4] [5, 6]", float64);
        Assert.Null(hv.Error);
        var hvm = Assert.IsType<MatrixValue>(hv.Value);
        Assert.Equal(2, hvm.Rows);
        Assert.Equal(3, hvm.Cols);
        Assert.Equal(5d, AsDouble(hvm.At(0, 2)), 12);
        Assert.Equal(6d, AsDouble(hvm.At(1, 2)), 12);

        var v = Eval("vstack ([1, 2] m) ([300, 400] cm)", float64);
        Assert.Null(v.Error);
        var vm = Assert.IsType<MatrixValue>(v.Value);
        Assert.Equal(2, vm.Rows);
        Assert.Equal(2, vm.Cols);
        Assert.Equal("m", vm.Unit?.DisplayName);
        Assert.Equal(3d, AsDouble(vm.At(1, 0)), 12);
        Assert.Equal(4d, AsDouble(vm.At(1, 1)), 12);

        var mm = Eval("vstack [1, 2; 3, 4] [5, 6]", float64);
        Assert.Null(mm.Error);
        var mmm = Assert.IsType<MatrixValue>(mm.Value);
        Assert.Equal(3, mmm.Rows);
        Assert.Equal(2, mmm.Cols);
        Assert.Equal(5d, AsDouble(mmm.At(2, 0)), 12);
    }

    [Fact]
    public void HstackAndVstack_MismatchedShapesOrUnits_RaiseExpectedErrors()
    {
        Assert.Equal(ErrorKind.DimensionMismatch, Eval("hstack [1, 2; 3, 4] [5, 6; 7, 8; 9, 10]").Error!.Kind);
        Assert.Equal(ErrorKind.DimensionMismatch, Eval("vstack [1, 2; 3, 4] [5, 6, 7]").Error!.Kind);
        Assert.Equal(ErrorKind.UnitMismatch, Eval("hstack ([1; 2] m) ([3; 4] s)").Error!.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Submatrix_ValidAndInvalidRanges_BehaveCorrectly(bool float64)
    {
        var res = Eval("submatrix ([1, 2, 3; 4, 5, 6; 7, 8, 9] m) 0 2 1 3", float64);
        Assert.Null(res.Error);
        var mat = Assert.IsType<MatrixValue>(res.Value);
        Assert.Equal(2, mat.Rows);
        Assert.Equal(2, mat.Cols);
        Assert.Equal("m", mat.Unit?.DisplayName);
        Assert.Equal(2d, AsDouble(mat.At(0, 0)), 12);
        Assert.Equal(3d, AsDouble(mat.At(0, 1)), 12);
        Assert.Equal(5d, AsDouble(mat.At(1, 0)), 12);
        Assert.Equal(6d, AsDouble(mat.At(1, 1)), 12);

        Assert.Equal(ErrorKind.IndexOutOfBounds, Eval("submatrix [1, 2; 3, 4] 1 1 0 2", float64).Error!.Kind);
        Assert.Equal(ErrorKind.IndexOutOfBounds, Eval("submatrix [1, 2; 3, 4] 0 3 0 2", float64).Error!.Kind);
        Assert.Equal(ErrorKind.IndexOutOfBounds, Eval("submatrix [1, 2; 3, 4] -1 1 0 2", float64).Error!.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Norm_MatrixFrobeniusAndComplexVector_ComputesAccurately(bool float64)
    {
        // Real matrix Frobenius norm: sqrt(1+4+9+16) = sqrt(30)
        var mRes = Eval("norm ([1, 2; 3, 4] m)", float64);
        Assert.Null(mRes.Error);
        Assert.Equal(Math.Sqrt(30d), AsDouble(mRes.Value!), 10);
        Assert.Equal("m", mRes.Value!.Unit?.DisplayName);

        // Complex vector norm: sqrt(|3+4i|^2 + |12i|^2) = sqrt(25 + 144) = 13
        var cvRes = Eval("norm ([3+4i, 12i] V)", float64);
        Assert.Null(cvRes.Error);
        Assert.Equal(13d, AsDouble(cvRes.Value!), 10);
        Assert.Equal("V", cvRes.Value!.Unit?.DisplayName);

        // Complex matrix Frobenius norm: sqrt(|1+1i|^2 + |2|^2) = sqrt(2 + 4) = sqrt(6)
        var cmRes = Eval("norm [1+1i, 0; 0, 2]", float64);
        Assert.Null(cmRes.Error);
        Assert.Equal(Math.Sqrt(6d), AsDouble(cmRes.Value!), 10);
    }

    // -------------------------------------------------------------------------
    // P8-002: QR, Cholesky & Least Squares
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Qr_TallSquareAndWide_ReconstructsMatrixAndOrthonormalQ(bool float64)
    {
        // Tall 3x2 matrix with units
        var tall = Eval("""
            let M = [12, -51; 6, 167; -4, 24] m
            let res = qr M
            let recon = res.q * res.r
            let qtq = transpose res.q * res.q
            { recon: recon, qtq: qtq, q: res.q, r: res.r }
            """, float64);
        Assert.Null(tall.Error);
        var rec = Assert.IsType<RecordValue>(tall.Value);
        Assert.True(rec.TryGetField("recon", out var reconVal));
        Assert.True(rec.TryGetField("qtq", out var qtqVal));
        Assert.True(rec.TryGetField("q", out var qVal));
        Assert.True(rec.TryGetField("r", out var rVal));

        var recon = Assert.IsType<MatrixValue>(reconVal);
        Assert.Equal("m", recon.Unit?.DisplayName);
        Assert.Null(qVal.Unit);
        Assert.Equal("m", rVal.Unit?.DisplayName);

        var orig = Assert.IsType<MatrixValue>(Eval("[12, -51; 6, 167; -4, 24] m", float64).Value);
        AssertMatrixClose(orig, recon, 1e-9);
        var eye2 = Assert.IsType<MatrixValue>(Eval("identity 2", float64).Value);
        AssertMatrixClose(eye2, Assert.IsType<MatrixValue>(qtqVal), 1e-9);

        // Wide 2x3 matrix
        var wide = Eval("""
            let W = [1, 2, 3; 4, 5, 6]
            let r = qr W
            { recon: r.q * r.r, qtq: transpose r.q * r.q }
            """, float64);
        Assert.Null(wide.Error);
        var wrec = Assert.IsType<RecordValue>(wide.Value);
        wrec.TryGetField("recon", out var wRecon);
        wrec.TryGetField("qtq", out var wQtq);
        AssertMatrixClose(
            Assert.IsType<MatrixValue>(Eval("[1, 2, 3; 4, 5, 6]", float64).Value),
            Assert.IsType<MatrixValue>(wRecon),
            1e-9);
        AssertMatrixClose(eye2, Assert.IsType<MatrixValue>(wQtq), 1e-9);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Chol_SymmetricPositiveDefinite_ReconstructsAndRootsUnit(bool float64)
    {
        var res = Eval("""
            let A = [4, 12, -16; 12, 37, -43; -16, -43, 98] m^2
            let L = chol A
            { l: L, prod: L * transpose L }
            """, float64);
        Assert.Null(res.Error);
        var rec = Assert.IsType<RecordValue>(res.Value);
        rec.TryGetField("l", out var lVal);
        rec.TryGetField("prod", out var prodVal);
        var lMat = Assert.IsType<MatrixValue>(lVal);
        Assert.Equal("m", lMat.Unit?.DisplayName);
        // Expected L = [2,0,0; 6,1,0; -8,5,3]
        Assert.Equal(2d, AsDouble(lMat.At(0, 0)), 10);
        Assert.Equal(6d, AsDouble(lMat.At(1, 0)), 10);
        Assert.Equal(1d, AsDouble(lMat.At(1, 1)), 10);
        Assert.Equal(-8d, AsDouble(lMat.At(2, 0)), 10);
        Assert.Equal(5d, AsDouble(lMat.At(2, 1)), 10);
        Assert.Equal(3d, AsDouble(lMat.At(2, 2)), 10);
        Assert.Equal(0d, AsDouble(lMat.At(0, 1)), 10);

        var orig = Assert.IsType<MatrixValue>(Eval("[4, 12, -16; 12, 37, -43; -16, -43, 98]", float64).Value);
        AssertMatrixClose(orig, Assert.IsType<MatrixValue>(prodVal), 1e-9);
    }

    [Fact]
    public void Chol_InvalidMatrices_RaiseExpectedErrors()
    {
        // Not symmetric
        Assert.Equal(ErrorKind.Domain, Eval("chol [1, 2; 3, 4]").Error!.Kind);
        // Symmetric but not positive definite
        Assert.Equal(ErrorKind.Domain, Eval("chol [1, 2; 2, 1]").Error!.Kind);
        // Non-square
        Assert.Equal(ErrorKind.DimensionMismatch, Eval("chol [1, 2, 3; 4, 5, 6]").Error!.Kind);
        // Odd unit power
        Assert.Equal(ErrorKind.UnitMismatch, Eval("chol ([4, 0; 0, 9] m)").Error!.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lstsq_OverdeterminedAndUnderdetermined_SolvesAndDividesUnits(bool float64)
    {
        // Fit line y = 2x + 1 to points (0,1), (1,3), (2,5), (3,7) with units
        var over = Eval("lstsq ([0, 1; 1, 1; 2, 1; 3, 1] s) ([1, 3, 5, 7] m)", float64);
        Assert.Null(over.Error);
        var x = Assert.IsType<VectorValue>(over.Value);
        Assert.Equal("m/s", x.Unit?.DisplayName);
        Assert.Equal(2d, AsDouble(x.ElementAt(0)), 9);
        Assert.Equal(1d, AsDouble(x.ElementAt(1)), 9);

        // Underdetermined 2x3: x0 + x1 = 2, x1 + x2 = 2 -> minimum norm solution [2/3, 4/3, 2/3]
        var under = Eval("lstsq [1, 1, 0; 0, 1, 1] [2, 2]", float64);
        Assert.Null(under.Error);
        var xu = Assert.IsType<VectorValue>(under.Value);
        Assert.Equal(2d / 3d, AsDouble(xu.ElementAt(0)), 9);
        Assert.Equal(4d / 3d, AsDouble(xu.ElementAt(1)), 9);
        Assert.Equal(2d / 3d, AsDouble(xu.ElementAt(2)), 9);
    }

    // -------------------------------------------------------------------------
    // P8-003: Eigenvalues & Eigenvectors
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Eig_SymmetricMatrix_ProducesExactRealEigenpairsAndOrthonormalVectors(bool float64)
    {
        var res = Eval("""
            let A = [2, 1; 1, 2] N
            let e = eig A
            { vals: e.values, vecs: e.vectors, vtv: transpose e.vectors * e.vectors }
            """, float64);
        Assert.Null(res.Error);
        var rec = Assert.IsType<RecordValue>(res.Value);
        rec.TryGetField("vals", out var valsObj);
        rec.TryGetField("vecs", out var vecsObj);
        rec.TryGetField("vtv", out var vtvObj);

        var vals = Assert.IsType<VectorValue>(valsObj);
        var vecs = Assert.IsType<MatrixValue>(vecsObj);
        Assert.Equal("N", vals.Unit?.DisplayName);
        Assert.Null(vecs.Unit);

        var sorted = vals.Elements.Select(AsDouble).OrderByDescending(v => v).ToArray();
        Assert.Equal(3d, sorted[0], 9);
        Assert.Equal(1d, sorted[1], 9);

        // Verify A * v_k == lambda_k * v_k
        var aMat = Assert.IsType<MatrixValue>(Eval("[2, 1; 1, 2]", float64).Value);
        for (var k = 0; k < 2; k++)
        {
            var lam = AsDouble(vals.ElementAt(k));
            for (var i = 0; i < 2; i++)
            {
                double av = 0;
                for (var j = 0; j < 2; j++)
                {
                    av += AsDouble(aMat.At(i, j)) * AsDouble(vecs.At(j, k));
                }

                Assert.Equal(lam * AsDouble(vecs.At(i, k)), av, 9);
            }
        }

        AssertMatrixClose(
            Assert.IsType<MatrixValue>(Eval("identity 2", float64).Value),
            Assert.IsType<MatrixValue>(vtvObj),
            1e-9);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EigAndEigvals_GeneralNonSymmetricAndRotationMatrix_HandlesComplexEigenpairs(bool float64)
    {
        // Rotation by 90 deg: [0, -1; 1, 0] -> eigenvalues +i and -i
        var rotVals = Eval("eigvals [0, -1; 1, 0]", float64);
        Assert.Null(rotVals.Error);
        var rv = Assert.IsType<VectorValue>(rotVals.Value);
        Assert.Equal(2, rv.Length);
        var rComplex = rv.Elements.Select(AsComplex).OrderByDescending(z => z.Imaginary).ToArray();
        Assert.Equal(0d, rComplex[0].Real, 9);
        Assert.Equal(1d, rComplex[0].Imaginary, 9);
        Assert.Equal(0d, rComplex[1].Real, 9);
        Assert.Equal(-1d, rComplex[1].Imaginary, 9);

        // Verify M * v_k == lambda_k * v_k for complex eigenvectors
        var rotEig = Eval("eig [0, -1; 1, 0]", float64);
        Assert.Null(rotEig.Error);
        var rotRec = Assert.IsType<RecordValue>(rotEig.Value);
        rotRec.TryGetField("values", out var evObj);
        rotRec.TryGetField("vectors", out var evecObj);
        var ev = Assert.IsType<VectorValue>(evObj);
        var evec = Assert.IsType<MatrixValue>(evecObj);
        var rotA = new[,] { { 0d, -1d }, { 1d, 0d } };
        for (var k = 0; k < 2; k++)
        {
            var lam = AsComplex(ev.ElementAt(k));
            for (var i = 0; i < 2; i++)
            {
                var av = System.Numerics.Complex.Zero;
                for (var j = 0; j < 2; j++)
                {
                    av += rotA[i, j] * AsComplex(evec.At(j, k));
                }

                var lv = lam * AsComplex(evec.At(i, k));
                Assert.True(System.Numerics.Complex.Abs(av - lv) < 1e-9, $"Complex eigenpair residual too large: {av} vs {lv}");
            }
        }

        // General 3x3 non-symmetric with real and complex eigenvalues:
        // [0, -1, 0; 1, 0, 0; 0, 0, 5] -> eigenvalues 5, +i, -i
        var genEig = Eval("eig [0, -1, 2; 1, 0, -1; 0, 0, 5]", float64);
        Assert.Null(genEig.Error);
        var genRec = Assert.IsType<RecordValue>(genEig.Value);
        genRec.TryGetField("values", out var gValsObj);
        genRec.TryGetField("vectors", out var gVecsObj);
        var gVals = Assert.IsType<VectorValue>(gValsObj);
        var gVecs = Assert.IsType<MatrixValue>(gVecsObj);
        var gA = new[,] { { 0d, -1d, 2d }, { 1d, 0d, -1d }, { 0d, 0d, 5d } };
        for (var k = 0; k < 3; k++)
        {
            var lam = AsComplex(gVals.ElementAt(k));
            var vNormSq = 0d;
            for (var i = 0; i < 3; i++)
            {
                var vi = AsComplex(gVecs.At(i, k));
                vNormSq += vi.Magnitude * vi.Magnitude;
                var av = System.Numerics.Complex.Zero;
                for (var j = 0; j < 3; j++)
                {
                    av += gA[i, j] * AsComplex(gVecs.At(j, k));
                }

                Assert.True(System.Numerics.Complex.Abs(av - (lam * vi)) < 1e-8);
            }

            Assert.Equal(1d, Math.Sqrt(vNormSq), 8);
        }
    }

    // -------------------------------------------------------------------------
    // P8-004: SVD, pinv, rank, cond
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Svd_TallWideAndRankDeficient_ReconstructsAndPreservesUnit(bool float64)
    {
        var tall = Eval("""
            let A = [3, 2, 2; 2, 3, -2] m
            let res = svd A
            { u: res.u, s: res.s, vt: res.vt, recon: res.u * diag res.s * res.vt }
            """, float64);
        Assert.Null(tall.Error);
        var rec = Assert.IsType<RecordValue>(tall.Value);
        rec.TryGetField("u", out var uVal);
        rec.TryGetField("s", out var sVal);
        rec.TryGetField("vt", out var vtVal);
        rec.TryGetField("recon", out var reconVal);

        var s = Assert.IsType<VectorValue>(sVal);
        Assert.Equal("m", s.Unit?.DisplayName);
        Assert.Null(uVal.Unit);
        Assert.Null(vtVal.Unit);
        // Exact singular values of [3,2,2; 2,3,-2] are 5 and 3!
        Assert.Equal(5d, AsDouble(s.ElementAt(0)), 9);
        Assert.Equal(3d, AsDouble(s.ElementAt(1)), 9);

        var orig = Assert.IsType<MatrixValue>(Eval("[3, 2, 2; 2, 3, -2] m", float64).Value);
        var recon = Assert.IsType<MatrixValue>(reconVal);
        Assert.Equal("m", recon.Unit?.DisplayName);
        AssertMatrixClose(orig, recon, 1e-9);

        // Rank-deficient 3x2: [1, 2; 2, 4; 3, 6]
        var rankDef = Eval("""
            let B = [1, 2; 2, 4; 3, 6]
            let r = svd B
            { recon: r.u * diag r.s * r.vt, utu: transpose r.u * r.u }
            """, float64);
        Assert.Null(rankDef.Error);
        var rdRec = Assert.IsType<RecordValue>(rankDef.Value);
        rdRec.TryGetField("recon", out var rdRecon);
        rdRec.TryGetField("utu", out var rdUtu);
        AssertMatrixClose(
            Assert.IsType<MatrixValue>(Eval("[1, 2; 2, 4; 3, 6]", float64).Value),
            Assert.IsType<MatrixValue>(rdRecon),
            1e-9);
        AssertMatrixClose(
            Assert.IsType<MatrixValue>(Eval("identity 2", float64).Value),
            Assert.IsType<MatrixValue>(rdUtu),
            1e-9);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PinvRankCond_PropertiesAndSingularHandling(bool float64)
    {
        // Moore-Penrose identity: M * pinv(M) * M == M and pinv unit is M^-1
        var mp = Eval("""
            let M = [1, 2; 3, 4; 5, 6] m
            let P = pinv M
            { p: P, mpm: M * P * M }
            """, float64);
        Assert.Null(mp.Error);
        var mpRec = Assert.IsType<RecordValue>(mp.Value);
        mpRec.TryGetField("p", out var pVal);
        mpRec.TryGetField("mpm", out var mpmVal);
        Assert.Equal("m^-1", pVal.Unit?.DisplayName);
        AssertMatrixClose(
            Assert.IsType<MatrixValue>(Eval("[1, 2; 3, 4; 5, 6] m", float64).Value),
            Assert.IsType<MatrixValue>(mpmVal),
            1e-9);

        // Rank
        Assert.Equal(2d, AsDouble(Eval("rank [1, 2; 3, 4]", float64).Value!), 12);
        Assert.Equal(1d, AsDouble(Eval("rank [1, 2; 2, 4; 3, 6]", float64).Value!), 12);
        Assert.Equal(0d, AsDouble(Eval("rank [0, 0; 0, 0]", float64).Value!), 12);
        Assert.Null(Eval("rank ([1, 2; 3, 4] m)", float64).Value!.Unit);

        // Cond: diag([10, 2]) has cond = 5; singular matrix raises SingularMatrix
        var condRes = Eval("cond ([10, 0; 0, 2] m)", float64);
        Assert.Null(condRes.Error);
        Assert.Equal(5d, AsDouble(condRes.Value!), 9);
        Assert.Null(condRes.Value!.Unit);

        var singCond = Eval("cond [1, 2; 2, 4]", float64);
        Assert.NotNull(singCond.Error);
        Assert.Equal(ErrorKind.SingularMatrix, singCond.Error.Kind);
    }

    // -------------------------------------------------------------------------
    // P8-005: Complex Matrix Algebra
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComplexLinearAlgebra_DetInvSolveTransposeAndConjTranspose(bool float64)
    {
        // transpose vs conjTranspose / ctranspose
        var ct = Eval("conjTranspose ([1+2i, 3-4i; 5i, 6] Ohm)", float64);
        Assert.Null(ct.Error);
        var ctMat = Assert.IsType<MatrixValue>(ct.Value);
        Assert.Equal("Ohm", ctMat.Unit?.DisplayName);
        Assert.Equal(new System.Numerics.Complex(1, -2), AsComplex(ctMat.At(0, 0)));
        Assert.Equal(new System.Numerics.Complex(0, -5), AsComplex(ctMat.At(0, 1)));
        Assert.Equal(new System.Numerics.Complex(3, 4), AsComplex(ctMat.At(1, 0)));
        Assert.Equal(new System.Numerics.Complex(6, 0), AsComplex(ctMat.At(1, 1)));

        var alias = Eval("ctranspose [1+2i, 3-4i; 5i, 6]", float64);
        Assert.Null(alias.Error);
        AssertMatrixClose(ctMat, Assert.IsType<MatrixValue>(alias.Value), 1e-12);

        // Complex det: det [1+1i, 2; 3i, 4-1i] = (1+1i)(4-1i) - 6i = (5+3i) - 6i = 5 - 3i
        var detRes = Eval("det ([1+1i, 2; 3i, 4-1i] Ohm)", float64);
        Assert.Null(detRes.Error);
        Assert.Equal("Ohm^2", detRes.Value!.Unit?.DisplayName);
        var detZ = AsComplex(detRes.Value!);
        Assert.Equal(5d, detZ.Real, 9);
        Assert.Equal(-3d, detZ.Imaginary, 9);

        // Complex inv: A * inv(A) == I
        var invCheck = Eval("""
            let A = [1+1i, 2; 3i, 4-1i]
            A * inv A
            """, float64);
        Assert.Null(invCheck.Error);
        AssertMatrixClose(
            Assert.IsType<MatrixValue>(Eval("identity 2", float64).Value),
            Assert.IsType<MatrixValue>(invCheck.Value),
            1e-9);

        // Multi-node AC circuit nodal analysis: Y * V = I
        // Node 1 connected to ground via R1 = 10 Ohm, to node 2 via Z12 = j*10 Ohm;
        // Node 2 connected to ground via Z2 = -j*10 Ohm (capacitor);
        // Current injection I = [1 A, 0 A]
        // Y = [[0.1 - 0.1i, 0.1i], [0.1i, 0]] (in 1/Ohm)
        // Solving Y * V = I:
        // Eq 2: 0.1i * V1 = 0 => V1 = 0
        // Eq 1: (0.1 - 0.1i)*0 + 0.1i * V2 = 1 => V2 = 1 / (0.1i) = -10i V!
        var nodal = Eval("""
            let Y = [0.1-0.1i, 0.1i; 0.1i, 0]
            let I = [1, 0]
            solve Y I
            """, float64);
        Assert.Null(nodal.Error);
        var vNodes = Assert.IsType<VectorValue>(nodal.Value);
        Assert.Equal(2, vNodes.Length);
        Assert.True(System.Numerics.Complex.Abs(AsComplex(vNodes.ElementAt(0)) - System.Numerics.Complex.Zero) < 1e-9);
        Assert.True(System.Numerics.Complex.Abs(AsComplex(vNodes.ElementAt(1)) - new System.Numerics.Complex(0, -10)) < 1e-9);

        // Singular complex matrix raises SingularMatrix
        Assert.Equal(ErrorKind.SingularMatrix, Eval("inv [1+1i, 2+2i; 2+2i, 4+4i]", float64).Error!.Kind);
        Assert.Equal(ErrorKind.SingularMatrix, Eval("solve [1+1i, 2+2i; 2+2i, 4+4i] [1, 2]", float64).Error!.Kind);
    }

    [Fact]
    public void Phase8LinearAlgebra_EdgeCasesCancellationAndSadPaths()
    {
        // hstack on two vectors concatenates into one vector
        var hv = Eval("hstack [1, 2] [3, 4]");
        Assert.Null(hv.Error);
        Assert.Equal([1d, 2d, 3d, 4d], Assert.IsType<VectorValue>(hv.Value).Elements.Select(AsDouble).ToArray());

        // lstsq with multi-column matrix RHS
        var multi = Eval("lstsq [1, 0; 0, 1; 1, 1] [1, 2; 3, 4; 4, 6]");
        Assert.Null(multi.Error);
        var xm = Assert.IsType<MatrixValue>(multi.Value);
        Assert.Equal(2, xm.Rows);
        Assert.Equal(2, xm.Cols);
        Assert.Equal(1d, AsDouble(xm.At(0, 0)), 9);
        Assert.Equal(2d, AsDouble(xm.At(0, 1)), 9);
        Assert.Equal(3d, AsDouble(xm.At(1, 0)), 9);
        Assert.Equal(4d, AsDouble(xm.At(1, 1)), 9);

        // 4x4 block rotation matrix: two distinct complex conjugate pairs (+-2i, +-3i)
        var eig4 = Eval("eig [0, -2, 0, 0; 2, 0, 0, 0; 0, 0, 0, -3; 0, 0, 3, 0]");
        Assert.Null(eig4.Error);
        var e4Rec = Assert.IsType<RecordValue>(eig4.Value);
        e4Rec.TryGetField("values", out var e4Vals);
        var mags = Assert.IsType<VectorValue>(e4Vals).Elements.Select(v => System.Numerics.Complex.Abs(AsComplex(v))).OrderBy(x => x).ToArray();
        Assert.Equal(2d, mags[0], 9);
        Assert.Equal(2d, mags[1], 9);
        Assert.Equal(3d, mags[2], 9);
        Assert.Equal(3d, mags[3], 9);

        // Zero matrix SVD and pinv
        var zPinv = Eval("pinv [0, 0; 0, 0]");
        Assert.Null(zPinv.Error);
        Assert.Equal(0d, AsDouble(Assert.IsType<MatrixValue>(zPinv.Value).At(0, 0)), 12);

        // Type & arity sad paths
        Assert.Equal(ErrorKind.Type, Eval("trace [1, 2, 3]").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("diag 5").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("outer 1 [2, 3]").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("qr [1, 2]").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("svd [1, 2]").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("eig [1, 2]").Error!.Kind);
        Assert.Equal(ErrorKind.Type, Eval("conjTranspose [1, 2]").Error!.Kind);
        Assert.Equal(ErrorKind.DimensionMismatch, Eval("eigvals [1, 2, 3; 4, 5, 6]").Error!.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("submatrix [1, 2; 3, 4] 0 1 0").Error!.Kind);
        Assert.Equal(ErrorKind.Arity, Eval("outer [1, 2]").Error!.Kind);

        // Cancellation token honored by O(n^3) decomposition
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var units = new UnitRegistry();
        var tokens = new Lexer("svd [1, 2; 3, 4]").Tokenize();
        var program = new Parser(tokens, units).ParseProgram();
        Assert.Throws<OperationCanceledException>(
            () => new Evaluator(units).WithCancellation(cts.Token).EvaluateProgram(program));
    }
}
