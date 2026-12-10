using System.Collections.Immutable;
using System.Numerics;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Numerics;

/// <summary>
/// Phase 8 slice P8-001: matrix utility, construction, concatenation, slicing, and
/// Frobenius/complex norm routines. Pure computation — zero I/O, NativeAOT-safe.
/// </summary>
public static class MatrixUtilities
{
    /// <summary>
    /// Computes the trace (sum of main diagonal entries) of a square matrix.
    /// Supports both real and complex entries and preserves the matrix unit.
    /// </summary>
    /// <param name="arg">The square matrix argument.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <returns>The diagonal sum with <paramref name="arg"/>'s unit attached.</returns>
    public static CalcValue Trace(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        if (arg is not MatrixValue matrix)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"trace requires a matrix, not {NumericsHelpers.DescribeType(arg)}",
                hint: "pass a square matrix, e.g. trace [1, 2; 3, 4]");
        }

        if (matrix.Rows != matrix.Cols || matrix.Rows == 0)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"trace requires a square matrix, got {matrix.Rows}×{matrix.Cols}");
        }

        var n = matrix.Rows;
        var hasComplex = false;
        for (var i = 0; i < n; i++)
        {
            var elem = matrix.At(i, i);
            if (elem is NaNValue)
            {
                return new NaNValue { Unit = matrix.Unit };
            }

            if (elem is ComplexValue)
            {
                hasComplex = true;
            }
        }

        if (hasComplex)
        {
            if (useFloat64)
            {
                var sum = Complex.Zero;
                for (var i = 0; i < n; i++)
                {
                    sum += NumericsHelpers.ToComplex(matrix.At(i, i), "trace", span);
                }

                return NumericsHelpers.FromComplex(sum, span, useFloat64: true, collapseReal: false) with { Unit = matrix.Unit };
            }

            decimal re = 0m;
            decimal im = 0m;
            for (var i = 0; i < n; i++)
            {
                switch (matrix.At(i, i))
                {
                    case ComplexValue c:
                        re += c.Real;
                        im += c.Imaginary;
                        break;
                    default:
                        re += NumericsHelpers.ToDecimal(matrix.At(i, i), "trace", span);
                        break;
                }
            }

            return (im == 0m ? NumericsHelpers.FromDecimal(re) : new ComplexValue(re, im)) with { Unit = matrix.Unit };
        }

        if (useFloat64)
        {
            var sum = 0d;
            var isFloat = false;
            for (var i = 0; i < n; i++)
            {
                var elem = matrix.At(i, i);
                isFloat |= elem is ScalarValue { IsFloat: true };
                sum += NumericsHelpers.ToDouble(elem, "trace", span);
            }

            return NumericsHelpers.FromDouble(sum, span, useFloat64: true, isFloat: isFloat, tightenIntegral: !isFloat) with
            {
                Unit = matrix.Unit,
            };
        }

        decimal total = 0m;
        var anyFloat = false;
        for (var i = 0; i < n; i++)
        {
            var elem = matrix.At(i, i);
            anyFloat |= elem is ScalarValue { IsFloat: true };
            total += NumericsHelpers.ToDecimal(elem, "trace", span);
        }

        return NumericsHelpers.FromDecimal(total, isFloat: anyFloat, tightenIntegral: !anyFloat) with
        {
            Unit = matrix.Unit,
        };
    }

    /// <summary>
    /// Dual-mode diagonal operator: constructs an <c>n×n</c> diagonal matrix from a
    /// length-<c>n</c> vector, or extracts the main diagonal vector of length
    /// <c>min(m, n)</c> from an <c>m×n</c> matrix. Preserves units.
    /// </summary>
    /// <param name="arg">A vector or matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <returns>A diagonal <see cref="MatrixValue"/> or diagonal <see cref="VectorValue"/>.</returns>
    public static CalcValue Diag(CalcValue arg, SourceSpan span)
    {
        switch (arg)
        {
            case VectorValue vector:
                {
                    var n = vector.Length;
                    NumericsHelpers.ValidateMatrixDimensions(n, n, "diag", span);
                    if (vector.IsPackedInt64 && !vector.HasNaN)
                    {
                        var src = vector.AsInt64Span();
                        var dst = new long[n * n];
                        for (var i = 0; i < n; i++)
                        {
                            dst[(i * n) + i] = src[i];
                        }

                        return MatrixValue.WrapInt64s(n, n, dst) with { Unit = vector.Unit };
                    }

                    if (vector.IsPackedFloat64 && !vector.HasNaN)
                    {
                        var src = vector.AsFloat64Span();
                        var dst = new double[n * n];
                        for (var i = 0; i < n; i++)
                        {
                            dst[(i * n) + i] = src[i];
                        }

                        return MatrixValue.WrapFloat64s(n, n, dst, vector.PackedIsFloat) with { Unit = vector.Unit };
                    }

                    if (vector.IsPackedDecimal && !vector.HasNaN)
                    {
                        var src = vector.AsDecimalSpan();
                        var dst = new decimal[n * n];
                        for (var i = 0; i < n; i++)
                        {
                            dst[(i * n) + i] = src[i];
                        }

                        return MatrixValue.WrapDecimals(n, n, dst, vector.PackedIsFloat) with { Unit = vector.Unit };
                    }

                    var zero = new IntegerValue(0);
                    var builder = ImmutableArray.CreateBuilder<CalcValue>(n * n);
                    for (var r = 0; r < n; r++)
                    {
                        for (var c = 0; c < n; c++)
                        {
                            builder.Add(r == c ? vector.ElementAt(r) : zero);
                        }
                    }

                    return MatrixValue.FromElements(n, n, builder.MoveToImmutable()) with { Unit = vector.Unit };
                }

            case MatrixValue matrix:
                {
                    var k = Math.Min(matrix.Rows, matrix.Cols);
                    var builder = ImmutableArray.CreateBuilder<CalcValue>(k);
                    for (var i = 0; i < k; i++)
                    {
                        builder.Add(matrix.At(i, i));
                    }

                    return new VectorValue(builder.MoveToImmutable()) { Unit = matrix.Unit };
                }

            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"diag requires a vector or matrix, not {NumericsHelpers.DescribeType(arg)}",
                    hint: "pass a vector (e.g. diag [1, 2, 3]) or a matrix (e.g. diag [1, 2; 3, 4])");
        }
    }

    /// <summary>
    /// Computes the outer product <c>M[i, j] = a[i] * b[j]</c> of two vectors,
    /// multiplying their units via <see cref="UnitArithmetic.CombineMultiplicative"/>.
    /// </summary>
    /// <param name="aArg">Left vector of length <c>m</c>.</param>
    /// <param name="bArg">Right vector of length <c>n</c>.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <param name="registry">Unit registry for derived-unit normalization.</param>
    /// <returns>An <c>m×n</c> <see cref="MatrixValue"/>.</returns>
    public static CalcValue Outer(
        CalcValue aArg,
        CalcValue bArg,
        SourceSpan span,
        bool useFloat64 = false,
        UnitRegistry? registry = null)
    {
        if (aArg is not VectorValue a)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"outer requires two vectors, got {NumericsHelpers.DescribeType(aArg)} as first argument");
        }

        if (bArg is not VectorValue b)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"outer requires two vectors, got {NumericsHelpers.DescribeType(bArg)} as second argument");
        }

        if (a.Length == 0 || b.Length == 0)
        {
            throw new CalcError(
                ErrorKind.EmptyCollection, span,
                "outer requires non-empty vectors");
        }

        NumericsHelpers.ValidateMatrixDimensions(a.Length, b.Length, "outer", span);

        var (unit, fixup) = UnitArithmetic.CombineMultiplicative(
            a.Unit, b.Unit, sign: +1, span, registry);

        var hasComplex = NumericsHelpers.HasComplex(a) || NumericsHelpers.HasComplex(b);
        if (!hasComplex && a.IsPackedNumeric && b.IsPackedNumeric && !a.HasNaN && !b.HasNaN)
        {
            var mLen = a.Length;
            var nLen = b.Length;
            if (useFloat64 || a.IsPackedFloat64 || b.IsPackedFloat64)
            {
                var aVals = NumericsHelpers.RequireRealVector(a, "outer", span, out _);
                var bVals = NumericsHelpers.RequireRealVector(b, "outer", span, out _);
                var isFloat = (a.IsPackedDecimal || a.IsPackedFloat64 ? a.PackedIsFloat : false)
                    || (b.IsPackedDecimal || b.IsPackedFloat64 ? b.PackedIsFloat : false);
                var dst = new double[mLen * nLen];
                var idx = 0;
                for (var i = 0; i < mLen; i++)
                {
                    var ai = aVals[i];
                    for (var j = 0; j < nLen; j++, idx++)
                    {
                        var v = ai * bVals[j];
                        if (!double.IsFinite(v))
                        {
                            throw new CalcError(ErrorKind.Overflow, span, "result exceeds representable range");
                        }

                        dst[idx] = v == 0d ? 0d : v;
                    }
                }

                return NumericsHelpers.AttachUnit(
                    MatrixValue.WrapFloat64s(mLen, nLen, dst, isFloat), unit, fixup, span);
            }

            if (a.IsPackedInt64 && b.IsPackedInt64)
            {
                try
                {
                    var aSpan = a.AsInt64Span();
                    var bSpan = b.AsInt64Span();
                    var dst = new long[mLen * nLen];
                    var idx = 0;
                    checked
                    {
                        for (var i = 0; i < mLen; i++)
                        {
                            var ai = aSpan[i];
                            for (var j = 0; j < nLen; j++, idx++)
                            {
                                dst[idx] = ai * bSpan[j];
                            }
                        }
                    }

                    return NumericsHelpers.AttachUnit(
                        MatrixValue.WrapInt64s(mLen, nLen, dst), unit, fixup, span);
                }
                catch (OverflowException)
                {
                    // Fall through to decimal path.
                }
            }
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(a.Length * b.Length);

        if (hasComplex)
        {
            if (useFloat64)
            {
                for (var i = 0; i < a.Length; i++)
                {
                    var ai = NumericsHelpers.ToComplex(a.ElementAt(i), "outer", span);
                    for (var j = 0; j < b.Length; j++)
                    {
                        var bj = NumericsHelpers.ToComplex(b.ElementAt(j), "outer", span);
                        builder.Add(NumericsHelpers.FromComplex(ai * bj, span, useFloat64: true));
                    }
                }
            }
            else
            {
                for (var i = 0; i < a.Length; i++)
                {
                    var (ar, ai) = ExtractDecimalComplex(a.ElementAt(i), "outer", span);
                    for (var j = 0; j < b.Length; j++)
                    {
                        var (br, bi) = ExtractDecimalComplex(b.ElementAt(j), "outer", span);
                        var re = (ar * br) - (ai * bi);
                        var im = (ar * bi) + (ai * br);
                        builder.Add(im == 0m ? NumericsHelpers.FromDecimal(re) : new ComplexValue(re, im));
                    }
                }
            }
        }
        else if (useFloat64)
        {
            for (var i = 0; i < a.Length; i++)
            {
                var aiVal = a.ElementAt(i);
                var ai = NumericsHelpers.ToDouble(aiVal, "outer", span);
                var aiFloat = aiVal is ScalarValue { IsFloat: true };
                for (var j = 0; j < b.Length; j++)
                {
                    var bjVal = b.ElementAt(j);
                    var bj = NumericsHelpers.ToDouble(bjVal, "outer", span);
                    var isFloat = aiFloat || bjVal is ScalarValue { IsFloat: true };
                    builder.Add(NumericsHelpers.FromDouble(ai * bj, span, useFloat64: true, isFloat: isFloat, tightenIntegral: !isFloat));
                }
            }
        }
        else
        {
            for (var i = 0; i < a.Length; i++)
            {
                var aiVal = a.ElementAt(i);
                var ai = NumericsHelpers.ToDecimal(aiVal, "outer", span);
                var aiFloat = aiVal is ScalarValue { IsFloat: true };
                for (var j = 0; j < b.Length; j++)
                {
                    var bjVal = b.ElementAt(j);
                    var bj = NumericsHelpers.ToDecimal(bjVal, "outer", span);
                    var isFloat = aiFloat || bjVal is ScalarValue { IsFloat: true };
                    builder.Add(NumericsHelpers.FromDecimal(ai * bj, isFloat: isFloat, tightenIntegral: !isFloat));
                }
            }
        }

        var result = new MatrixValue(a.Length, b.Length, builder.MoveToImmutable());
        return NumericsHelpers.AttachUnit(result, unit, fixup, span);
    }

    /// <summary>
    /// Horizontally concatenates two matrices with matching row counts, a matrix and a
    /// column vector of matching length, or two vectors into one vector. Reconciles
    /// compatible units (adopting the left operand's unit).
    /// </summary>
    /// <param name="aArg">Left matrix or vector.</param>
    /// <param name="bArg">Right matrix or vector.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <returns>The horizontally concatenated matrix or vector.</returns>
    public static CalcValue Hstack(CalcValue aArg, CalcValue bArg, SourceSpan span)
    {
        var (unit, rightScale) = UnitArithmetic.CombineAdditive(aArg.Unit, bArg.Unit, isAdd: true, span);

        if (aArg is VectorValue va && bArg is VectorValue vb)
        {
            NumericsHelpers.ValidateVectorLength((long)va.Length + vb.Length, "hstack", span);
            var builder = ImmutableArray.CreateBuilder<CalcValue>(va.Length + vb.Length);
            for (var i = 0; i < va.Length; i++)
            {
                builder.Add(va.ElementAt(i));
            }

            for (var i = 0; i < vb.Length; i++)
            {
                var elem = vb.ElementAt(i);
                builder.Add(rightScale == 1m ? elem : NumericsHelpers.ScaleValue(elem, rightScale, span));
            }

            return new VectorValue(builder.MoveToImmutable()) { Unit = unit };
        }

        var left = AsColumnMatrix(aArg, "hstack", span);
        var right = AsColumnMatrix(bArg, "hstack", span);

        if (left.Rows != right.Rows)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"hstack requires matching row counts, got {left.Rows}×{left.Cols} and {right.Rows}×{right.Cols}");
        }

        var rows = left.Rows;
        var cols = left.Cols + right.Cols;
        NumericsHelpers.ValidateMatrixDimensions(rows, cols, "hstack", span);

        var elems = ImmutableArray.CreateBuilder<CalcValue>(rows * cols);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < left.Cols; c++)
            {
                elems.Add(left.At(r, c));
            }

            for (var c = 0; c < right.Cols; c++)
            {
                var elem = right.At(r, c);
                elems.Add(rightScale == 1m ? elem : NumericsHelpers.ScaleValue(elem, rightScale, span));
            }
        }

        return new MatrixValue(rows, cols, elems.MoveToImmutable()) { Unit = unit };
    }

    /// <summary>
    /// Vertically concatenates two matrices with matching column counts, a matrix and a
    /// row vector of matching length, or two equal-length vectors into a <c>2×n</c> matrix.
    /// Reconciles compatible units (adopting the left operand's unit).
    /// </summary>
    /// <param name="aArg">Top matrix or vector.</param>
    /// <param name="bArg">Bottom matrix or vector.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <returns>The vertically concatenated matrix.</returns>
    public static CalcValue Vstack(CalcValue aArg, CalcValue bArg, SourceSpan span)
    {
        var (unit, rightScale) = UnitArithmetic.CombineAdditive(aArg.Unit, bArg.Unit, isAdd: true, span);

        var top = AsRowMatrix(aArg, "vstack", span);
        var bottom = AsRowMatrix(bArg, "vstack", span);

        if (top.Cols != bottom.Cols)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"vstack requires matching column counts, got {top.Rows}×{top.Cols} and {bottom.Rows}×{bottom.Cols}");
        }

        var rows = top.Rows + bottom.Rows;
        var cols = top.Cols;
        NumericsHelpers.ValidateMatrixDimensions(rows, cols, "vstack", span);

        var elems = ImmutableArray.CreateBuilder<CalcValue>(rows * cols);
        for (var i = 0; i < top.Elements.Length; i++)
        {
            elems.Add(top.Elements[i]);
        }

        for (var i = 0; i < bottom.Elements.Length; i++)
        {
            var elem = bottom.Elements[i];
            elems.Add(rightScale == 1m ? elem : NumericsHelpers.ScaleValue(elem, rightScale, span));
        }

        return new MatrixValue(rows, cols, elems.MoveToImmutable()) { Unit = unit };
    }

    /// <summary>
    /// Extracts a 0-based submatrix slice <c>[r0..r1, c0..c1]</c> (inclusive start,
    /// exclusive end) from <paramref name="matrixArg"/>. Preserves the matrix unit.
    /// </summary>
    /// <param name="matrixArg">Source matrix.</param>
    /// <param name="r0Arg">Inclusive start row index (<c>0 &lt;= r0 &lt; r1</c>).</param>
    /// <param name="r1Arg">Exclusive end row index (<c>r0 &lt; r1 &lt;= Rows</c>).</param>
    /// <param name="c0Arg">Inclusive start column index (<c>0 &lt;= c0 &lt; c1</c>).</param>
    /// <param name="c1Arg">Exclusive end column index (<c>c0 &lt; c1 &lt;= Cols</c>).</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <returns>The sliced <see cref="MatrixValue"/>.</returns>
    public static CalcValue Submatrix(
        CalcValue matrixArg,
        CalcValue r0Arg,
        CalcValue r1Arg,
        CalcValue c0Arg,
        CalcValue c1Arg,
        SourceSpan span)
    {
        if (matrixArg is not MatrixValue matrix)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"submatrix requires a matrix as its first argument, not {NumericsHelpers.DescribeType(matrixArg)}");
        }

        var r0 = NumericsHelpers.RequireInt(r0Arg, "submatrix", "r0", span);
        var r1 = NumericsHelpers.RequireInt(r1Arg, "submatrix", "r1", span);
        var c0 = NumericsHelpers.RequireInt(c0Arg, "submatrix", "c0", span);
        var c1 = NumericsHelpers.RequireInt(c1Arg, "submatrix", "c1", span);

        if (r0 < 0 || r1 > matrix.Rows || r0 >= r1)
        {
            throw new CalcError(
                ErrorKind.IndexOutOfBounds, span,
                $"submatrix row range [{r0}, {r1}) is invalid for a {matrix.Rows}×{matrix.Cols} matrix",
                hint: "indices are 0-based with 0 <= r0 < r1 <= Rows");
        }

        if (c0 < 0 || c1 > matrix.Cols || c0 >= c1)
        {
            throw new CalcError(
                ErrorKind.IndexOutOfBounds, span,
                $"submatrix column range [{c0}, {c1}) is invalid for a {matrix.Rows}×{matrix.Cols} matrix",
                hint: "indices are 0-based with 0 <= c0 < c1 <= Cols");
        }

        var rows = r1 - r0;
        var cols = c1 - c0;
        var elems = ImmutableArray.CreateBuilder<CalcValue>(rows * cols);
        for (var r = r0; r < r1; r++)
        {
            for (var c = c0; c < c1; c++)
            {
                elems.Add(matrix.At(r, c));
            }
        }

        return new MatrixValue(rows, cols, elems.MoveToImmutable()) { Unit = matrix.Unit };
    }

    /// <summary>
    /// Computes the Euclidean 2-norm of a vector or the Frobenius norm of a matrix,
    /// supporting both real and complex entries without intermediate overflow.
    /// Float-promoted and unit-preserving.
    /// </summary>
    /// <param name="arg">A vector or matrix.</param>
    /// <param name="span">Call-site source span for error anchoring.</param>
    /// <param name="useFloat64">Whether to evaluate in IEEE-754 binary64 mode.</param>
    /// <returns>A non-negative real scalar norm carrying <paramref name="arg"/>'s unit.</returns>
    public static CalcValue Norm(CalcValue arg, SourceSpan span, bool useFloat64 = false)
    {
        var scale = 0d;
        var scaledSquares = 1d;

        void AccumulateMagnitude(double magnitude)
        {
            if (double.IsNaN(magnitude))
            {
                scale = double.NaN;
                return;
            }

            if (magnitude == 0d || double.IsNaN(scale))
            {
                return;
            }

            if (scale < magnitude)
            {
                var ratio = scale / magnitude;
                scaledSquares = 1d + (scaledSquares * ratio * ratio);
                scale = magnitude;
            }
            else
            {
                var ratio = magnitude / scale;
                scaledSquares += ratio * ratio;
            }
        }

        void Accumulate(CalcValue element)
        {
            var magnitude = element switch
            {
                IntegerValue i => Math.Abs((double)i.Value),
                ScalarValue { Binary64Value: { } b } => Math.Abs(b),
                ScalarValue s => Math.Abs((double)s.Value),
                ComplexValue { Binary64Real: { } re, Binary64Imaginary: { } im } =>
                    NumericsHelpers.Hypot(re, im),
                ComplexValue c => NumericsHelpers.Hypot((double)c.Real, (double)c.Imaginary),
                NaNValue => double.NaN,
                _ => throw new CalcError(
                    ErrorKind.Type, span,
                    $"norm requires numeric elements, not {NumericsHelpers.DescribeType(element)}"),
            };
            AccumulateMagnitude(magnitude);
        }

        switch (arg)
        {
            case VectorValue vector:
                if (vector.IsPackedFloat64)
                {
                    var f64 = vector.AsFloat64Span();
                    for (var i = 0; i < f64.Length; i++)
                    {
                        AccumulateMagnitude(Math.Abs(f64[i]));
                    }
                }
                else if (vector.IsPackedDecimal)
                {
                    var dec = vector.AsDecimalSpan();
                    var hasNaN = vector.HasNaN;
                    for (var i = 0; i < dec.Length; i++)
                    {
                        AccumulateMagnitude(hasNaN && vector.IsNaNAt(i) ? double.NaN : Math.Abs((double)dec[i]));
                    }
                }
                else if (vector.IsPackedInt64)
                {
                    var i64 = vector.AsInt64Span();
                    var hasNaN = vector.HasNaN;
                    for (var i = 0; i < i64.Length; i++)
                    {
                        AccumulateMagnitude(hasNaN && vector.IsNaNAt(i) ? double.NaN : Math.Abs((double)i64[i]));
                    }
                }
                else
                {
                    for (var i = 0; i < vector.Length; i++)
                    {
                        Accumulate(vector.ElementAt(i));
                    }
                }

                break;

            case MatrixValue matrix:
                if (matrix.TryGetPackedFloat64Span(out var mf64))
                {
                    for (var i = 0; i < mf64.Length; i++)
                    {
                        AccumulateMagnitude(Math.Abs(mf64[i]));
                    }
                }
                else if (matrix.TryGetPackedDecimalSpan(out var mdec))
                {
                    var hasNaN = matrix.HasNaN;
                    for (var i = 0; i < mdec.Length; i++)
                    {
                        AccumulateMagnitude(hasNaN && matrix.IsNaNAt(i) ? double.NaN : Math.Abs((double)mdec[i]));
                    }
                }
                else if (matrix.TryGetPackedInt64Span(out var mi64))
                {
                    var hasNaN = matrix.HasNaN;
                    for (var i = 0; i < mi64.Length; i++)
                    {
                        AccumulateMagnitude(hasNaN && matrix.IsNaNAt(i) ? double.NaN : Math.Abs((double)mi64[i]));
                    }
                }
                else
                {
                    for (var i = 0; i < matrix.Count; i++)
                    {
                        Accumulate(matrix.ElementAt(i));
                    }
                }

                break;

            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"norm requires a vector or matrix, not {NumericsHelpers.DescribeType(arg)}",
                    hint: "norm computes the Euclidean norm of a vector or Frobenius norm of a matrix");
        }

        if (double.IsNaN(scale))
        {
            return new NaNValue { Unit = arg.Unit };
        }

        var resultMag = scale == 0d ? 0d : scale * Math.Sqrt(scaledSquares);
        if (!double.IsFinite(resultMag))
        {
            throw new CalcError(ErrorKind.Overflow, span, "norm result exceeds representable range");
        }

        CalcValue scalar = useFloat64
            ? NumericsHelpers.FromDouble(resultMag, span, useFloat64: true, isFloat: true, tightenIntegral: false)
            : new ScalarValue((decimal)resultMag, IsFloat: true);
        return scalar with { Unit = arg.Unit };
    }

    private static MatrixValue AsColumnMatrix(CalcValue arg, string fn, SourceSpan span) => arg switch
    {
        MatrixValue m => m,
        VectorValue v when v.Length > 0 => new MatrixValue(v.Length, 1, v.Elements) { Unit = v.Unit },
        VectorValue => throw new CalcError(
            ErrorKind.DimensionMismatch, span,
            $"{fn} cannot stack an empty vector with a matrix"),
        _ => throw new CalcError(
            ErrorKind.Type, span,
            $"{fn} requires matrices or vectors, not {NumericsHelpers.DescribeType(arg)}"),
    };

    private static MatrixValue AsRowMatrix(CalcValue arg, string fn, SourceSpan span) => arg switch
    {
        MatrixValue m => m,
        VectorValue v when v.Length > 0 => new MatrixValue(1, v.Length, v.Elements) { Unit = v.Unit },
        VectorValue => throw new CalcError(
            ErrorKind.DimensionMismatch, span,
            $"{fn} cannot vertically stack an empty vector"),
        _ => throw new CalcError(
            ErrorKind.Type, span,
            $"{fn} requires matrices or vectors, not {NumericsHelpers.DescribeType(arg)}"),
    };

    private static (decimal Real, decimal Imag) ExtractDecimalComplex(
        CalcValue value, string fn, SourceSpan span) => value switch
        {
            ComplexValue c => (c.Real, c.Imaginary),
            _ => (NumericsHelpers.ToDecimal(value, fn, span), 0m),
        };
}
