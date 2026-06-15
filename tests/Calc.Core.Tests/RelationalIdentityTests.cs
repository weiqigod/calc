using Calc.Core.Ast;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using FsCheck.Xunit;
using Environment = Calc.Core.Evaluation.Environment;

namespace Calc.Core.Tests;

/// <summary>
/// Property-based checks that the evaluator honours the basic relational
/// identities. Operands are generated as <see cref="int"/> to stay in range.
/// Expressions are built directly as AST nodes (like
/// <see cref="ArithmeticIdentityTests"/>) so no parsing is involved.
/// </summary>
public class RelationalIdentityTests
{
    // == is commutative: a == b ⟺ b == a
    [Property]
    public bool Equality_IsCommutative(int a, int b) =>
        EvalBool(Bin(Lit(a), BinaryOperator.Eq, Lit(b)))
            == EvalBool(Bin(Lit(b), BinaryOperator.Eq, Lit(a)));

    // == is reflexive: a == a is always true for numeric values
    [Property]
    public bool Equality_IsReflexive(int a) =>
        EvalBool(Bin(Lit(a), BinaryOperator.Eq, Lit(a)));

    // != is commutative: a != b ⟺ b != a
    [Property]
    public bool Inequality_IsCommutative(int a, int b) =>
        EvalBool(Bin(Lit(a), BinaryOperator.Ne, Lit(b)))
            == EvalBool(Bin(Lit(b), BinaryOperator.Ne, Lit(a)));

    // != is the negation of ==: (a != b) ⟺ !(a == b)
    [Property]
    public bool Inequality_IsNegationOfEquality(int a, int b) =>
        EvalBool(Bin(Lit(a), BinaryOperator.Ne, Lit(b)))
            == !EvalBool(Bin(Lit(a), BinaryOperator.Eq, Lit(b)));

    // < is anti-symmetric: if a < b then !(b < a)
    [Property]
    public bool LessThan_IsAntiSymmetric(int a, int b)
    {
        var aLtB = EvalBool(Bin(Lit(a), BinaryOperator.Lt, Lit(b)));
        var bLtA = EvalBool(Bin(Lit(b), BinaryOperator.Lt, Lit(a)));
        return !(aLtB && bLtA); // both cannot be true simultaneously
    }

    private static bool EvalBool(Expr expr)
    {
        var value = new Evaluator().Evaluate(expr, Environment.Empty);
        return ((BooleanValue)value).Value;
    }

    private static Expr Lit(long value) => new NumberLiteral(value, IsInteger: true);

    // The operator span only anchors division-by-zero and type errors; relational
    // operators on integers never throw here, so a default span is fine.
    private static Expr Bin(Expr left, BinaryOperator op, Expr right) =>
        new BinaryOp(left, op, right, default);
}
