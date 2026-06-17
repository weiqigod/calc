using System.Collections.Immutable;

namespace Calc.Core.Types;

/// <summary>
/// A 2-D matrix stored row-major as a flat <see cref="ImmutableArray{T}"/> of
/// <c>Rows * Cols</c> elements (engineering §13.2). Structural equality over shape
/// and elements; the default <see cref="ImmutableArray{T}"/> equality is
/// reference-based, so <see cref="Equals"/>/<see cref="GetHashCode"/> are
/// overridden (mirrors <see cref="VectorValue"/>).
/// </summary>
public sealed record MatrixValue(int Rows, int Cols, ImmutableArray<CalcValue> Elements) : CalcValue
{
    /// <summary>The element at (<paramref name="row"/>, <paramref name="col"/>),
    /// 0-based, row-major.</summary>
    public CalcValue At(int row, int col) => Elements[(row * Cols) + col];

    /// <inheritdoc/>
    public bool Equals(MatrixValue? other) =>
        other is not null && Unit == other.Unit && Rows == other.Rows
        && Cols == other.Cols && Elements.SequenceEqual(other.Elements);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Unit);
        hash.Add(Rows);
        hash.Add(Cols);
        foreach (var element in Elements)
        {
            hash.Add(element);
        }
        return hash.ToHashCode();
    }
}
