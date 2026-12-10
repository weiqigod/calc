using System.Collections.Immutable;
using System.Numerics;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.Core.Numerics;

/// <summary>
/// Shared pure numerical conversion, validation, unit-attachment, and snapping helpers
/// for Phase 8 linear algebra, polynomial, and signal-processing routines.
/// Zero I/O, 100% pure C#, NativeAOT-safe.
/// </summary>
internal static class NumericsHelpers
{
    /// <summary>Maximum matrix dimension (matches <c>identity</c>, spec §17).</summary>
    internal const int MaxMatrixDimension = 1_000;

    /// <summary>Maximum vector length constructed by Phase 8 generators.</summary>
    internal const int MaxVectorLength = 1_000_000;

    /// <summary>IEEE-754 machine epsilon (<c>2^-52</c>).</summary>
    internal const double MachineEpsilon = 2.220446049250313e-16;

    /// <summary>Default decimal rounding places for double-computed decomposition outputs.</summary>
    internal const int DecimalSnapPlaces = 14;

    /// <summary>Checks whether a collection contains any <see cref="ComplexValue"/>.</summary>
    internal static bool HasComplex(MatrixValue matrix)
    {
        if (matrix.IsPackedNumeric)
        {
            return false;
        }

        for (var i = 0; i < matrix.Count; i++)
        {
            if (matrix.ElementAt(i) is ComplexValue)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks whether a vector contains any <see cref="ComplexValue"/>.</summary>
    internal static bool HasComplex(VectorValue vector)
    {
        if (vector.IsPackedNumeric)
        {
            return false;
        }

        for (var i = 0; i < vector.Length; i++)
        {
            if (vector.ElementAt(i) is ComplexValue)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Extracts a real finite <see cref="double"/> from a numeric <see cref="CalcValue"/>.</summary>
    internal static double ToDouble(CalcValue value, string fn, SourceSpan span)
    {
        double result = value switch
        {
            IntegerValue i => i.Value,
            ScalarValue { Binary64Value: { } b } => b,
            ScalarValue s => (double)s.Value,
            ComplexValue => throw new CalcError(
                ErrorKind.Type, span,
                $"{fn} requires real numeric elements, not complex numbers"),
            NaNValue => throw new CalcError(
                ErrorKind.Domain, span,
                $"{fn} does not accept NaN elements"),
            _ => throw new CalcError(
                ErrorKind.Type, span,
                $"{fn} requires numeric elements, not {DescribeType(value)}"),
        };

        if (!double.IsFinite(result))
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                $"{fn} encountered a non-finite numeric value");
        }

        return result;
    }

    /// <summary>Extracts an exact <see cref="decimal"/> from a real numeric <see cref="CalcValue"/>.</summary>
    internal static decimal ToDecimal(CalcValue value, string fn, SourceSpan span) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        ComplexValue => throw new CalcError(
            ErrorKind.Type, span,
            $"{fn} requires real numeric elements, not complex numbers"),
        NaNValue => throw new CalcError(
            ErrorKind.Domain, span,
            $"{fn} does not accept NaN elements"),
        _ => throw new CalcError(
            ErrorKind.Type, span,
            $"{fn} requires numeric elements, not {DescribeType(value)}"),
    };

    /// <summary>Extracts a finite <see cref="Complex"/> from a real or complex <see cref="CalcValue"/>.</summary>
    internal static Complex ToComplex(CalcValue value, string fn, SourceSpan span)
    {
        Complex z = value switch
        {
            IntegerValue i => new Complex(i.Value, 0d),
            ScalarValue { Binary64Value: { } b } => new Complex(b, 0d),
            ScalarValue s => new Complex((double)s.Value, 0d),
            ComplexValue { Binary64Real: { } re, Binary64Imaginary: { } im } => new Complex(re, im),
            ComplexValue c => new Complex((double)c.Real, (double)c.Imaginary),
            NaNValue => throw new CalcError(
                ErrorKind.Domain, span,
                $"{fn} does not accept NaN elements"),
            _ => throw new CalcError(
                ErrorKind.Type, span,
                $"{fn} requires numeric elements, not {DescribeType(value)}"),
        };

        if (!double.IsFinite(z.Real) || !double.IsFinite(z.Imaginary))
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                $"{fn} encountered a non-finite complex value");
        }

        return z;
    }

    /// <summary>Extracts a dimensionless <see cref="int"/> argument.</summary>
    internal static int RequireInt(CalcValue arg, string fn, string paramName, SourceSpan span)
    {
        if (arg.Unit is not null)
        {
            throw new CalcError(
                ErrorKind.UnitMismatch, span,
                $"{fn} requires dimensionless integer {paramName}, got unit '{arg.Unit.Value.DisplayName}'");
        }

        switch (arg)
        {
            case IntegerValue i:
                if (i.Value < int.MinValue || i.Value > int.MaxValue)
                {
                    throw new CalcError(ErrorKind.Overflow, span, $"{fn} {paramName} {i.Value} is out of range");
                }

                return (int)i.Value;

            case ScalarValue { Binary64Value: { } b }:
                if (!double.IsFinite(b) || b != Math.Truncate(b))
                {
                    throw new CalcError(ErrorKind.Domain, span, $"{fn} requires an integer {paramName}");
                }

                if (b < int.MinValue || b > int.MaxValue)
                {
                    throw new CalcError(ErrorKind.Overflow, span, $"{fn} {paramName} is out of range");
                }

                return (int)b;

            case ScalarValue s:
                if (s.Value != Math.Truncate(s.Value))
                {
                    throw new CalcError(ErrorKind.Domain, span, $"{fn} requires an integer {paramName}");
                }

                if (s.Value < int.MinValue || s.Value > int.MaxValue)
                {
                    throw new CalcError(ErrorKind.Overflow, span, $"{fn} {paramName} is out of range");
                }

                return (int)s.Value;

            default:
                throw new CalcError(
                    ErrorKind.Type, span,
                    $"{fn} requires an integer {paramName}, not {DescribeType(arg)}");
        }
    }

    /// <summary>Extracts a real <see cref="MatrixValue"/> into a <c>double[,]</c> without boxing packed storage.</summary>
    internal static double[,] ExtractRealMatrix(MatrixValue m, string fn, SourceSpan span)
    {
        var rows = m.Rows;
        var cols = m.Cols;
        var data = new double[rows, cols];

        if (m.TryGetPackedFloat64Span(out var f64))
        {
            var idx = 0;
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++, idx++)
                {
                    var v = f64[idx];
                    if (double.IsNaN(v))
                    {
                        throw new CalcError(
                            ErrorKind.Domain, span,
                            $"{fn} does not accept NaN elements");
                    }

                    if (!double.IsFinite(v))
                    {
                        throw new CalcError(
                            ErrorKind.Overflow, span,
                            $"{fn} encountered a non-finite numeric value");
                    }

                    data[r, c] = v;
                }
            }

            return data;
        }

        if (m.TryGetPackedDecimalSpan(out var dec))
        {
            var hasNaN = m.HasNaN;
            var idx = 0;
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++, idx++)
                {
                    if (hasNaN && m.IsNaNAt(idx))
                    {
                        throw new CalcError(
                            ErrorKind.Domain, span,
                            $"{fn} does not accept NaN elements");
                    }

                    var v = (double)dec[idx];
                    if (!double.IsFinite(v))
                    {
                        throw new CalcError(
                            ErrorKind.Overflow, span,
                            $"{fn} encountered a non-finite numeric value");
                    }

                    data[r, c] = v;
                }
            }

            return data;
        }

        if (m.TryGetPackedInt64Span(out var i64))
        {
            var hasNaN = m.HasNaN;
            var idx = 0;
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++, idx++)
                {
                    if (hasNaN && m.IsNaNAt(idx))
                    {
                        throw new CalcError(
                            ErrorKind.Domain, span,
                            $"{fn} does not accept NaN elements");
                    }

                    data[r, c] = i64[idx];
                }
            }

            return data;
        }

        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                data[r, c] = ToDouble(m.At(r, c), fn, span);
            }
        }

        return data;
    }

    /// <summary>Extracts a real <see cref="MatrixValue"/> into a <c>double[,]</c>.</summary>
    internal static double[,] RequireRealMatrix(
        CalcValue arg, string fn, SourceSpan span, out MatrixValue matrix)
    {
        if (arg is not MatrixValue m)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"{fn} requires a matrix, not {DescribeType(arg)}");
        }

        if (m.Rows == 0 || m.Cols == 0)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"{fn} requires a non-empty matrix, got {m.Rows}×{m.Cols}");
        }

        matrix = m;
        return ExtractRealMatrix(m, fn, span);
    }

    /// <summary>Extracts a square real <see cref="MatrixValue"/> into a <c>double[,]</c>.</summary>
    internal static double[,] RequireSquareRealMatrix(
        CalcValue arg, string fn, SourceSpan span, out MatrixValue matrix)
    {
        var data = RequireRealMatrix(arg, fn, span, out matrix);
        if (matrix.Rows != matrix.Cols)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"{fn} requires a square matrix, got {matrix.Rows}×{matrix.Cols}");
        }

        return data;
    }

    /// <summary>Extracts a real <see cref="VectorValue"/> into a <c>double[]</c>.</summary>
    internal static double[] RequireRealVector(
        CalcValue arg, string fn, SourceSpan span, out VectorValue vector)
    {
        if (arg is not VectorValue v)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"{fn} requires a vector, not {DescribeType(arg)}");
        }

        vector = v;
        var data = new double[v.Length];
        if (v.IsPackedFloat64)
        {
            var f64 = v.AsFloat64Span();
            for (var i = 0; i < f64.Length; i++)
            {
                var x = f64[i];
                if (double.IsNaN(x))
                {
                    throw new CalcError(ErrorKind.Domain, span, $"{fn} does not accept NaN elements");
                }

                if (!double.IsFinite(x))
                {
                    throw new CalcError(ErrorKind.Overflow, span, $"{fn} encountered a non-finite numeric value");
                }

                data[i] = x;
            }

            return data;
        }

        if (v.IsPackedDecimal)
        {
            var dec = v.AsDecimalSpan();
            var hasNaN = v.HasNaN;
            for (var i = 0; i < dec.Length; i++)
            {
                if (hasNaN && v.IsNaNAt(i))
                {
                    throw new CalcError(ErrorKind.Domain, span, $"{fn} does not accept NaN elements");
                }

                var x = (double)dec[i];
                if (!double.IsFinite(x))
                {
                    throw new CalcError(ErrorKind.Overflow, span, $"{fn} encountered a non-finite numeric value");
                }

                data[i] = x;
            }

            return data;
        }

        if (v.IsPackedInt64)
        {
            var i64 = v.AsInt64Span();
            var hasNaN = v.HasNaN;
            for (var i = 0; i < i64.Length; i++)
            {
                if (hasNaN && v.IsNaNAt(i))
                {
                    throw new CalcError(ErrorKind.Domain, span, $"{fn} does not accept NaN elements");
                }

                data[i] = i64[i];
            }

            return data;
        }

        for (var i = 0; i < v.Length; i++)
        {
            data[i] = ToDouble(v.ElementAt(i), fn, span);
        }

        return data;
    }

    /// <summary>Extracts a complex <see cref="VectorValue"/> into a <c>Complex[]</c>.</summary>
    internal static Complex[] RequireComplexVector(
        CalcValue arg, string fn, SourceSpan span, out VectorValue vector)
    {
        if (arg is not VectorValue v)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"{fn} requires a vector, not {DescribeType(arg)}");
        }

        vector = v;
        var data = new Complex[v.Length];
        for (var i = 0; i < v.Length; i++)
        {
            data[i] = ToComplex(v.ElementAt(i), fn, span);
        }

        return data;
    }

    /// <summary>Extracts a square complex <see cref="MatrixValue"/> into a <c>Complex[,]</c>.</summary>
    internal static Complex[,] RequireSquareComplexMatrix(
        CalcValue arg, string fn, SourceSpan span, out MatrixValue matrix)
    {
        if (arg is not MatrixValue m)
        {
            throw new CalcError(
                ErrorKind.Type, span,
                $"{fn} requires a matrix, not {DescribeType(arg)}");
        }

        if (m.Rows != m.Cols || m.Rows == 0)
        {
            throw new CalcError(
                ErrorKind.DimensionMismatch, span,
                $"{fn} requires a square matrix, got {m.Rows}×{m.Cols}");
        }

        matrix = m;
        var data = new Complex[m.Rows, m.Cols];
        for (var r = 0; r < m.Rows; r++)
        {
            for (var c = 0; c < m.Cols; c++)
            {
                data[r, c] = ToComplex(m.At(r, c), fn, span);
            }
        }

        return data;
    }

    /// <summary>Converts a <see cref="double"/> to a <see cref="CalcValue"/> respecting decimal/float64 mode.</summary>
    internal static CalcValue FromDouble(
        double value,
        SourceSpan span,
        bool useFloat64,
        bool isFloat = true,
        bool tightenIntegral = true,
        double zeroSnapTol = 0d)
    {
        if (!double.IsFinite(value))
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                "result exceeds representable range");
        }

        if (zeroSnapTol > 0d && Math.Abs(value) <= zeroSnapTol)
        {
            value = 0d;
        }
        else if (value == 0d)
        {
            value = 0d; // normalize -0.0
        }

        if (useFloat64)
        {
            if (tightenIntegral && IsExactLong(value))
            {
                return new IntegerValue((long)value);
            }

            return new ScalarValue(DecimalShadow(value), IsFloat: isFloat, Binary64Value: value);
        }

        decimal dec;
        try
        {
            dec = (decimal)value;
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                "result exceeds representable decimal range");
        }

        if (dec == 0m)
        {
            dec = 0m;
        }

        // Snap near-integers within double-precision rounding noise when values are O(1) or larger.
        var rounded = Math.Round(dec, DecimalSnapPlaces, MidpointRounding.AwayFromZero);
        if (Math.Abs(dec) >= 1e-6m && Math.Abs(dec - rounded) <= Math.Abs(dec) * 1e-13m)
        {
            dec = rounded;
        }

        if (tightenIntegral && dec == Math.Truncate(dec) && dec >= long.MinValue && dec <= long.MaxValue)
        {
            return new IntegerValue((long)dec);
        }

        return new ScalarValue(dec, IsFloat: isFloat);
    }

    /// <summary>Converts an exact <see cref="decimal"/> into <see cref="IntegerValue"/> or <see cref="ScalarValue"/>.</summary>
    internal static CalcValue FromDecimal(decimal value, bool isFloat = false, bool tightenIntegral = true)
    {
        if (value == 0m)
        {
            value = 0m;
        }

        if (tightenIntegral && !isFloat && value == Math.Truncate(value) && value >= long.MinValue && value <= long.MaxValue)
        {
            return new IntegerValue((long)value);
        }

        if (tightenIntegral && value == Math.Truncate(value) && value >= long.MinValue && value <= long.MaxValue)
        {
            return new IntegerValue((long)value);
        }

        return new ScalarValue(value, IsFloat: isFloat);
    }

    /// <summary>
    /// Converts a <see cref="Complex"/> into a <see cref="CalcValue"/> (either real when
    /// <paramref name="collapseReal"/> is true and imaginary part is within <paramref name="imagSnapTol"/>,
    /// or <see cref="ComplexValue"/>).
    /// </summary>
    internal static CalcValue FromComplex(
        Complex z,
        SourceSpan span,
        bool useFloat64,
        double zeroSnapTol = 0d,
        double imagSnapTol = 0d,
        bool collapseReal = true,
        bool isFloat = true)
    {
        var re = z.Real;
        var im = z.Imaginary;
        if (!double.IsFinite(re) || !double.IsFinite(im))
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                "complex result exceeds representable range");
        }

        if (zeroSnapTol > 0d)
        {
            if (Math.Abs(re) <= zeroSnapTol)
            {
                re = 0d;
            }

            if (Math.Abs(im) <= zeroSnapTol)
            {
                im = 0d;
            }
        }

        if (imagSnapTol > 0d && Math.Abs(im) <= imagSnapTol)
        {
            im = 0d;
        }

        if (re == 0d)
        {
            re = 0d;
        }

        if (im == 0d)
        {
            im = 0d;
        }

        if (collapseReal && im == 0d)
        {
            return FromDouble(re, span, useFloat64, isFloat: isFloat, tightenIntegral: true);
        }

        if (useFloat64)
        {
            return new ComplexValue(DecimalShadow(re), DecimalShadow(im), re, im);
        }

        decimal dRe;
        decimal dIm;
        try
        {
            dRe = SnapDecimalNoise((decimal)re);
            dIm = SnapDecimalNoise((decimal)im);
        }
        catch (OverflowException)
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                "complex result exceeds representable decimal range");
        }

        if (collapseReal && dIm == 0m)
        {
            return FromDecimal(dRe, isFloat: isFloat);
        }

        return new ComplexValue(dRe, dIm);
    }

    /// <summary>Builds a packed <see cref="MatrixValue"/> from a <c>double[,]</c> without per-cell boxing.</summary>
    internal static MatrixValue ToMatrix(
        double[,] data,
        SourceSpan span,
        bool useFloat64,
        double zeroSnapTol = 0d,
        UnitDimension? unit = null) =>
        MatrixFromDoubles(data, span, useFloat64, zeroSnapTol, unit);

    /// <summary>Builds a packed <see cref="MatrixValue"/> from a <c>double[,]</c>.</summary>
    internal static MatrixValue MatrixFromDoubles(
        double[,] data,
        SourceSpan span,
        bool useFloat64,
        double zeroSnapTol = 0d,
        UnitDimension? unit = null)
    {
        var rows = data.GetLength(0);
        var cols = data.GetLength(1);
        var count = rows * cols;

        if (useFloat64)
        {
            var flat = new double[count];
            var idx = 0;
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++, idx++)
                {
                    var v = data[r, c];
                    if (!double.IsFinite(v))
                    {
                        throw new CalcError(
                            ErrorKind.Overflow, span,
                            "result exceeds representable range");
                    }

                    if (zeroSnapTol > 0d && Math.Abs(v) <= zeroSnapTol)
                    {
                        v = 0d;
                    }
                    else if (v == 0d)
                    {
                        v = 0d;
                    }

                    flat[idx] = v;
                }
            }

            return MatrixValue.WrapFloat64s(rows, cols, flat, isFloat: false) with { Unit = unit };
        }

        var decs = new decimal[count];
        var dIdx = 0;
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++, dIdx++)
            {
                var v = data[r, c];
                if (!double.IsFinite(v))
                {
                    throw new CalcError(
                        ErrorKind.Overflow, span,
                        "result exceeds representable range");
                }

                if (zeroSnapTol > 0d && Math.Abs(v) <= zeroSnapTol)
                {
                    v = 0d;
                }
                else if (v == 0d)
                {
                    v = 0d;
                }

                decimal dec;
                try
                {
                    dec = (decimal)v;
                }
                catch (OverflowException)
                {
                    throw new CalcError(
                        ErrorKind.Overflow, span,
                        "result exceeds representable decimal range");
                }

                decs[dIdx] = SnapDecimalNoise(dec);
            }
        }

        return MatrixValue.WrapDecimals(rows, cols, decs, isFloat: false) with { Unit = unit };
    }

    /// <summary>Builds a <see cref="MatrixValue"/> from a <c>Complex[,]</c>, packing as real when all entries collapse to real.</summary>
    internal static MatrixValue MatrixFromComplexes(
        Complex[,] data,
        SourceSpan span,
        bool useFloat64,
        double zeroSnapTol = 0d,
        double imagSnapTol = 0d,
        bool collapseReal = true,
        UnitDimension? unit = null)
    {
        var rows = data.GetLength(0);
        var cols = data.GetLength(1);

        if (collapseReal)
        {
            var allReal = true;
            for (var r = 0; r < rows && allReal; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    var z = data[r, c];
                    if (!double.IsFinite(z.Real) || !double.IsFinite(z.Imaginary))
                    {
                        throw new CalcError(
                            ErrorKind.Overflow, span,
                            "complex result exceeds representable range");
                    }

                    var tol = Math.Max(imagSnapTol, 1e-12 * Math.Abs(z.Real));
                    if (Math.Abs(z.Imaginary) > Math.Max(zeroSnapTol, tol))
                    {
                        allReal = false;
                        break;
                    }
                }
            }

            if (allReal)
            {
                var reals = new double[rows, cols];
                for (var r = 0; r < rows; r++)
                {
                    for (var c = 0; c < cols; c++)
                    {
                        reals[r, c] = data[r, c].Real;
                    }
                }

                return MatrixFromDoubles(reals, span, useFloat64, zeroSnapTol: zeroSnapTol, unit: unit);
            }
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(rows * cols);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var tol = Math.Max(imagSnapTol, 1e-12 * Math.Abs(data[r, c].Real));
                builder.Add(FromComplex(
                    data[r, c], span, useFloat64,
                    zeroSnapTol: zeroSnapTol,
                    imagSnapTol: collapseReal ? tol : 0d,
                    collapseReal: collapseReal));
            }
        }

        return new MatrixValue(rows, cols, builder.MoveToImmutable()) { Unit = unit };
    }

    /// <summary>Builds a packed <see cref="VectorValue"/> from a <c>double[]</c>.</summary>
    internal static VectorValue VectorFromDoubles(
        double[] data,
        SourceSpan span,
        bool useFloat64,
        double zeroSnapTol = 0d,
        UnitDimension? unit = null)
    {
        if (useFloat64)
        {
            var flat = new double[data.Length];
            for (var i = 0; i < data.Length; i++)
            {
                var v = data[i];
                if (!double.IsFinite(v))
                {
                    throw new CalcError(
                        ErrorKind.Overflow, span,
                        "result exceeds representable range");
                }

                if (zeroSnapTol > 0d && Math.Abs(v) <= zeroSnapTol)
                {
                    v = 0d;
                }
                else if (v == 0d)
                {
                    v = 0d;
                }

                flat[i] = v;
            }

            return VectorValue.WrapFloat64s(flat, isFloat: false) with { Unit = unit };
        }

        var decs = new decimal[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            var v = data[i];
            if (!double.IsFinite(v))
            {
                throw new CalcError(
                    ErrorKind.Overflow, span,
                    "result exceeds representable range");
            }

            if (zeroSnapTol > 0d && Math.Abs(v) <= zeroSnapTol)
            {
                v = 0d;
            }
            else if (v == 0d)
            {
                v = 0d;
            }

            decimal dec;
            try
            {
                dec = (decimal)v;
            }
            catch (OverflowException)
            {
                throw new CalcError(
                    ErrorKind.Overflow, span,
                    "result exceeds representable decimal range");
            }

            decs[i] = SnapDecimalNoise(dec);
        }

        return VectorValue.WrapDecimals(decs, isFloat: false) with { Unit = unit };
    }

    /// <summary>Builds a <see cref="VectorValue"/> from a <c>Complex[]</c>, packing as real when all entries collapse to real.</summary>
    internal static VectorValue VectorFromComplexes(
        Complex[] data,
        SourceSpan span,
        bool useFloat64,
        double zeroSnapTol = 0d,
        bool collapseReal = true,
        UnitDimension? unit = null)
    {
        if (collapseReal)
        {
            var allReal = true;
            for (var i = 0; i < data.Length; i++)
            {
                var z = data[i];
                if (!double.IsFinite(z.Real) || !double.IsFinite(z.Imaginary))
                {
                    throw new CalcError(
                        ErrorKind.Overflow, span,
                        "complex result exceeds representable range");
                }

                var imagTol = Math.Max(zeroSnapTol, 1e-12 * Math.Abs(z.Real));
                if (Math.Abs(z.Imaginary) > imagTol)
                {
                    allReal = false;
                    break;
                }
            }

            if (allReal)
            {
                var reals = new double[data.Length];
                for (var i = 0; i < data.Length; i++)
                {
                    reals[i] = data[i].Real;
                }

                return VectorFromDoubles(reals, span, useFloat64, zeroSnapTol: zeroSnapTol, unit: unit);
            }
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(data.Length);
        for (var i = 0; i < data.Length; i++)
        {
            var imagTol = collapseReal ? Math.Max(zeroSnapTol, 1e-12 * Math.Abs(data[i].Real)) : 0d;
            builder.Add(FromComplex(
                data[i], span, useFloat64,
                zeroSnapTol: zeroSnapTol,
                imagSnapTol: imagTol,
                collapseReal: collapseReal));
        }

        return new VectorValue(builder.MoveToImmutable()) { Unit = unit };
    }

    /// <summary>Applies an optional unit and magnitude scale fix-up to any numeric/collection result.</summary>
    internal static CalcValue AttachUnit(
        CalcValue value, UnitDimension? unit, decimal scaleFixup, SourceSpan span)
    {
        var scaled = scaleFixup == 1m ? value : ScaleValue(value, scaleFixup, span);
        return scaled with { Unit = unit };
    }

    /// <summary>Scales a scalar, complex, vector, or matrix value by <paramref name="factor"/>.</summary>
    internal static CalcValue ScaleValue(CalcValue value, decimal factor, SourceSpan span) => value switch
    {
        NaNValue => value,
        IntegerValue i => FromDecimal(i.Value * factor),
        ScalarValue { Binary64Value: { } b } s => FromDouble(b * (double)factor, span, useFloat64: true, isFloat: s.IsFloat, tightenIntegral: false),
        ScalarValue s => new ScalarValue(s.Value * factor, s.IsFloat),
        ComplexValue { Binary64Real: { } re, Binary64Imaginary: { } im } =>
            FromComplex(new Complex(re * (double)factor, im * (double)factor), span, useFloat64: true, collapseReal: false),
        ComplexValue c => new ComplexValue(c.Real * factor, c.Imaginary * factor),
        VectorValue v => ScaleVector(v, factor, span),
        MatrixValue m => ScaleMatrix(m, factor, span),
        _ => throw new CalcError(ErrorKind.Type, span, $"cannot scale {DescribeType(value)}"),
    };

    private static VectorValue ScaleVector(VectorValue vector, decimal factor, SourceSpan span)
    {
        if (vector.IsPackedFloat64)
        {
            var src = vector.AsFloat64Span();
            var dst = new double[src.Length];
            var dFactor = (double)factor;
            for (var i = 0; i < src.Length; i++)
            {
                var v = src[i];
                if (double.IsNaN(v))
                {
                    dst[i] = double.NaN;
                }
                else
                {
                    var scaled = v * dFactor;
                    if (!double.IsFinite(scaled))
                    {
                        throw new CalcError(ErrorKind.Overflow, span, "result exceeds representable range");
                    }

                    dst[i] = scaled;
                }
            }

            return VectorValue.WrapFloat64s(dst, vector.PackedIsFloat) with { Unit = vector.Unit };
        }

        if (vector.IsPackedDecimal)
        {
            var src = vector.AsDecimalSpan();
            var dst = new decimal[src.Length];
            var hasNaN = vector.HasNaN;
            for (var i = 0; i < src.Length; i++)
            {
                if (!hasNaN || !vector.IsNaNAt(i))
                {
                    dst[i] = src[i] * factor;
                }
            }

            return VectorValue.FromDecimals(
                System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dst),
                vector.PackedIsFloat,
                vector.NaNBits,
                vector.NaNCount) with
            {
                Unit = vector.Unit,
            };
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(vector.Length);
        for (var i = 0; i < vector.Length; i++)
        {
            builder.Add(ScaleValue(vector.ElementAt(i), factor, span));
        }

        return new VectorValue(builder.MoveToImmutable()) { Unit = vector.Unit };
    }

    private static MatrixValue ScaleMatrix(MatrixValue matrix, decimal factor, SourceSpan span)
    {
        if (matrix.TryGetPackedFloat64Span(out var f64))
        {
            var dst = new double[f64.Length];
            var dFactor = (double)factor;
            for (var i = 0; i < f64.Length; i++)
            {
                var v = f64[i];
                if (double.IsNaN(v))
                {
                    dst[i] = double.NaN;
                }
                else
                {
                    var scaled = v * dFactor;
                    if (!double.IsFinite(scaled))
                    {
                        throw new CalcError(ErrorKind.Overflow, span, "result exceeds representable range");
                    }

                    dst[i] = scaled;
                }
            }

            return MatrixValue.WrapFloat64s(matrix.Rows, matrix.Cols, dst, matrix.PackedIsFloat) with { Unit = matrix.Unit };
        }

        if (matrix.TryGetPackedDecimalSpan(out var dec))
        {
            var dst = new decimal[dec.Length];
            var hasNaN = matrix.HasNaN;
            for (var i = 0; i < dec.Length; i++)
            {
                if (!hasNaN || !matrix.IsNaNAt(i))
                {
                    dst[i] = dec[i] * factor;
                }
            }

            return MatrixValue.FromDecimals(
                matrix.Rows,
                matrix.Cols,
                System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(dst),
                matrix.PackedIsFloat,
                matrix.NaNBits,
                matrix.NaNCount) with
            {
                Unit = matrix.Unit,
            };
        }

        var builder = ImmutableArray.CreateBuilder<CalcValue>(matrix.Count);
        for (var i = 0; i < matrix.Count; i++)
        {
            builder.Add(ScaleValue(matrix.ElementAt(i), factor, span));
        }

        return MatrixValue.FromElements(matrix.Rows, matrix.Cols, builder.MoveToImmutable()) with { Unit = matrix.Unit };
    }

    /// <summary>Computes the maximum absolute element magnitude of a real matrix.</summary>
    internal static double MaxAbs(double[,] data)
    {
        var max = 0d;
        var rows = data.GetLength(0);
        var cols = data.GetLength(1);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var v = Math.Abs(data[r, c]);
                if (v > max)
                {
                    max = v;
                }
            }
        }

        return max;
    }

    /// <summary>Computes the Euclidean 2-norm of a slice without intermediate overflow.</summary>
    internal static double Hypot(double a, double b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        if (a < b)
        {
            (a, b) = (b, a);
        }

        if (a == 0d)
        {
            return 0d;
        }

        var r = b / a;
        return a * Math.Sqrt(1d + (r * r));
    }

    /// <summary>Validates that matrix dimensions do not exceed <see cref="MaxMatrixDimension"/>.</summary>
    internal static void ValidateMatrixDimensions(int rows, int cols, string fn, SourceSpan span)
    {
        if (rows > MaxMatrixDimension || cols > MaxMatrixDimension)
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                $"{fn} result ({rows}×{cols}) exceeds the maximum matrix dimension of {MaxMatrixDimension}×{MaxMatrixDimension}");
        }
    }

    /// <summary>Validates that vector length does not exceed <see cref="MaxVectorLength"/>.</summary>
    internal static void ValidateVectorLength(long length, string fn, SourceSpan span)
    {
        if (length > MaxVectorLength)
        {
            throw new CalcError(
                ErrorKind.Overflow, span,
                $"{fn} length {length} exceeds the maximum vector length of {MaxVectorLength}");
        }
    }

    /// <summary>Human-readable type label for error messages.</summary>
    internal static string DescribeType(CalcValue value) => value switch
    {
        IntegerValue => "an integer",
        ScalarValue => "a number",
        ComplexValue => "a complex number",
        BooleanValue => "a boolean",
        StringValue => "a string",
        VectorValue => "a vector",
        MatrixValue => "a matrix",
        RecordValue => "a record",
        PlotValue => "a plot",
        FunctionValue => "a function",
        NaNValue => "NaN",
        _ => value.GetType().Name,
    };

    private static decimal SnapDecimalNoise(decimal value)
    {
        if (value == 0m)
        {
            return 0m;
        }

        var rounded = Math.Round(value, DecimalSnapPlaces, MidpointRounding.AwayFromZero);
        if (Math.Abs(value) >= 1e-6m && Math.Abs(value - rounded) <= Math.Abs(value) * 1e-13m)
        {
            return rounded;
        }

        return value;
    }

    private static bool IsExactLong(double value) =>
        value >= long.MinValue && value <= long.MaxValue && value == Math.Truncate(value);

    private static decimal DecimalShadow(double value)
    {
        try
        {
            return (decimal)value;
        }
        catch (OverflowException)
        {
            return decimal.Zero;
        }
    }
}
