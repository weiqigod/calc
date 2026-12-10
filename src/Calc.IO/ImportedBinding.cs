using Calc.Core.Evaluation;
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
    /// A scalar/integer that carries a unit renders its full formatted value+unit
    /// (spec §11 vars-seed summary: "g (9.80665 m/s^2)").
    /// </summary>
    public string Descriptor => Value switch
    {
        VectorValue v => $"vector, {v.Length} values",
        MatrixValue m => $"matrix, {m.Rows}×{m.Cols}",
        RecordValue r => $"record, {r.Fields.Length} fields",
        PlotValue => "plot",
        ComplexValue => "complex",
        UncertainValue { Unit: not null } => ValueFormatter.Format(Value),
        UncertainValue => "uncertain",
        BooleanValue => "boolean",
        // A scalar/integer with a declared unit renders its full value+unit
        // (spec §11 vars-seed summary: "g (9.80665 m/s^2)").
        ScalarValue { Unit: not null } => ValueFormatter.Format(Value),
        IntegerValue { Unit: not null } => ValueFormatter.Format(Value),
        ScalarValue => "scalar",
        IntegerValue => "scalar",
        _ => "value",
    };
}
