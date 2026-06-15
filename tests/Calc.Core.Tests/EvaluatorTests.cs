using System.Globalization;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;

namespace Calc.Core.Tests;

public class EvaluatorTests
{
    [Theory]
    [InlineData("2 + 3", 5L)]
    [InlineData("2 + 3 * 4", 14L)]
    [InlineData("(2 + 3) * 4", 20L)]
    [InlineData("10 - 2 - 3", 5L)]
    public void Eval_IntegerArithmetic_ReturnsIntegerValue(string src, long expected)
    {
        var value = Assert.IsType<IntegerValue>(Evaluate(src));

        Assert.Equal(expected, value.Value);
    }

    [Theory]
    [InlineData("5 / 2", "2.5")]
    [InlineData("20 / 5 / 2", "2")]
    public void Eval_Division_ReturnsScalarValue(string src, string expectedDecimal)
    {
        var value = Assert.IsType<ScalarValue>(Evaluate(src));

        Assert.Equal(decimal.Parse(expectedDecimal, CultureInfo.InvariantCulture), value.Value);
    }

    [Fact]
    public void Eval_IntegerOverflow_PromotesToScalar()
    {
        var value = Assert.IsType<ScalarValue>(Evaluate($"{long.MaxValue} + 1"));

        Assert.Equal((decimal)long.MaxValue + 1m, value.Value);
    }

    [Theory]
    [InlineData("5 / 0")]
    [InlineData("0 / 0")]
    [InlineData("5 / (3 - 3)")]
    public void Eval_DivisionByZero_ThrowsCalcError(string src)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(src));

        Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
    }

    [Fact]
    public void Eval_DivisionByZero_AnchorsAtOperatorWithHint()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("5 / 0"));

        Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
        Assert.Equal(3, error.Span.Column); // the '/' operator, per spec (col 3, not col 1)
        Assert.Equal("check that the divisor is non-zero", error.Hint);
    }

    [Fact]
    public void Eval_OversizedLiteral_ReturnsScalarValue()
    {
        // Too big for long, fits decimal: a typed big number behaves like a
        // computed one (which already promotes to a scalar on overflow).
        var value = Assert.IsType<ScalarValue>(Evaluate("99999999999999999999999999"));

        Assert.Equal(99999999999999999999999999m, value.Value);
    }

    [Theory]
    [InlineData("2 ^ 3 ^ 2", 512L)]   // right-assoc: 2^(3^2) = 2^9
    [InlineData("2 ^ 10", 1024L)]
    [InlineData("0 ^ 0", 1L)]
    [InlineData("(-2)^2", 4L)]
    public void Eval_Power_IntegerResult(string src, long expected)
    {
        var value = Assert.IsType<IntegerValue>(Evaluate(src));
        Assert.Equal(expected, value.Value);
    }

    [Fact]
    public void Eval_UnaryMinusPower_IsNegativeOfPower()
    {
        // -2^2 = -(2^2) = -4
        var value = Assert.IsType<IntegerValue>(Evaluate("-2^2"));
        Assert.Equal(-4L, value.Value);
    }

    [Theory]
    [InlineData("5 ^ -1", "0.2")]      // negative exponent → float
    public void Eval_NegativeExponent_ReturnsFloatScalar(string src, string expected)
    {
        var value = Assert.IsType<ScalarValue>(Evaluate(src));
        Assert.True(value.IsFloat);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), value.Value);
    }

    [Theory]
    [InlineData("7 % 3", 1L)]
    [InlineData("-7 % 3", 2L)]
    [InlineData("7 % -3", -2L)]
    [InlineData("-7 % -3", -1L)]
    [InlineData("2 * 3 % 4", 2L)]      // precedence: (2*3) % 4
    public void Eval_FlooredModulo_TakesSignOfDivisor(string src, long expected)
    {
        var value = Assert.IsType<IntegerValue>(Evaluate(src));
        Assert.Equal(expected, value.Value);
    }

    [Theory]
    [InlineData("5 % 0")]
    [InlineData("7 % (3 - 3)")]
    public void Eval_ModuloByZero_ThrowsDivisionByZero(string src)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
    }

    [Theory]
    [InlineData("--2", 2L)]            // double unary minus
    [InlineData("- 3 + 4", 1L)]        // unary minus then additive
    public void Eval_UnaryMinus_Cases(string src, long expected)
    {
        var value = Assert.IsType<IntegerValue>(Evaluate(src));
        Assert.Equal(expected, value.Value);
    }

    [Fact]
    public void Eval_UnaryMinus_OnScalarOperand_NegatesDecimalValue()
    {
        // -(5/2) — the operand is a ScalarValue (division returns decimal);
        // unary negate must propagate the scalar type and negate the value.
        var value = Assert.IsType<ScalarValue>(Evaluate("-(5/2)"));
        Assert.Equal(-2.5m, value.Value);
    }

    [Fact]
    public void EvaluateProgram_ThreeBareExpressions_ReturnsThreeValues()
    {
        var tokens = new Lexer("1 + 1; 2 + 2; 3 + 3").Tokenize();
        var program = new Parser(tokens).ParseProgram();
        var values = new Evaluator().EvaluateProgram(program);

        Assert.Equal(3, values.Length);
        Assert.Equal(2L, Assert.IsType<IntegerValue>(values[0]).Value);
        Assert.Equal(4L, Assert.IsType<IntegerValue>(values[1]).Value);
        Assert.Equal(6L, Assert.IsType<IntegerValue>(values[2]).Value);
    }

    [Fact]
    public void EvaluateProgram_Empty_ReturnsNoValues()
    {
        var tokens = new Lexer("").Tokenize();
        var program = new Parser(tokens).ParseProgram();
        Assert.Empty(new Evaluator().EvaluateProgram(program));
    }

    [Theory]
    [InlineData("let x = 5; x ^ 2", 25L)]
    [InlineData("let a = 2; let b = a + 3; b", 5L)]
    [InlineData("let x = 1; let x = 100; x", 100L)]
    [InlineData("let x = 1; let x = x + 1; x", 2L)]
    [InlineData("let m = 3; m", 3L)]
    public void EvaluateProgram_LetBindings_ResolveThroughEnvironment(string src, long expected)
    {
        var values = EvaluateAll(src);
        Assert.Equal(expected, Assert.IsType<IntegerValue>(Assert.Single(values)).Value);
    }

    [Fact]
    public void EvaluateProgram_LetIsSilent_ProducesNoValue()
    {
        Assert.Empty(EvaluateAll("let x = 5"));
    }

    [Fact]
    public void EvaluateProgram_UndefinedName_ThrowsUndefined()
    {
        var error = Assert.Throws<CalcError>(() => EvaluateAll("y"));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
    }

    [Fact]
    public void EvaluateProgram_AnsHoldsPreviousBareResult()
    {
        // 2 + 3 -> 5 (and ans=5); ans * 10 -> 50
        var values = EvaluateAll("2 + 3; ans * 10");
        Assert.Equal(2, values.Length);
        Assert.Equal(5L, Assert.IsType<IntegerValue>(values[0]).Value);
        Assert.Equal(50L, Assert.IsType<IntegerValue>(values[1]).Value);
    }

    [Fact]
    public void EvaluateProgram_AnsTracksMostRecentBareExpression()
    {
        // 2+2 -> 4 (ans=4); 3+3 -> 6 (ans=6); ans -> 6
        var values = EvaluateAll("2+2; 3+3; ans");
        Assert.Equal(3, values.Length);
        Assert.Equal(6L, Assert.IsType<IntegerValue>(values[2]).Value);
    }

    [Fact]
    public void EvaluateProgram_LetDoesNotUpdateAns_ThrowsUndefined()
    {
        // `let` does not set ans; referencing ans with no prior bare expr is undefined.
        var error = Assert.Throws<CalcError>(() => EvaluateAll("let x = 7; ans"));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
    }

    [Fact]
    public void EvaluateProgram_AnsAsFirstStatement_ThrowsUndefined()
    {
        var error = Assert.Throws<CalcError>(() => EvaluateAll("ans"));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
    }

    [Fact]
    public void EvaluateProgram_LetRebindingAns_ThrowsReservedWord()
    {
        var error = Assert.Throws<CalcError>(() => EvaluateAll("let ans = 5"));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
        Assert.Equal("'ans' holds the last result; choose a different name", error.Hint);
    }

    [Fact]
    public void EvaluateProgram_AnsCarriesScalarResult()
    {
        // ans must carry a non-integer result too: 5/2 -> 2.5 (float), ans + ans -> 5.0
        var values = EvaluateAll("5 / 2; ans + ans");
        Assert.Equal(2, values.Length);
        Assert.Equal(5m, Assert.IsType<ScalarValue>(values[1]).Value);
    }

    // P1-006: if/then/else evaluator tests

    [Theory]
    [InlineData("if true then 1 else 2", 1L)]
    [InlineData("if false then 10 else 20", 20L)]
    [InlineData("if false then 1 else if true then 2 else 3", 2L)]
    [InlineData("if true then 10 else 20 * 2", 10L)]   // then taken; else swallows 20*2 but unused
    [InlineData("if false then 10 else 20 * 2", 40L)]  // else = 20*2
    public void Eval_IfThenElse_SelectsBranch(string src, long expected)
    {
        var value = Assert.IsType<IntegerValue>(Evaluate(src));
        Assert.Equal(expected, value.Value);
    }

    [Fact]
    public void Eval_IfNonBooleanCondition_ThrowsType()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("if 1 then 2 else 3"));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    [Fact]
    public void Eval_IfUntakenBranchNotEvaluated_NoDivisionByZero()
    {
        // The else-branch (1/0) must not be evaluated when the condition is true.
        var value = Assert.IsType<IntegerValue>(Evaluate("if true then 1 else 1 / 0"));
        Assert.Equal(1L, value.Value);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void Eval_BooleanLiteral_ReturnsBooleanValue(string src)
    {
        var value = Assert.IsType<BooleanValue>(Evaluate(src));
        Assert.Equal(src == "true", value.Value);
    }

    [Theory]
    [InlineData("true + 1")]
    [InlineData("-true")]
    [InlineData("true % 3")]
    public void Eval_ArithmeticOnBoolean_ThrowsType(string src)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    private static System.Collections.Immutable.ImmutableArray<CalcValue> EvaluateAll(string source)
    {
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens).ParseProgram();
        return new Evaluator().EvaluateProgram(program);
    }

    private static CalcValue Evaluate(string source)
    {
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens).ParseProgram();
        return new Evaluator().EvaluateProgram(program).Single(); // single-statement tests
    }
}
