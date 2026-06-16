using Calc.Core.Ast;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using FsCheck.Xunit;
using Environment = Calc.Core.Evaluation.Environment;

namespace Calc.Core.Tests;

/// <summary>
/// Property-based checks that the evaluator honours the basic logical
/// identities for <c>&amp;&amp;</c>, <c>||</c>, and <c>!</c>. Operands are
/// generated as <see cref="bool"/> by FsCheck. Expressions are built directly
/// as AST nodes (like <see cref="RelationalIdentityTests"/>) so no parsing is
/// involved.
/// </summary>
public class LogicalIdentityTests
{
    /// <summary>Double negation: <c>!!a == a</c>.</summary>
    [Property]
    public bool Not_IsInvolutive(bool a) =>
        EvalBool(Not(Not(Lit(a)))) == a;

    /// <summary><c>&amp;&amp;</c> is commutative for boolean operands: <c>a &amp;&amp; b == b &amp;&amp; a</c>.</summary>
    [Property]
    public bool And_IsCommutative(bool a, bool b) =>
        EvalBool(Bin(Lit(a), BinaryOperator.And, Lit(b)))
            == EvalBool(Bin(Lit(b), BinaryOperator.And, Lit(a)));

    /// <summary><c>||</c> is commutative for boolean operands: <c>a || b == b || a</c>.</summary>
    [Property]
    public bool Or_IsCommutative(bool a, bool b) =>
        EvalBool(Bin(Lit(a), BinaryOperator.Or, Lit(b)))
            == EvalBool(Bin(Lit(b), BinaryOperator.Or, Lit(a)));

    /// <summary>De Morgan: <c>!(a &amp;&amp; b) == (!a) || (!b)</c>.</summary>
    [Property]
    public bool DeMorgan_AndOverOr(bool a, bool b) =>
        EvalBool(Not(Bin(Lit(a), BinaryOperator.And, Lit(b))))
            == EvalBool(Bin(Not(Lit(a)), BinaryOperator.Or, Not(Lit(b))));

    /// <summary>Truth table for <c>&amp;&amp;</c> matches C# <c>&amp;&amp;</c>.</summary>
    [Property]
    public bool And_MatchesReference(bool a, bool b) =>
        EvalBool(Bin(Lit(a), BinaryOperator.And, Lit(b))) == (a && b);

    /// <summary>Truth table for <c>||</c> matches C# <c>||</c>.</summary>
    [Property]
    public bool Or_MatchesReference(bool a, bool b) =>
        EvalBool(Bin(Lit(a), BinaryOperator.Or, Lit(b))) == (a || b);

    private static bool EvalBool(Expr expr) =>
        ((BooleanValue)new Evaluator().Evaluate(expr, Environment.Empty)).Value;

    private static Expr Lit(bool value) => new BooleanLiteral(value);

    private static Expr Not(Expr operand) => new UnaryOp(UnaryOperator.Not, operand, default);

    // The operator span only anchors type errors; logical operators on booleans never
    // throw here, so a default span is fine.
    private static Expr Bin(Expr l, BinaryOperator op, Expr r) => new BinaryOp(l, op, r, default);
}
