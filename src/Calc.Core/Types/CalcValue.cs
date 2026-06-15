namespace Calc.Core.Types;

/// <summary>
/// The root of the runtime value discriminated union. Every result the evaluator
/// produces is one of its sealed variants. This slice defines
/// <see cref="IntegerValue"/> and <see cref="ScalarValue"/>; later phases add
/// booleans, complex numbers, vectors, matrices, and more.
/// </summary>
public abstract record CalcValue;
