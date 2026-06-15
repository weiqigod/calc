using Calc.Core.Ast;
using Calc.Core.Errors;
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
    public CalcValue Evaluate(Expr expr) => expr switch
    {
        NumberLiteral n => n.IsInteger ? new IntegerValue((long)n.Value) : new ScalarValue(n.Value),
        BinaryOp b => EvaluateBinary(b),
        _ => throw new InvalidOperationException($"unhandled expression node {expr.GetType().Name}"),
    };

    private CalcValue EvaluateBinary(BinaryOp node)
    {
        var left = Evaluate(node.Left);
        var right = Evaluate(node.Right);

        // Division is never integer division: it always yields a decimal scalar.
        if (node.Op == BinaryOperator.Div)
        {
            var divisor = ToDecimal(right);
            if (divisor == 0m)
            {
                throw new CalcError(
                    ErrorKind.DivisionByZero,
                    node.OperatorSpan,
                    "division by zero",
                    hint: "check that the divisor is non-zero");
            }

            return new ScalarValue(ToDecimal(left) / divisor, IsFloat: true);
        }

        // Two integers stay integer-typed unless the result overflows long.
        if (left is IntegerValue li && right is IntegerValue ri)
        {
            return IntegerArithmetic(li.Value, ri.Value, node.Op);
        }

        // Any scalar operand promotes both to decimal.
        return new ScalarValue(DecimalArithmetic(ToDecimal(left), ToDecimal(right), node.Op));
    }

    private static CalcValue IntegerArithmetic(long left, long right, BinaryOperator op)
    {
        try
        {
            var result = checked(op switch
            {
                BinaryOperator.Add => left + right,
                BinaryOperator.Sub => left - right,
                BinaryOperator.Mul => left * right,
                _ => throw new InvalidOperationException($"non-integer operator {op} in integer path"),
            });
            return new IntegerValue(result);
        }
        catch (OverflowException)
        {
            return new ScalarValue(DecimalArithmetic(left, right, op));
        }
    }

    private static decimal DecimalArithmetic(decimal left, decimal right, BinaryOperator op) => op switch
    {
        BinaryOperator.Add => left + right,
        BinaryOperator.Sub => left - right,
        BinaryOperator.Mul => left * right,
        // Div never reaches here: EvaluateBinary returns early for division (with
        // the zero-guard) and the integer-overflow fallback only passes Add/Sub/Mul.
        // Keeping a single guarded source of truth for division.
        _ => throw new InvalidOperationException($"unhandled operator {op}"),
    };

    private static decimal ToDecimal(CalcValue value) => value switch
    {
        IntegerValue i => i.Value,
        ScalarValue s => s.Value,
        _ => throw new InvalidOperationException($"non-numeric value {value.GetType().Name}"),
    };
}
