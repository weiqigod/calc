using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Calc.Core.Types;

/// <summary>
/// A 2-D matrix stored row-major as <c>Rows * Cols</c> elements (engineering §13.2).
/// Supports both general boxed <see cref="CalcValue"/> storage and compact packed numeric
/// storage (<see cref="long"/>, <see cref="decimal"/>, <see cref="double"/>) with an
/// optional 1-bit-per-element NaN bitset so large numeric matrices avoid per-cell object
/// boxing while keeping full structural equality, immutability, and backward compatibility.
/// </summary>
public sealed record MatrixValue : CalcValue
{
    private enum StorageKind : byte
    {
        General = 0,
        PackedInt64 = 1,
        PackedDecimal = 2,
        PackedFloat64 = 3,
    }

    private StorageKind _storageKind;
    private ImmutableArray<CalcValue> _elements;
    private ImmutableArray<long> _int64s;
    private ImmutableArray<decimal> _decimals;
    private ImmutableArray<double> _float64s;
    private ImmutableArray<ulong> _nanBits;
    private int _nanCount;
    private bool _packedIsFloat;
    private ImmutableArray<CalcValue> _materializedElements;

    /// <summary>Number of rows in the matrix.</summary>
    public int Rows { get; init; }

    /// <summary>Number of columns in the matrix.</summary>
    public int Cols { get; init; }

    /// <summary>Creates a matrix backed by general <see cref="CalcValue"/> elements (row-major).</summary>
    /// <param name="rows">Number of rows.</param>
    /// <param name="cols">Number of columns.</param>
    /// <param name="elements">Row-major immutable element array.</param>
    public MatrixValue(int rows, int cols, ImmutableArray<CalcValue> elements)
    {
        Rows = rows;
        Cols = cols;
        _storageKind = StorageKind.General;
        _elements = elements.IsDefault ? ImmutableArray<CalcValue>.Empty : elements;
    }

    /// <summary>Copy constructor preserving packed storage across <c>with</c> expressions.</summary>
    private MatrixValue(MatrixValue original)
        : base(original)
    {
        Rows = original.Rows;
        Cols = original.Cols;
        _storageKind = original._storageKind;
        _elements = original._elements;
        _int64s = original._int64s;
        _decimals = original._decimals;
        _float64s = original._float64s;
        _nanBits = original._nanBits;
        _nanCount = original._nanCount;
        _packedIsFloat = original._packedIsFloat;
        _materializedElements = original._materializedElements;
    }

    private MatrixValue(
        int rows,
        int cols,
        StorageKind storageKind,
        ImmutableArray<long> int64s,
        ImmutableArray<decimal> decimals,
        ImmutableArray<double> float64s,
        ImmutableArray<ulong> nanBits,
        int nanCount,
        bool packedIsFloat)
    {
        Rows = rows;
        Cols = cols;
        _storageKind = storageKind;
        _int64s = int64s;
        _decimals = decimals;
        _float64s = float64s;
        _nanBits = nanBits;
        _nanCount = nanCount;
        _packedIsFloat = packedIsFloat;
    }

    /// <summary>
    /// The boxed row-major element array. For packed numeric matrices this is materialized
    /// lazily on first access; prefer <see cref="Count"/>, <see cref="At"/>,
    /// <see cref="ElementAt"/>, and the packed span accessors on hot paths.
    /// </summary>
    public ImmutableArray<CalcValue> Elements
    {
        get => GetElements();
        init
        {
            _storageKind = StorageKind.General;
            _elements = value.IsDefault ? ImmutableArray<CalcValue>.Empty : value;
            _int64s = default;
            _decimals = default;
            _float64s = default;
            _nanBits = default;
            _nanCount = 0;
            _packedIsFloat = false;
            _materializedElements = default;
        }
    }

    /// <summary>Total number of elements (<c>Rows * Cols</c>), computed in O(1) without boxing.</summary>
    public int Count => _storageKind switch
    {
        StorageKind.PackedInt64 => _int64s.Length,
        StorageKind.PackedDecimal => _decimals.Length,
        StorageKind.PackedFloat64 => _float64s.Length,
        _ => _elements.Length,
    };

    /// <summary><see langword="true"/> when the matrix has zero elements.</summary>
    public bool IsEmpty => Count == 0;

    /// <summary><see langword="true"/> when backed by a packed <see cref="long"/> array.</summary>
    public bool IsPackedInt64 => _storageKind == StorageKind.PackedInt64;

    /// <summary><see langword="true"/> when backed by a packed <see cref="decimal"/> array.</summary>
    public bool IsPackedDecimal => _storageKind == StorageKind.PackedDecimal;

    /// <summary><see langword="true"/> when backed by a packed <see cref="double"/> array.</summary>
    public bool IsPackedFloat64 => _storageKind == StorageKind.PackedFloat64;

    /// <summary><see langword="true"/> when backed by any packed numeric representation.</summary>
    public bool IsPackedNumeric => _storageKind != StorageKind.General;

    /// <summary>
    /// For packed decimal or float64 matrices, whether non-NaN elements carry <c>IsFloat = true</c>.
    /// Always <see langword="false"/> for packed int64 matrices.
    /// </summary>
    public bool PackedIsFloat => _packedIsFloat;

    /// <summary><see langword="true"/> when any element is <see cref="NaNValue"/>.</summary>
    public bool HasNaN => _storageKind switch
    {
        StorageKind.PackedInt64 or StorageKind.PackedDecimal or StorageKind.PackedFloat64 => _nanCount > 0,
        _ => ContainsBoxedNaN(),
    };

    /// <summary>Count of non-NaN elements.</summary>
    public int NonNaNCount => _storageKind switch
    {
        StorageKind.PackedInt64 or StorageKind.PackedDecimal or StorageKind.PackedFloat64 => Count - _nanCount,
        _ => CountBoxedNonNaN(),
    };

    /// <summary>Internal access to the NaN bitset for zero-copy conversions and transforms.</summary>
    internal ImmutableArray<ulong> NaNBits => _nanBits;

    /// <summary>Internal count of NaN entries for packed matrices.</summary>
    internal int NaNCount => _nanCount;

    /// <summary>Creates a packed int64 matrix with an optional NaN bitset.</summary>
    /// <param name="rows">Number of rows.</param>
    /// <param name="cols">Number of columns.</param>
    /// <param name="values">Row-major packed 64-bit integer array of length <c>rows * cols</c>.</param>
    /// <param name="nanBits">Optional 1-bit-per-element NaN mask (default when dense).</param>
    /// <param name="nanCount">Number of set bits in <paramref name="nanBits"/>.</param>
    /// <returns>A packed <see cref="MatrixValue"/>.</returns>
    public static MatrixValue FromInt64s(
        int rows,
        int cols,
        ImmutableArray<long> values,
        ImmutableArray<ulong> nanBits = default,
        int nanCount = 0)
    {
        var arr = values.IsDefault ? ImmutableArray<long>.Empty : values;
        ValidateDimensions(rows, cols, arr.Length);
        return new(
            rows,
            cols,
            StorageKind.PackedInt64,
            arr,
            default,
            default,
            nanCount > 0 ? nanBits : default,
            nanCount,
            packedIsFloat: false);
    }

    /// <summary>Creates a packed decimal matrix with an optional NaN bitset.</summary>
    /// <param name="rows">Number of rows.</param>
    /// <param name="cols">Number of columns.</param>
    /// <param name="values">Row-major packed decimal array of length <c>rows * cols</c>.</param>
    /// <param name="isFloat">Whether materialized elements carry <c>IsFloat = true</c>.</param>
    /// <param name="nanBits">Optional 1-bit-per-element NaN mask (default when dense).</param>
    /// <param name="nanCount">Number of set bits in <paramref name="nanBits"/>.</param>
    /// <returns>A packed <see cref="MatrixValue"/>.</returns>
    public static MatrixValue FromDecimals(
        int rows,
        int cols,
        ImmutableArray<decimal> values,
        bool isFloat = true,
        ImmutableArray<ulong> nanBits = default,
        int nanCount = 0)
    {
        var arr = values.IsDefault ? ImmutableArray<decimal>.Empty : values;
        ValidateDimensions(rows, cols, arr.Length);
        return new(
            rows,
            cols,
            StorageKind.PackedDecimal,
            default,
            arr,
            default,
            nanCount > 0 ? nanBits : default,
            nanCount,
            isFloat);
    }

    /// <summary>Creates a packed IEEE-754 binary64 matrix (NaN entries encoded via <see cref="double.NaN"/>).</summary>
    /// <param name="rows">Number of rows.</param>
    /// <param name="cols">Number of columns.</param>
    /// <param name="values">Row-major packed double array of length <c>rows * cols</c>.</param>
    /// <param name="isFloat">Whether materialized non-NaN elements carry <c>IsFloat = true</c>.</param>
    /// <returns>A packed <see cref="MatrixValue"/>.</returns>
    public static MatrixValue FromFloat64s(
        int rows,
        int cols,
        ImmutableArray<double> values,
        bool isFloat = true)
    {
        var arr = values.IsDefault ? ImmutableArray<double>.Empty : values;
        ValidateDimensions(rows, cols, arr.Length);
        var nanCount = 0;
        var span = arr.AsSpan();
        for (var i = 0; i < span.Length; i++)
        {
            if (double.IsNaN(span[i]))
            {
                nanCount++;
            }
        }

        return new(
            rows,
            cols,
            StorageKind.PackedFloat64,
            default,
            default,
            arr,
            default,
            nanCount,
            isFloat);
    }

    /// <summary>Creates a packed <see cref="MatrixValue"/> adopting an already-owned <see cref="long"/> array without copying.</summary>
    /// <param name="rows">Number of rows.</param>
    /// <param name="cols">Number of columns.</param>
    /// <param name="values">Owned row-major array; caller must not mutate after calling.</param>
    /// <param name="nanBits">Optional owned NaN bitset array.</param>
    /// <param name="nanCount">Number of NaN elements.</param>
    /// <returns>A packed <see cref="MatrixValue"/>.</returns>
    public static MatrixValue WrapInt64s(
        int rows,
        int cols,
        long[] values,
        ulong[]? nanBits = null,
        int nanCount = 0) =>
        FromInt64s(
            rows,
            cols,
            ImmutableCollectionsMarshal.AsImmutableArray(values),
            nanBits is not null && nanCount > 0
                ? ImmutableCollectionsMarshal.AsImmutableArray(nanBits)
                : default,
            nanCount);

    /// <summary>Creates a packed <see cref="MatrixValue"/> adopting an already-owned <see cref="decimal"/> array without copying.</summary>
    /// <param name="rows">Number of rows.</param>
    /// <param name="cols">Number of columns.</param>
    /// <param name="values">Owned row-major array; caller must not mutate after calling.</param>
    /// <param name="isFloat">Whether elements carry <c>IsFloat = true</c>.</param>
    /// <param name="nanBits">Optional owned NaN bitset array.</param>
    /// <param name="nanCount">Number of NaN elements.</param>
    /// <returns>A packed <see cref="MatrixValue"/>.</returns>
    public static MatrixValue WrapDecimals(
        int rows,
        int cols,
        decimal[] values,
        bool isFloat = true,
        ulong[]? nanBits = null,
        int nanCount = 0) =>
        FromDecimals(
            rows,
            cols,
            ImmutableCollectionsMarshal.AsImmutableArray(values),
            isFloat,
            nanBits is not null && nanCount > 0
                ? ImmutableCollectionsMarshal.AsImmutableArray(nanBits)
                : default,
            nanCount);

    /// <summary>Creates a packed <see cref="MatrixValue"/> adopting an already-owned <see cref="double"/> array without copying.</summary>
    /// <param name="rows">Number of rows.</param>
    /// <param name="cols">Number of columns.</param>
    /// <param name="values">Owned row-major array; caller must not mutate after calling.</param>
    /// <param name="isFloat">Whether non-NaN elements carry <c>IsFloat = true</c>.</param>
    /// <returns>A packed <see cref="MatrixValue"/>.</returns>
    public static MatrixValue WrapFloat64s(
        int rows,
        int cols,
        double[] values,
        bool isFloat = true) =>
        FromFloat64s(rows, cols, ImmutableCollectionsMarshal.AsImmutableArray(values), isFloat);

    /// <summary>
    /// Builds a packed NaN bitset for <paramref name="length"/> elements with the specified
    /// indices marked NaN.
    /// </summary>
    /// <param name="length">Total matrix element count.</param>
    /// <param name="nanIndices">Zero-based row-major indices that are NaN.</param>
    /// <returns>An immutable bitset suitable for <see cref="FromInt64s"/> or <see cref="FromDecimals"/>.</returns>
    public static ImmutableArray<ulong> CreateNaNBitset(int length, IEnumerable<int> nanIndices) =>
        VectorValue.CreateNaNBitset(length, nanIndices);

    /// <summary>
    /// Packs homogeneous numeric <paramref name="elements"/> into compact storage when every
    /// non-NaN element shares the same numeric representation (<see cref="IntegerValue"/>,
    /// decimal <see cref="ScalarValue"/> with uniform <c>IsFloat</c>, or binary64
    /// <see cref="ScalarValue"/> with uniform <c>IsFloat</c>); otherwise returns a general
    /// boxed <see cref="MatrixValue"/>.
    /// </summary>
    /// <param name="rows">Number of rows.</param>
    /// <param name="cols">Number of columns.</param>
    /// <param name="elements">Row-major elements (expected to be dimensionless; attach unit separately).</param>
    /// <returns>A packed or general <see cref="MatrixValue"/>.</returns>
    public static MatrixValue FromElements(int rows, int cols, ImmutableArray<CalcValue> elements)
    {
        if (elements.IsDefaultOrEmpty || elements.Length != rows * cols)
        {
            return new MatrixValue(rows, cols, elements);
        }

        var kind = StorageKind.General;
        var isFloat = false;
        var hasKind = false;
        var nanCount = 0;

        for (var i = 0; i < elements.Length; i++)
        {
            var e = elements[i];
            if (e.Unit is not null)
            {
                return new MatrixValue(rows, cols, elements);
            }

            switch (e)
            {
                case NaNValue:
                    nanCount++;
                    break;

                case IntegerValue:
                    if (!hasKind)
                    {
                        kind = StorageKind.PackedInt64;
                        hasKind = true;
                    }
                    else if (kind != StorageKind.PackedInt64)
                    {
                        return new MatrixValue(rows, cols, elements);
                    }

                    break;

                case ScalarValue { Binary64Value: not null } s64:
                    if (!hasKind)
                    {
                        kind = StorageKind.PackedFloat64;
                        isFloat = s64.IsFloat;
                        hasKind = true;
                    }
                    else if (kind != StorageKind.PackedFloat64 || isFloat != s64.IsFloat)
                    {
                        return new MatrixValue(rows, cols, elements);
                    }

                    break;

                case ScalarValue sDec:
                    if (!hasKind)
                    {
                        kind = StorageKind.PackedDecimal;
                        isFloat = sDec.IsFloat;
                        hasKind = true;
                    }
                    else if (kind != StorageKind.PackedDecimal || isFloat != sDec.IsFloat)
                    {
                        return new MatrixValue(rows, cols, elements);
                    }

                    break;

                default:
                    return new MatrixValue(rows, cols, elements);
            }
        }

        if (!hasKind)
        {
            return new MatrixValue(rows, cols, elements);
        }

        var len = elements.Length;
        switch (kind)
        {
            case StorageKind.PackedInt64:
                {
                    var dst = new long[len];
                    var nanBits = nanCount > 0 ? new ulong[(len + 63) >> 6] : null;
                    for (var i = 0; i < len; i++)
                    {
                        if (elements[i] is IntegerValue iv)
                        {
                            dst[i] = iv.Value;
                        }
                        else
                        {
                            nanBits![i >> 6] |= 1UL << (i & 63);
                        }
                    }

                    return WrapInt64s(rows, cols, dst, nanBits, nanCount);
                }

            case StorageKind.PackedDecimal:
                {
                    var dst = new decimal[len];
                    var nanBits = nanCount > 0 ? new ulong[(len + 63) >> 6] : null;
                    for (var i = 0; i < len; i++)
                    {
                        if (elements[i] is ScalarValue sv)
                        {
                            dst[i] = sv.Value;
                        }
                        else
                        {
                            nanBits![i >> 6] |= 1UL << (i & 63);
                        }
                    }

                    return WrapDecimals(rows, cols, dst, isFloat, nanBits, nanCount);
                }

            case StorageKind.PackedFloat64:
                {
                    var dst = new double[len];
                    for (var i = 0; i < len; i++)
                    {
                        dst[i] = elements[i] is ScalarValue { Binary64Value: { } b } ? b : double.NaN;
                    }

                    return WrapFloat64s(rows, cols, dst, isFloat);
                }

            default:
                return new MatrixValue(rows, cols, elements);
        }
    }

    /// <summary>Tries to obtain the underlying packed <see cref="long"/> span.</summary>
    /// <param name="span">The row-major packed int64 span when backed by <see cref="IsPackedInt64"/>.</param>
    /// <returns><see langword="true"/> when this matrix uses packed int64 storage.</returns>
    public bool TryGetPackedInt64Span(out ReadOnlySpan<long> span)
    {
        if (_storageKind == StorageKind.PackedInt64)
        {
            span = _int64s.AsSpan();
            return true;
        }

        span = default;
        return false;
    }

    /// <summary>Tries to obtain the underlying packed <see cref="decimal"/> span.</summary>
    /// <param name="span">The row-major packed decimal span when backed by <see cref="IsPackedDecimal"/>.</param>
    /// <returns><see langword="true"/> when this matrix uses packed decimal storage.</returns>
    public bool TryGetPackedDecimalSpan(out ReadOnlySpan<decimal> span)
    {
        if (_storageKind == StorageKind.PackedDecimal)
        {
            span = _decimals.AsSpan();
            return true;
        }

        span = default;
        return false;
    }

    /// <summary>Tries to obtain the underlying packed <see cref="double"/> span.</summary>
    /// <param name="span">The row-major packed binary64 span when backed by <see cref="IsPackedFloat64"/>.</param>
    /// <returns><see langword="true"/> when this matrix uses packed float64 storage.</returns>
    public bool TryGetPackedFloat64Span(out ReadOnlySpan<double> span)
    {
        if (_storageKind == StorageKind.PackedFloat64)
        {
            span = _float64s.AsSpan();
            return true;
        }

        span = default;
        return false;
    }

    /// <summary>Returns the underlying packed <see cref="long"/> span. Requires <see cref="IsPackedInt64"/>.</summary>
    /// <returns>Read-only span of packed 64-bit integers.</returns>
    public ReadOnlySpan<long> AsInt64Span() =>
        _storageKind == StorageKind.PackedInt64
            ? _int64s.AsSpan()
            : throw new InvalidOperationException("matrix is not backed by packed int64 storage");

    /// <summary>Returns the underlying packed <see cref="decimal"/> span. Requires <see cref="IsPackedDecimal"/>.</summary>
    /// <returns>Read-only span of packed decimals.</returns>
    public ReadOnlySpan<decimal> AsDecimalSpan() =>
        _storageKind == StorageKind.PackedDecimal
            ? _decimals.AsSpan()
            : throw new InvalidOperationException("matrix is not backed by packed decimal storage");

    /// <summary>Returns the underlying packed <see cref="double"/> span. Requires <see cref="IsPackedFloat64"/>.</summary>
    /// <returns>Read-only span of packed binary64 values.</returns>
    public ReadOnlySpan<double> AsFloat64Span() =>
        _storageKind == StorageKind.PackedFloat64
            ? _float64s.AsSpan()
            : throw new InvalidOperationException("matrix is not backed by packed float64 storage");

    /// <summary>Returns <see langword="true"/> when the row-major element at <paramref name="index"/> is NaN.</summary>
    /// <param name="index">Zero-based row-major index.</param>
    /// <returns><see langword="true"/> if element <paramref name="index"/> is NaN.</returns>
    public bool IsNaNAt(int index) => _storageKind switch
    {
        StorageKind.PackedInt64 or StorageKind.PackedDecimal =>
            !_nanBits.IsDefaultOrEmpty && ((_nanBits[index >> 6] & (1UL << (index & 63))) != 0UL),
        StorageKind.PackedFloat64 => double.IsNaN(_float64s[index]),
        _ => _elements[index] is NaNValue,
    };

    /// <summary>Returns <see langword="true"/> when the element at (<paramref name="row"/>, <paramref name="col"/>) is NaN.</summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="col">Zero-based column index.</param>
    /// <returns><see langword="true"/> if the element is NaN.</returns>
    public bool IsNaNAt(int row, int col) => IsNaNAt((row * Cols) + col);

    /// <summary>
    /// The element at (<paramref name="row"/>, <paramref name="col"/>), 0-based, row-major,
    /// without materializing the full boxed element array.
    /// </summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="col">Zero-based column index.</param>
    /// <returns>The element value at (<paramref name="row"/>, <paramref name="col"/>).</returns>
    public CalcValue At(int row, int col) => ElementAt((row * Cols) + col);

    /// <summary>
    /// Returns the element at row-major <paramref name="index"/> as a <see cref="CalcValue"/>
    /// without materializing the whole matrix.
    /// </summary>
    /// <param name="index">Zero-based row-major element index.</param>
    /// <returns>The element value at <paramref name="index"/>.</returns>
    public CalcValue ElementAt(int index) => _storageKind switch
    {
        StorageKind.PackedInt64 => IsNaNAt(index)
            ? new NaNValue()
            : new IntegerValue(_int64s[index]),
        StorageKind.PackedDecimal => IsNaNAt(index)
            ? new NaNValue()
            : new ScalarValue(_decimals[index], _packedIsFloat),
        StorageKind.PackedFloat64 => double.IsNaN(_float64s[index])
            ? new NaNValue()
            : BoxFloat64(_float64s[index], _packedIsFloat),
        _ => _elements[index],
    };

    /// <summary>
    /// Returns a row-major flat <see cref="VectorValue"/> sharing this matrix's underlying
    /// packed numeric buffer and <see cref="CalcValue.Unit"/> in O(1) without boxing.
    /// </summary>
    /// <returns>A row-major <see cref="VectorValue"/> with identical elements and unit.</returns>
    public VectorValue ToFlatVector()
    {
        var vec = _storageKind switch
        {
            StorageKind.PackedInt64 => VectorValue.FromInt64s(_int64s, _nanBits, _nanCount),
            StorageKind.PackedDecimal => VectorValue.FromDecimals(_decimals, _packedIsFloat, _nanBits, _nanCount),
            StorageKind.PackedFloat64 => VectorValue.FromFloat64s(_float64s, _packedIsFloat),
            _ => new VectorValue(_elements),
        };
        return Unit is { } u ? vec with { Unit = u } : vec;
    }

    /// <inheritdoc/>
    public bool Equals(MatrixValue? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (Unit != other.Unit || Rows != other.Rows || Cols != other.Cols || Count != other.Count)
        {
            return false;
        }

        if (_storageKind == other._storageKind)
        {
            switch (_storageKind)
            {
                case StorageKind.General:
                    return _elements.SequenceEqual(other._elements);

                case StorageKind.PackedInt64:
                    if (_nanCount != other._nanCount)
                    {
                        return false;
                    }

                    if (_nanCount == 0)
                    {
                        return _int64s.AsSpan().SequenceEqual(other._int64s.AsSpan());
                    }

                    for (var i = 0; i < _int64s.Length; i++)
                    {
                        var lNan = IsNaNAt(i);
                        if (lNan != other.IsNaNAt(i))
                        {
                            return false;
                        }

                        if (!lNan && _int64s[i] != other._int64s[i])
                        {
                            return false;
                        }
                    }

                    return true;

                case StorageKind.PackedDecimal:
                    if (_nanCount != other._nanCount || _packedIsFloat != other._packedIsFloat)
                    {
                        return false;
                    }

                    if (_nanCount == 0)
                    {
                        return _decimals.AsSpan().SequenceEqual(other._decimals.AsSpan());
                    }

                    for (var i = 0; i < _decimals.Length; i++)
                    {
                        var lNan = IsNaNAt(i);
                        if (lNan != other.IsNaNAt(i))
                        {
                            return false;
                        }

                        if (!lNan && _decimals[i] != other._decimals[i])
                        {
                            return false;
                        }
                    }

                    return true;

                case StorageKind.PackedFloat64:
                    if (_nanCount != other._nanCount || _packedIsFloat != other._packedIsFloat)
                    {
                        return false;
                    }

                    for (var i = 0; i < _float64s.Length; i++)
                    {
                        var l = _float64s[i];
                        var r = other._float64s[i];
                        var lNan = double.IsNaN(l);
                        if (lNan != double.IsNaN(r))
                        {
                            return false;
                        }

                        if (!lNan && !l.Equals(r))
                        {
                            return false;
                        }
                    }

                    return true;
            }
        }

        var len = Count;
        for (var i = 0; i < len; i++)
        {
            if (!ElementAt(i).Equals(other.ElementAt(i)))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Unit);
        hash.Add(Rows);
        hash.Add(Cols);
        var len = Count;
        for (var i = 0; i < len; i++)
        {
            hash.Add(ElementAt(i));
        }

        return hash.ToHashCode();
    }

    private ImmutableArray<CalcValue> GetElements()
    {
        if (_storageKind == StorageKind.General)
        {
            return _elements;
        }

        if (!_materializedElements.IsDefault)
        {
            return _materializedElements;
        }

        var len = Count;
        var builder = ImmutableArray.CreateBuilder<CalcValue>(len);
        for (var i = 0; i < len; i++)
        {
            builder.Add(ElementAt(i));
        }

        var materialized = builder.MoveToImmutable();
        _materializedElements = materialized;
        return materialized;
    }

    private bool ContainsBoxedNaN()
    {
        for (var i = 0; i < _elements.Length; i++)
        {
            if (_elements[i] is NaNValue)
            {
                return true;
            }
        }

        return false;
    }

    private int CountBoxedNonNaN()
    {
        var count = 0;
        for (var i = 0; i < _elements.Length; i++)
        {
            if (_elements[i] is not NaNValue)
            {
                count++;
            }
        }

        return count;
    }

    private static void ValidateDimensions(int rows, int cols, int length)
    {
        if (rows < 0 || cols < 0 || (long)rows * cols != length)
        {
            throw new ArgumentException(
                $"Matrix dimensions {rows}x{cols} do not match element count {length}.");
        }
    }

    private static ScalarValue BoxFloat64(double value, bool isFloat)
    {
        decimal shadow;
        try
        {
            shadow = (decimal)value;
        }
        catch (OverflowException)
        {
            shadow = decimal.Zero;
        }

        return new ScalarValue(shadow, isFloat, value);
    }
}
