using Calc.Core.Types;

namespace Calc.IO;

/// <summary>
/// One column imported from a CSV/TSV file: its header name and a
/// <see cref="VectorValue"/> holding all element values (integer, scalar, or NaN).
/// </summary>
/// <param name="Name">The sanitized column header name.</param>
/// <param name="Values">The vector of element values for this column.</param>
public sealed record ImportedColumn(string Name, VectorValue Values)
{
    /// <summary>Number of elements (including NaN placeholders for empty cells).</summary>
    public int Count => Values.Elements.Length;
}
