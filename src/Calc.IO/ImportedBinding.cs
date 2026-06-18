using Calc.Core.Types;

namespace Calc.IO;

/// <summary>
/// One binding imported from a JSON file: its (sanitized) name and any
/// <see cref="CalcValue"/> (scalar, integer, boolean, complex, vector, or matrix).
/// Unlike <see cref="ImportedColumn"/> (vector-only), this carries the full value DU.
/// </summary>
/// <param name="Name">The (sanitized) binding name.</param>
/// <param name="Value">The mapped runtime value.</param>
public sealed record ImportedBinding(string Name, CalcValue Value)
{
    /// <summary>
    /// Human-readable type descriptor for the "loaded N bindings: ..." summary
    /// (e.g. "scalar", "vector, 4 values", "matrix, 2×2", "complex").
    /// Numbers render as "scalar" per spec §11 regardless of integer/float storage.
    /// </summary>
    public string Descriptor => Value switch
    {
        VectorValue v => $"vector, {v.Elements.Length} values",
        MatrixValue m => $"matrix, {m.Rows}×{m.Cols}",
        ComplexValue => "complex",
        BooleanValue => "boolean",
        ScalarValue => "scalar",
        IntegerValue => "scalar",
        _ => "value",
    };
}
