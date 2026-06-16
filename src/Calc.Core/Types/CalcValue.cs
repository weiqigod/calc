using Calc.Core.Units;

namespace Calc.Core.Types;

/// <summary>
/// The root of the runtime value discriminated union. Every result the evaluator
/// produces is one of its sealed variants. This slice defines
/// <see cref="IntegerValue"/> and <see cref="ScalarValue"/>; later phases add
/// booleans, complex numbers, vectors, matrices, and more.
/// <para>
/// Every value optionally carries a <see cref="UnitDimension"/>; <see langword="null"/>
/// means dimensionless (engineering §2.1).
/// </para>
/// </summary>
public abstract record CalcValue
{
    /// <summary>The unit dimension this value carries, or <see langword="null"/> when dimensionless.</summary>
    public UnitDimension? Unit { get; init; }
}
