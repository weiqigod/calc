using Calc.Core.Ast;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using FsCheck.Xunit;
using Environment = Calc.Core.Evaluation.Environment;

namespace Calc.Core.Tests;

/// <summary>
/// Property-based checks that the evaluator honours the basic arithmetic
/// identities. Operands are generated as <see cref="int"/>: any int sum or
/// product (and the three-int sum below) stays within <see cref="long"/>, so
/// these all evaluate within the integer-typed path with no promotion, giving an
/// exact <see cref="IntegerValue"/>-to-<see cref="IntegerValue"/> comparison.
/// Expressions are built directly as AST so negative operands are allowed (the
/// lexer has no unary minus this slice).
/// </summary>
public class ArithmeticIdentityTests
{
    [Property]
    public bool Addition_IsCommutative(int a, int b) =>
        Eval(Bin(Lit(a), BinaryOperator.Add, Lit(b)))
            == Eval(Bin(Lit(b), BinaryOperator.Add, Lit(a)));

    [Property]
    public bool Multiplication_IsCommutative(int a, int b) =>
        Eval(Bin(Lit(a), BinaryOperator.Mul, Lit(b)))
            == Eval(Bin(Lit(b), BinaryOperator.Mul, Lit(a)));

    [Property]
    public bool Addition_IsAssociative(int a, int b, int c) =>
        Eval(Bin(Bin(Lit(a), BinaryOperator.Add, Lit(b)), BinaryOperator.Add, Lit(c)))
            == Eval(Bin(Lit(a), BinaryOperator.Add, Bin(Lit(b), BinaryOperator.Add, Lit(c))));

    private static CalcValue Eval(Expr expr) => new Evaluator().Evaluate(expr, Environment.Empty);

    private static Expr Lit(long value) => new NumberLiteral(value, IsInteger: true);

    // The operator span only anchors division-by-zero errors; these identities use
    // no division, so a default span is fine for the synthetic AST.
    private static Expr Bin(Expr left, BinaryOperator op, Expr right) =>
        new BinaryOp(left, op, right, default);
}
