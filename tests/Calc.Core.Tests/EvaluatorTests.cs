using System.Globalization;
using System.Linq;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Types;
using FsCheck.Xunit;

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

    [Fact]
    public void Eval_CompoundUnitPower_RendersUnambiguously()
    {
        var value = Assert.IsType<IntegerValue>(Evaluate("(10 m/s)^2"));

        Assert.Equal(100L, value.Value);
        Assert.Equal("m^2/s^2", value.Unit?.DisplayName);
    }

    [Fact]
    public void Eval_CollectionEquality_RaisesModeledTypeError()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("[1,2,3] == [1,2,3]"));

        Assert.Equal(ErrorKind.Type, error.Kind);
        Assert.Contains("collections", error.Message);
    }

    // P1-016: out-of-decimal-range float literals raise ErrorKind.Overflow (exit 3),
    // not ErrorKind.Parse (exit 2). The lexer emits a sentinel token; the evaluator
    // raises the overflow when the literal is actually evaluated.
    [Theory]
    [InlineData("1e308")]
    [InlineData("1e308 * 10")]
    [InlineData("-1e308")]
    public void Eval_OutOfRangeFloatLiteral_ThrowsOverflow(string src)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.Overflow, error.Kind);
    }

    // P1-016: decimal arithmetic overflow raises ErrorKind.Overflow (spec §1529).
    // decimal.MaxValue ≈ 7.9e28; products that exceed this range must be caught
    // and surfaced as a user-facing error, not an unhandled OverflowException.
    [Theory]
    [InlineData("1e28 * 1e28")]   // product ≈ 1e56, far past decimal max
    [InlineData("7e28 * 7e28")]   // both operands in range, product overflows
    public void Eval_DecimalProductOverflow_ThrowsOverflow(string src)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.Overflow, error.Kind);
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

    // P1-029: multi-line if/then/else (spec §16) — newline tolerance around branches.

    [Theory]
    [InlineData("if 3 > 5 then 1\nelse 2", "2")]                              // Form A: newline before else
    [InlineData("if 5 > 0 then\n    1\nelse\n    2", "1")]                    // Form B: indented branch body
    [InlineData("let f x =\n    if x > 0 then\n        1\n    else\n        0\nf 5", "1")] // composes with let body indentation
    public void Evaluate_MultiLineIf_MatchesSingleLineSemantics(string source, string expected)
    {
        Assert.Equal(expected, Interpreter.Run(source));
    }

    [Fact]
    public void Evaluate_SpecSection16GradingFunction_Verbatim_ProducesB()
    {
        var source =
            "let grade score =\n" +
            "    if score >= 90 then \"A\"\n" +
            "    else if score >= 80 then \"B\"\n" +
            "    else if score >= 70 then \"C\"\n" +
            "    else \"F\"\n" +
            "\n" +
            "grade 85";
        Assert.Equal("B", Interpreter.Run(source));
    }

    // P1-029: multi-line bracket literals (vector, matrix, comprehension, paren) —
    // newlines inside '[' / '(' are insignificant continuation (engineering design §3.2).

    [Theory]
    [InlineData("[\n1,\n2,\n3\n]", "[1, 2, 3]")]
    [InlineData("[\n1, 2;\n3, 4\n]", "[1, 2; 3, 4]")]
    [InlineData("[x^2\nfor x in 1..3]", "[1, 4, 9]")]
    [InlineData("(1 +\n2)", "3")]
    [InlineData("[[1,\n2],\n[3,\n4]]", "[[1, 2], [3, 4]]")]
    [InlineData("let f x =\n    [x,\n     x+1]\nf 5", "[5, 6]")]
    public void Evaluate_MultiLineBracketLiteral_MatchesSingleLineSemantics(string source, string expected)
    {
        Assert.Equal(expected, Interpreter.Run(source));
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

    // P1-009: constants and builtin function evaluation tests

    [Theory]
    [InlineData("sqrt 49", 7L)]
    [InlineData("cbrt 27", 3L)]
    [InlineData("abs -42", 42L)]
    [InlineData("floor 3", 3L)]
    public void Eval_UnaryBuiltin_IntegerResult(string src, long expected)
    {
        Assert.Equal(expected, Assert.IsType<IntegerValue>(Evaluate(src)).Value);
    }

    [Theory]
    [InlineData("floor 3.7", 3L)]
    [InlineData("floor -2.3", -3L)]
    [InlineData("ceil 3.2", 4L)]
    [InlineData("ceil -2.7", -2L)]
    [InlineData("sign -5", -1L)]
    [InlineData("sign 0", 0L)]
    public void Eval_UnaryBuiltin_WithScalar_IntegerResult(string src, long expected)
    {
        Assert.Equal(expected, Assert.IsType<IntegerValue>(Evaluate(src)).Value);
    }

    [Theory]
    [InlineData("sqrt 49 * 2", 14L)]
    public void Eval_ApplicationBindsTighterThanMul(string src, long expected)
    {
        Assert.Equal(expected, Assert.IsType<IntegerValue>(Evaluate(src)).Value);
    }

    [Fact]
    public void Eval_Constant_Pi_IsFloatScalar()
    {
        var s = Assert.IsType<ScalarValue>(Evaluate("pi"));
        Assert.True(s.IsFloat);
    }

    [Theory]
    [InlineData("pi", "3.14159265359")]
    [InlineData("tau", "6.28318530718")]
    [InlineData("e", "2.71828182846")]
    [InlineData("phi", "1.61803398875")]
    public void Eval_Constants_FormatAtPrecision12(string src, string expected)
    {
        var value = Evaluate(src);
        Assert.Equal(expected, Calc.Core.Evaluation.ValueFormatter.Format(value));
    }

    [Fact]
    public void Eval_LetShadowsConstant()
    {
        // a user binding wins over the built-in constant
        Assert.Equal(3L, Assert.IsType<IntegerValue>(EvaluateAll("let pi = 3; pi").Single()).Value);
    }

    [Fact]
    public void Eval_UndefinedFunction_ThrowsUndefined()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("frobnicate 3"));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
        Assert.Contains("frobnicate", error.Message);
    }

    [Fact]
    public void Eval_SqrtNegative_PromotesToComplex()
    {
        // P1-014: sqrt of a negative real promotes to complex (spec §12: sqrt -1 → 0+1i).
        var v = Assert.IsType<ComplexValue>(Evaluate("sqrt -1"));
        Assert.Equal(0m, v.Real);
        Assert.Equal(1m, v.Imaginary);
    }

    [Fact]
    public void Eval_SqrtNonPerfectSquare_ReturnsFloat()
    {
        var result = Assert.IsType<ScalarValue>(Evaluate("sqrt 2"));
        Assert.True(result.IsFloat);
        Assert.Equal("1.41421356237", Calc.Core.Evaluation.ValueFormatter.Format(result));
    }

    [Theory]
    [InlineData("pi - 1", "2.14159265359")]
    [InlineData("e - 1", "1.71828182846")]
    public void Eval_ConstantMinusNumber_IsSubtraction(string src, string expected)
    {
        // "pi - 1" must evaluate as subtraction (pi minus 1), NOT as function application.
        // Regression for the parser bug where identifier followed by "- N" was parsed as App.
        var value = Evaluate(src);
        Assert.Equal(expected, Calc.Core.Evaluation.ValueFormatter.Format(value));
    }

    [Theory]
    [InlineData("let x = 5; x - 3", 2L)]
    [InlineData("let a = 10; let b = 3; a - b", 7L)]
    public void Eval_LetBoundNameMinusSomething_IsSubtraction(string src, long expected)
    {
        // "let x = 5; x - 3" must evaluate to 2 (subtraction, not function application).
        // Non-constant bound identifiers followed by '-' are always infix subtraction;
        // only known builtins and in-chain callers accept a leading '-' as a negative arg.
        var value = Assert.IsType<IntegerValue>(EvaluateAll(src).Last());
        Assert.Equal(expected, value.Value);
    }

    [Fact]
    public void Eval_BoundValueInFunctionPosition_ThrowsType()
    {
        // "let f = 5; f 3" parses as App(f, 3); evaluating should give Type error, not Undefined.
        var error = Assert.Throws<CalcError>(() => EvaluateAll("let f = 5; f 3"));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    // P1-007: comparison and equality evaluator tests

    [Theory]
    [InlineData("3 < 5", true)]
    [InlineData("5 <= 5", true)]
    [InlineData("5 > 3", true)]
    [InlineData("5 >= 6", false)]
    [InlineData("2 == 2", true)]
    [InlineData("2 != 3", true)]
    [InlineData("2 == 3", false)]
    [InlineData("3 < 3", false)]
    public void Eval_Relational_ReturnsBoolean(string src, bool expected)
    {
        var value = Assert.IsType<BooleanValue>(Evaluate(src));
        Assert.Equal(expected, value.Value);
    }

    [Fact]
    public void Eval_IntegerFloatEquality_ComparesByValue()
    {
        // 5 == 5.0 — an IntegerValue and a (float) ScalarValue compare equal by value.
        var value = Assert.IsType<BooleanValue>(Evaluate("5 == 5.0"));
        Assert.True(value.Value);
    }

    [Fact]
    public void Eval_BooleanEquality_ComparesByValue()
    {
        // "2 < 3 == true" => (2 < 3) == true => true == true => true
        var value = Assert.IsType<BooleanValue>(Evaluate("2 < 3 == true"));
        Assert.True(value.Value);
    }

    [Fact]
    public void Eval_BooleanInequality_ComparesByValue()
    {
        // "true != false" => true (the Ne branch for two BooleanValues)
        var value = Assert.IsType<BooleanValue>(Evaluate("true != false"));
        Assert.True(value.Value);
    }

    [Fact]
    public void Eval_BooleanInequalityFalse_ComparesByValue()
    {
        // "true != true" => false
        var value = Assert.IsType<BooleanValue>(Evaluate("true != true"));
        Assert.False(value.Value);
    }

    [Fact]
    public void Eval_ChainedComparison_ThrowsType()
    {
        // "1 < 2 < 3" => (1 < 2) < 3 => (true) < 3 => Error[type] (spec §1474)
        var error = Assert.Throws<CalcError>(() => Evaluate("1 < 2 < 3"));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    [Fact]
    public void Eval_BooleanVsNumberEquality_ThrowsType()
    {
        // true == 1 — mixed boolean/number equality is a type error.
        var error = Assert.Throws<CalcError>(() => Evaluate("true == 1"));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    [Theory]
    [InlineData("if 3 < 5 then 1 else 0", 1L)]
    [InlineData("if 5 < 3 then 1 else 0", 0L)]
    public void Eval_ComparisonFeedsIfCondition(string src, long expected)
    {
        var value = Assert.IsType<IntegerValue>(Evaluate(src));
        Assert.Equal(expected, value.Value);
    }

    // P1-018: user-defined functions

    [Theory]
    [InlineData("let f x y = x + y; f 2 3", 5L)]
    [InlineData("let g x = x^2; g(4)", 16L)]
    [InlineData("let g x = x^2; g 4", 16L)]
    [InlineData("let quadratic a b c x = a*x^2 + b*x + c; quadratic 1 -2 1 3", 4L)]
    [InlineData("let myabs x = if x < 0 then -x else x; myabs (-7)", 7L)]
    [InlineData("let f x = let y = x * 2; y + 1; f 5", 11L)]
    [InlineData("let f x y = x + y; f(2, 3)", 5L)]              // P1-030 observable (task behavior 1)
    [InlineData("let f x y z = x + y + z; f(1, 2, 3)", 6L)]      // P1-030: 3-arg call
    [InlineData("let f x y = x + y; f(2 + 1, 4)", 7L)]           // P1-030: expression args
    [InlineData("let f x y = x - y; f(-2, 3)", -5L)]             // P1-030: negative first arg needs no inner parens
    public void EvaluateProgram_UserFunction_ReturnsExpected(string src, long expected)
    {
        var value = Assert.IsType<IntegerValue>(EvaluateLast(src));
        Assert.Equal(expected, value.Value);
    }

    [Theory] // P1-030 behavior 5: parenthesized multi-arg builtin call == space-separated
    [InlineData("nCr(10, 3)", 120L)]
    [InlineData("nCr 10 3", 120L)]
    public void Evaluate_ParenAndSpaceMultiArgBuiltinCall_MatchExactly(string src, long expected)
    {
        var value = Assert.IsType<IntegerValue>(EvaluateLast(src));
        Assert.Equal(expected, value.Value);
    }

    [Fact]
    public void EvaluateProgram_FunctionDefIsSilent_ProducesNoValue()
    {
        Assert.Empty(EvaluateAll("let f x = x + 1"));
    }

    [Fact]
    public void EvaluateProgram_BareFunctionReference_ReturnsFirstClassFunctionValue()
    {
        var values = EvaluateAll("let f x = x + 1; f");
        var fn = Assert.IsType<FunctionValue>(Assert.Single(values));
        Assert.Equal("f", fn.Name);
        Assert.Equal("<function f(x)>", ValueFormatter.Format(fn));
    }

    [Fact]
    public void EvaluateProgram_OverApplication_ThrowsArity()
    {
        var error = Assert.Throws<CalcError>(() => EvaluateAll("let f x = x; f 1 2"));
        Assert.Equal(ErrorKind.Arity, error.Kind);
    }

    [Fact] // P1-030: f(2) on a 2-arg function is an arity error, same as `f 2` — no partial application
    public void Evaluate_ParenUnderApplication_ThrowsArity()
    {
        var error = Assert.Throws<CalcError>(() => EvaluateAll("let f x y = x + y; f(2)"));
        Assert.Equal(ErrorKind.Arity, error.Kind);
    }

    [Fact] // P1-030: sqrt(1, 2) — too many args to a unary builtin via the paren-list form — is an arity error
    public void Evaluate_BuiltinParenOverArity_ThrowsArity()
    {
        var error = Assert.Throws<CalcError>(() => EvaluateAll("sqrt(1, 2)"));
        Assert.Equal(ErrorKind.Arity, error.Kind);
    }

    [Fact]
    public void Eval_Sin_WrongArity_HasArityHint()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("sin 1 2"));
        Assert.Equal(ErrorKind.Arity, error.Kind);
        Assert.Equal("'sin' requires 1 argument, got 2", error.Message);
        Assert.Equal(ErrorHints.Arity, error.Hint);
    }

    [Fact]
    public void Eval_UnknownFunction_MessageIncludesDidYouMean()
    {
        // averge applied to a number; DYM should suggest 'mean' via synonym map
        var error = Assert.Throws<CalcError>(() => Evaluate("averge 42"));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
        Assert.Equal("unknown function 'averge'; did you mean 'mean'?", error.Message);
        Assert.Equal("mean", error.Suggestion);
    }

    [Fact]
    public void Eval_UnknownFunction_FarMiss_NoDidYouMean()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("zzzzzzz 1"));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
        Assert.Equal("unknown function 'zzzzzzz'", error.Message);
        Assert.Null(error.Suggestion);
    }

    [Fact]
    public void EvaluateProgram_RecursiveCall_ThrowsUndefined()
    {
        // The closure captures the env before `fac` is bound, so the body's `fac`
        // reference is undefined (recursion unsupported, spec §12).
        var error = Assert.Throws<CalcError>(
            () => EvaluateAll("let fac n = if n <= 1 then 1 else n * fac (n - 1); fac 5"));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
        Assert.Contains("fac", error.Message);
    }

    [Fact]
    public void EvaluateProgram_LocalLetInBody_DoesNotLeak()
    {
        // `y` is local to f's body; referencing it after the call is undefined.
        var error = Assert.Throws<CalcError>(
            () => EvaluateAll("let f x = let y = x * 2; y + 1; f 5; y"));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
    }

    [Fact]
    public void EvaluateProgram_FunctionDoesNotSeeLaterBindings()
    {
        // Closure captures definition-time env: a name bound AFTER the function is
        // defined is not visible in the body.
        var error = Assert.Throws<CalcError>(
            () => EvaluateAll("let f x = x + z; let z = 10; f 1"));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
    }

    // P1-020: multi-line bodies, nested defs, call-frame errors

    [Theory]
    [InlineData("let f x =\n    let g y = y + 1\n    g x\nf 4", 5L)]          // nested def callable in body
    [InlineData("let f x =\n    let y = x + 1\n    y * 2\nf 4", 10L)]         // observable 2
    [InlineData("let classify x =\n    let t = x * 2\n    if t > 10 then 1 else 0\nclassify 6", 1L)] // observable 1
    [InlineData("let f x = let g y = y + 1; g x; f 4", 5L)]                   // inline nested def
    public void EvaluateProgram_MultiLineBody_ReturnsExpected(string src, long expected)
    {
        var value = Assert.IsType<IntegerValue>(EvaluateLast(src));
        Assert.Equal(expected, value.Value);
    }

    [Fact]
    public void EvaluateProgram_NestedFunctionDoesNotLeak()
    {
        // `g` is local to f's body; calling it at top level is undefined.
        var error = Assert.Throws<CalcError>(
            () => EvaluateAll("let f x =\n    let g y = y + 1\n    g x\nf 4\ng 1"));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
        Assert.Contains("g", error.Message);
    }

    [Fact]
    public void EvaluateProgram_ErrorInBody_CarriesCallFrame()
    {
        var error = Assert.Throws<CalcError>(
            () => EvaluateAll("let f x =\n    let y = x / 0\n    y + 1\nf 5"));
        Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
        Assert.NotNull(error.CallSite);
        Assert.Equal("f", error.CallSite!.Value.FunctionName);
        Assert.Equal(4, error.CallSite!.Value.CallLine);   // `f 5` is on line 4
        Assert.Equal(2, error.Span.Line);                  // `x / 0` is on line 2
    }

    [Fact]
    public void EvaluateProgram_ErrorInArgument_HasNoCallFrame()
    {
        // The error is in the argument (caller scope), so no in-function frame.
        var error = Assert.Throws<CalcError>(() => EvaluateAll("let f x = x + 1; f (1 / 0)"));
        Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
        Assert.Null(error.CallSite);
    }

    [Fact]
    public void EvaluateProgram_NestedLetAns_ThrowsReservedWord()
    {
        var error = Assert.Throws<CalcError>(
            () => EvaluateAll("let f x =\n    let ans = x\n    ans + 1\nf 2"));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
    }

    // Finding #3: top-level FunctionDefinition named 'ans' must throw reserved-word.
    [Fact]
    public void EvaluateProgram_FunctionDefNamedAns_ThrowsReservedWord()
    {
        var error = Assert.Throws<CalcError>(() => EvaluateAll("let ans x = x"));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
        Assert.Contains("ans", error.Message);
    }

    // Finding #4: nested FunctionDefinition named 'ans' inside a body must throw reserved-word.
    [Fact]
    public void EvaluateProgram_NestedFunctionDefAns_ThrowsReservedWord()
    {
        // GuardName is exercised via the FunctionDefinition arm of EvaluateBodyStatement.
        var error = Assert.Throws<CalcError>(
            () => EvaluateAll("let f x =\n    let ans z = z\n    x + 1\nf 2"));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
        Assert.Contains("ans", error.Message);
    }

    // P1-008: logical operators with short-circuit

    [Theory]
    [InlineData("true && false", false)]
    [InlineData("true && true", true)]
    [InlineData("false && true", false)]
    [InlineData("true || false", true)]
    [InlineData("false || false", false)]
    [InlineData("false || true", true)]
    [InlineData("!true", false)]
    [InlineData("!false", true)]
    [InlineData("!(3 > 5)", true)]
    [InlineData("1 < 2 && 2 < 3", true)]        // idiomatic chained-comparison replacement
    [InlineData("true || false && false", true)] // && binds tighter than ||
    public void Eval_Logical_ReturnsBoolean(string src, bool expected)
    {
        var value = Assert.IsType<BooleanValue>(Evaluate(src));
        Assert.Equal(expected, value.Value);
    }

    [Fact]
    public void Eval_And_ShortCircuits_DoesNotEvaluateRight()
    {
        // false && (1/0 == 0): right operand is never evaluated → no division error.
        var value = Assert.IsType<BooleanValue>(Evaluate("false && (1 / 0 == 0)"));
        Assert.False(value.Value);
    }

    [Fact]
    public void Eval_Or_ShortCircuits_DoesNotEvaluateRight()
    {
        // true || (1/0 == 0): right operand is never evaluated → no division error.
        var value = Assert.IsType<BooleanValue>(Evaluate("true || (1 / 0 == 0)"));
        Assert.True(value.Value);
    }

    [Theory]
    [InlineData("1 && true")]   // non-boolean left operand
    [InlineData("true && 1")]   // non-boolean right operand (left is true, no short-circuit)
    [InlineData("0 || false")]  // non-boolean left operand
    [InlineData("false || 2")]  // non-boolean right operand (left is false, no short-circuit)
    public void Eval_LogicalOnNonBoolean_ThrowsType(string src)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    [Theory]
    [InlineData("!5")]
    [InlineData("!3.5")]
    public void Eval_NotOnNonBoolean_ThrowsType(string src)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    [Fact]
    public void Eval_AndShortCircuit_LeftFalse_DoesNotTypeCheckRight()
    {
        // `false && 1`: left is false → short-circuit returns false WITHOUT
        // evaluating/type-checking the (non-boolean) right.
        var value = Assert.IsType<BooleanValue>(Evaluate("false && 1"));
        Assert.False(value.Value);
    }

    [Fact]
    public void Eval_OrShortCircuit_LeftTrue_DoesNotTypeCheckRight()
    {
        var value = Assert.IsType<BooleanValue>(Evaluate("true || 1"));
        Assert.True(value.Value);
    }

    // P1-013: arithmetic with new literal forms

    [Theory]
    [InlineData("0xFF + 1", "256")]     // hex participates as integer
    [InlineData("2e3 * 2", "4000")]     // scientific whole-valued stays integer
    [InlineData("0b1010 * 2", "20")]
    [InlineData("1.23e-4", "0.000123")]
    [InlineData("1.5e2", "150")]
    public void Evaluate_NewLiteral_Arithmetic(string src, string expected)
    {
        Assert.Equal(expected, Interpreter.Run(src));
    }

    // P1-014: sqrt/power complex promotion

    [Theory]
    [InlineData("(-1) ^ 0.5", 0, 1)]
    public void Eval_NegativeBaseFractionalExponent_PromotesToComplex(string src, double re, double im)
    {
        var v = Assert.IsType<ComplexValue>(Evaluate(src));
        Assert.Equal((decimal)re, v.Real);
        Assert.Equal((decimal)im, v.Imaginary);
    }

    [Theory]
    [InlineData("4 ^ 0.5", 2L)]   // latent truncation bug fix: was returning 1
    [InlineData("9 ^ 0.5", 3L)]
    public void Eval_PositiveBaseFractionalExponent_ReturnsRealRoot(string src, long expected)
    {
        var v = Assert.IsType<IntegerValue>(Evaluate(src));
        Assert.Equal(expected, v.Value);
    }

    // P1-014: complex number literals, arithmetic, and promotion

    [Theory]
    [InlineData("(3+4i) + (1+2i)", 4, 6)]
    [InlineData("(3+4i) * (1+2i)", -5, 10)]
    [InlineData("(3+4i) - (1+2i)", 2, 2)]
    [InlineData("5 + 2i", 5, 2)]            // real promoted to complex
    [InlineData("2i * 2i", -4, 0)]          // i² = -1 → -4+0i
    public void Eval_ComplexArithmetic_ReturnsComplexValue(string src, double re, double im)
    {
        var value = Assert.IsType<ComplexValue>(Evaluate(src));
        Assert.Equal((decimal)re, value.Real);
        Assert.Equal((decimal)im, value.Imaginary);
    }

    [Fact]
    public void Eval_ComplexDivision_ReturnsComplexValue()
    {
        // (3+4i) / (1+2i) = (3+4i)(1-2i) / (1+4) = (3-6i+4i-8i²) / 5
        //                  = (3-2i+8) / 5 = (11-2i) / 5 = 2.2 - 0.4i
        var value = Assert.IsType<ComplexValue>(Evaluate("(3+4i) / (1+2i)"));
        Assert.Equal(2.2m, value.Real);
        Assert.Equal(-0.4m, value.Imaginary);
    }

    [Fact]
    public void Eval_ComplexDivisionByZero_Throws()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("(1+1i) / (0+0i)"));
        Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
    }

    [Fact]
    public void Eval_ComplexNegation_NegatesBothComponents()
    {
        var value = Assert.IsType<ComplexValue>(Evaluate("-(3+4i)"));
        Assert.Equal(-3m, value.Real);
        Assert.Equal(-4m, value.Imaginary);
    }

    [Fact]
    public void Eval_ComplexZeroImaginary_CollapsesToReal()
    {
        // (3+0i) → displays as 3 (collapses on format, not evaluation)
        Assert.Equal("3", Interpreter.Run("(3+0i)"));
    }

    [Fact]
    public void Eval_ComplexModulo_ThrowsDomain()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("3+4i % 2"));
        Assert.Equal(ErrorKind.Domain, error.Kind);
    }

    // P1-014 review finding #1 + #4: complex equality (== and !=)
    [Fact]
    public void Eval_ComplexEquality_EqualValues_ReturnsTrue()
    {
        var result = Assert.IsType<BooleanValue>(Evaluate("(3+4i) == (3+4i)"));
        Assert.True(result.Value);
    }

    [Fact]
    public void Eval_ComplexEquality_DifferentImaginary_ReturnsFalse()
    {
        var result = Assert.IsType<BooleanValue>(Evaluate("(3+4i) == (3+5i)"));
        Assert.False(result.Value);
    }

    [Fact]
    public void Eval_ComplexInequality_EqualValues_ReturnsFalse()
    {
        var result = Assert.IsType<BooleanValue>(Evaluate("(3+4i) != (3+4i)"));
        Assert.False(result.Value);
    }

    [Fact]
    public void Eval_ComplexInequality_DifferentReal_ReturnsTrue()
    {
        var result = Assert.IsType<BooleanValue>(Evaluate("(2+4i) != (3+4i)"));
        Assert.True(result.Value);
    }

    [Fact]
    public void Eval_ComplexLessThan_ThrowsTypeError_WithOrderingMessage()
    {
        // Ordering (<, <=, >, >=) on complex must raise Type error
        // and the message must reference ordering (NOT equality).
        var error = Assert.Throws<CalcError>(() => Evaluate("(3+4i) < (1+2i)"));
        Assert.Equal(ErrorKind.Type, error.Kind);
        Assert.Contains("ordering", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    // P1-015: NaN literal, propagation, and comparison semantics

    [Fact]
    public void Eval_NaNLiteral_ReturnsNaNValue() =>
        Assert.IsType<NaNValue>(Evaluate("NaN"));

    [Theory]
    [InlineData("NaN + 5")]
    [InlineData("NaN * 0")]
    [InlineData("5 - NaN")]
    [InlineData("NaN / 2")]
    [InlineData("NaN / 0")]   // NaN dominates division-by-zero
    [InlineData("NaN % 0")]   // NaN dominates modulo-by-zero
    [InlineData("NaN ^ 2")]
    [InlineData("2 ^ NaN")]
    [InlineData("-NaN")]
    public void Eval_ArithmeticWithNaN_PropagatesNaN(string src) =>
        Assert.IsType<NaNValue>(Evaluate(src));

    // P2-015: NaN no longer silently drops the operand's unit in binary arithmetic
    // (spec §"Special Values": "NaN preserves its unit — NaN m + 5 m → NaN m").
    [Theory]
    [InlineData("NaN m + 5 m", "NaN m")]
    [InlineData("NaN m - 5 m", "NaN m")]
    [InlineData("5 m + NaN", "NaN m")]     // bare NaN adopts the unit (spec §1507/§1510)
    [InlineData("NaN + 5 m", "NaN m")]
    [InlineData("NaN * 5 m", "NaN m")]     // behavior #3
    [InlineData("5 m * NaN", "NaN m")]
    [InlineData("NaN m * 3", "NaN m")]
    [InlineData("1 km + NaN m", "NaN km")] // both units, compatible → adopts left (km)
    public void Eval_NaNWithUnit_PreservesUnit(string src, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(src)));

    // P2-015: a genuine incompatible-unit combination must still raise UnitMismatch even
    // when one operand is NaN — the NaN short-circuit must not suppress the check.
    [Theory]
    [InlineData("NaN m + 5 s")]   // behavior #2
    [InlineData("NaN m - 5 s")]
    [InlineData("5 s + NaN m")]
    public void Eval_NaNIncompatibleUnits_RaisesUnitMismatch(string src)
    {
        var err = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
        Assert.Contains("[L]", err.Message);
        Assert.Contains("[T]", err.Message);
    }

    // P2-015 review finding #1 (Critical): CombineNaNUnit's Pow arm must not silently
    // swallow the "exponent must be dimensionless" check when the exponent operand itself
    // is a NaN carrying a unit — `5 ^ NaN m` was returning bare `NaN` (exit 0) instead of
    // raising UnitMismatch, exactly like the non-NaN control `5 ^ 2 m` already does.
    [Theory]
    [InlineData("5 ^ NaN m")]
    [InlineData("5 ^ NaN kg")]
    [InlineData("NaN ^ (2 m)")]   // reverse-styled: base is NaN, exponent carries a unit
    public void Eval_NaNPowUnitBearingExponent_RaisesUnitMismatch(string src)
    {
        var err = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
        Assert.Contains("dimensionless", err.Message, StringComparison.OrdinalIgnoreCase);
    }

    // P2-015 review finding #1: coverage for the Pow/NaN combinations that were already
    // correct (base carries the unit, exponent is a concrete non-NaN value) but had zero
    // test coverage — the exact gap that let the exponent-side bug above go undetected.
    [Fact]
    public void Eval_NaNBasePow_IntegerExponent_PreservesUnitSquared() =>
        Assert.Equal("NaN m^2", ValueFormatter.Format(Evaluate("(NaN m) ^ 2")));

    [Fact]
    public void Eval_NaNBasePow_FractionalExponent_RaisesUnitMismatch()
    {
        var err = Assert.Throws<CalcError>(() => Evaluate("(NaN m) ^ 2.5"));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
    }

    // P2-015: dimensionless NaN exponent must remain unaffected by the fix above.
    [Theory]
    [InlineData("5 ^ NaN")]
    [InlineData("NaN ^ 2")]
    [InlineData("2 ^ NaN")]
    public void Eval_NaNPowDimensionless_StaysBareNaN(string src) =>
        Assert.IsType<NaNValue>(Evaluate(src));

    [Theory]
    [InlineData("NaN == NaN", false)]
    [InlineData("NaN != NaN", true)]
    [InlineData("NaN < 5", false)]
    [InlineData("NaN > 5", false)]
    [InlineData("NaN <= 5", false)]
    [InlineData("NaN >= 5", false)]
    [InlineData("5 == NaN", false)]
    [InlineData("5 != NaN", true)]
    public void Eval_ComparisonWithNaN_FollowsIeee(string src, bool expected)
    {
        var value = Assert.IsType<BooleanValue>(Evaluate(src));
        Assert.Equal(expected, value.Value);
    }

    [Fact]
    public void Eval_NaNFlowsThroughBinding()
    {
        // `let missing = NaN; missing + 5` → NaN
        var values = EvaluateAll("let missing = NaN; missing + 5");
        Assert.IsType<NaNValue>(Assert.Single(values));
    }

    [Fact]
    public void Eval_LetNaN_ThrowsReservedWord()
    {
        var error = Assert.Throws<CalcError>(() => EvaluateAll("let NaN = 5"));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
    }

    // P1-017: string literal evaluation
    [Fact]
    public void Evaluate_StringLiteral_ProducesStringValue()
    {
        Assert.Equal(new StringValue("hello"), Evaluate("\"hello\""));
    }

    [Theory]
    [InlineData("\"a\" == \"a\"", true)]
    [InlineData("\"a\" == \"b\"", false)]
    [InlineData("\"a\" != \"b\"", true)]
    [InlineData("\"a\" != \"a\"", false)]
    public void Evaluate_StringEquality_ReturnsBoolean(string input, bool expected)
    {
        Assert.Equal(new BooleanValue(expected), Evaluate(input));
    }

    [Theory]
    [InlineData("\"a\" + \"b\"")]   // arithmetic
    [InlineData("\"a\" * 2")]       // mixed arithmetic
    [InlineData("\"a\" < \"b\"")]   // ordering
    [InlineData("\"a\" <= \"b\"")]
    [InlineData("\"a\" > \"b\"")]
    [InlineData("\"a\" >= \"b\"")]
    [InlineData("-\"a\"")]          // unary negate
    [InlineData("\"a\" == 1")]      // cross-type equality
    [InlineData("\"a\" == true")]   // cross-type equality
    public void Evaluate_StringNonEqualityOperation_RaisesTypeError(string input)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(input));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    // P1-017 (bug fix): string operands must raise ErrorKind.Type even when the
    // other operand is NaN. The NaN dominance short-circuit in EvaluateBinary must
    // NOT run before the string type guard (spec §12: strings cannot participate in
    // arithmetic, with no exception for NaN operands).
    [Theory]
    [InlineData("\"a\" + NaN")]
    [InlineData("NaN + \"a\"")]
    [InlineData("NaN * \"a\"")]
    [InlineData("\"a\" * NaN")]
    [InlineData("NaN - \"a\"")]
    [InlineData("\"a\" - NaN")]
    public void Evaluate_StringWithNaNArithmetic_RaisesTypeError(string input)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(input));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    [Fact]
    public void Evaluate_StringBoundWithLet_ResolvesToString()
    {
        Assert.Equal(new StringValue("Grade: A"),
            EvaluateLast("let label = \"Grade: A\"; label"));
    }

    [Fact]
    public void Evaluate_StringAsConditionalResult_ReturnsChosenBranch()
    {
        Assert.Equal(new StringValue("Grade: A"),
            EvaluateLast("let label = \"Grade: A\"; if 90 > 80 then label else \"fail\""));
    }

    [Fact]
    public void Evaluate_StringValueFlowsIntoAns()
    {
        Assert.Equal(new StringValue("hi"), EvaluateLast("\"hi\"\nans"));
    }

    // P1-021: shadow warning via EvaluateProgramWithWarnings

    [Fact]
    public void EvaluateProgram_ShadowBuiltinFunction_RecordsShadowWarning()
    {
        var program = new Parser(new Lexer("let sin x = x + 1; sin 2").Tokenize()).ParseProgram();
        var (values, _, warnings) = new Evaluator().EvaluateProgramWithWarnings(program, Evaluation.Environment.Empty);
        Assert.Equal("3", ValueFormatter.Format(Assert.Single(values)));
        Assert.Equal("shadow", Assert.Single(warnings).Kind);
    }

    [Fact]
    public void EvaluateProgram_NonShadowBinding_RecordsNoWarning()
    {
        var program = new Parser(new Lexer("let g x = x + 1; g 2").Tokenize()).ParseProgram();
        var (_, _, warnings) = new Evaluator().EvaluateProgramWithWarnings(program, Evaluation.Environment.Empty);
        Assert.Empty(warnings);
    }

    // P3-010 finding #1: spec §1578 lists map/filter as built-in names that warn when shadowed
    [Theory]
    [InlineData("let map x = x + 1; map 2")]
    [InlineData("let filter x = x + 1; filter 2")]
    public void EvaluateProgram_ShadowHigherOrderBuiltin_RecordsShadowWarning(string source)
    {
        var program = new Parser(new Lexer(source).Tokenize()).ParseProgram();
        var (_, _, warnings) = new Evaluator().EvaluateProgramWithWarnings(program, Evaluation.Environment.Empty);
        Assert.Equal("shadow", Assert.Single(warnings).Kind);
    }

    // P2-001: unit attachment evaluation

    [Fact]
    public void Evaluate_FiveMeters_CarriesLengthDimensionAndDisplayName()
    {
        var v = Evaluate("5 m");
        Assert.NotNull(v.Unit);
        Assert.Equal(1, v.Unit!.Value.Length);
        Assert.Equal("m", v.Unit!.Value.DisplayName);
    }

    [Fact]
    public void Evaluate_Acceleration_HasLengthOverTimeSquared()
    {
        var v = Evaluate("9.8 m/s^2");
        Assert.NotNull(v.Unit);
        Assert.Equal(1, v.Unit!.Value.Length);
        Assert.Equal(-2, v.Unit!.Value.Time);
        Assert.Equal("m/s^2", v.Unit!.Value.DisplayName);
    }

    [Fact]
    public void Evaluate_KmH_HasLengthAndTimeDimension()
    {
        var v = Evaluate("30 km/h");
        Assert.NotNull(v.Unit);
        Assert.Equal("km/h", v.Unit!.Value.DisplayName);
    }

    [Fact]
    public void Evaluate_BareNumber_IsDimensionless() =>
        Assert.Null(Evaluate("5").Unit);

    [Fact]
    public void Evaluate_FiveMeters_PreservesValue()
    {
        var v = Evaluate("5 m");
        var iv = Assert.IsType<IntegerValue>(v);
        Assert.Equal(5L, iv.Value);
    }

    // P2-002: unit arithmetic through the evaluator

    [Theory]
    [InlineData("10 m + 5 m", "15 m")]
    [InlineData("10 m - 3 m", "7 m")]
    [InlineData("10 m * 5 s", "50 m*s")]
    [InlineData("10 m / 5 s", "2.0 m/s")]
    [InlineData("(5 m)^2", "25 m^2")]
    [InlineData("10 m / 2 m", "5.0")]          // dimensionless collapse (division → float)
    [InlineData("5 m * 3", "15 m")]            // scalar scales magnitude, unit unchanged
    [InlineData("3 * 5 m", "15 m")]            // scalar on the left
    [InlineData("-(5 m)", "-5 m")]             // unary negation preserves unit
    public void Eval_UnitArithmetic_FormatsWithUnit(string src, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(src)));

    [Theory]
    [InlineData("3 m + 2 s")]
    [InlineData("3 m - 2 s")]
    public void Eval_IncompatibleAddition_RaisesUnitMismatch(string src)
    {
        var err = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
        Assert.Contains("[L]", err.Message);
        Assert.Contains("[T]", err.Message);
    }

    [Fact]
    public void Eval_IncompatibleAddition_SpanAnchorsAtOperator()
    {
        // "3 m + 2 s": operator '+' is at column 5
        var err = Assert.Throws<CalcError>(() => Evaluate("3 m + 2 s"));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
        Assert.Equal(5, err.Span.Column);
    }

    [Fact]
    public void Eval_UnitBaseFractionalExponent_RaisesUnitMismatch()
    {
        // "(10 m) ^ 2.5": the base carries a unit and the exponent is fractional.
        // Must be parenthesized because "10 m ^ 2.5" would be parsed as 10*(m^2.5),
        // a parse-time rejection of fractional unit exponents.
        var err = Assert.Throws<CalcError>(() => Evaluate("(10 m) ^ 2.5"));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
    }

    [Fact]
    public void Eval_SameDimensionDifferentScale_ConvertsToLeft()
    {
        // 1 km + 500 m → should adopt km, converting m→km: 500/1000 = 0.5 km
        Assert.Equal("1.5 km", ValueFormatter.Format(Evaluate("1 km + 500 m")));
    }

    [Fact]
    public void Eval_AdditionPreservesIntegerTyping()
    {
        var v = Evaluate("10 m + 5 m");
        Assert.IsType<IntegerValue>(v);
        Assert.Equal("m", v.Unit!.Value.DisplayName);
    }

    [Fact]
    public void Eval_DimensionCancel_ProducesFloat()
    {
        // 10 m / 2 m → 5.0 (division always produces float, unit cancelled)
        var v = Evaluate("10 m / 2 m");
        Assert.Null(v.Unit);
        var sv = Assert.IsType<ScalarValue>(v);
        Assert.True(sv.IsFloat);
        Assert.Equal(5m, sv.Value);
    }

    [Fact]
    public void Eval_KmOverM_CancelsWithCorrectMagnitude()
    {
        // 10 km / 2 m → 5000.0 (km/m = 1000, so 10/2 × 1000 = 5000)
        Assert.Equal("5000.0", ValueFormatter.Format(Evaluate("10 km / 2 m")));
    }

    [Fact]
    public void Eval_DimensionlessOverUnit_ProducesInverseDimension()
    {
        // 1 / (5 m) → 0.2 1/m (dimensionless divided by unit → inverse dimension)
        var v = Evaluate("1 / (5 m)");
        // The result should carry a non-null unit (the inverse dimension)
        Assert.NotNull(v.Unit);
        // The display name should be visible (non-null) so output includes the unit
        Assert.NotNull(v.Unit!.Value.DisplayName);
        // Formatted output should show the inverse unit
        var formatted = ValueFormatter.Format(v);
        Assert.Contains("1/m", formatted);
    }

    // P2-002 review finding #1: boolean operands with unit-bearing partners must produce
    // ErrorKind.Type — never ErrorKind.UnitMismatch — regardless of operator.

    [Theory]
    [InlineData("true + 5 m")]     // boolean (dimensionless) + unit → must be Type, not UnitMismatch
    [InlineData("false + 5 m")]
    [InlineData("true - 5 m")]
    [InlineData("false - 5 m")]
    [InlineData("5 m + true")]     // unit + boolean (dimensionless) → must be Type
    [InlineData("5 m - true")]
    public void Eval_BooleanPlusOrMinusUnit_RaisesType_NotUnitMismatch(string src)
    {
        var err = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.Type, err.Kind);
    }

    [Theory]
    [InlineData("true * 5 m")]     // mul: boolean × unit
    [InlineData("5 m * true")]     // mul: unit × boolean
    [InlineData("true / 5 m")]     // div: boolean / unit
    [InlineData("5 m / true")]     // div: unit / boolean
    [InlineData("true ^ 5 m")]     // pow: boolean ^ unit (exponent carries a unit)
    public void Eval_BooleanArithmeticWithUnit_RaisesType(string src)
    {
        var err = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.Type, err.Kind);
    }

    // P2-002 review finding #2: end-to-end wiring test for unit-bearing exponent.
    [Fact]
    public void Eval_UnitBearingExponent_RaisesUnitMismatch()
    {
        // "2 ^ (3 m)": the exponent carries a unit — must raise UnitMismatch end-to-end.
        var err = Assert.Throws<CalcError>(() => Evaluate("2 ^ (3 m)"));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
    }

    // P2-004: unit conversion via =>
    [Theory]
    [InlineData("10 ft => m", "3.048 m")]
    [InlineData("1.8 m => ft", "5.90551181102 ft")]   // 12 sig digits — see plan decision 7
    [InlineData("1 km => m", "1000.0 m")]              // scale-up, exact
    [InlineData("1000 m => km", "1.0 km")]             // scale-down, exact
    public void Convert_Compatible_ProducesScaledValue(string src, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(src)));

    [Fact]
    public void Convert_LengthToMass_UnitMismatch()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("10 m => kg"));
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
        Assert.Equal("cannot convert length to mass", error.Message);
    }

    // P2-016: mol (amount-of-substance) is a genuinely incompatible dimension vs. mass.
    [Fact]
    public void Eval_MolToKg_RaisesUnitMismatch()
    {
        var err = Assert.Throws<CalcError>(() => Evaluate("1 mol => kg"));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
        Assert.Contains("amount", err.Message);
        Assert.Contains("mass", err.Message);
    }

    [Fact]
    public void Convert_DimensionlessSource_UnitMismatch()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("5 => m"));
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
        Assert.Contains("dimensionless", error.Message);
    }

    [Fact]
    public void Convert_UnknownTargetUnit_UnknownUnit()
    {
        // Raised at PARSE time by ParseUnitAtom; asserted here via the full pipeline.
        var error = Assert.Throws<CalcError>(() => Evaluate("10 m => zorp"));
        Assert.Equal(ErrorKind.UnknownUnit, error.Kind);
    }

    [Fact]
    public void Convert_BooleanSource_TypeError()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("true => m"));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    // P4-006: => elementwise conversion on unit-bearing vectors
    [Theory]
    [InlineData("withUnit mV [4.98, 5.02, 5.01, 4.99, 5.03] => V",
                "[0.00498, 0.00502, 0.00501, 0.00499, 0.00503] V")]
    [InlineData("withUnit mV [] => V", "[] V")]
    public void Convert_UnitVector_ScalesElementwise(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Fact]
    public void Convert_DimensionlessVector_RaisesUnitMismatch()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("[1, 2, 3] => V"));
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    }

    [Fact]
    public void Convert_IncompatibleUnitVector_RaisesUnitMismatch()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("withUnit mV [1] => s"));
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    }

    [Fact]
    public void Convert_VectorWithNaN_PropagatesNaNElementwise() =>
        Assert.Equal(
            "[0.00498, NaN, 0.00502] V",
            Interpreter.Run("withUnit mV [4.98, NaN, 5.02] => V"));

    // Composition guard: mean of a converted unit vector preserves the unit (behavior #5)
    [Theory]
    [InlineData("mean (withUnit mV [4.98, 5.02, 5.01, 4.99, 5.03] => V)", "0.005006 V")]
    [InlineData("mean (withUnit mA [10.1, 10.0, 9.98, 10.02, 9.99] => A)", "0.010018 A")]
    public void Mean_OfConvertedUnitVector_PreservesUnit(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    // P2-005: unit-aware ordering comparisons (spec §1469-1470)

    [Theory]
    [InlineData("30 cm < 0.5 m", true)]    // 0.30 m < 0.5 m (spec §1469)
    [InlineData("0.5 m < 30 cm", false)]   // 0.5 m < 0.30 m → false
    [InlineData("100 cm > 0.5 m", true)]   // 1.0 m > 0.5 m
    [InlineData("1 m <= 100 cm", true)]    // exactly equal after convert
    [InlineData("1 km > 999 m", true)]
    [InlineData("4 ft < 2 m", true)]       // 1.2192 m < 2 m
    [InlineData("5 m < 5 m", false)]
    public void Eval_UnitComparison_AutoConverts(string src, bool expected)
    {
        var value = Assert.IsType<BooleanValue>(Evaluate(src));
        Assert.Equal(expected, value.Value);
    }

    [Theory]
    [InlineData("5 m < 3 s")]        // length vs time
    [InlineData("5 m > 3 kg")]       // length vs mass
    [InlineData("5 m < 3")]          // unit vs dimensionless
    [InlineData("3 < 5 m")]          // dimensionless vs unit
    public void Eval_IncompatibleComparison_RaisesUnitMismatch(string src)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(src));
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    }

    [Fact]
    public void Eval_NaNVsUnit_StaysFalse()
    {
        // NaN dominance runs before unit logic; ordering against NaN is false.
        var value = Assert.IsType<BooleanValue>(Evaluate("NaN < 5 m"));
        Assert.False(value.Value);
    }

    // P2-008: => offset blocking (engineering §5.5 step 3).

    [Fact]
    public void Convert_AbsoluteTemperature_IsOffsetBlocked()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("20 degC => degF"));
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
        Assert.Contains("toK", error.Hint ?? string.Empty);   // steering hint names the functions
    }

    [Fact]
    public void Convert_DegFSource_IsOffsetBlocked()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("68 degF => degC"));
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    }

    [Fact]
    public void Convert_KelvinToKelvin_IsNotOffsetBlocked()
    {
        // K has Offset 0, so => is allowed. Result: 300 K.
        Assert.Equal("300.0 K", ValueFormatter.Format(Evaluate("300 K => K")));
    }

    // P2-008: offset preservation through atomic unit attachment.

    [Fact]
    public void Evaluate_DegCValue_CarriesKelvinOffset()
    {
        var value = Evaluate("20 degC");
        Assert.Equal(273.15m, value.Unit!.Value.Offset);
    }

    [Fact]
    public void Evaluate_DegFValue_CarriesDegFOffset()
    {
        var value = Evaluate("68 degF");
        Assert.Equal(459.67m * 5m / 9m, value.Unit!.Value.Offset);
    }

    [Fact]
    public void Evaluate_MeterValue_HasZeroOffset()
    {
        var value = Evaluate("5 m");
        Assert.Equal(0m, value.Unit!.Value.Offset);
    }

    [Fact]
    public void Evaluate_PoweredUnit_DropsOffset()
    {
        // degC^2 is nonsensical but must not carry an offset on a compound dimension.
        var value = Evaluate("4 degC^2");
        Assert.Equal(0m, value.Unit!.Value.Offset);
    }

    // P2-009: temperature arithmetic rules (spec §6)

    [Fact]
    public void Eval_AbsolutePlusDifference_YieldsAbsolute()
    {
        var v = Evaluate("20 degC + 5 deltaC");
        Assert.Equal("25 degC", ValueFormatter.Format(v));
    }

    [Fact]
    public void Eval_AbsoluteMinusAbsolute_YieldsDifference()
    {
        var v = Evaluate("25 degC - 20 degC");
        Assert.Equal("5 deltaC", ValueFormatter.Format(v));
    }

    [Fact]
    public void Eval_DegFMinusDegF_YieldsDeltaF()
    {
        var v = Evaluate("100 degF - 32 degF");
        Assert.Equal("deltaF", v.Unit!.Value.DisplayName);
    }

    [Fact]
    public void Eval_AbsolutePlusAbsolute_ThrowsUnitMismatch()
    {
        var ex = Assert.Throws<CalcError>(() => Evaluate("20 degC + 20 degC"));
        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("absolute temperatures", ex.Message);
    }

    [Fact]
    public void Eval_ScalingAbsolute_ThrowsUnitMismatch()
    {
        var ex = Assert.Throws<CalcError>(() => Evaluate("20 degC * 2"));
        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("scaling an absolute temperature", ex.Message);
    }

    [Fact]
    public void Eval_ScalingAbsolute_Commutative_Throws()
    {
        Assert.Throws<CalcError>(() => Evaluate("2 * 20 degC"));
    }

    [Fact]
    public void Eval_ScalingDifference_IsAllowed()
    {
        var v = Evaluate("5 deltaC * 2");
        Assert.Equal("10 deltaC", ValueFormatter.Format(v));
    }

    // Regression: non-temperature and difference arithmetic untouched
    [Fact]
    public void Eval_DeltaCPlusDeltaC_StillWorks()
    {
        var v = Evaluate("5 deltaC + 3 deltaC");
        Assert.Equal("8 deltaC", ValueFormatter.Format(v));
    }

    [Fact]
    public void Eval_KelvinPlusKelvin_StillWorks()
    {
        var v = Evaluate("5 K + 3 K");  // K has Offset 0 → generic path
        Assert.Equal("8 K", ValueFormatter.Format(v));
    }

    // Delta conversion (already works; locks behaviour at the evaluator level)
    [Fact]
    public void Convert_DeltaCToDeltaF_Works()
    {
        Assert.Equal("9.0 deltaF", ValueFormatter.Format(Evaluate("5 deltaC => deltaF")));
    }

    [Fact]
    public void Convert_DeltaCToKelvin_Works()
    {
        Assert.Equal("1.0 K", ValueFormatter.Format(Evaluate("1 deltaC => K")));
    }

    // ─── P2-009 improvement: all operand orderings and scale combinations ─────
    // Covers numeric correctness for all 4 orderings and rejects cross-scale "absolute on right".

    // Ordering 1: absolute + difference (absolute on left, same scale)
    [Fact]
    public void Eval_DegCPlusDeltaC_YieldsDegC_NumericCorrect()
    {
        var v = Evaluate("20 degC + 5 deltaC");
        Assert.Equal("25 degC", ValueFormatter.Format(v));
    }

    [Fact]
    public void Eval_DegFPlusDeltaF_YieldsDegF_NumericCorrect()
    {
        var v = Evaluate("32 degF + 9 deltaF");
        Assert.Equal("41 degF", ValueFormatter.Format(v));
    }

    // Ordering 2: absolute - difference (absolute on left, same scale)
    [Fact]
    public void Eval_DegCMinusDeltaC_YieldsDegC_NumericCorrect()
    {
        var v = Evaluate("25 degC - 5 deltaC");
        Assert.Equal("20 degC", ValueFormatter.Format(v));
    }

    [Fact]
    public void Eval_DegFMinusDeltaF_YieldsDegF_NumericCorrect()
    {
        var v = Evaluate("41 degF - 9 deltaF");
        Assert.Equal("32 degF", ValueFormatter.Format(v));
    }

    // Ordering 1 cross-scale: absolute + difference, different scales (well-defined, rescales right)
    // 32 degF + 5 deltaC: rightFactor = deltaC.Scale/degF.Scale = 1/(5/9) = 9/5 = 1.8
    // result = 32 + 5 * 1.8 = 32 + 9 = 41 degF
    [Fact]
    public void Eval_DegFPlusDeltaC_CrossScale_YieldsDegF_NumericCorrect()
    {
        var v = Evaluate("32 degF + 5 deltaC");
        Assert.Equal("41 degF", ValueFormatter.Format(v));
    }

    // 20 degC + 9 deltaF: rightFactor = deltaF.Scale/degC.Scale = (5/9)/1 = 5/9
    // result = 20 + 9*(5/9) = 20 + 5 = 25 degC
    [Fact]
    public void Eval_DegCPlusDeltaF_CrossScale_YieldsDegC_NumericCorrect()
    {
        var v = Evaluate("20 degC + 9 deltaF");
        Assert.Equal("25 degC", ValueFormatter.Format(v));
    }

    // Ordering 3: difference + absolute (absolute on right, same scale)
    // 5 deltaC + 20 degC = 25 degC (evaluator: left + right*1 = 5 + 20 = 25)
    [Fact]
    public void Eval_DeltaCPlusDegC_SameScale_YieldsDegC_NumericCorrect()
    {
        var v = Evaluate("5 deltaC + 20 degC");
        Assert.Equal("25 degC", ValueFormatter.Format(v));
    }

    [Fact]
    public void Eval_DeltaFPlusDegF_SameScale_YieldsDegF_NumericCorrect()
    {
        var v = Evaluate("9 deltaF + 32 degF");
        Assert.Equal("41 degF", ValueFormatter.Format(v));
    }

    // Ordering 4: difference - absolute (absolute on right, same scale)
    // 5 deltaC - 20 degC = -15 degC (plan promised this test; same scale, does not crash)
    [Fact]
    public void Eval_DifferenceMinusAbsolute_SameScale_DeltaCMinusDegC_YieldsDegC()
    {
        var v = Evaluate("5 deltaC - 20 degC");
        Assert.Equal("degC", v.Unit!.Value.DisplayName);
        Assert.Equal("-15", ValueFormatter.Format(v with { Unit = null })); // magnitude check
    }

    [Fact]
    public void Eval_DifferenceMinusAbsolute_SameScale_DeltaFMinusDegF_YieldsDegF()
    {
        var v = Evaluate("9 deltaF - 32 degF");
        Assert.Equal("degF", v.Unit!.Value.DisplayName);
    }

    // Ordering 3 & 4 cross-scale: difference ± absolute where scales differ → UnitMismatch
    [Fact]
    public void Eval_DeltaFPlusDegC_CrossScale_ThrowsUnitMismatch()
    {
        var ex = Assert.Throws<CalcError>(() => Evaluate("5 deltaF + 20 degC"));
        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("cannot mix temperature scales", ex.Message);
    }

    [Fact]
    public void Eval_DeltaCPlusDegF_CrossScale_ThrowsUnitMismatch()
    {
        var ex = Assert.Throws<CalcError>(() => Evaluate("5 deltaC + 20 degF"));
        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("cannot mix temperature scales", ex.Message);
    }

    [Fact]
    public void Eval_DeltaFMinusDegC_CrossScale_ThrowsUnitMismatch()
    {
        var ex = Assert.Throws<CalcError>(() => Evaluate("5 deltaF - 20 degC"));
        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("cannot mix temperature scales", ex.Message);
    }

    [Fact]
    public void Eval_DeltaCMinusDegF_CrossScale_ThrowsUnitMismatch()
    {
        var ex = Assert.Throws<CalcError>(() => Evaluate("5 deltaC - 20 degF"));
        Assert.Equal(ErrorKind.UnitMismatch, ex.Kind);
        Assert.Contains("cannot mix temperature scales", ex.Message);
    }

    // P2-010: custom unit evaluation

    [Fact]
    public void Evaluate_DefineThenConvert_ResolvesUserUnit()
    {
        Assert.Equal("1.5 h", Interpreter.Run("unit min2 = 60 s; 90 min2 => h"));
    }

    [Fact]
    public void Evaluate_CompoundUserUnit_ConvertsToDerived()
    {
        Assert.Equal("10.0 N", Interpreter.Run("unit myforce = kg*m/s^2; 10 myforce => N"));
    }

    [Fact]
    public void Evaluate_UnitDefinitionOnly_PrintsNothing()
    {
        Assert.Equal(string.Empty, Interpreter.Run("unit min2 = 60 s"));
    }

    [Fact]
    public void Evaluate_UnitDefinition_DoesNotUpdateAns()
    {
        // 2+2 sets ans=4; the unit statement must not overwrite it.
        // The output is "4\n4": first from the expression, second from `ans`.
        var output = Interpreter.Run("2 + 2; unit min2 = 60 s; ans");
        Assert.Equal("4\n4", output);
    }

    [Fact]
    public void Evaluate_UnitNameSharesValueName_BothResolve()
    {
        // Value and unit namespaces are separate: 'widget' as a let-binding and 'min2'
        // as a unit do not conflict.
        Assert.Equal("3 min2", Interpreter.Run("let widget = 5; unit min2 = 60 s; 3 min2"));
    }

    // P2-014: general expression coefficient in custom unit definitions

    // observable: parenthesized expression coefficient with pi
    [Fact]
    public void Evaluate_ParenExprCoefficient_ConvertsUserUnit() =>
        Assert.Equal("6.28318530718 rad/s",
            Interpreter.Run("unit rpm = (2*pi/60) rad/s; 60 rpm => rad/s"));

    // behavior 3: unparenthesized coeff parses/evaluates like the parenthesized form
    [Theory]
    [InlineData("unit foo = 2*3 m; 1 foo => m", "6.0 m")]
    [InlineData("unit foo = (2*3) m; 1 foo => m", "6.0 m")]
    public void Evaluate_ExprCoefficient_Consistent(string src, string expected) =>
        Assert.Equal(expected, Interpreter.Run(src));

    // behavior 2 regression: bare literal coefficient unchanged
    [Fact]
    public void Evaluate_BareLiteralCoefficient_Unchanged() =>
        Assert.Equal("1.5 h", Interpreter.Run("unit min2 = 60 s; 90 min2 => h"));

    // behavior 4: erroring coefficient raises CalcError, not a crash
    [Fact]
    public void Evaluate_DivByZeroCoefficient_RaisesDivisionByZero()
    {
        var ex = Assert.Throws<CalcError>(() => Interpreter.Run("unit bad = (1/0) s"));
        Assert.Equal(ErrorKind.DivisionByZero, ex.Kind);
    }

    // edge: complex coefficient is not a valid dimensionless scale
    [Fact]
    public void Evaluate_ComplexCoefficient_RaisesType()
    {
        var ex = Assert.Throws<CalcError>(() => Interpreter.Run("unit x = (3+4i) rad/s"));
        Assert.Equal(ErrorKind.Type, ex.Kind);
    }

    // review finding (P2-014): a unit-bearing coefficient that folds to an IntegerValue
    // (rather than a ScalarValue) must be rejected the same way a unit-bearing ScalarValue
    // coefficient already is - the unit must not be silently dropped.
    [Fact]
    public void Evaluate_IntegerUnitBearingCoefficient_RaisesType()
    {
        var ex = Assert.Throws<CalcError>(() => Interpreter.Run("unit z2 = (withUnit rad 5) m"));
        Assert.Equal(ErrorKind.Type, ex.Kind);
    }

    // P2-011: withUnit evaluation tests

    [Theory]
    [InlineData("withUnit K 20.1", "20.1 K")]
    [InlineData("withUnit kg*m/s^2 5", "5 N")]
    [InlineData("withUnit m 5", "5 m")]
    public void Eval_WithUnit_AttachesUnitNoConversion(string src, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(src)));

    [Fact]
    public void Eval_WithUnit_AlreadyHasUnit_RaisesError()
    {
        var err = Assert.Throws<CalcError>(() => Evaluate("withUnit m (5 kg)"));
        Assert.Equal(ErrorKind.AlreadyHasUnit, err.Kind);
        Assert.Equal("value already has unit 'kg'; cannot attach 'm'", err.Message);
    }

    [Fact]
    public void Eval_WithUnit_DoesNotConvertMagnitude()
    {
        // 20.1 stays 20.1 — withUnit asserts, it does not convert (spec §1670).
        var v = Evaluate("withUnit K 20.1");
        Assert.Equal("20.1 K", ValueFormatter.Format(v));
    }

    [Fact]
    public void Eval_WithUnit_UnitShadowingCarriesUnitForward()
    {
        // let temp = withUnit K temp where temp was dimensionless (behavior 6).
        Assert.Equal("300 K", Interpreter.Run("let temp = 300; let temp = withUnit K temp; temp"));
    }

    [Fact]
    public void Eval_WithUnit_NonNumericValue_RaisesType()
    {
        var err = Assert.Throws<CalcError>(() => Evaluate("withUnit m true"));
        Assert.Equal(ErrorKind.Type, err.Kind);
    }

    // P4-006: withUnit on dimensionless vectors (shared-unit model)
    [Theory]
    [InlineData("withUnit mV [4.98, 5.02, 5.01]", "[4.98, 5.02, 5.01] mV")]
    [InlineData("withUnit kPa [101.3, 101.2]", "[101.3, 101.2] kPa")]
    [InlineData("withUnit mV []", "[] mV")]
    public void WithUnit_OnDimensionlessVector_AttachesSharedUnit(string input, string expected) =>
        Assert.Equal(expected, Interpreter.Run(input));

    [Fact]
    public void WithUnit_OnUnitBearingVector_RaisesAlreadyHasUnit()
    {
        // withUnit V (withUnit mV [1]) — the outer withUnit sees vec.Unit = mV → AlreadyHasUnit.
        var err = Assert.Throws<CalcError>(() => Evaluate("withUnit V (withUnit mV [1])"));
        Assert.Equal(ErrorKind.AlreadyHasUnit, err.Kind);
    }

    // P2-012: complex arithmetic carries the unit channel (spec §6).
    [Theory]
    [InlineData("(3+4i) Ohm + (1+2i) Ohm", "(4+6i) Ohm")]
    [InlineData("(3+4i) Ohm - (1+2i) Ohm", "(2+2i) Ohm")]
    [InlineData("(3+4i) Ohm * (2 A)", "(6+8i) V")]      // derived-unit normalization Ohm*A → V
    [InlineData("(3+4i) Ohm", "(3+4i) Ohm")]            // attachment only
    public void Evaluate_ComplexWithUnit_CombinesChannels(string input, string expected)
    {
        Assert.Equal(expected, Interpreter.Run(input));
    }

    [Fact]
    public void Evaluate_ComplexUnitMismatch_RaisesUnitMismatch()
    {
        var err = Assert.Throws<CalcError>(() => Interpreter.Run("(3+4i) Ohm + (1+2i) V"));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
    }

    [Fact]
    public void Evaluate_ComplexPlusDimensionless_RaisesUnitMismatch()
    {
        var err = Assert.Throws<CalcError>(() => Interpreter.Run("(3+4i) Ohm + (1+2i)"));
        Assert.Equal(ErrorKind.UnitMismatch, err.Kind);
    }

    [Fact]
    public void Evaluate_AbsComplexWithUnit_PreservesUnit()
    {
        Assert.Equal("5 Ohm", Interpreter.Run("abs((3+4i) Ohm)"));
    }

    private static System.Collections.Immutable.ImmutableArray<CalcValue> EvaluateAll(string source)
    {
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens).ParseProgram();
        return new Evaluator().EvaluateProgram(program);
    }

    private static CalcValue EvaluateLast(string src) => EvaluateAll(src)[^1];

    private static CalcValue Evaluate(string source)
    {
        var tokens = new Lexer(source).Tokenize();
        var program = new Parser(tokens).ParseProgram();
        return new Evaluator().EvaluateProgram(program).Single(); // single-statement tests
    }

    // P3-001: vector literals and indexing

    [Theory]
    [InlineData("[1, 2, 3]", "[1, 2, 3]")]
    [InlineData("[]", "[]")]
    [InlineData("[1.5, 2, 3]", "[1.5, 2, 3]")]
    public void Evaluate_VectorLiteral_Displays(string input, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
    }

    [Theory]
    [InlineData("[1, 2, 3][0]", "1")]
    [InlineData("[1, 2, 3][2]", "3")]
    [InlineData("[10, 20, 30][1+1]", "30")]
    public void Evaluate_Index_ReturnsElement(string input, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
    }

    [Theory]
    [InlineData("[1, 2, 3][5]")]
    [InlineData("[1, 2, 3][-1]")]
    [InlineData("[][0]")]
    public void Evaluate_OutOfBounds_RaisesIndexOutOfBounds(string input)
    {
        Assert.Equal(ErrorKind.IndexOutOfBounds, Assert.Throws<CalcError>(() => Evaluate(input)).Kind);
    }

    [Theory]
    [InlineData("[1, 2, 3][1.5]")]
    [InlineData("5[0]")]
    public void Evaluate_BadIndex_RaisesType(string input)
    {
        Assert.Equal(ErrorKind.Type, Assert.Throws<CalcError>(() => Evaluate(input)).Kind);
    }

    [Fact]
    public void Evaluate_MixedVector_RetainsElementTypes()
    {
        var v = Assert.IsType<VectorValue>(Evaluate("[1.5, 2, 3]"));
        Assert.IsType<ScalarValue>(v.Elements[0]);
        Assert.IsType<IntegerValue>(v.Elements[1]);
    }

    // P3-001: FsCheck property test — for any non-empty integer vector, indexing
    // position i returns the element originally placed at i (round-trip identity).
    [Property]
    public bool VectorIndex_RoundTrips_ToOriginalElement(FsCheck.NonEmptyArray<int> xs, int rawIndex)
    {
        var elems = xs.Get;
        // Normalize rawIndex to a valid in-bounds index (avoid out-of-bounds path).
        var i = ((rawIndex % elems.Length) + elems.Length) % elems.Length;
        var literal = "[" + string.Join(", ",
            elems.Select(e => e.ToString(CultureInfo.InvariantCulture))) + "]";
        var result = Interpreter.Run($"{literal}[{i}]");
        return result == elems[i].ToString(CultureInfo.InvariantCulture);
    }

    // P3-005: matrix literals and 2-D indexing

    [Theory]
    [InlineData("[1, 2; 3, 4]", "[1, 2; 3, 4]")]
    [InlineData("[1; 2; 3]", "[1; 2; 3]")]          // 3×1 column matrix
    public void Evaluate_MatrixLiteral_Displays(string input, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

    [Fact]
    public void Evaluate_MatrixLiteral_ProducesMatrixValueWithShape()
    {
        var m = Assert.IsType<MatrixValue>(Evaluate("[1, 2; 3, 4]"));
        Assert.Equal((2, 2), (m.Rows, m.Cols));
    }

    [Fact]
    public void Evaluate_RaggedRows_RaisesDimensionMismatch() =>
        Assert.Equal(ErrorKind.DimensionMismatch,
            Assert.Throws<CalcError>(() => Evaluate("[1, 2; 3, 4, 5]")).Kind);

    [Theory]
    [InlineData("[1, 2; 3, 4][0, 1]", "2")]
    [InlineData("[1, 2; 3, 4][1, 0]", "3")]
    [InlineData("[1, 2; 3, 4][0, 0]", "1")]
    public void Evaluate_MatrixIndex_ReturnsElement(string input, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

    [Theory]
    [InlineData("[1, 2; 3, 4][2, 0]")]   // row out of range
    [InlineData("[1, 2; 3, 4][0, 5]")]   // col out of range
    [InlineData("[1, 2; 3, 4][-1, 0]")]  // negative (no negative indexing)
    public void Evaluate_MatrixIndexOutOfBounds_RaisesIndexOutOfBounds(string input) =>
        Assert.Equal(ErrorKind.IndexOutOfBounds,
            Assert.Throws<CalcError>(() => Evaluate(input)).Kind);

    [Fact]
    public void Evaluate_TwoDIndexOnVector_RaisesType() =>
        Assert.Equal(ErrorKind.Type, Assert.Throws<CalcError>(() => Evaluate("[1, 2, 3][0, 1]")).Kind);

    [Fact]
    public void Evaluate_OneDIndexOnMatrix_RaisesType() =>
        Assert.Equal(ErrorKind.Type, Assert.Throws<CalcError>(() => Evaluate("[1, 2; 3, 4][0]")).Kind);

    // P3-002: vector elementwise arithmetic and scalar broadcasting

    [Theory]
    [InlineData("[1,2,3] + [4,5,6]", "[5, 7, 9]")]       // elementwise add
    [InlineData("[1,2,3] - [1,1,1]", "[0, 1, 2]")]       // elementwise sub
    [InlineData("[1,2,3] * 2", "[2, 4, 6]")]             // V * S broadcast
    [InlineData("2 * [1,2,3]", "[2, 4, 6]")]             // S * V broadcast
    [InlineData("[1,2,3] + 5", "[6, 7, 8]")]             // V + bare scalar broadcast
    [InlineData("[1,2,3] / 2", "[0.5, 1.0, 1.5]")]       // V / S float promotion + .0
    [InlineData("10 - [1,2,3]", "[9, 8, 7]")]            // S - V order
    [InlineData("12 / [2,3,4]", "[6.0, 4.0, 3.0]")]      // S / V order + .0
    [InlineData("[] + []", "[]")]                         // empty vectors
    [InlineData("[] * 2", "[]")]                          // broadcast over empty
    [InlineData("[1, NaN, 3] + [1,1,1]", "[2, NaN, 4]")] // NaN element propagates
    public void Evaluate_VectorArithmetic_ReturnsExpected(string input, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
    }

    // P2-015 (Step 2): locks that the container-level unit (not the per-element NaN
    // short-circuit in ApplyScalarBinary/ApplyElementBinary) governs the result unit for a
    // NaN element — this must already pass before Step 2's edit (a true no-op for today's
    // inputs, since elements reaching those helpers are always dimensionless) and stay
    // green after it.
    [Fact]
    public void Eval_VectorNaNElement_ContainerUnitSurvives()
    {
        Assert.Equal("[2, NaN, 4] m", ValueFormatter.Format(Evaluate("[1, NaN, 3] m + [1, 1, 1] m")));
    }

    [Theory]
    [InlineData("[1,2] + [1,2,3]")]   // longer right
    [InlineData("[] + [1]")]          // empty vs non-empty
    public void Evaluate_VectorLengthMismatch_RaisesDimensionMismatch(string input) =>
        Assert.Equal(ErrorKind.DimensionMismatch, Assert.Throws<CalcError>(() => Evaluate(input)).Kind);

    [Theory]
    [InlineData("[1,2,3] + true")]    // non-numeric element (boolean)
    [InlineData("[1,2,3] + \"x\"")]   // non-numeric element (string)
    [InlineData("[1,2] * [1,2]")]     // V*V deferred → type error
    [InlineData("[1,2] / [1,2]")]     // V/V deferred → type error
    [InlineData("[1,2,3] ^ 2")]       // operator undefined on vectors
    [InlineData("[1,2,3] % 2")]       // operator undefined on vectors
    public void Evaluate_VectorUnsupported_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type, Assert.Throws<CalcError>(() => Evaluate(input)).Kind);

    [Fact]
    public void Evaluate_VectorBroadcastDivByZero_RaisesDivisionByZero() =>
        Assert.Equal(ErrorKind.DivisionByZero, Assert.Throws<CalcError>(() => Evaluate("2 / [1,0]")).Kind);

    // P3-002: FsCheck property test — elementwise vector addition is commutative.
    // Both arrays are truncated to a common length so the dimension-mismatch guard
    // is never exercised. Elements are restricted to int so every pair stays on the
    // integer arithmetic path (no float promotion, no NaN, no overflow surprises).
    [Property]
    public bool VectorAddition_IsCommutative(FsCheck.NonEmptyArray<int> xs, FsCheck.NonEmptyArray<int> ys)
    {
        var xElems = xs.Get;
        var yElems = ys.Get;
        var n = xElems.Length < yElems.Length ? xElems.Length : yElems.Length;
        var left = "[" + string.Join(", ",
            xElems.Take(n).Select(e => e.ToString(CultureInfo.InvariantCulture))) + "]";
        var right = "[" + string.Join(", ",
            yElems.Take(n).Select(e => e.ToString(CultureInfo.InvariantCulture))) + "]";
        return Interpreter.Run($"{left} + {right}") == Interpreter.Run($"{right} + {left}");
    }

    // Phase 9 (P9-003): first-class lambdas and closures (replaces v1.0 inline-only guards)

    [Fact]
    public void Evaluate_StandaloneArrowLambda_ReturnsLambdaFunctionValue()
    {
        var fn = Assert.IsType<FunctionValue>(Evaluate("(x -> x * 2)"));
        Assert.Equal(FunctionKind.Lambda, fn.Kind);
        Assert.Equal("<lambda(x)>", ValueFormatter.Format(fn));
    }

    [Fact]
    public void Evaluate_StandaloneUnderscoreLambda_ReturnsLambdaFunctionValue()
    {
        var fn = Assert.IsType<FunctionValue>(Evaluate("(_ * 2)"));
        Assert.Equal(FunctionKind.Lambda, fn.Kind);
        Assert.Equal("<lambda(_)>", ValueFormatter.Format(fn));
    }

    [Fact]
    public void Evaluate_LetBindingToLambda_CreatesCallableClosure()
    {
        var result = EvaluateLast("let f = (x -> x * 2); f 21");
        Assert.Equal(42L, Assert.IsType<IntegerValue>(result).Value);
    }

    [Fact]
    public void Evaluate_FunctionReturningLambda_CreatesCapturingClosure()
    {
        var result = EvaluateLast("let make_adder n = (x -> x + n); (make_adder 5) 3");
        Assert.Equal(8L, Assert.IsType<IntegerValue>(result).Value);
    }

    // P3-010: higher-order map/filter

    [Theory]
    [InlineData("map (x -> x * 2) [1, 2, 3]", "[2, 4, 6]")]    // behavior 1: arrow lambda
    [InlineData("map (_ * 2) [1, 2, 3]", "[2, 4, 6]")]         // behavior 2: underscore
    [InlineData("filter (_ > 0) [-2, -1, 0, 1, 2]", "[1, 2]")] // behavior 4
    [InlineData("filter (_ > 100) [1, 2, 3]", "[]")]            // behavior 5: empty result (non-empty input)
    [InlineData("filter (_ > 0) []", "[]")]                     // finding #4: empty input → empty output
    [InlineData("map (_ * 2) [1, 2; 3, 4]", "[2, 4; 6, 8]")]   // behavior 6: matrix element-wise
    public void Evaluate_HigherOrder_ProducesExpected(string input, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

    [Fact] // behavior 3: named-function argument
    public void Evaluate_MapNamedFunction_ProducesExpected() =>
        Assert.Equal("[2, 4, 6]",
            ValueFormatter.Format(EvaluateLast("let double x = x * 2; map double [1, 2, 3]")));

    [Fact] // finding #3: named-function with arity 2 → Arity (distinct path from lambda arity check)
    public void Evaluate_MapNamedFunctionArityTwo_RaisesArity() =>
        Assert.Equal(ErrorKind.Arity,
            Assert.Throws<CalcError>(() => EvaluateLast("let add x y = x + y; map add [1, 2, 3]")).Kind);

    [Fact] // behavior 7: predicate returns a number → Type
    public void Evaluate_FilterNonBooleanPredicate_RaisesType() =>
        Assert.Equal(ErrorKind.Type,
            Assert.Throws<CalcError>(() => Evaluate("filter (_ + 1) [1, 2, 3]")).Kind);

    [Fact] // behavior 8: arity-2 lambda → Arity
    public void Evaluate_MapArityTwoLambda_RaisesArity() =>
        Assert.Equal(ErrorKind.Arity,
            Assert.Throws<CalcError>(() => Evaluate("map (x y -> x + y) [1, 2, 3]")).Kind);

    [Fact] // map over a non-collection → Type
    public void Evaluate_MapOnScalar_RaisesType() =>
        Assert.Equal(ErrorKind.Type,
            Assert.Throws<CalcError>(() => Evaluate("map (_ * 2) 5")).Kind);

    [Fact] // empty input maps to empty output
    public void Evaluate_MapEmptyVector_ReturnsEmpty() =>
        Assert.Equal("[]", ValueFormatter.Format(Evaluate("map (_ * 2) []")));

    [Fact] // filter on a matrix → Type (no defined shape for filtered matrix)
    public void Evaluate_FilterOnMatrix_RaisesType() =>
        Assert.Equal(ErrorKind.Type,
            Assert.Throws<CalcError>(() => Evaluate("filter (_ > 0) [1, 2; 3, 4]")).Kind);

    [Fact] // finding #5: unknown identifier passed to map → Undefined, not Type
    public void Evaluate_MapUnknownIdentifier_RaisesUndefined() =>
        Assert.Equal(ErrorKind.Undefined,
            Assert.Throws<CalcError>(() => Evaluate("map nope [1, 2, 3]")).Kind);

    [Fact] // finding #5+#2: did-you-mean spans higher-order names (mapp → map)
    public void Evaluate_MapMisspelledIdentifier_SuggestsMap()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("map mapp [1, 2, 3]"));
        Assert.Equal(ErrorKind.Undefined, error.Kind);
        Assert.Equal("map", error.Suggestion);
    }

    // P3-010 review iter-2 finding #3: EvaluateHigherOrder arity guard (map/filter with < 2 args)
    [Fact]
    public void Evaluate_MapMissingCollection_RaisesArity() =>
        Assert.Equal(ErrorKind.Arity,
            Assert.Throws<CalcError>(() => Evaluate("map (_ * 2)")).Kind);

    // P3-010 review iter-2 finding #2a: named function whose body has inner let-bindings (statements)
    [Fact]
    public void Evaluate_MapNamedFunctionWithBodyStatements_ProducesExpected() =>
        Assert.Equal("[3, 5, 7]",
            ValueFormatter.Format(EvaluateLast("let f x = let y = x * 2; y + 1; map f [1, 2, 3]")));

    // P3-010 review iter-2 finding #2b: CalcError from inside named-function body is wrapped with CallFrame
    [Fact]
    public void Evaluate_MapNamedFunctionRaising_WrapsWithCallFrame()
    {
        var error = Assert.Throws<CalcError>(() => EvaluateLast("let bad x = 1 / 0; map bad [1, 2, 3]"));
        Assert.Equal(ErrorKind.DivisionByZero, error.Kind);
        Assert.Equal("bad", error.CallSite?.FunctionName);
    }

    // P3-010 review iter-2 finding #2c: Identifier bound to a non-function value → Type (default arm)
    [Fact]
    public void Evaluate_MapIdentifierBoundToNonFunction_RaisesType() =>
        Assert.Equal(ErrorKind.Type,
            Assert.Throws<CalcError>(() => EvaluateLast("let x = 5; map x [1, 2, 3]")).Kind);

    // P1-028: bound-arity bare-identifier argument tests

    [Fact] // behavior 1 — the task's observable
    public void Evaluate_MultiArgBareIdentifierArgs_ReturnsSum() =>
        Assert.Equal(5L, Assert.IsType<IntegerValue>(
            EvaluateLast("let f x y = x + y; let a = 2; let b = 3; f a b")).Value);

    [Fact] // behavior 2 — bare-identifier map arg matches the literal-arg form
    public void Evaluate_MapNamedFunctionIdentifierCollection_MatchesLiteralForm()
    {
        const string viaVars = "let addTax price = price*1.08; let prices = [10,20,30]; map addTax prices";
        const string viaLiteral = "let addTax price = price*1.08; map addTax [10,20,30]";
        Assert.Equal("[10.8, 21.6, 32.4]", ValueFormatter.Format(EvaluateLast(viaVars)));
        Assert.Equal(ValueFormatter.Format(EvaluateLast(viaLiteral)), ValueFormatter.Format(EvaluateLast(viaVars)));
    }

    [Fact] // behavior 3
    public void Evaluate_DotBareIdentifierArgs_ReturnsScalar() =>
        Assert.Equal("0", ValueFormatter.Format(
            EvaluateLast("let v1 = [1,0,0]; let v2 = [0,1,0]; dot v1 v2")));

    [Fact] // behavior 4
    public void Evaluate_CrossBareIdentifierArgs_ReturnsVector() =>
        Assert.Equal("[0, 0, 1]", ValueFormatter.Format(
            EvaluateLast("let v1 = [1,0,0]; let v2 = [0,1,0]; cross v1 v2")));

    [Fact] // behavior 5 — mixed literal + variable argument, unchanged
    public void Evaluate_MixedLiteralIdentifierArg_Unchanged() =>
        Assert.Equal(5L, Assert.IsType<IntegerValue>(
            EvaluateLast("let f x y = x + y; let b = 3; f 2 b")).Value);

    [Fact] // behavior 6 — parenthesized-argument regression guard (already worked pre-fix)
    public void Evaluate_ReduceParenthesizedArgs_ReturnsMax() =>
        Assert.Equal(30L, Assert.IsType<IntegerValue>(EvaluateLast(
            "let payments = [10,20,30]; reduce (a b -> if a>b then a else b) (first payments) (drop 1 payments)")).Value);

    [Fact] // edge case: parenthesized nested call as a non-final argument
    public void Evaluate_NestedParenApplication_Composes() =>
        Assert.Equal(10L, Assert.IsType<IntegerValue>(
            EvaluateLast("let inc x = x + 1; let f x y = x * y; let n = 4; f (inc n) 2")).Value);

    [Fact] // edge case: three bare-identifier args nest correctly (not just two)
    public void Evaluate_ThreeBareIdentifierArgs_ReturnsExpected() =>
        Assert.Equal(9L, Assert.IsType<IntegerValue>(EvaluateLast(
            "let sum3 x y z = x + y + z; let a = 2; let b = 3; let c = 4; sum3 a b c")).Value);

    // P1-032: unit-symbol-shadowing bound variables as function arguments

    [Fact] // behavior 1 — the task's observable
    public void Evaluate_DetOfBoundUnitNamedMatrix_ReturnsDeterminant() =>
        Assert.Equal("-2.0", ValueFormatter.Format(EvaluateLast("let A = [1,2;3,4]; det A")));

    [Fact] // behavior 2
    public void Evaluate_TransposeOfBoundUnitNamedMatrix_ReturnsTranspose() =>
        Assert.Equal("[1, 3; 2, 4]", ValueFormatter.Format(EvaluateLast("let A = [1,2;3,4]; transpose A")));

    [Fact] // behavior 3: non-colliding bound name, unchanged
    public void Evaluate_NonCollidingBoundVar_Unchanged() =>
        Assert.Equal("-2.0", ValueFormatter.Format(EvaluateLast("let Z = [1,2;3,4]; det Z")));

    [Fact] // behavior 4: parenthesized workaround, unchanged
    public void Evaluate_ParenthesizedBoundVar_Unchanged() =>
        Assert.Equal("-2.0", ValueFormatter.Format(EvaluateLast("let A = [1,2;3,4]; det (A)")));

    [Fact] // behavior 5: 5 A with A UNBOUND stays an ampere attachment
    public void Evaluate_UnboundUnitAttachment_Unchanged() =>
        Assert.Equal("5 A", ValueFormatter.Format(EvaluateLast("5 A")));

    [Theory] // edge case: non-matrix values bound to unit-colliding names, used as arguments
    [InlineData("let N = [1,2,3]; sum N", "6")]      // N = newton
    [InlineData("let V = [3,4]; norm V", "5.0")]      // V = volt
    public void Evaluate_BoundUnitNamedCollection_AsArgument(string src, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(EvaluateLast(src)));

    [Fact] // edge case: nested call with the bound unit-colliding var inside the parens
    public void Evaluate_NestedCallWithBoundUnitNamedVar() =>
        Assert.Equal("-2.0", ValueFormatter.Format(EvaluateLast("let A = [1,2;3,4]; det (transpose A)")));

    // P3-011: higher-order reduce/zipWith/sortBy

    [Theory]
    [InlineData("reduce (x y -> x + y) 0 [1, 2, 3, 4]", "10")]      // behavior 1: left-fold sum
    [InlineData("reduce (x y -> x * y) 1 [1, 2, 3, 4]", "24")]      // behavior 2: product
    [InlineData("reduce (acc x -> acc + x^2) 0 [1, 2, 3]", "14")]   // behavior 3: sum of squares
    [InlineData("reduce (x y -> x + y) 0 []", "0")]                  // behavior 4: empty → init
    [InlineData("reduce (x y -> x + y) 5 []", "5")]                  // empty → non-zero init
    [InlineData("zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]", "[5, 7, 9]")]  // behavior 5
    [InlineData("zipWith (x y -> x * y) [1, 2, 3] [4, 5, 6]", "[4, 10, 18]")]
    [InlineData("zipWith (x y -> x + y) [] []", "[]")]               // edge: two empties → empty
    [InlineData("sortBy (_ * -1) [3, 1, 4]", "[4, 3, 1]")]           // behavior 6: descending via key
    [InlineData("sortBy (x -> x) [3, 1, 4]", "[1, 3, 4]")]           // ascending identity key
    [InlineData("sortBy (_ * -1) []", "[]")]                         // edge: empty → empty
    [InlineData("sortBy (_ * -1) [7]", "[7]")]                       // edge: single element
    public void Evaluate_HigherOrderReduceZipSort_ProducesExpected(string input, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

    [Fact] // behavior 7: unequal-length zipWith → DimensionMismatch
    public void Evaluate_ZipWithUnequalLengths_RaisesDimensionMismatch() =>
        Assert.Equal(ErrorKind.DimensionMismatch,
            Assert.Throws<CalcError>(() => Evaluate("zipWith (x y -> x + y) [1, 2] [4, 5, 6]")).Kind);

    [Fact] // behavior 8: arity-1 function to reduce → Arity
    public void Evaluate_ReduceArityOneLambda_RaisesArity() =>
        Assert.Equal(ErrorKind.Arity,
            Assert.Throws<CalcError>(() => Evaluate("reduce (x -> x) 0 [1, 2, 3]")).Kind);

    [Fact] // named 2-arg function works with zipWith (parsing note: bare named fn + scalar init
           // has a parsing ambiguity in reduce; named fns work when followed by bracket args)
    public void Evaluate_ZipWithNamedFunction_ProducesExpected() =>
        Assert.Equal("[5, 7, 9]",
            ValueFormatter.Format(EvaluateLast("let add x y = x + y; zipWith add [1, 2, 3] [4, 5, 6]")));

    [Fact] // named 1-arg function to zipWith → Arity
    public void Evaluate_ZipWithNamedFunctionArityOne_RaisesArity() =>
        Assert.Equal(ErrorKind.Arity,
            Assert.Throws<CalcError>(() => EvaluateLast("let neg x = -x; zipWith neg [1, 2] [3, 4]")).Kind);

    [Fact] // reduce on a non-vector → Type
    public void Evaluate_ReduceOnScalar_RaisesType() =>
        Assert.Equal(ErrorKind.Type,
            Assert.Throws<CalcError>(() => Evaluate("reduce (x y -> x + y) 0 5")).Kind);

    [Fact] // zipWith first arg not a vector → Type
    public void Evaluate_ZipWithScalarOperand_RaisesType() =>
        Assert.Equal(ErrorKind.Type,
            Assert.Throws<CalcError>(() => Evaluate("zipWith (x y -> x + y) 5 [1, 2]")).Kind);

    [Fact] // sortBy on a non-vector → Type
    public void Evaluate_SortByOnScalar_RaisesType() =>
        Assert.Equal(ErrorKind.Type,
            Assert.Throws<CalcError>(() => Evaluate("sortBy (_ * -1) 5")).Kind);

    [Fact] // sortBy with arity-2 key lambda → Arity (reuses 1-arg ApplyCallable guard)
    public void Evaluate_SortByArityTwoKey_RaisesArity() =>
        Assert.Equal(ErrorKind.Arity,
            Assert.Throws<CalcError>(() => Evaluate("sortBy (x y -> x + y) [3, 1, 4]")).Kind);

    [Fact] // reduce missing the collection (2 args) → Arity
    public void Evaluate_ReduceMissingCollection_RaisesArity() =>
        Assert.Equal(ErrorKind.Arity,
            Assert.Throws<CalcError>(() => Evaluate("reduce (x y -> x + y) 0")).Kind);

    [Fact] // unknown identifier inside reduce lambda body → Undefined (not Type)
    // Note: bare unknown-identifier in function position (e.g. reduce nope 0 [...]) has a parsing
    // ambiguity where `nope 0` is greedily parsed as App(nope, 0) before higher-order dispatch.
    // We test the Undefined path via a lambda that references an undefined name.
    public void Evaluate_ReduceUnknownIdentifier_RaisesUndefined() =>
        Assert.Equal(ErrorKind.Undefined,
            Assert.Throws<CalcError>(() => Evaluate("reduce (x y -> nope x y) 0 [1, 2, 3]")).Kind);

    [Fact] // sortBy is a STABLE sort: equal keys preserve input order
    public void Evaluate_SortByStable_PreservesInputOrderForEqualKeys() =>
        Assert.Equal("[3, 1, 4]",
            ValueFormatter.Format(Evaluate("sortBy (_ * 0) [3, 1, 4]")));

    [Fact] // sortBy with mixed integer/float elements compares by value
    public void Evaluate_SortByMixedNumeric_OrdersByValue() =>
        Assert.Equal("[1, 2.5, 4]",
            ValueFormatter.Format(Evaluate("sortBy (x -> x) [2.5, 4, 1]")));

    [Fact] // property-style: reduce + over a range equals the closed-form sum
    public void Evaluate_ReduceSumOverRange_EqualsClosedForm() =>
        Assert.Equal("55",
            ValueFormatter.Format(Evaluate("reduce (x y -> x + y) 0 [1..10]")));

    // P3-003: ranges and step ranges

    [Theory]
    [InlineData("[1..5]", "[1, 2, 3, 4, 5]")]
    [InlineData("[0..2..10]", "[0, 2, 4, 6, 8, 10]")]
    [InlineData("1..5", "[1, 2, 3, 4, 5]")]
    [InlineData("[5..1]", "[]")]
    [InlineData("[1..2..10]", "[1, 3, 5, 7, 9]")]
    [InlineData("[10..-2..0]", "[10, 8, 6, 4, 2, 0]")]
    [InlineData("[3..3]", "[3]")]
    [InlineData("[1..-1..5]", "[]")]
    public void Eval_Range_ProducesExpectedVector(string input, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
    }

    [Fact]
    public void Eval_ZeroStepRange_ThrowsDomain()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("[0..0..10]"));
        Assert.Equal(ErrorKind.Domain, error.Kind);
    }

    [Fact]
    public void Eval_RangeExceedingLimit_ThrowsOverflow()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("[1..2000000]"));
        Assert.Equal(ErrorKind.Overflow, error.Kind);
    }

    [Fact]
    public void Eval_Range_ElementsAreIntegerValue()
    {
        var result = Assert.IsType<VectorValue>(Evaluate("[1..3]"));
        Assert.IsType<IntegerValue>(result.Elements[0]);
    }

    [Fact]
    public void Eval_FloatRangeEndpoint_ThrowsDomain()
    {
        // Float endpoints are deferred to linspace (P3-004); this slice rejects them
        // with a Domain error — not a crash. "1..1.5" uses the bare infix form: lexes
        // as Integer DotDot Float, parses fine (1.5 is a NumberLiteral), and the
        // evaluator rejects the non-integer end operand.
        var error = Assert.Throws<CalcError>(() => Evaluate("1..1.5"));
        Assert.Equal(ErrorKind.Domain, error.Kind);
    }

    // P3-003: FsCheck property test — for any ascending integer range [a..b], the
    // element count equals b - a + 1 (the inclusive-difference identity). The step
    // offset is capped to [0, 999] so the range always stays under the 1,000,000
    // element limit and never triggers an Overflow error. We compute b = a + len - 1
    // (where len = offset % 1000 + 1) so a <= b is guaranteed and the arithmetic is
    // overflow-safe because len <= 1000 regardless of a's magnitude.
    // InvariantCulture is required: the system locale may format negative integers
    // with U+2212 (mathematical minus) rather than ASCII '-', which the lexer rejects.
    [Property]
    public bool Range_LengthIsInclusiveDifferencePlusOne(int a, FsCheck.NonNegativeInt offset)
    {
        var len = (offset.Get % 1000) + 1; // len ∈ [1, 1000]
        var b = (long)a + len - 1;         // use long to avoid overflow on near-max a
        var aStr = a.ToString(CultureInfo.InvariantCulture);
        var bStr = b.ToString(CultureInfo.InvariantCulture);
        var result = Assert.IsType<VectorValue>(Evaluate($"[{aStr}..{bStr}]"));
        return result.Elements.Length == len;
    }

    // P3-007: matrix multiply (*) and elementwise operators (.* ./ .^ .+ .-)

    [Theory]
    [InlineData("[1,2; 3,4] * [5,6; 7,8]", "[19, 22; 43, 50]")]          // observable 1
    [InlineData("[1,2; 3,4] * [5,6,7; 8,9,10]", "[21, 24, 27; 47, 54, 61]")] // observable 4: 2×2·2×3
    [InlineData("[1,1; 1,1] * [1,0; 0,1]", "[1, 1; 1, 1]")]              // identity right
    [InlineData("[1,2; 3,4] * 2", "[2, 4; 6, 8]")]                        // matrix × scalar broadcast
    [InlineData("2 * [1,2; 3,4]", "[2, 4; 6, 8]")]                        // scalar × matrix broadcast
    public void Evaluate_MatrixMul_ReturnsExpected(string input, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

    [Theory]
    [InlineData("[1,2; 3,4] * [1,2,3]")]                                  // observable 5: matrix × vector
    [InlineData("[1,2; 3,4] * [1,2,3; 4,5,6; 7,8,9]")]                    // 2×2 * 3×3 inner-dim mismatch
    public void Evaluate_MatrixMulShapeMismatch_RaisesDimensionMismatch(string input) =>
        Assert.Equal(ErrorKind.DimensionMismatch,
            Assert.Throws<CalcError>(() => Evaluate(input)).Kind);

    [Theory]
    [InlineData("[1,2; 3,4] .* [5,6; 7,8]", "[5, 12; 21, 32]")]          // observable 2
    [InlineData("[1,2; 3,4] .+ [10,20; 30,40]", "[11, 22; 33, 44]")]     // elementwise add
    [InlineData("[1,2; 3,4] .- [1,1; 1,1]", "[0, 1; 2, 3]")]             // elementwise sub
    [InlineData("[2,4; 6,8] ./ [2,2; 2,2]", "[1.0, 2.0; 3.0, 4.0]")]    // div → float cells
    [InlineData("[1,2; 3,4] .^ 2", "[1, 4; 9, 16]")]                     // scalar broadcast .^ on matrix
    [InlineData("[1,2,3] .* [4,5,6]", "[4, 10, 18]")]                    // vector elementwise mul
    [InlineData("[1,2,3] .^ 2", "[1, 4, 9]")]                            // observable 3: vector .^
    [InlineData("[1,2,3] .+ [10,20,30]", "[11, 22, 33]")]                // vector .+
    [InlineData("[1, NaN, 3] .* [1,1,1]", "[1, NaN, 3]")]               // NaN per element
    public void Evaluate_Elementwise_ReturnsExpected(string input, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

    [Theory]
    [InlineData("[1,2; 3,4] .* [1,2,3; 4,5,6]")]                         // matrix shape mismatch
    [InlineData("[1,2] .* [1,2,3]")]                                      // vector length mismatch
    [InlineData("[1,2; 3,4] .* [1,2,3]")]                                 // matrix vs vector
    public void Evaluate_ElementwiseShapeMismatch_RaisesDimensionMismatch(string input) =>
        Assert.Equal(ErrorKind.DimensionMismatch,
            Assert.Throws<CalcError>(() => Evaluate(input)).Kind);

    [Fact]
    public void Evaluate_ElementwiseDivByZero_RaisesDivisionByZero() =>
        Assert.Equal(ErrorKind.DivisionByZero,
            Assert.Throws<CalcError>(() => Evaluate("[1,2] ./ [1,0]")).Kind);

    // Dotted operators (.* ./ .^ .+ .-) are defined on vectors and matrices only.
    // Applied to scalar-scalar operands they must raise CalcError(ErrorKind.Type),
    // not leak an internal InvalidOperationException.
    [Theory]
    [InlineData("2 .* 3")]      // dotted multiply on two integer scalars
    [InlineData("2 ./ 3")]      // dotted divide on two integer scalars
    [InlineData("2 .^ 3")]      // dotted power on two integer scalars
    [InlineData("2 .+ 3")]      // dotted add on two integer scalars
    [InlineData("2 .- 3")]      // dotted subtract on two integer scalars
    [InlineData("2.5 .* 3.5")]  // dotted multiply on two decimal scalars (decimal path)
    public void Evaluate_ElementwiseOnScalars_RaisesType(string input) =>
        Assert.Equal(ErrorKind.Type,
            Assert.Throws<CalcError>(() => Evaluate(input)).Kind);

    // P3-007: FsCheck property test — elementwise multiply of two equal-shape integer
    // matrices is commutative (A .* B == B .* A). Uses InvariantCulture so negative
    // integers serialise with ASCII '-', not the unicode minus U+2212.
    [Property]
    public bool MatrixElementwiseMul_IsCommutative(
        FsCheck.NonEmptyArray<int> row0, FsCheck.NonEmptyArray<int> row1)
    {
        // Build two 2×N matrices with integer elements
        var cols = Math.Max(1, Math.Min(row0.Get.Length, row1.Get.Length));
        var aElems = string.Join(",", row0.Get.Take(cols).Select(x => x.ToString(CultureInfo.InvariantCulture)));
        var bElems = string.Join(",", row1.Get.Take(cols).Select(x => x.ToString(CultureInfo.InvariantCulture)));
        var a = $"[{aElems}; {aElems}]";  // same rows to keep it simple
        var b = $"[{bElems}; {bElems}]";
        var ab = ValueFormatter.Format(Evaluate($"{a} .* {b}"));
        var ba = ValueFormatter.Format(Evaluate($"{b} .* {a}"));
        return ab == ba;
    }

    // P3-009: List comprehension evaluation tests

    [Theory]
    [InlineData("[x^2 for x in 1..5]", "[1, 4, 9, 16, 25]")]                     // behavior 1
    [InlineData("[x^2 for x in 1..10 if x % 2 == 0]", "[4, 16, 36, 64, 100]")]   // behavior 2
    [InlineData("[a + b for a in 1..3, for b in 1..a]", "[2, 3, 4, 4, 5, 6]")]   // behavior 4
    [InlineData("[x for x in 1..5 if x > 100]", "[]")]                            // behavior 5 (empty)
    [InlineData("[x for x in 5..1]", "[]")]                                        // empty source
    [InlineData("[x for x in 0..2..10]", "[0, 2, 4, 6, 8, 10]")]                  // step-range source
    [InlineData("[x*x for x in [2, 3, 4]]", "[4, 9, 16]")]                        // vector source
    [InlineData("[a for a in 1..2, for b in 1..2, for c in 1..1]", "[1, 1, 2, 2]")] // 3 clauses
    public void Eval_Comprehension_ProducesExpectedVector(string src, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(src)));

    [Fact]
    public void Eval_Comprehension_NonBooleanFilter_ThrowsType()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("[x for x in 1..5 if x]"));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    [Fact]
    public void Eval_Comprehension_NonVectorSource_ThrowsType()
    {
        var error = Assert.Throws<CalcError>(() => Evaluate("[x for x in 5]"));
        Assert.Equal(ErrorKind.Type, error.Kind);
    }

    [Fact]
    public void Eval_Comprehension_VectorSourceFiltered()
    {
        // behavior 7: filter from a vector variable (not a range)
        var result = EvaluateAll("let prices = [29.99, 85, 12.5]; [p for p in prices if p < 50]");
        Assert.Equal("[29.99, 12.5]", ValueFormatter.Format(result[^1]));
    }

    [Fact]
    public void Eval_Comprehension_LoopVarDoesNotLeak()
    {
        // behavior 3: outer x = 10 must be unchanged after the comprehension
        var values = EvaluateAll("let x = 10; [x^2 for x in 1..3]; x");
        Assert.Equal(10L, Assert.IsType<IntegerValue>(values[^1]).Value);
    }

    [Fact]
    public void Eval_Comprehension_ResultElementsAreIntegerValue()
    {
        // x^2 over an integer range produces IntegerValue elements
        var result = Assert.IsType<VectorValue>(Evaluate("[x^2 for x in 1..3]"));
        Assert.IsType<IntegerValue>(result.Elements[0]);
    }

    // P3-019: unit-aware comprehensions / filter / sortBy / map

    [Fact] // observable B4
    public void Eval_Comprehension_UnitPredicate_KeepsMatching() =>
        Assert.Equal("[350] K",
            ValueFormatter.Format(EvaluateLast("let r = [280 K, 350 K, 300 K]; [x for x in r if x > 320 K]")));

    [Fact] // unfiltered body re-attaches unit; result re-normalises
    public void Eval_Comprehension_UnitVectorNoFilter_PreservesUnit() =>
        Assert.Equal("[280, 350, 300] K",
            ValueFormatter.Format(EvaluateLast("let r = [280 K, 350 K, 300 K]; [x for x in r]")));

    [Theory] // observable B5 / spec §16
    [InlineData("let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]; filter (_ < 130 km/h) speeds", "[120, 85, 60] km/h")]
    [InlineData("let spd = [10 m/s, 20 m/s, 30 m/s]; filter (_ > 15 m/s) spd", "[20, 30] m/s")]
    public void Evaluate_FilterUnitPredicate_KeepsUnitBearing(string input, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(EvaluateLast(input)));

    [Fact] // observable B6 / spec §16
    public void Evaluate_SortByUnitKey_OrdersByUnitBearingKey() =>
        Assert.Equal("[85, 120, 60, 150, 200] km/h",
            ValueFormatter.Format(EvaluateLast(
                "let speeds = [120 km/h, 85 km/h, 200 km/h, 60 km/h, 150 km/h]; sortBy (x -> abs (x - 100 km/h)) speeds")));

    [Fact] // map body sees the unit and result re-collapses to a shared unit (P3-024)
    public void Evaluate_MapUnitVector_BodySeesUnit() =>
        Assert.Equal("[20, 40] m",
            ValueFormatter.Format(EvaluateLast("let v = [10 m, 20 m]; map (x -> x * 2) v")));

    [Fact]
    public void Evaluate_MapTemperatureConversion_CollapsesIdenticalOffsetUnit() =>
        Assert.Equal("[6.85, 21.85] degC",
            ValueFormatter.Format(EvaluateLast(
                "let readings_k = [280, 295] K; map (x -> toCelsius x) readings_k")));

    [Fact]
    public void Evaluate_MapDimensionlessVector_RemainsDimensionless() =>
        Assert.Equal("[2, 4]",
            ValueFormatter.Format(EvaluateLast("map (x -> x * 2) [1, 2]")));

    [Fact]
    public void Evaluate_MapCompatibleMixedUnits_UsesLiteralVectorNormalization() =>
        Assert.Equal("[1, 1] m",
            ValueFormatter.Format(EvaluateLast(
                "map (x -> if x == 1 then 1 m else 100 cm) [1, 2]")));

    [Fact] // empty filter result stays empty (unit preserved on the vector, displayed once per spec §"Vector Display")
    public void Evaluate_FilterEmptyResultUnitVector_ReturnsEmpty() =>
        Assert.Equal("[] m",
            ValueFormatter.Format(EvaluateLast("let v = [10 m, 20 m]; filter (_ > 99 m) v")));

    // P3-019 review #1: NaN elements in unit vectors must survive comprehension iteration
    // (regression guard: the NaN guard in ReattachElementUnit was removed so NaN receives
    // the shared unit before binding, consistent with BuiltinFunctions.ReattachVectorUnit;
    // NormalizeVectorUnits re-strips it to bare NaN when collapsing the result).

    [Fact] // NaN in leading position — primary regression for review finding #1
    public void Eval_Comprehension_UnitVectorLeadingNaN_PreservesUnit() =>
        Assert.Equal("[NaN, 5] m",
            ValueFormatter.Format(EvaluateLast("let v = [NaN m, 5 m]; [x for x in v]")));

    [Fact] // NaN in trailing position
    public void Eval_Comprehension_UnitVectorTrailingNaN_PreservesUnit() =>
        Assert.Equal("[5, NaN] m",
            ValueFormatter.Format(EvaluateLast("let v = [5 m, NaN m]; [x for x in v]")));

    [Fact] // NaN fails the unit predicate (IEEE), only unit-bearing element kept
    public void Eval_Comprehension_UnitPredicate_DropsNaN() =>
        Assert.Equal("[350] K",
            ValueFormatter.Format(EvaluateLast("let r = [NaN K, 350 K, 300 K]; [x for x in r if x > 320 K]")));

    // P3-017: vector construction-time unit normalisation

    [Theory]
    [InlineData("[5 m, 300 cm]", "[5, 3] m")]        // normalise to first element's unit
    [InlineData("[5 m, 10 m]", "[5, 10] m")]          // homogeneous, unit once
    [InlineData("[60 km/h, 85 km/h]", "[60, 85] km/h")]
    [InlineData("[1 m, 50 cm]", "[1, 0.5] m")]        // non-integral conversion stays "0.5"
    [InlineData("[1, 2, 3]", "[1, 2, 3]")]            // dimensionless unchanged
    [InlineData("[]", "[]")]                          // empty unchanged
    [InlineData("[5 m]", "[5] m")]                    // single-element
    public void Evaluate_VectorUnitNormalisation_DisplaysSharedUnit(string input, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
    }

    [Theory]
    [InlineData("[5 m, 3 kg]")]      // incompatible dimensions
    [InlineData("[1, 2 m]")]         // mixed dimensionless + unit
    [InlineData("[2 m, 3]")]         // unit then dimensionless
    [InlineData("[20 degC, 50 degF]")] // absolute temperature — offset units cannot be normalised
    public void Evaluate_IncompatibleVectorUnits_RaisesUnitMismatch(string input)
    {
        var error = Assert.Throws<CalcError>(() => Evaluate(input));
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    }

    [Fact]
    public void Evaluate_NormalisedVector_StoresSharedUnitAndDimensionlessElements()
    {
        var v = Assert.IsType<VectorValue>(Evaluate("[5 m, 300 cm]"));
        Assert.Equal("m", v.Unit!.Value.DisplayName);
        Assert.All(v.Elements, e => Assert.Null(e.Unit));
    }

    // P3-017: re-attach shared unit on indexing

    [Theory]
    [InlineData("[10 m/s, 20 m/s][1]", "20 m/s")]    // per-element form (behavior 4)
    [InlineData("[5 m, 300 cm][1]", "3 m")]           // normalised element re-attaches unit
    [InlineData("[1, 2, 3][0]", "1")]                 // dimensionless unchanged
    public void Evaluate_IndexingUnitVector_ReturnsUnitBearingElement(string input, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
    }

    [Fact]
    public void Evaluate_IndexingWholeVectorUnitForm_ReattachesUnit()
    {
        // Whole-vector form via let to avoid the m/s[1] precedence ambiguity.
        Assert.Equal("20 m/s", ValueFormatter.Format(EvaluateLast("let v = [10, 20] m/s; v[1]")));
    }

    // P3-017: NaN element propagation in unit-bearing vectors

    [Theory]
    [InlineData("[NaN m, 5 m]", "[NaN, 5] m")]   // NaN propagates; shared unit preserved
    [InlineData("[5 m, NaN m]", "[5, NaN] m")]   // NaN in non-leading position
    public void Evaluate_VectorWithNaNElement_PropagatesNaNAndSharedUnit(string input, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
    }

    // P3-018: unit-aware elementwise vector⊕vector

    [Theory]
    [InlineData("[10 m/s, 20 m/s] + [5 m/s, 5 m/s]", "[15, 25] m/s")]
    [InlineData("[10 m, 20 m] - [3 m, 3 m]", "[7, 17] m")]
    [InlineData("[1 km, 2 km] + [500 m, 500 m]", "[1.5, 2.5] km")]   // right pre-scaled to left
    public void Evaluate_UnitElementwise_CarriesUnit(string input, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
    }

    [Theory]
    [InlineData("[10 m, 20 m] + [5 s, 5 s]")]   // incompatible dimensions
    [InlineData("[10 m, 20 m] + [5, 5]")]        // unit vs dimensionless
    public void Evaluate_UnitElementwiseMismatch_RaisesUnitMismatch(string input)
    {
        var error = Interpreter.TryRun(input).Error;
        Assert.NotNull(error);
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    }

    // P3-018: unit-preserving scalar broadcast

    [Theory]
    [InlineData("[10 m, 20 m] * 2", "[20, 40] m")]
    [InlineData("2 * [10 m, 20 m]", "[20, 40] m")]
    [InlineData("[10 m, 20 m] / 2", "[5.0, 10.0] m")]
    public void Evaluate_UnitBroadcast_PreservesUnit(string input, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
    }

    // P3-018: cross-scale scalar broadcast (finding #1 — must pre-scale the scalar)

    [Theory]
    [InlineData("[10 m, 20 m] + 5 cm", "[10.05, 20.05] m")]  // scalar pre-scaled 0.05 m
    [InlineData("[10 m, 20 m] - 50 cm", "[9.5, 19.5] m")]     // 50 cm → 0.5 m, then subtract
    [InlineData("50 cm + [10 m, 20 m]", "[10.5, 20.5] m")]    // scalar on left, vector unit wins
    [InlineData("[1 m] + 100 cm", "[2] m")]              // integer-clean result stays integer
    public void Evaluate_UnitBroadcast_CrossScale_PreScalesScalar(string input, string expected)
    {
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));
    }

    [Fact]
    public void Evaluate_UnitVectorPlusBareScalar_RaisesUnitMismatch()
    {
        // "[10 m, 20 m] + 5" → ErrorKind.UnitMismatch (unit vs dimensionless)
        var error = Interpreter.TryRun("[10 m, 20 m] + 5").Error;
        Assert.NotNull(error);
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    }

    // P3-022: unit-aware dotted elementwise vector⊕vector (mirrors P3-018's non-dotted tests)

    [Theory]
    [InlineData("[1 m, 2 m] .+ [3 m, 4 m]", "[4, 6] m")]            // behavior 1 (observable)
    [InlineData("[1 m, 2 m] .- [3 m, 4 m]", "[-2, -2] m")]          // behavior 2
    [InlineData("[1 kg, 2 kg] .* [3, 4]", "[3, 8] kg")]             // behavior 3 (unit x dimensionless)
    [InlineData("[6 m, 8 m] ./ [2 s, 2 s]", "[3.0, 4.0] m/s")]      // ./ combines units (m/s)
    [InlineData("[1 km, 2 km] .+ [500 m, 500 m]", "[1.5, 2.5] km")] // right pre-scaled to left
    [InlineData("[NaN m, 5 m] .+ [1 m, 2 m]", "[NaN, 7] m")]        // behavior 5 (NaN + unit)
    [InlineData("[1000 m, 2000 m] ./ [1 km, 1 km]", "[1.0, 2.0]")]  // division remains float-promoted after the m/km scale fix-up
    [InlineData("[NaN km, 2 km] ./ [1 m, 1 m]", "[NaN, 2000.0]")]   // full cancel + NaN-skip guard: NaN preserved, division remains float
    public void Evaluate_UnitDottedElementwise_CarriesUnit(string input, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

    [Theory]
    [InlineData("[1 m, 2 m] .+ [3 s, 4 s]")]   // behavior 4: dimension mismatch (m vs s)
    [InlineData("[1 m, 2 m] .- [3, 4]")]        // unit vs dimensionless
    public void Evaluate_UnitDottedElementwiseMismatch_RaisesUnitMismatch(string input)
    {
        var error = Interpreter.TryRun(input).Error;
        Assert.NotNull(error);
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    }

    // Regression guard: dimensionless dotted elementwise must be byte-identical to today
    // (CombineAdditive/CombineMultiplicative(null, null) => (null, 1m), no unit attached).
    [Theory]
    [InlineData("[1,2,3] .+ [10,20,30]", "[11, 22, 33]")]
    [InlineData("[1,2,3] .* [4,5,6]", "[4, 10, 18]")]
    [InlineData("[1, NaN, 3] .* [1,1,1]", "[1, NaN, 3]")]
    public void Evaluate_DimensionlessDottedElementwise_Unchanged(string input, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

    // P3-022 Step 3: unit-preserving/-checking scalar broadcast for dotted operators
    // (consistency completion -- closes the analogous gap in BroadcastVectorScalar so the
    // dotted broadcast path matches EvaluateVectorBinary's non-dotted broadcast exactly).
    [Theory]
    [InlineData("[1 kg, 2 kg] .* 3", "[3, 6] kg")]
    [InlineData("[10 m, 20 m] .+ 5 m", "[15, 25] m")]
    public void Evaluate_UnitDottedBroadcast_PreservesUnit(string input, string expected) =>
        Assert.Equal(expected, ValueFormatter.Format(Evaluate(input)));

    [Fact]
    public void Evaluate_UnitDottedBroadcastBareScalar_RaisesUnitMismatch()
    {
        var error = Interpreter.TryRun("[10 m, 20 m] .+ 5").Error;
        Assert.NotNull(error);
        Assert.Equal(ErrorKind.UnitMismatch, error.Kind);
    }

    // --- P4-001: load statement ---

    [Fact]
    public void EvaluateLoad_NoResolver_RaisesUnsupportedFormat()
    {
        // A Session without an import resolver should raise UnsupportedFormat when
        // evaluating a load statement, not crash with an exception.
        var session = new Session();
        var result = session.Evaluate("load \"sensor.csv\"");
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.UnsupportedFormat, result.Error!.Kind);
    }

    // --- P4-011: CancellationToken threading ---

    [Fact]
    public void Evaluate_WithAlreadyCanceledToken_ThrowsOperationCanceled()
    {
        using var cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();
        var units = new Calc.Core.Units.UnitRegistry();
        var evaluator = new Evaluator(units, null, null, cts.Token);
        var tokens = new Lexer("1 + 1").Tokenize();
        var program = new Parser(tokens).ParseProgram();
        Assert.Throws<System.OperationCanceledException>(() => evaluator.EvaluateProgram(program));
    }

    [Fact]
    public void Evaluate_FastExpression_NotCanceled_Succeeds()
    {
        var units = new Calc.Core.Units.UnitRegistry();
        var evaluator = new Evaluator(units, null, null, System.Threading.CancellationToken.None);
        var tokens = new Lexer("2 + 2").Tokenize();
        var program = new Parser(tokens).ParseProgram();
        var values = evaluator.EvaluateProgram(program);
        Assert.Single(values);
        Assert.Equal(4L, Assert.IsType<IntegerValue>(values[0]).Value);
    }

    [Fact]
    public void EvalRange_LongRange_WithCanceledToken_ObservesCancellation()
    {
        using var cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();
        var units = new Calc.Core.Units.UnitRegistry();
        var evaluator = new Evaluator(units, null, null, cts.Token);
        var tokens = new Lexer("[1..1000000]").Tokenize();
        var program = new Parser(tokens).ParseProgram();
        Assert.Throws<System.OperationCanceledException>(() => evaluator.EvaluateProgram(program));
    }

    // --- P5-007: comparison of incompatible units (behavior 5) ---

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Compare_IncompatibleUnits_RaisesUnitMismatch_DefaultAndStrict(bool strict)
    {
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Strict = strict });
        var r = s.Evaluate("5 m < 3 s");
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.UnitMismatch, r.Error!.Kind);
    }

    // --- P5-007: underflow warning in strict mode (behavior 6) ---

    [Fact]
    public void Multiply_StrictUnderflowToZero_EmitsWarning_AndReturnsZero()
    {
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Strict = true });
        var r = s.Evaluate("1e-28 * 1e-28");
        Assert.Null(r.Error);
        Assert.Equal("0", r.Output);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "underflow");
    }

    [Fact]
    public void Multiply_NonStrictUnderflow_NoWarning()
    {
        var r = new Session().Evaluate("1e-28 * 1e-28");
        Assert.Null(r.Error);
        Assert.DoesNotContain(r.SafeWarnings, w => w.Kind == "underflow");
    }

    [Fact]
    public void Multiply_StrictByZeroOperand_NoUnderflowWarning()
    {
        // 0 * 5 in strict mode — one operand is zero, so it's legitimate zero, NOT underflow.
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Strict = true });
        var r = s.Evaluate("0 * 5");
        Assert.Null(r.Error);
        Assert.DoesNotContain(r.SafeWarnings, w => w.Kind == "underflow");
    }

    [Fact]
    public void Divide_StrictUnderflowToZero_EmitsWarning()
    {
        // 1e-28 / 1e28 = 1e-56, far beyond decimal scale 28 → rounds to 0; strict mode emits underflow.
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Strict = true });
        var r = s.Evaluate("1e-28 / 1e28");
        Assert.Null(r.Error);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "underflow");
    }

    [Fact]
    public void Divide_NonStrictUnderflow_NoWarning()
    {
        // Same computation in non-strict mode → no underflow warning.
        var r = new Session().Evaluate("1e-28 / 1e28");
        Assert.Null(r.Error);
        Assert.DoesNotContain(r.SafeWarnings, w => w.Kind == "underflow");
    }

    [Fact]
    public void Power_StrictUnderflowToZero_EmitsWarning()
    {
        // 1e-15 ^ 2 = 1e-30, scale 30 > decimal max scale 28 → rounds to 0; strict mode emits underflow.
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Strict = true });
        var r = s.Evaluate("1e-15 ^ 2");
        Assert.Null(r.Error);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "underflow");
    }

    [Fact]
    public void Power_NonStrictUnderflow_NoWarning()
    {
        // Same computation in non-strict mode → no underflow warning.
        var r = new Session().Evaluate("1e-15 ^ 2");
        Assert.Null(r.Error);
        Assert.DoesNotContain(r.SafeWarnings, w => w.Kind == "underflow");
    }

    // --- P5-007: Power operator negative-base fractional-exponent complex promotion gate ---

    [Fact]
    public void Power_DefaultMode_NegBaseFracExp_PromotesToComplex()
    {
        // Default mode (complex on, strict off): (-1)^0.5 → 0+1i.
        var r = new Session().Evaluate("(-1) ^ 0.5");
        Assert.Null(r.Error);
        Assert.Contains("i", r.Output);
    }

    [Fact]
    public void Power_ComplexOff_NegBaseFracExp_RaisesDomain()
    {
        // spec §1500: --complex off → (-1) ^ 0.5 is Error[domain].
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Complex = false });
        var r = s.Evaluate("(-1) ^ 0.5");
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
        Assert.Contains("requires complex mode", r.Error!.Message);
    }

    [Fact]
    public void Power_StrictMode_NegBaseFracExp_RaisesDomain()
    {
        // spec §1500: --strict → no implicit complex promotion → (-1) ^ 0.5 is Error[domain].
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Strict = true });
        var r = s.Evaluate("(-1) ^ 0.5");
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
    }

    [Fact]
    public void Power_BothComplexOffAndStrict_NegBaseFracExp_RaisesDomain()
    {
        // Both flags: domain error.
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Complex = false, Strict = true });
        var r = s.Evaluate("(-1) ^ 0.5");
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Domain, r.Error!.Kind);
    }

    [Fact]
    public void Power_ComplexOff_PositiveBaseFracExp_StillComputes()
    {
        // --complex off does NOT gate positive-base fractional exponent: 4^0.5 → 2.
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Complex = false });
        var r = s.Evaluate("4 ^ 0.5");
        Assert.Null(r.Error);
        Assert.Equal("2", r.Output);
    }

    [Fact]
    public void Power_ComplexOff_IntegerExpNegBase_StillComputes()
    {
        // Integer exponent path never hits ComplexPow: (-2) ^ 2 → 4 even with --complex off.
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Complex = false });
        var r = s.Evaluate("(-2) ^ 2");
        Assert.Null(r.Error);
        Assert.Equal("4", r.Output);
    }

    // --- P5-007: WithComplexStrict threading ---

    [Fact]
    public void WithComplexStrict_PreservesAngleMode()
    {
        // sin(90) in degrees mode with strict on (dimensionless arg is allowed) must still return 1.
        var e = new Evaluator(new Calc.Core.Units.UnitRegistry())
            .WithAngleMode(AngleMode.Degrees)
            .WithComplexStrict(complex: true, strict: true);
        var tokens = new Lexer("sin(90)").Tokenize();
        var program = new Parser(tokens).ParseProgram();
        var (vals, _, _) = e.EvaluateProgramWithWarnings(program, Calc.Core.Evaluation.Environment.Empty);
        Assert.Equal("1", Calc.Core.Evaluation.ValueFormatter.Format(vals[0], 12, NotationMode.Auto));
    }

    [Fact]
    public void WithComplexStrict_Default_ComplexOnStrictOff()
    {
        // Default evaluator: complex on, strict off → sqrt(-1) promotes to complex.
        var e = new Evaluator();
        var tokens = new Lexer("sqrt(-1)").Tokenize();
        var program = new Parser(tokens).ParseProgram();
        var (vals, _, _) = e.EvaluateProgramWithWarnings(program, Calc.Core.Evaluation.Environment.Empty);
        var c = Assert.IsType<ComplexValue>(vals[0]);
        Assert.Equal(0m, c.Real);
        Assert.Equal(1m, c.Imaginary);
    }

    // --- P5-011: performance warnings — collection size threshold ---

    [Theory]
    [InlineData("zeros(20000)")]
    [InlineData("ones(10001)")]
    [InlineData("1..20000")]
    [InlineData("[i for i in 1..15000]")]
    public void Eval_LargeVector_EmitsPerformanceWarning(string src)
    {
        var r = new Session().Evaluate(src);
        Assert.Null(r.Error);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "performance" && w.Message.Contains("over 10000"));
    }

    [Fact]
    public void Eval_LargeVector_WarningTextMatchesObservable()
    {
        var r = new Session().Evaluate("zeros(20000)");
        Assert.Null(r.Error);
        var w = Assert.Single(r.SafeWarnings, w => w.Kind == "performance");
        Assert.Equal("vector has 20000 elements (over 10000); operations may be slow", w.Message);
    }

    [Theory]
    [InlineData("zeros(10000)")]
    [InlineData("zeros(5000)")]
    [InlineData("[1,2,3]")]
    public void Eval_BelowThreshold_NoPerformanceWarning(string src)
    {
        var r = new Session().Evaluate(src);
        Assert.Null(r.Error);
        Assert.DoesNotContain(r.SafeWarnings, w => w.Kind == "performance");
    }

    [Fact]
    public void Eval_Exactly10001_Warns()
    {
        var r = new Session().Evaluate("zeros(10001)");
        Assert.Null(r.Error);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "performance");
    }

    [Fact]
    public void Eval_Exactly10000_NoWarn()
    {
        var r = new Session().Evaluate("zeros(10000)");
        Assert.Null(r.Error);
        Assert.DoesNotContain(r.SafeWarnings, w => w.Kind == "performance");
    }

    [Fact]
    public void Eval_LargeMatrix_EmitsPerformanceWarning()
    {
        // identity(120) = 120×120 = 14400 elements — over 10000
        var r = new Session().Evaluate("identity(120)");
        Assert.Null(r.Error);
        var w = Assert.Single(r.SafeWarnings, w => w.Kind == "performance");
        Assert.Contains("matrix has 120×120 elements (over 10000)", w.Message);
    }

    [Fact]
    public void Eval_SameLargeVectorTwice_WarnsOnce()
    {
        // Same expression evaluated in a single top-level call → dedup → one warning
        var r = new Session().Evaluate("sum(zeros(20000)) + sum(zeros(20000))");
        Assert.Null(r.Error);
        var perfWarnings = r.SafeWarnings.Where(w => w.Kind == "performance").ToList();
        Assert.Single(perfWarnings);
    }

    [Fact]
    public void Eval_SecondEvalWithDifferentSize_ProducesItsOwnWarning()
    {
        // Each top-level Evaluate() resets the dedup set, so a second evaluation with a
        // different size produces its own warning independent of the first.
        var s = new Session();
        s.Evaluate("zeros(20000)"); // first evaluation (separate top-level call)
        var r = s.Evaluate("zeros(30000)"); // second evaluation → its own perf warning
        Assert.Null(r.Error);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "performance" && w.Message.Contains("30000"));
    }

    [Fact]
    public void Eval_TwoDifferentLargeSizesInOneEvaluation_WarnsTwice()
    {
        // Two distinct large sizes in a single top-level evaluation produce two distinct
        // messages → dedup set keeps both → two performance warnings.
        var r = new Session().Evaluate("zeros(20000)\nzeros(30000)");
        Assert.Null(r.Error);
        var perfWarnings = r.SafeWarnings.Where(w => w.Kind == "performance").ToList();
        Assert.Equal(2, perfWarnings.Count);
        Assert.Contains(perfWarnings, w => w.Message.Contains("20000"));
        Assert.Contains(perfWarnings, w => w.Message.Contains("30000"));
    }

    [Fact]
    public void Eval_SumOfLargeVector_StillComputesResult()
    {
        var r = new Session().Evaluate("sum(zeros(20000))");
        Assert.Null(r.Error);
        Assert.Equal("0", r.Output);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "performance");
    }

    // --- P5-011: performance warnings — recursion depth threshold ---

    [Fact]
    public void Eval_DeepCallChain_Over500_EmitsStackWarningOnce()
    {
        // Exercise the boundary without relying on the xUnit worker thread's much
        // smaller platform stack. The 1000-level hard-limit tests use a dedicated
        // large-stack thread in RecursionLimitTests.
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("let f0 x = x");
        for (int i = 1; i <= 510; i++)
            sb.AppendLine($"let f{i} x = f{i - 1} x");
        sb.Append("f510 0");

        var s = new Session();
        var r = RecursionLimitTests.RunWithLargeStack(() => s.Evaluate(sb.ToString()));
        Assert.Null(r.Error);
        var stackWarnings = r.SafeWarnings.Where(w => w.Kind == "performance" && w.Message.Contains("500 levels")).ToList();
        Assert.Single(stackWarnings);
    }

    [Fact]
    public void Eval_ShallowCallChain_Under500_NoStackWarning()
    {
        // 100-deep chain — should not trigger the 500-level threshold
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("let f0 x = x");
        for (int i = 1; i <= 100; i++)
            sb.AppendLine($"let f{i} x = f{i - 1} x");
        sb.Append("f100 0");

        var r = new Session().Evaluate(sb.ToString());
        Assert.Null(r.Error);
        Assert.DoesNotContain(r.SafeWarnings, w => w.Kind == "performance" && w.Message.Contains("levels"));
    }

    [Fact]
    public void Eval_DeepChain_StillReturnsResult()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("let f0 x = x");
        for (int i = 1; i <= 550; i++)
            sb.AppendLine($"let f{i} x = f{i - 1} x");
        sb.Append("f550 42");

        var r = RecursionLimitTests.RunWithLargeStack(() => new Session().Evaluate(sb.ToString()));
        Assert.Null(r.Error);
        Assert.Equal("42", r.Output);
        Assert.Contains(r.SafeWarnings, w => w.Kind == "performance" && w.Message.Contains("500 levels"));
    }

    [Fact]
    public void Eval_DepthCounterResetsAcrossEvaluations()
    {
        // A separate, later shallow evaluation should produce no stack warning
        var s = new Session();
        // First eval: deep chain
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("let f0 x = x");
        for (int i = 1; i <= 550; i++)
            sb.AppendLine($"let f{i} x = f{i - 1} x");
        sb.Append("f550 0");
        var r1 = RecursionLimitTests.RunWithLargeStack(() => s.Evaluate(sb.ToString()));
        Assert.Contains(r1.SafeWarnings, w => w.Kind == "performance" && w.Message.Contains("500 levels"));

        // Second eval: shallow — counter was reset → no stack warning
        var r2 = s.Evaluate("f100 0");
        Assert.Null(r2.Error);
        Assert.DoesNotContain(r2.SafeWarnings, w => w.Kind == "performance" && w.Message.Contains("levels"));
    }
}
