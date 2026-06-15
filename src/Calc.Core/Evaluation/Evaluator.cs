using Calc.Core.Ast;
using Calc.Core.Types;

namespace Calc.Core.Evaluation;

/// <summary>
/// Walks an expression tree and computes its <see cref="CalcValue"/>. Integer
/// operands stay integer-typed for <c>+ - *</c> (falling back to a decimal scalar
/// on overflow); division always yields a <see cref="ScalarValue"/>.
/// </summary>
public sealed class Evaluator
{
    /// <summary>Evaluates an expression to a runtime value.</summary>
    /// <param name="expr">The expression to evaluate.</param>
    /// <returns>The computed value.</returns>
    public CalcValue Evaluate(Expr expr) => throw new NotImplementedException();
}
