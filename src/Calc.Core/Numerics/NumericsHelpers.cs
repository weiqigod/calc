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
        for (var i = 0; i < matrix.Elements.Length; i++)
        {
            if (matrix.Elements[i] is ComplexValue)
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
        var data = new double[m.Rows, m.Cols];
        for (var r = 0; r < m.Rows; r++)
        {
            for (var c = 0; c < m.Cols; c++)
            {
                data[r, c] = ToDouble(m.At(r, c), fn, span);
            }
        }

        return data;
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

    /// <summary>Builds a <see cref="MatrixValue"/> from a <c>double[,]</c>.</summary>
    internal static MatrixValue MatrixFromDoubles(
        double[,] data,
        SourceSpan span,
        bool useFloat64,
        double zeroSnapTol = 0d,
        UnitDimension? unit = null)
    {
        var rows = data.GetLength(0);
        var cols = data.GetLength(1);
        var builder = ImmutableArray.CreateBuilder<CalcValue>(rows * cols);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                builder.Add(FromDouble(data[r, c], span, useFloat64, zeroSnapTol: zeroSnapTol));
            }
        }

        return new MatrixValue(rows, cols, builder.MoveToImmutable()) { Unit = unit };
    }

    /// <summary>Builds a <see cref="MatrixValue"/> from a <c>Complex[,]</c>.</summary>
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

    /// <summary>Builds a <see cref="VectorValue"/> from a <c>double[]</c>.</summary>
    internal static VectorValue VectorFromDoubles(
        double[] data,
        SourceSpan span,
        bool useFloat64,
        double zeroSnapTol = 0d,
        UnitDimension? unit = null)
    {
        var builder = ImmutableArray.CreateBuilder<CalcValue>(data.Length);
        for (var i = 0; i < data.Length; i++)
        {
            builder.Add(FromDouble(data[i], span, useFloat64, zeroSnapTol: zeroSnapTol));
        }

        return new VectorValue(builder.MoveToImmutable()) { Unit = unit };
    }

    /// <summary>Builds a <see cref="VectorValue"/> from a <c>Complex[]</c>.</summary>
    internal static VectorValue VectorFromComplexes(
        Complex[] data,
        SourceSpan span,
        bool useFloat64,
        double zeroSnapTol = 0d,
        bool collapseReal = true,
        UnitDimension? unit = null)
    {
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
        var builder = ImmutableArray.CreateBuilder<CalcValue>(vector.Length);
        for (var i = 0; i < vector.Length; i++)
        {
            builder.Add(ScaleValue(vector.ElementAt(i), factor, span));
        }

        return new VectorValue(builder.MoveToImmutable()) { Unit = vector.Unit };
    }

    private static MatrixValue ScaleMatrix(MatrixValue matrix, decimal factor, SourceSpan span)
    {
        var builder = ImmutableArray.CreateBuilder<CalcValue>(matrix.Elements.Length);
        for (var i = 0; i < matrix.Elements.Length; i++)
        {
            builder.Add(ScaleValue(matrix.Elements[i], factor, span));
        }

        return new MatrixValue(matrix.Rows, matrix.Cols, builder.MoveToImmutable()) { Unit = matrix.Unit };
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
