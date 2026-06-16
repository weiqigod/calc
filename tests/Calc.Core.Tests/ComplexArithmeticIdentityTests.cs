using Calc.Core.Ast;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using FsCheck.Xunit;
using Environment = Calc.Core.Evaluation.Environment;

namespace Calc.Core.Tests;

/// <summary>
/// Property-based checks (FsCheck) that the evaluator honours the canonical
/// algebraic identities for complex arithmetic: commutativity of addition and
/// multiplication. Operands are generated as pairs of <see cref="int"/> so
/// the components stay within a range that avoids decimal overflow. Expressions
/// are built directly as AST nodes (no parsing) following the pattern of
/// <see cref="ArithmeticIdentityTests"/> and <see cref="LogicalIdentityTests"/>.
/// </summary>
public class ComplexArithmeticIdentityTests
{
    /// <summary>
    /// Complex addition is commutative: <c>(a+bi) + (c+di) == (c+di) + (a+bi)</c>.
    /// </summary>
    [Property]
    public bool ComplexAddition_IsCommutative(int aRe, int aIm, int bRe, int bIm)
    {
        var a = Lit(aRe, aIm);
        var b = Lit(bRe, bIm);
        return ComplexEqual(
            Eval(Bin(a, BinaryOperator.Add, b)),
            Eval(Bin(b, BinaryOperator.Add, a)));
    }

    /// <summary>
    /// Complex multiplication is commutative: <c>(a+bi) * (c+di) == (c+di) * (a+bi)</c>.
    /// </summary>
    [Property]
    public bool ComplexMultiplication_IsCommutative(int aRe, int aIm, int bRe, int bIm)
    {
        var a = Lit(aRe, aIm);
        var b = Lit(bRe, bIm);
        return ComplexEqual(
            Eval(Bin(a, BinaryOperator.Mul, b)),
            Eval(Bin(b, BinaryOperator.Mul, a)));
    }

    // ---- helpers ----

    private static CalcValue Eval(Expr expr) =>
        new Evaluator().Evaluate(expr, Environment.Empty);

    // A complex literal node is the AST representation of a complex number.
    private static Expr Lit(int real, int imaginary) =>
        new ComplexLiteral((decimal)real, (decimal)imaginary);

    // The operator span only anchors division-by-zero / type errors; these
    // identities use no division, so a default span is safe for synthetic AST.
    private static Expr Bin(Expr left, BinaryOperator op, Expr right) =>
        new BinaryOp(left, op, right, default);

    // Structural equality of two CalcValues in the complex domain: both are
    // expected to be ComplexValue (or a collapsed IntegerValue / ScalarValue
    // when both imaginary parts cancel). We promote real results to 0-imaginary
    // complex for comparison so the identity still holds when result is, e.g., 0.
    private static bool ComplexEqual(CalcValue x, CalcValue y) =>
        ToComplex(x) == ToComplex(y);

    private static ComplexValue ToComplex(CalcValue v) => v switch
    {
        ComplexValue c => c,
        IntegerValue i => new ComplexValue(i.Value, 0m),
        ScalarValue s => new ComplexValue(s.Value, 0m),
        _ => throw new InvalidOperationException($"unexpected value type {v.GetType().Name}"),
    };
}
