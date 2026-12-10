namespace Calc.Core.Types;

/// <summary>
/// Maps a runtime <see cref="CalcValue"/> to its human-facing type name, used by the
/// REPL <c>:type</c> command. Lives in Calc.Core (zero I/O) so the REPL needs no
/// knowledge of the value model — the same boundary rationale as <c>BindingSummary</c>.
/// </summary>
public static class TypeName
{
    /// <summary>
    /// The display type name of <paramref name="value"/> (e.g. <c>scalar</c>).
    /// Functions report their arity: <c>function (N param[s])</c>.
    /// </summary>
    /// <param name="value">The value whose type name is requested.</param>
    /// <returns>A human-readable type name string.</returns>
    public static string Of(CalcValue value) => value switch
    {
        IntegerValue => "integer",
        ScalarValue => "scalar",
        UncertainValue => "uncertain",
        DualValue => "dual",
        BooleanValue => "boolean",
        ComplexValue => "complex",
        StringValue => "string",
        NaNValue => "NaN",
        VectorValue => "vector",
        MatrixValue => "matrix",
        RecordValue => "record",
        PlotValue => "plot",
        FunctionValue { Kind: FunctionKind.Builtin or FunctionKind.HigherOrder } => "function (builtin)",
        FunctionValue fn =>
            $"function ({fn.Parameters.Length} {(fn.Parameters.Length == 1 ? "param" : "params")})",
        _ => throw new InvalidOperationException($"unhandled CalcValue variant '{value.GetType().Name}'"),
    };
}
