using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Calc.Core.Types;

/// <summary>
/// A 1-D vector of values (engineering §2.1, spec §7). Immutable via
/// <see cref="ImmutableArray{T}"/>. Supports both general boxed elements and compact
/// packed numeric storage (<see cref="long"/>, <see cref="decimal"/>, <see cref="double"/>)
/// with an optional 1-bit-per-element NaN bitset so million-element numeric columns avoid
/// per-cell object boxing while keeping full structural equality and immutability.
/// </summary>
public sealed record VectorValue : CalcValue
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

    /// <summary>Creates a vector backed by general <see cref="CalcValue"/> elements.</summary>
    /// <param name="elements">The immutable element array.</param>
    public VectorValue(ImmutableArray<CalcValue> elements)
    {
        _storageKind = StorageKind.General;
        _elements = elements.IsDefault ? ImmutableArray<CalcValue>.Empty : elements;
    }

    /// <summary>Copy constructor preserving packed storage across <c>with</c> expressions.</summary>
    private VectorValue(VectorValue original)
        : base(original)
    {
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

    private VectorValue(
        StorageKind storageKind,
        ImmutableArray<long> int64s,
        ImmutableArray<decimal> decimals,
        ImmutableArray<double> float64s,
        ImmutableArray<ulong> nanBits,
        int nanCount,
        bool packedIsFloat)
    {
        _storageKind = storageKind;
        _int64s = int64s;
        _decimals = decimals;
        _float64s = float64s;
        _nanBits = nanBits;
        _nanCount = nanCount;
        _packedIsFloat = packedIsFloat;
    }

    /// <summary>
    /// The boxed element array. For packed numeric vectors this is materialized lazily on
    /// first access; prefer <see cref="Length"/>, <see cref="ElementAt"/>, and the packed
    /// span accessors on hot paths.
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

    /// <summary>Total number of elements in the vector, computed in O(1) without boxing.</summary>
    public int Length => _storageKind switch
    {
        StorageKind.PackedInt64 => _int64s.Length,
        StorageKind.PackedDecimal => _decimals.Length,
        StorageKind.PackedFloat64 => _float64s.Length,
        _ => _elements.Length,
    };

    /// <summary><see langword="true"/> when the vector has zero elements.</summary>
    public bool IsEmpty => Length == 0;

    /// <summary><see langword="true"/> when backed by a packed <see cref="long"/> array.</summary>
    public bool IsPackedInt64 => _storageKind == StorageKind.PackedInt64;

    /// <summary><see langword="true"/> when backed by a packed <see cref="decimal"/> array.</summary>
    public bool IsPackedDecimal => _storageKind == StorageKind.PackedDecimal;

    /// <summary><see langword="true"/> when backed by a packed <see cref="double"/> array.</summary>
    public bool IsPackedFloat64 => _storageKind == StorageKind.PackedFloat64;

    /// <summary><see langword="true"/> when backed by any packed numeric representation.</summary>
    public bool IsPackedNumeric => _storageKind != StorageKind.General;

    /// <summary>
    /// For packed decimal or float64 vectors, whether non-NaN elements carry <c>IsFloat = true</c>.
    /// Always <see langword="false"/> for packed int64 vectors.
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
        StorageKind.PackedInt64 or StorageKind.PackedDecimal or StorageKind.PackedFloat64 => Length - _nanCount,
        _ => CountBoxedNonNaN(),
    };

    /// <summary>Internal access to the NaN bitset for zero-copy unit conversions.</summary>
    internal ImmutableArray<ulong> NaNBits => _nanBits;

    /// <summary>Internal count of NaN entries for packed vectors.</summary>
    internal int NaNCount => _nanCount;

    /// <summary>Creates a packed int64 vector with an optional NaN bitset.</summary>
    /// <param name="values">The packed 64-bit integer array.</param>
    /// <param name="nanBits">Optional 1-bit-per-element NaN mask (default when dense).</param>
    /// <param name="nanCount">Number of set bits in <paramref name="nanBits"/>.</param>
    /// <returns>A packed <see cref="VectorValue"/>.</returns>
    public static VectorValue FromInt64s(
        ImmutableArray<long> values,
        ImmutableArray<ulong> nanBits = default,
        int nanCount = 0) =>
        new(
            StorageKind.PackedInt64,
            values.IsDefault ? ImmutableArray<long>.Empty : values,
            default,
            default,
            nanCount > 0 ? nanBits : default,
            nanCount,
            packedIsFloat: false);

    /// <summary>Creates a packed decimal vector with an optional NaN bitset.</summary>
    /// <param name="values">The packed decimal array.</param>
    /// <param name="isFloat">Whether materialized elements carry <c>IsFloat = true</c>.</param>
    /// <param name="nanBits">Optional 1-bit-per-element NaN mask (default when dense).</param>
    /// <param name="nanCount">Number of set bits in <paramref name="nanBits"/>.</param>
    /// <returns>A packed <see cref="VectorValue"/>.</returns>
    public static VectorValue FromDecimals(
        ImmutableArray<decimal> values,
        bool isFloat = true,
        ImmutableArray<ulong> nanBits = default,
        int nanCount = 0) =>
        new(
            StorageKind.PackedDecimal,
            default,
            values.IsDefault ? ImmutableArray<decimal>.Empty : values,
            default,
            nanCount > 0 ? nanBits : default,
            nanCount,
            isFloat);

    /// <summary>Creates a packed IEEE-754 binary64 vector (NaN entries encoded via <see cref="double.NaN"/>).</summary>
    /// <param name="values">The packed double array.</param>
    /// <param name="isFloat">Whether materialized non-NaN elements carry <c>IsFloat = true</c>.</param>
    /// <returns>A packed <see cref="VectorValue"/>.</returns>
    public static VectorValue FromFloat64s(
        ImmutableArray<double> values,
        bool isFloat = true)
    {
        var arr = values.IsDefault ? ImmutableArray<double>.Empty : values;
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
            StorageKind.PackedFloat64,
            default,
            default,
            arr,
            default,
            nanCount,
            isFloat);
    }

    /// <summary>Creates a packed <see cref="VectorValue"/> adopting an already-owned <see cref="long"/> array without copying.</summary>
    /// <param name="values">Owned array; caller must not mutate after calling.</param>
    /// <param name="nanBits">Optional owned NaN bitset array.</param>
    /// <param name="nanCount">Number of NaN elements.</param>
    /// <returns>A packed <see cref="VectorValue"/>.</returns>
    public static VectorValue WrapInt64s(long[] values, ulong[]? nanBits = null, int nanCount = 0) =>
        FromInt64s(
            ImmutableCollectionsMarshal.AsImmutableArray(values),
            nanBits is not null && nanCount > 0
                ? ImmutableCollectionsMarshal.AsImmutableArray(nanBits)
                : default,
            nanCount);

    /// <summary>Creates a packed <see cref="VectorValue"/> adopting an already-owned <see cref="decimal"/> array without copying.</summary>
    /// <param name="values">Owned array; caller must not mutate after calling.</param>
    /// <param name="isFloat">Whether elements carry <c>IsFloat = true</c>.</param>
    /// <param name="nanBits">Optional owned NaN bitset array.</param>
    /// <param name="nanCount">Number of NaN elements.</param>
    /// <returns>A packed <see cref="VectorValue"/>.</returns>
    public static VectorValue WrapDecimals(
        decimal[] values,
        bool isFloat = true,
        ulong[]? nanBits = null,
        int nanCount = 0) =>
        FromDecimals(
            ImmutableCollectionsMarshal.AsImmutableArray(values),
            isFloat,
            nanBits is not null && nanCount > 0
                ? ImmutableCollectionsMarshal.AsImmutableArray(nanBits)
                : default,
            nanCount);

    /// <summary>Creates a packed <see cref="VectorValue"/> adopting an already-owned <see cref="double"/> array without copying.</summary>
    /// <param name="values">Owned array; caller must not mutate after calling.</param>
    /// <param name="isFloat">Whether non-NaN elements carry <c>IsFloat = true</c>.</param>
    /// <returns>A packed <see cref="VectorValue"/>.</returns>
    public static VectorValue WrapFloat64s(double[] values, bool isFloat = true) =>
        FromFloat64s(ImmutableCollectionsMarshal.AsImmutableArray(values), isFloat);

    /// <summary>Builds a packed NaN bitset for <paramref name="length"/> elements with the specified indices marked NaN.</summary>
    /// <param name="length">Total vector length.</param>
    /// <param name="nanIndices">Zero-based indices that are NaN.</param>
    /// <returns>An immutable bitset suitable for <see cref="FromInt64s"/> or <see cref="FromDecimals"/>.</returns>
    public static ImmutableArray<ulong> CreateNaNBitset(int length, IEnumerable<int> nanIndices)
    {
        var words = new ulong[(length + 63) >> 6];
        foreach (var index in nanIndices)
        {
            words[index >> 6] |= 1UL << (index & 63);
        }

        return ImmutableCollectionsMarshal.AsImmutableArray(words);
    }

    /// <summary>Returns the underlying packed <see cref="long"/> span. Requires <see cref="IsPackedInt64"/>.</summary>
    /// <returns>Read-only span of packed 64-bit integers.</returns>
    public ReadOnlySpan<long> AsInt64Span() =>
        _storageKind == StorageKind.PackedInt64
            ? _int64s.AsSpan()
            : throw new InvalidOperationException("vector is not backed by packed int64 storage");

    /// <summary>Returns the underlying packed <see cref="decimal"/> span. Requires <see cref="IsPackedDecimal"/>.</summary>
    /// <returns>Read-only span of packed decimals.</returns>
    public ReadOnlySpan<decimal> AsDecimalSpan() =>
        _storageKind == StorageKind.PackedDecimal
            ? _decimals.AsSpan()
            : throw new InvalidOperationException("vector is not backed by packed decimal storage");

    /// <summary>Returns the underlying packed <see cref="double"/> span. Requires <see cref="IsPackedFloat64"/>.</summary>
    /// <returns>Read-only span of packed binary64 values.</returns>
    public ReadOnlySpan<double> AsFloat64Span() =>
        _storageKind == StorageKind.PackedFloat64
            ? _float64s.AsSpan()
            : throw new InvalidOperationException("vector is not backed by packed float64 storage");

    /// <summary>Returns <see langword="true"/> when the element at <paramref name="index"/> is NaN.</summary>
    /// <param name="index">Zero-based element index.</param>
    /// <returns><see langword="true"/> if element <paramref name="index"/> is NaN.</returns>
    public bool IsNaNAt(int index) => _storageKind switch
    {
        StorageKind.PackedInt64 or StorageKind.PackedDecimal =>
            !_nanBits.IsDefaultOrEmpty && ((_nanBits[index >> 6] & (1UL << (index & 63))) != 0UL),
        StorageKind.PackedFloat64 => double.IsNaN(_float64s[index]),
        _ => _elements[index] is NaNValue,
    };

    /// <summary>Returns the element at <paramref name="index"/> as a <see cref="CalcValue"/> without materializing the whole vector.</summary>
    /// <param name="index">Zero-based element index.</param>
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
    /// Returns a copy of this vector with all <see cref="NaNValue"/> elements removed,
    /// preserving packed numeric storage and the shared <see cref="CalcValue.Unit"/>.
    /// </summary>
    /// <returns>A NaN-free <see cref="VectorValue"/>.</returns>
    public VectorValue FilterNaN()
    {
        if (!HasNaN)
        {
            return this;
        }

        switch (_storageKind)
        {
            case StorageKind.PackedInt64:
                {
                    var src = _int64s.AsSpan();
                    var dst = new long[src.Length - _nanCount];
                    var k = 0;
                    for (var i = 0; i < src.Length; i++)
                    {
                        if (!IsNaNAt(i))
                        {
                            dst[k++] = src[i];
                        }
                    }

                    var result = WrapInt64s(dst);
                    return Unit is { } u ? result with { Unit = u } : result;
                }

            case StorageKind.PackedDecimal:
                {
                    var src = _decimals.AsSpan();
                    var dst = new decimal[src.Length - _nanCount];
                    var k = 0;
                    for (var i = 0; i < src.Length; i++)
                    {
                        if (!IsNaNAt(i))
                        {
                            dst[k++] = src[i];
                        }
                    }

                    var result = WrapDecimals(dst, _packedIsFloat);
                    return Unit is { } u ? result with { Unit = u } : result;
                }

            case StorageKind.PackedFloat64:
                {
                    var src = _float64s.AsSpan();
                    var dst = new double[src.Length - _nanCount];
                    var k = 0;
                    for (var i = 0; i < src.Length; i++)
                    {
                        if (!double.IsNaN(src[i]))
                        {
                            dst[k++] = src[i];
                        }
                    }

                    var result = WrapFloat64s(dst, _packedIsFloat);
                    return Unit is { } u ? result with { Unit = u } : result;
                }

            default:
                {
                    var kept = _elements.Where(e => e is not NaNValue).ToImmutableArray();
                    return Unit is { } u ? new VectorValue(kept) { Unit = u } : new VectorValue(kept);
                }
        }
    }

    /// <inheritdoc/>
    public bool Equals(VectorValue? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (Unit != other.Unit || Length != other.Length)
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

        var len = Length;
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
        var len = Length;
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

        var len = Length;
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
