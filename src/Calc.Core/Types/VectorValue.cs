using System.Collections.Immutable;

namespace Calc.Core.Types;

/// <summary>
/// A 1-D vector of values (engineering §2.1, spec §7). Immutable via
/// <see cref="ImmutableArray{T}"/>. Structural equality over elements — the default
/// <see cref="ImmutableArray{T}"/> equality is reference-based, so <see cref="Equals"/>
/// and <see cref="GetHashCode"/> are overridden.
/// </summary>
public sealed record VectorValue(ImmutableArray<CalcValue> Elements) : CalcValue
{
    /// <inheritdoc/>
    public bool Equals(VectorValue? other) =>
        other is not null && Unit == other.Unit && Elements.SequenceEqual(other.Elements);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Unit);
        foreach (var element in Elements)
        {
            hash.Add(element);
        }
        return hash.ToHashCode();
    }
}
