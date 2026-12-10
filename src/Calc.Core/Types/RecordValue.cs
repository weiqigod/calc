using System.Collections.Immutable;

namespace Calc.Core.Types;

/// <summary>
/// An immutable, insertion-ordered record mapping string field names to
/// <see cref="CalcValue"/>s (e.g. <c>{ q: Q, r: R }</c> or <c>phys</c>).
/// Structural equality compares field sets and values regardless of field order.
/// </summary>
public sealed record RecordValue : CalcValue
{
    private readonly ImmutableDictionary<string, CalcValue> _lookup;

    /// <summary>The record's fields in insertion order.</summary>
    public ImmutableArray<(string Key, CalcValue Value)> Fields { get; }

    /// <summary>The field names in insertion order (for <c>keys</c> and did-you-mean).</summary>
    public IEnumerable<string> FieldNames => Fields.Select(f => f.Key);

    /// <summary>An empty record with no fields (<c>{}</c>).</summary>
    public static readonly RecordValue Empty = new(ImmutableArray<(string Key, CalcValue Value)>.Empty);

    /// <summary>Creates an immutable record from ordered unique key/value pairs.</summary>
    /// <param name="fields">The ordered field entries.</param>
    public RecordValue(ImmutableArray<(string Key, CalcValue Value)> fields)
    {
        Fields = fields;
        var builder = ImmutableDictionary.CreateBuilder<string, CalcValue>(StringComparer.Ordinal);
        foreach (var (key, value) in fields)
        {
            builder[key] = value;
        }

        _lookup = builder.ToImmutable();
    }

    /// <summary>Tries to retrieve the value bound to <paramref name="name"/>.</summary>
    /// <param name="name">The field name to look up.</param>
    /// <param name="value">The field value when found.</param>
    /// <returns><see langword="true"/> when the field exists.</returns>
    public bool TryGetField(string name, out CalcValue value) =>
        _lookup.TryGetValue(name, out value!);

    /// <summary>Structural equality over field sets and values (order-independent).</summary>
    public bool Equals(RecordValue? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (Fields.Length != other.Fields.Length || !Equals(Unit, other.Unit))
        {
            return false;
        }

        foreach (var (key, value) in Fields)
        {
            if (!other._lookup.TryGetValue(key, out var otherValue) || !Equals(value, otherValue))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = 17;
        foreach (var (key, value) in Fields)
        {
            // XOR across fields so hash is independent of field insertion order.
            hash ^= HashCode.Combine(StringComparer.Ordinal.GetHashCode(key), value.GetHashCode());
        }

        return HashCode.Combine(hash, Unit);
    }
}
