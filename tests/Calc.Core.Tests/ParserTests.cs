using Calc.Core;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Lexing;
using Calc.Core.Parsing;
using Calc.Core.Units;

namespace Calc.Core.Tests;

public class ParserTests
{
    [Fact]
    public void Parse_Addition_LeftLeaning()
    {
        var bin = Assert.IsType<BinaryOp>(Parse("2 + 3"));

        Assert.Equal(BinaryOperator.Add, bin.Op);
        AssertInteger(2, bin.Left);
        AssertInteger(3, bin.Right);
    }

    [Fact]
    public void Parse_PrecedenceMulOverAdd()
    {
        // "2 + 3 * 4" => 2 Add (3 Mul 4)
        var bin = Assert.IsType<BinaryOp>(Parse("2 + 3 * 4"));

        Assert.Equal(BinaryOperator.Add, bin.Op);
        AssertInteger(2, bin.Left);

        var right = Assert.IsType<BinaryOp>(bin.Right);
        Assert.Equal(BinaryOperator.Mul, right.Op);
        AssertInteger(3, right.Left);
        AssertInteger(4, right.Right);
    }

    [Fact]
    public void Parse_Parens_OverridePrecedence()
    {
        // "(2 + 3) * 4" => (2 Add 3) Mul 4
        var bin = Assert.IsType<BinaryOp>(Parse("(2 + 3) * 4"));

        Assert.Equal(BinaryOperator.Mul, bin.Op);
        AssertInteger(4, bin.Right);

        var left = Assert.IsType<BinaryOp>(bin.Left);
        Assert.Equal(BinaryOperator.Add, left.Op);
        AssertInteger(2, left.Left);
        AssertInteger(3, left.Right);
    }

    [Fact]
    public void Parse_SubtractionLeftAssociative()
    {
        // "10 - 2 - 3" => (10 Sub 2) Sub 3
        var bin = Assert.IsType<BinaryOp>(Parse("10 - 2 - 3"));

        Assert.Equal(BinaryOperator.Sub, bin.Op);
        AssertInteger(3, bin.Right);

        var left = Assert.IsType<BinaryOp>(bin.Left);
        Assert.Equal(BinaryOperator.Sub, left.Op);
        AssertInteger(10, left.Left);
        AssertInteger(2, left.Right);
    }

    [Fact]
    public void Parse_DivisionLeftAssociative()
    {
        // "20 / 5 / 2" => (20 Div 5) Div 2
        var bin = Assert.IsType<BinaryOp>(Parse("20 / 5 / 2"));

        Assert.Equal(BinaryOperator.Div, bin.Op);
        AssertInteger(2, bin.Right);

        var left = Assert.IsType<BinaryOp>(bin.Left);
        Assert.Equal(BinaryOperator.Div, left.Op);
        AssertInteger(20, left.Left);
        AssertInteger(5, left.Right);
    }

    [Fact]
    public void Parse_BinaryOp_CapturesOperatorSpan()
    {
        // The operator span anchors operator-level errors (e.g. division by zero);
        // it must be the operator's column, not the start of the expression.
        var bin = Assert.IsType<BinaryOp>(Parse("5 / 0"));

        Assert.Equal(3, bin.OperatorSpan.Column); // the '/' at col 3
    }

    [Fact]
    public void Parse_UnterminatedExpression_ThrowsParse()
    {
        var error = Assert.Throws<CalcError>(() => Parse("2 +"));

        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Equal(4, error.Span.Column); // end-of-input, just past the '+'
    }

    [Fact]
    public void Parse_UnbalancedParen_ThrowsParse()
    {
        var error = Assert.Throws<CalcError>(() => Parse("(2 + 3"));

        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void Parse_TwoAdjacentIntegerAtoms_ThrowsParse()
    {
        // "2 3" — two numbers adjacent with no operator — is a parse error because
        // application only activates when the callee is an Identifier. A number
        // cannot be in function position, so "3" is an unexpected trailing token.
        // This preserves "10 - 2 - 3" as subtraction (not application).
        var error = Assert.Throws<CalcError>(() => Parse("2 3"));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void Parse_Power_RightAssociative()
    {
        // "2 ^ 3 ^ 2" => 2 Pow (3 Pow 2)
        var bin = Assert.IsType<BinaryOp>(Parse("2 ^ 3 ^ 2"));
        Assert.Equal(BinaryOperator.Pow, bin.Op);
        AssertInteger(2, bin.Left);
        var right = Assert.IsType<BinaryOp>(bin.Right);
        Assert.Equal(BinaryOperator.Pow, right.Op);
        AssertInteger(3, right.Left);
        AssertInteger(2, right.Right);
    }

    [Fact]
    public void Parse_UnaryMinus_BindsLooserThanPower()
    {
        // "-2^2" => Negate(2 Pow 2)
        var un = Assert.IsType<UnaryOp>(Parse("-2^2"));
        Assert.Equal(UnaryOperator.Negate, un.Op);
        var pow = Assert.IsType<BinaryOp>(un.Operand);
        Assert.Equal(BinaryOperator.Pow, pow.Op);
    }

    [Fact]
    public void Parse_ParenNegateThenPower_NegatesFirst()
    {
        // "(-2)^2" => (Negate 2) Pow 2
        var bin = Assert.IsType<BinaryOp>(Parse("(-2)^2"));
        Assert.Equal(BinaryOperator.Pow, bin.Op);
        Assert.IsType<UnaryOp>(bin.Left);
    }

    [Fact]
    public void Parse_Modulo_SharesMultiplicativeLevelLeftAssoc()
    {
        // "2 * 3 % 4" => (2 Mul 3) Mod 4
        var bin = Assert.IsType<BinaryOp>(Parse("2 * 3 % 4"));
        Assert.Equal(BinaryOperator.Mod, bin.Op);
        var left = Assert.IsType<BinaryOp>(bin.Left);
        Assert.Equal(BinaryOperator.Mul, left.Op);
    }

    [Fact]
    public void Parse_DoubleUnaryMinus_Nests()
    {
        // "--2" => Negate(Negate 2)
        var outer = Assert.IsType<UnaryOp>(Parse("--2"));
        var inner = Assert.IsType<UnaryOp>(outer.Operand);
        AssertInteger(2, inner.Operand);
    }

    [Fact]
    public void Parse_UnaryMinus_CapturesOperatorSpan()
    {
        var un = Assert.IsType<UnaryOp>(Parse("-2"));
        Assert.Equal(1, un.OperatorSpan.Column);
    }

    private static Calc.Core.Ast.Program ParseProgram(string source)
    {
        var tokens = new Lexer(source).Tokenize();
        return new Parser(tokens).ParseProgram();
    }

    private static Expr Parse(string source)
    {
        var program = ParseProgram(source);
        return Assert.Single(program.Statements); // existing single-expr tests still pass
    }

    [Fact]
    public void ParseProgram_ThreeStatements_ProducesThreeInOrder()
    {
        var program = ParseProgram("1 + 1; 2 + 2; 3 + 3");
        Assert.Equal(3, program.Statements.Length);
    }

    [Fact]
    public void ParseProgram_TrailingSemicolon_IgnoresEmptyStatement()
    {
        var program = ParseProgram("2+2;");
        Assert.Single(program.Statements);
    }

    [Fact]
    public void ParseProgram_RedundantSeparators_AreCollapsed()
    {
        var program = ParseProgram(";;2+2;;");
        Assert.Single(program.Statements);
    }

    [Fact]
    public void ParseProgram_NewlineSeparated_ProducesTwo()
    {
        var program = ParseProgram("2+2\n3+3");
        Assert.Equal(2, program.Statements.Length);
    }

    [Fact]
    public void ParseProgram_CommentOnly_ProducesNoStatements()
    {
        var program = ParseProgram("# nothing here");
        Assert.Empty(program.Statements);
    }

    [Fact]
    public void ParseProgram_Empty_ProducesNoStatements()
    {
        var program = ParseProgram("");
        Assert.Empty(program.Statements);
    }

    [Fact]
    public void ParseProgram_MalformedStatement_StillThrows()
    {
        // A genuinely malformed statement (trailing operator, no RHS) must still throw.
        // See Parse_TwoAdjacentIntegerAtoms_ThrowsParse for the adjacent-atoms guard.
        // "2 +" is the regression guard for statement-level parse errors.
        var error = Assert.Throws<CalcError>(() => ParseProgram("2 +"));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void ParseStatement_Let_ProducesLetBinding()
    {
        var program = ParseProgram("let x = 5");
        var let = Assert.IsType<LetBinding>(Assert.Single(program.Statements));
        Assert.Equal("x", let.Name);
        var lit = Assert.IsType<NumberLiteral>(let.Value);
        Assert.Equal(5m, lit.Value);
    }

    [Fact]
    public void ParseStatement_LetWithExpressionRhs_ParsesFullExpr()
    {
        var program = ParseProgram("let y = 2 + 3 * 4");
        var let = Assert.IsType<LetBinding>(Assert.Single(program.Statements));
        Assert.IsType<BinaryOp>(let.Value); // RHS is a full expression
    }

    [Fact]
    public void ParseStatement_LetNegativeRhs_IsUnaryNotSubtraction()
    {
        // "let x = -5" is LetBinding(x, Negate(5)), not subtraction
        var program = ParseProgram("let x = -5");
        var let = Assert.IsType<LetBinding>(Assert.Single(program.Statements));
        Assert.IsType<UnaryOp>(let.Value);
    }

    [Fact]
    public void ParsePrefix_Identifier_ProducesIdentifierNode()
    {
        var program = ParseProgram("x");
        var id = Assert.IsType<Identifier>(Assert.Single(program.Statements));
        Assert.Equal("x", id.Name);
    }

    [Fact]
    public void ParseStatement_LetMissingName_ThrowsParse()
    {
        var error = Assert.Throws<CalcError>(() => ParseProgram("let = 5"));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void ParseStatement_LetMissingEquals_ThrowsParse()
    {
        var error = Assert.Throws<CalcError>(() => ParseProgram("let x 5"));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void ParseProgram_LetThenExpression_ProducesTwoStatements()
    {
        var program = ParseProgram("let x = 5; x ^ 2");
        Assert.Equal(2, program.Statements.Length);
        Assert.IsType<LetBinding>(program.Statements[0]);
    }

    // P1-006: boolean literals and if/then/else

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void Parse_BooleanLiteral_ProducesBooleanLiteralNode(string src, bool expected)
    {
        var lit = Assert.IsType<BooleanLiteral>(Parse(src));
        Assert.Equal(expected, lit.Value);
    }

    [Fact]
    public void Parse_IfThenElse_ProducesIfExprNode()
    {
        var ife = Assert.IsType<IfExpr>(Parse("if true then 1 else 2"));
        Assert.IsType<BooleanLiteral>(ife.Condition);
        AssertInteger(1, ife.Then);
        AssertInteger(2, ife.Else);
    }

    [Fact]
    public void Parse_ElseBranch_SwallowsArithmetic()
    {
        // "if false then 10 else 20 * 2" => else-branch is (20 Mul 2), not just 20.
        var ife = Assert.IsType<IfExpr>(Parse("if false then 10 else 20 * 2"));
        var mul = Assert.IsType<BinaryOp>(ife.Else);
        Assert.Equal(BinaryOperator.Mul, mul.Op);
    }

    [Fact]
    public void Parse_ElseIfChain_NestsInElseBranch()
    {
        // "if false then 1 else if true then 2 else 3" => IfExpr(_, _, IfExpr(...))
        var outer = Assert.IsType<IfExpr>(Parse("if false then 1 else if true then 2 else 3"));
        var inner = Assert.IsType<IfExpr>(outer.Else);
        AssertInteger(2, inner.Then);
        AssertInteger(3, inner.Else);
    }

    [Fact]
    public void Parse_IfMissingElse_ThrowsParse()
    {
        var error = Assert.Throws<CalcError>(() => Parse("if true then 1"));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void Parse_IfMissingThen_ThrowsParse()
    {
        var error = Assert.Throws<CalcError>(() => Parse("if true 1 else 2"));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    // --- P1-029: if/then/else newline tolerance (spec §16 multi-line form) ---

    [Fact]
    public void Parse_IfThenElse_NewlineBeforeElse_ParsesSameAsSingleLine()
    {
        var ife = Assert.IsType<IfExpr>(Parse("if true then 1\nelse 2"));
        AssertInteger(1, ife.Then);
        AssertInteger(2, ife.Else);
    }

    [Fact]
    public void Parse_IfMissingElse_StillThrowsParse_WithNewlineTolerance()
    {
        // Regression: newline-skipping must not turn a genuinely missing 'else' into silence.
        var error = Assert.Throws<CalcError>(() => Parse("if true then 1"));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void Parse_IfThenNewlineThenExpr_StillRequiresElse()
    {
        var error = Assert.Throws<CalcError>(() => ParseProgram("if true then 1\n2"));
        Assert.Contains("expected 'else'", error.Message);
    }

    // P1-009: function application tests

    [Fact]
    public void Parse_SpaceApplication_ProducesFunctionApplication()
    {
        var app = Assert.IsType<FunctionApplication>(Parse("sqrt 49"));
        Assert.Equal("sqrt", Assert.IsType<Identifier>(app.Callee).Name);
        AssertInteger(49, app.Argument);
    }

    [Fact]
    public void Parse_ParenApplication_SameShapeAsSpace()
    {
        Assert.IsType<FunctionApplication>(Parse("sqrt(49)"));
        Assert.IsType<FunctionApplication>(Parse("sqrt (49)"));
    }

    [Fact]
    public void Parse_Application_BindsTighterThanMul()
    {
        // "sqrt 49 * 2" => (sqrt 49) Mul 2
        var bin = Assert.IsType<BinaryOp>(Parse("sqrt 49 * 2"));
        Assert.Equal(BinaryOperator.Mul, bin.Op);
        Assert.IsType<FunctionApplication>(bin.Left);
        AssertInteger(2, bin.Right);
    }

    [Fact]
    public void Parse_AbsNegativeArgument_ConsumesUnaryMinus()
    {
        // "abs -42" => App(abs, Negate(42)), not (abs) - (42)
        var app = Assert.IsType<FunctionApplication>(Parse("abs -42"));
        Assert.IsType<UnaryOp>(app.Argument);
    }

    [Fact]
    public void Parse_ConstantMinusNumber_IsSubtraction()
    {
        // "pi - 1" must be BinaryOp(pi, Sub, 1), NOT FunctionApplication(pi, Negate(1)).
        // Constants are not callable; a trailing "- N" is always subtraction for identifiers
        // that are not known builtin function names.
        var bin = Assert.IsType<BinaryOp>(Parse("pi - 1"));
        Assert.Equal(BinaryOperator.Sub, bin.Op);
        Assert.IsType<Identifier>(bin.Left);
        AssertInteger(1, bin.Right);
    }

    [Fact]
    public void Parse_IdentifierMinusIdentifier_IsSubtraction()
    {
        // "x - y" must parse as BinaryOp(x, Sub, y) — subtraction, not application.
        // A bare non-builtin identifier followed by '-' is always infix subtraction.
        var bin = Assert.IsType<BinaryOp>(Parse("x - y"));
        Assert.Equal(BinaryOperator.Sub, bin.Op);
        Assert.Equal("x", Assert.IsType<Identifier>(bin.Left).Name);
        Assert.Equal("y", Assert.IsType<Identifier>(bin.Right).Name);
    }

    // P1-007: comparison and equality operators

    [Theory]
    [InlineData("3 < 5", BinaryOperator.Lt)]
    [InlineData("5 <= 5", BinaryOperator.Le)]
    [InlineData("5 > 3", BinaryOperator.Gt)]
    [InlineData("5 >= 6", BinaryOperator.Ge)]
    [InlineData("2 == 2", BinaryOperator.Eq)]
    [InlineData("2 != 3", BinaryOperator.Ne)]
    public void Parse_RelationalOperator_ProducesBinaryOp(string src, BinaryOperator op)
    {
        var bin = Assert.IsType<BinaryOp>(Parse(src));
        Assert.Equal(op, bin.Op);
    }

    [Fact]
    public void Parse_Comparison_BindsLooserThanAddition()
    {
        // "1 + 2 < 4" => (1 + 2) < 4
        var bin = Assert.IsType<BinaryOp>(Parse("1 + 2 < 4"));
        Assert.Equal(BinaryOperator.Lt, bin.Op);
        var left = Assert.IsType<BinaryOp>(bin.Left);
        Assert.Equal(BinaryOperator.Add, left.Op);
    }

    [Fact]
    public void Parse_Equality_BindsLooserThanComparison()
    {
        // "2 < 3 == true" => (2 < 3) == true
        var bin = Assert.IsType<BinaryOp>(Parse("2 < 3 == true"));
        Assert.Equal(BinaryOperator.Eq, bin.Op);
        var left = Assert.IsType<BinaryOp>(bin.Left);
        Assert.Equal(BinaryOperator.Lt, left.Op);
        Assert.IsType<BooleanLiteral>(bin.Right);
    }

    [Fact]
    public void Parse_ChainedComparison_IsLeftAssociative()
    {
        // "1 < 2 < 3" => (1 < 2) < 3  (spec §1474 — produces a type error at eval time)
        var bin = Assert.IsType<BinaryOp>(Parse("1 < 2 < 3"));
        Assert.Equal(BinaryOperator.Lt, bin.Op);
        var left = Assert.IsType<BinaryOp>(bin.Left);
        Assert.Equal(BinaryOperator.Lt, left.Op);
        AssertInteger(3, bin.Right);
    }

    [Fact]
    public void Parse_ComparisonInsideIfCondition_ParsesAsCondition()
    {
        // "if 3 < 5 then 1 else 0" => condition is (3 < 5)
        var ife = Assert.IsType<IfExpr>(Parse("if 3 < 5 then 1 else 0"));
        var cond = Assert.IsType<BinaryOp>(ife.Condition);
        Assert.Equal(BinaryOperator.Lt, cond.Op);
    }

    // P1-018: function definitions and multi-argument application

    [Fact]
    public void ParseStatement_FunctionDef_ProducesFunctionDefinition()
    {
        var program = ParseProgram("let f x y = x + y");
        var def = Assert.IsType<FunctionDefinition>(Assert.Single(program.Statements));
        Assert.Equal("f", def.Name);
        Assert.Equal(new[] { "x", "y" }, def.Parameters);
        Assert.Empty(def.Body.Statements);
        Assert.IsType<BinaryOp>(def.Body.Return);
    }

    [Fact]
    public void ParseStatement_ZeroParamLet_StaysLetBinding()
    {
        // Regression: `let x = 5` is still a value binding, not a 0-arg function.
        var program = ParseProgram("let x = 5");
        Assert.IsType<LetBinding>(Assert.Single(program.Statements));
    }

    [Fact]
    public void ParseStatement_FunctionBodyWithLocalLet_SplitsLocalsAndReturn()
    {
        // `let f x = let y = x * 2; y + 1` → body has one local and a return expr;
        // the trailing `; f 5` is a *separate* top-level statement.
        var program = ParseProgram("let f x = let y = x * 2; y + 1; f 5");
        Assert.Equal(2, program.Statements.Length);
        var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
        var local = Assert.IsType<LetBinding>(Assert.Single(def.Body.Statements));
        Assert.Equal("y", local.Name);
        Assert.IsType<BinaryOp>(def.Body.Return);          // y + 1
        Assert.IsType<FunctionApplication>(program.Statements[1]); // f 5
    }

    [Fact]
    public void ParseStatement_FunctionDefWithConditionalBody_ParsesIfAsReturn()
    {
        var program = ParseProgram("let myabs x = if x < 0 then -x else x");
        var def = Assert.IsType<FunctionDefinition>(Assert.Single(program.Statements));
        Assert.IsType<IfExpr>(def.Body.Return);
    }

    [Fact]
    public void Parse_MultiArgCall_NestsLeftAssociative()
    {
        // `f 2 3` → App(App(f, 2), 3)
        var outer = Assert.IsType<FunctionApplication>(Parse("f 2 3"));
        AssertInteger(3, outer.Argument);
        var inner = Assert.IsType<FunctionApplication>(outer.Callee);
        Assert.Equal("f", Assert.IsType<Identifier>(inner.Callee).Name);
        AssertInteger(2, inner.Argument);
    }

    [Fact] // P1-028: bare-identifier args nest left-assoc instead of being swallowed
    public void Parse_BareIdentifierArgs_NestLeftAssociative()
    {
        // `f a b` → App(App(f, a), b) — not App(f, App(a, b))
        var outer = Assert.IsType<FunctionApplication>(Parse("f a b"));
        Assert.Equal("b", Assert.IsType<Identifier>(outer.Argument).Name);
        var inner = Assert.IsType<FunctionApplication>(outer.Callee);
        Assert.Equal("f", Assert.IsType<Identifier>(inner.Callee).Name);
        Assert.Equal("a", Assert.IsType<Identifier>(inner.Argument).Name);
    }

    [Theory] // P1-028: higher-order + linear-algebra bare-identifier collection args
    [InlineData("map addTax prices")]
    [InlineData("dot v1 v2")]
    [InlineData("cross v1 v2")]
    public void Parse_TwoBareIdentifierArgs_ProducesTwoArgApplication(string src)
    {
        var outer = Assert.IsType<FunctionApplication>(Parse(src));
        Assert.IsType<Identifier>(outer.Argument);                 // arg2: bare identifier
        var inner = Assert.IsType<FunctionApplication>(outer.Callee);
        Assert.IsType<Identifier>(inner.Argument);                 // arg1: bare identifier
        Assert.IsType<Identifier>(inner.Callee);                   // head
    }

    [Fact] // P1-028: nested application still requires parentheses
    public void Parse_NestedApplication_RequiresParens()
    {
        var outer = Assert.IsType<FunctionApplication>(Parse("f (g a) b"));
        Assert.Equal("b", Assert.IsType<Identifier>(outer.Argument).Name);
        var inner = Assert.IsType<FunctionApplication>(outer.Callee); // App(f, App(g,a))
        Assert.IsType<FunctionApplication>(inner.Argument);           // arg1 = (g a)
    }

    [Fact] // P1-028 behavior 5 shape: mixed literal + identifier args unchanged
    public void Parse_MixedLiteralIdentifierArgs_NestLeftAssociative()
    {
        var outer = Assert.IsType<FunctionApplication>(Parse("f 2 b"));
        Assert.Equal("b", Assert.IsType<Identifier>(outer.Argument).Name);
        var inner = Assert.IsType<FunctionApplication>(outer.Callee);
        AssertInteger(2, inner.Argument);
    }

    [Fact]
    public void Parse_NegativeArgumentInChain_ConsumesUnaryMinus()
    {
        // `quadratic 1 -2 1 3` → the second argument is Negate(2), not subtraction.
        var app = Assert.IsType<FunctionApplication>(Parse("quadratic 1 -2 1 3"));
        // Walk down: App(App(App(App(q,1),-2),1),3)
        var third = Assert.IsType<FunctionApplication>(app.Callee);   // …(…,1)
        var second = Assert.IsType<FunctionApplication>(third.Callee); // …(…,-2)
        Assert.IsType<UnaryOp>(second.Argument);
    }

    [Fact]
    public void Parse_IdentifierMinusNumber_IsSubtraction()
    {
        // `x - 3` must parse as BinaryOp(x, Sub, 3) — subtraction, not function application.
        // Only known builtins and in-chain FunctionApplication callees accept a leading '-'
        // as a negative argument. A bare non-builtin identifier followed by '-' is always
        // infix subtraction: `let x = 5; x - 3` must evaluate to 2.
        var bin = Assert.IsType<BinaryOp>(Parse("x - 3"));
        Assert.Equal(BinaryOperator.Sub, bin.Op);
        Assert.Equal("x", Assert.IsType<Identifier>(bin.Left).Name);
        AssertInteger(3, bin.Right);
    }

    [Fact]
    public void Parse_ParenSingleArgCall_ProducesApplication()
    {
        // `g(4)` → App(g, 4)
        var app = Assert.IsType<FunctionApplication>(Parse("g(4)"));
        Assert.Equal("g", Assert.IsType<Identifier>(app.Callee).Name);
        AssertInteger(4, app.Argument);
    }

    [Fact] // P1-030
    public void Parse_ParenMultiArgCall_NestsLikeJuxtaposition()
    {
        // f(2, 3) => App(App(f, 2), 3) — identical shape to `f 2 3`
        var outer = Assert.IsType<FunctionApplication>(Parse("f(2, 3)"));
        AssertInteger(3, outer.Argument);
        var inner = Assert.IsType<FunctionApplication>(outer.Callee);
        Assert.Equal("f", Assert.IsType<Identifier>(inner.Callee).Name);
        AssertInteger(2, inner.Argument);
    }

    [Theory] // P1-030: three+ args, nested calls, negative/expression args, unit args
    [InlineData("f(1, 2, 3)")]
    [InlineData("f(g(1, 2), 3)")]
    [InlineData("f(-2, 3)")]
    [InlineData("f(2 + 1, 3 * 4)")]
    [InlineData("f(2 m, 3 s)")]
    public void Parse_ParenMultiArgCall_Parses(string src) =>
        Assert.IsType<FunctionApplication>(Parse(src));

    [Fact] // P1-030: vector argument is one argument, not three (bracket-depth guard)
    public void Parse_ParenCallWithVectorArg_IsSingleArgument()
    {
        var app = Assert.IsType<FunctionApplication>(Parse("f([1, 2, 3])"));
        Assert.IsType<VectorLiteral>(app.Argument);
    }

    [Fact] // P1-030: two vector arguments (top-level comma outside the brackets)
    public void Parse_ParenCallWithTwoVectorArgs_ProducesTwoArgApplication()
    {
        var outer = Assert.IsType<FunctionApplication>(Parse("dot([1, 2], [3, 4])"));
        Assert.IsType<VectorLiteral>(outer.Argument);
        var inner = Assert.IsType<FunctionApplication>(outer.Callee);
        Assert.IsType<VectorLiteral>(inner.Argument);
    }

    [Fact] // P1-030 regression guard: single-arg paren call is unchanged (P1-018 behavior)
    public void Parse_ParenSingleArgCall_StillGrouping()
    {
        var app = Assert.IsType<FunctionApplication>(Parse("g(4)"));
        AssertInteger(4, app.Argument); // (4) is the grouped inner value, not a 1-tuple
    }

    [Fact] // P1-030 regression guard: grouped expression with no callee is still arithmetic
    public void Parse_GroupedExpression_NotACall() =>
        Assert.IsType<BinaryOp>(Parse("(2 + 3)"));

    [Fact] // P1-030: a parenthesized lambda as the first element of a paren-call argument
           // list disambiguates correctly — the lambda's own comma-free inner parens are not
           // confused with the outer call's top-level comma, and vice versa.
    public void Parse_ParenCallWithLambdaArg_DisambiguatesCorrectly()
    {
        // f((x -> x * 2), 5) => App(App(f, ArrowLambda([x], x*2)), 5)
        var outer = Assert.IsType<FunctionApplication>(Parse("f((x -> x * 2), 5)"));
        AssertInteger(5, outer.Argument);
        var inner = Assert.IsType<FunctionApplication>(outer.Callee);
        Assert.IsType<ArrowLambda>(inner.Argument);
    }

    [Fact] // P1-030: bare parenthesized comma list with no callee stays a parse error (no tuple type)
    public void Parse_BareCommaTuple_ThrowsParse() =>
        Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("(2, 3)")).Kind);

    [Fact] // P1-030: trailing comma in a call argument list is a parse error
    public void Parse_TrailingCommaCall_ThrowsParse() =>
        Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("f(2, 3,)")).Kind);

    [Fact]
    public void ParseStatement_FunctionDefMissingBody_ThrowsParse()
    {
        var error = Assert.Throws<CalcError>(() => ParseProgram("let f x ="));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    // P1-019: indented (multi-line) function bodies

    [Fact]
    public void ParseStatement_IndentedBody_SplitsLocalsAndReturn()
    {
        // let f x =⏎    let y = x * 2⏎    y + 1⏎f 5
        var program = ParseProgram("let f x =\n    let y = x * 2\n    y + 1\nf 5");
        Assert.Equal(2, program.Statements.Length);
        var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
        var local = Assert.IsType<LetBinding>(Assert.Single(def.Body.Statements));
        Assert.Equal("y", local.Name);
        Assert.IsType<BinaryOp>(def.Body.Return);              // y + 1
        Assert.IsType<FunctionApplication>(program.Statements[1]); // f 5
    }

    [Fact]
    public void ParseStatement_IndentedBodyNoLocals_ParsesReturnOnly()
    {
        var program = ParseProgram("let f x =\n    x + 1\nf 5");
        var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
        Assert.Empty(def.Body.Statements);
        Assert.IsType<BinaryOp>(def.Body.Return);
    }

    [Fact]
    public void ParseStatement_IndentedBodyAtEof_ClosesViaDedentFlush()
    {
        // No trailing top-level statement: EOF flush closes the body via DEDENT.
        var program = ParseProgram("let f x =\n    x + 1");
        var def = Assert.IsType<FunctionDefinition>(Assert.Single(program.Statements));
        Assert.IsType<BinaryOp>(def.Body.Return);
    }

    [Fact]
    public void ParseStatement_IndentedConditionalBody_ParsesIfAsReturn()
    {
        var program = ParseProgram("let classify x =\n    if x < 0 then -1 else 1\nclassify 3");
        var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
        Assert.IsType<IfExpr>(def.Body.Return);
    }

    // P1-020: nested function definitions in bodies

    [Fact]
    public void ParseStatement_InlineNestedFunctionDef_IsBodyStatement()
    {
        // let f x = let g y = y + 1; g x   → body has one nested def + return App(g, x)
        var program = ParseProgram("let f x = let g y = y + 1; g x");
        var def = Assert.IsType<FunctionDefinition>(Assert.Single(program.Statements));
        Assert.IsType<FunctionDefinition>(Assert.Single(def.Body.Statements));
        Assert.IsType<FunctionApplication>(def.Body.Return);
    }

    [Fact]
    public void ParseStatement_IndentedNestedFunctionDef_IsBodyStatement()
    {
        // let f x =⏎    let g y = y + 1⏎    g x⏎f 4
        var program = ParseProgram("let f x =\n    let g y = y + 1\n    g x\nf 4");
        var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
        var nested = Assert.IsType<FunctionDefinition>(Assert.Single(def.Body.Statements));
        Assert.Equal("g", nested.Name);
        Assert.IsType<FunctionApplication>(def.Body.Return);
    }

    [Fact]
    public void ParseStatement_IndentedBodyMixedLetAndDef_PreservesOrder()
    {
        // local let, then nested def, then return
        var program = ParseProgram("let f x =\n    let a = x + 1\n    let g y = y * 2\n    g a\nf 3");
        var def = Assert.IsType<FunctionDefinition>(program.Statements[0]);
        Assert.Equal(2, def.Body.Statements.Length);
        Assert.IsType<LetBinding>(def.Body.Statements[0]);
        Assert.IsType<FunctionDefinition>(def.Body.Statements[1]);
    }

    // P1-008: logical operators && || !

    [Theory]
    [InlineData("true && false", BinaryOperator.And)]
    [InlineData("true || false", BinaryOperator.Or)]
    public void Parse_LogicalInfix_ProducesBinaryOp(string src, BinaryOperator op)
    {
        var bin = Assert.IsType<BinaryOp>(Parse(src));
        Assert.Equal(op, bin.Op);
    }

    [Fact]
    public void Parse_Not_ProducesUnaryOp()
    {
        var un = Assert.IsType<UnaryOp>(Parse("!true"));
        Assert.Equal(UnaryOperator.Not, un.Op);
        Assert.IsType<BooleanLiteral>(un.Operand);
    }

    [Fact]
    public void Parse_NotParenthesised_OperandIsTheParenExpr()
    {
        // "!(3 > 5)" => Not( (3 > 5) )
        var un = Assert.IsType<UnaryOp>(Parse("!(3 > 5)"));
        Assert.Equal(UnaryOperator.Not, un.Op);
        Assert.Equal(BinaryOperator.Gt, Assert.IsType<BinaryOp>(un.Operand).Op);
    }

    [Fact]
    public void Parse_And_BindsLooserThanEquality()
    {
        // "1 < 2 && 2 < 3" => (1 < 2) && (2 < 3)
        var bin = Assert.IsType<BinaryOp>(Parse("1 < 2 && 2 < 3"));
        Assert.Equal(BinaryOperator.And, bin.Op);
        Assert.Equal(BinaryOperator.Lt, Assert.IsType<BinaryOp>(bin.Left).Op);
        Assert.Equal(BinaryOperator.Lt, Assert.IsType<BinaryOp>(bin.Right).Op);
    }

    [Fact]
    public void Parse_Or_BindsLooserThanAnd()
    {
        // "true || false && false" => true || (false && false)
        var bin = Assert.IsType<BinaryOp>(Parse("true || false && false"));
        Assert.Equal(BinaryOperator.Or, bin.Op);
        Assert.IsType<BooleanLiteral>(bin.Left);
        Assert.Equal(BinaryOperator.And, Assert.IsType<BinaryOp>(bin.Right).Op);
    }

    [Fact]
    public void Parse_And_IsLeftAssociative()
    {
        // "a && b && c" => (a && b) && c
        var bin = Assert.IsType<BinaryOp>(Parse("true && false && true"));
        Assert.Equal(BinaryOperator.And, bin.Op);
        Assert.Equal(BinaryOperator.And, Assert.IsType<BinaryOp>(bin.Left).Op);
    }

    [Fact]
    public void Parse_Or_IsLeftAssociative()
    {
        // "false || true || false" => (false || true) || false
        var bin = Assert.IsType<BinaryOp>(Parse("false || true || false"));
        Assert.Equal(BinaryOperator.Or, bin.Op);
        Assert.Equal(BinaryOperator.Or, Assert.IsType<BinaryOp>(bin.Left).Op);
    }

    [Fact]
    public void Parse_Not_BindsTighterThanAnd()
    {
        // "!true && false" => (!true) && false
        var bin = Assert.IsType<BinaryOp>(Parse("!true && false"));
        Assert.Equal(BinaryOperator.And, bin.Op);
        Assert.IsType<UnaryOp>(bin.Left);
    }

    [Fact]
    public void Parse_LogicalFeedsIfCondition()
    {
        // "if a && b then 1 else 0" => condition is (a && b)
        var ife = Assert.IsType<IfExpr>(Parse("if true && false then 1 else 0"));
        Assert.Equal(BinaryOperator.And, Assert.IsType<BinaryOp>(ife.Condition).Op);
    }

    [Fact]
    public void Parse_Not_CapturesOperatorSpan()
    {
        var un = Assert.IsType<UnaryOp>(Parse("!true"));
        Assert.Equal(1, un.OperatorSpan.Column);
    }

    // P1-013: parse-level evaluation of new literal forms

    [Theory]
    [InlineData("0xFF", "255")]
    [InlineData("0b1010", "10")]
    [InlineData("1.5e2", "150")]
    [InlineData("2e3", "2000")]
    [InlineData("1.23e-4", "0.000123")]
    public void Parse_NewLiteral_EvaluatesToExpected(string src, string expected)
    {
        Assert.Equal(expected, Interpreter.Run(src));
    }

    // P1-014: complex literal parsing

    [Fact]
    public void Parse_ComplexLiteral_ProducesComplexLiteralNode()
    {
        var node = Parse("3+4i");
        var complex = Assert.IsType<ComplexLiteral>(node);
        Assert.Equal(3m, complex.Real);
        Assert.Equal(4m, complex.Imaginary);
    }

    [Fact]
    public void Parse_PurelyImaginaryLiteral_ProducesComplexLiteralWithZeroReal()
    {
        var node = Parse("5i");
        var complex = Assert.IsType<ComplexLiteral>(node);
        Assert.Equal(0m, complex.Real);
        Assert.Equal(5m, complex.Imaginary);
    }

    [Fact]
    public void Parse_AbsComplexArgument_ParsesComplexAsArgument()
    {
        // "abs 5i" — complex literal is a valid function argument
        var app = Assert.IsType<FunctionApplication>(Parse("abs 5i"));
        Assert.Equal("abs", Assert.IsType<Identifier>(app.Callee).Name);
        Assert.IsType<ComplexLiteral>(app.Argument);
    }

    // P1-016: overflow-sentinel float literal → NumberLiteral.IsOverflow

    [Fact]
    public void Parse_OutOfRangeFloatLiteral_ProducesNumberLiteralWithIsOverflowTrue()
    {
        // The lexer emits a Float token carrying a ScalarOverflow sentinel for literals
        // such as 1e308 that are syntactically valid but beyond decimal's ≈7.9e28 range.
        // The parser must propagate this sentinel by setting IsOverflow: true on the
        // resulting NumberLiteral so the evaluator can raise ErrorKind.Overflow (exit 3)
        // rather than a parse error (exit 2).
        var lit = Assert.IsType<NumberLiteral>(Parse("1e308"));

        Assert.True(lit.IsOverflow, "parser must set IsOverflow: true for out-of-range float literals");
        Assert.True(lit.IsFloat, "overflow literal is a float, not an integer");
        Assert.False(lit.IsInteger, "overflow literal must not be tagged as an integer");
    }

    [Fact]
    public void Parse_NormalFloatLiteral_HasIsOverflowFalse()
    {
        // Regression guard: a perfectly valid float literal must NOT have IsOverflow set.
        var lit = Assert.IsType<NumberLiteral>(Parse("1.5e2"));

        Assert.False(lit.IsOverflow, "in-range float literal must have IsOverflow: false");
    }

    // P1-015: NaN literal parsing and reserved-word enforcement

    [Fact]
    public void Parse_NaN_ProducesNaNLiteral()
    {
        var program = ParseProgram("NaN");
        var stmt = Assert.Single(program.Statements);
        Assert.IsType<NaNLiteral>(stmt);
    }

    [Fact]
    public void Parse_LetNaN_ThrowsReservedWord()
    {
        var error = Assert.Throws<CalcError>(() => ParseProgram("let NaN = 5"));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
    }

    // P1-017: string literal parsing
    [Fact]
    public void Parse_StringLiteral_ProducesStringLiteralNode()
    {
        var literal = Assert.IsType<StringLiteral>(Parse("\"hello\""));
        Assert.Equal("hello", literal.Value);
    }

    [Fact]
    public void Parse_EmptyString_ProducesEmptyStringLiteral()
    {
        var literal = Assert.IsType<StringLiteral>(Parse("\"\""));
        Assert.Equal(string.Empty, literal.Value);
    }

    // P1-021: reserved-word enforcement in ParseLet

    [Theory]
    [InlineData("let let = 5")]
    [InlineData("let if = 5")]
    [InlineData("let then = 5")]
    [InlineData("let else = 5")]
    [InlineData("let true = 5")]
    [InlineData("let false = 5")]
    [InlineData("let for = 5")]
    [InlineData("let in = 5")]
    [InlineData("let unit = 5")]
    [InlineData("let load = 5")]
    [InlineData("let NaN = 5")]
    [InlineData("let ans = 5")]
    [InlineData("let _ = 5")]
    public void Parse_LetReservedWordName_ThrowsReservedWord(string src)
    {
        var error = Assert.Throws<CalcError>(() => ParseProgram(src));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
    }

    [Theory]
    [InlineData("let f if = if")]      // reserved keyword token as a parameter
    [InlineData("let f let = 5")]      // 'let' keyword token as a parameter
    [InlineData("let f for = for")]    // soft keyword as a parameter
    [InlineData("let f _ = 5")]        // bare placeholder as a parameter
    public void Parse_LetReservedWordParameter_ThrowsReservedWord(string src)
    {
        var error = Assert.Throws<CalcError>(() => ParseProgram(src));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
    }

    [Theory]
    [InlineData("let my_var = 5")]     // embedded underscore is fine
    [InlineData("let _x = 5")]         // leading underscore + char is fine (not a bare _)
    [InlineData("let ans2 = 5")]       // 'ans' as a prefix is fine
    public void Parse_LetNonReservedName_Succeeds(string src) =>
        ParseProgram(src);   // must not throw

    // P3-008: Arrow lambda and underscore lambda tests

    [Fact] // behavior 5/general
    public void Parse_ArrowLambda_SingleParam_ProducesArrowLambda()
    {
        var lambda = Assert.IsType<Calc.Core.Ast.ArrowLambda>(Parse("(x -> x * 2)"));
        Assert.Equal(new[] { "x" }, lambda.Params.ToArray());
        var body = Assert.IsType<BinaryOp>(lambda.Body);
        Assert.Equal(BinaryOperator.Mul, body.Op);
    }

    [Fact] // behavior 4 — arrow binds whole body
    public void Parse_ArrowLambda_ArrowBindsWholeBody()
    {
        var lambda = Assert.IsType<Calc.Core.Ast.ArrowLambda>(Parse("(x -> x * 2 + 1)"));
        var add = Assert.IsType<BinaryOp>(lambda.Body);
        Assert.Equal(BinaryOperator.Add, add.Op);
        Assert.Equal(BinaryOperator.Mul, Assert.IsType<BinaryOp>(add.Left).Op);
    }

    [Fact] // behavior 5
    public void Parse_ArrowLambda_TwoParams_ProducesTwoParamList()
    {
        var lambda = Assert.IsType<Calc.Core.Ast.ArrowLambda>(Parse("(x y -> x + y)"));
        Assert.Equal(new[] { "x", "y" }, lambda.Params.ToArray());
    }

    [Fact]
    public void Parse_ArrowLambda_ThreeParams()
    {
        var lambda = Assert.IsType<Calc.Core.Ast.ArrowLambda>(Parse("(a b c -> a + b + c)"));
        Assert.Equal(3, lambda.Params.Length);
    }

    [Fact] // behavior 6
    public void Parse_UnderscoreLambda_DesugarsToSingleParam()
    {
        var lambda = Assert.IsType<Calc.Core.Ast.ArrowLambda>(Parse("(_ * 2)"));
        Assert.Equal(new[] { "_" }, lambda.Params.ToArray());
        var body = Assert.IsType<BinaryOp>(lambda.Body);
        Assert.Equal("_", Assert.IsType<Identifier>(body.Left).Name);
    }

    [Fact] // behavior 7
    public void Parse_UnderscoreLambda_BothUnderscoresBindSameParam()
    {
        var lambda = Assert.IsType<Calc.Core.Ast.ArrowLambda>(Parse("(_ * _)"));
        Assert.Single(lambda.Params);
        var body = Assert.IsType<BinaryOp>(lambda.Body);
        Assert.Equal("_", Assert.IsType<Identifier>(body.Left).Name);
        Assert.Equal("_", Assert.IsType<Identifier>(body.Right).Name);
    }

    [Fact]
    public void Parse_GroupedExpr_SingleIdent_IsNotLambda() =>
        Assert.IsType<Identifier>(Parse("(x)"));

    [Fact]
    public void Parse_GroupedExpr_BinaryOp_IsNotLambda() =>
        Assert.IsType<BinaryOp>(Parse("(x + y)"));

    [Fact]
    public void Parse_ArrowWithNoParams_IsParseError() =>
        Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("(-> x)")).Kind);

    [Fact]
    public void Parse_BareUnderscore_OutsideLambda_IsParseError() =>
        Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("1 + _")).Kind);

    [Fact]
    public void Parse_WhitespaceAroundArrow_StillLambda() =>
        Assert.IsType<Calc.Core.Ast.ArrowLambda>(Parse("( x -> y )"));

    // Phase 9 (P9-003): first-class lambdas are valid in let bindings and function returns
    [Fact]
    public void ParseStatement_LetValueLambda_ParsesAsLetBindingWithArrowLambda()
    {
        var program = ParseProgram("let f = (x -> x * 2)");
        var binding = Assert.IsType<LetBinding>(program.Statements[0]);
        Assert.Equal("f", binding.Name);
        Assert.IsType<ArrowLambda>(binding.Value);
    }

    [Fact]
    public void ParseStatement_FunctionReturnLambda_ParsesAsFunctionReturningArrowLambda()
    {
        var program = ParseProgram("let make_adder n = (x -> x + n)");
        var fn = Assert.IsType<FunctionDefinition>(program.Statements[0]);
        Assert.Equal("make_adder", fn.Name);
        Assert.IsType<ArrowLambda>(fn.Body.Return);
    }

    // P3-008: Step 8 regression tests — `_` in let-name/param positions stays ReservedWord
    [Fact]
    public void ParseStatement_LetUnderscoreName_ThrowsReservedWord() =>
        Assert.Equal(ErrorKind.ReservedWord,
            Assert.Throws<CalcError>(() => ParseProgram("let _ = 5")).Kind);

    [Fact]
    public void ParseStatement_LetUnderscoreParam_ThrowsReservedWord() =>
        Assert.Equal(ErrorKind.ReservedWord,
            Assert.Throws<CalcError>(() => ParseProgram("let f _ = 5")).Kind);

    // P3-008 fix: Finding #1 — underscore as function argument inside lambda body

    [Fact] // P3-008 finding #1: '_' must start an argument inside an underscore-lambda body
    public void Parse_UnderscoreLambda_FunctionApplicationBody_DesugarsToSingleParam()
    {
        var lambda = Assert.IsType<Calc.Core.Ast.ArrowLambda>(Parse("(abs _)"));
        Assert.Equal(new[] { "_" }, lambda.Params.ToArray());
        var app = Assert.IsType<FunctionApplication>(lambda.Body);
        Assert.Equal("abs", Assert.IsType<Identifier>(app.Callee).Name);
        Assert.Equal("_", Assert.IsType<Identifier>(app.Argument).Name);
    }

    // P3-008 fix: Finding #2 — empty body is a parse error (plan D7)
    [Fact]
    public void Parse_ArrowLambda_EmptyBody_IsParseError() =>
        Assert.Equal(ErrorKind.Parse, Assert.Throws<CalcError>(() => Parse("(x ->)")).Kind);

    // P3-008 fix: Finding #3 — reserved word in arrow-lambda param position is rejected
    [Fact]
    public void Parse_ArrowLambda_ReservedWordParam_ThrowsReservedWord() =>
        Assert.Equal(ErrorKind.ReservedWord,
            Assert.Throws<CalcError>(() => Parse("(ans -> x)")).Kind);

    // P2-001: Unit attachment parsing

    [Fact]
    public void Parse_NumberWithUnit_ProducesUnitAttachment()
    {
        var ua = Assert.IsType<UnitAttachment>(Parse("5 m"));
        AssertInteger(5, ua.Value);
        Assert.Equal("m", ua.Unit.DisplayName);
        var f = Assert.Single(ua.Unit.Factors);
        Assert.Equal("m", f.Name);
        Assert.Equal(1, f.Exponent);
    }

    [Fact]
    public void Parse_CompoundUnit_DivisionAndPower()
    {
        var ua = Assert.IsType<UnitAttachment>(Parse("9.8 m/s^2"));
        Assert.Equal("m/s^2", ua.Unit.DisplayName);
        Assert.Collection(ua.Unit.Factors,
            f =>
            {
                Assert.Equal("m", f.Name);
                Assert.Equal(1, f.Exponent);
            },
            f =>
            {
                Assert.Equal("s", f.Name);
                Assert.Equal(-2, f.Exponent);  // /s^2 → -2
            });
    }

    [Fact]
    public void Parse_KmPerHour() =>
        Assert.Equal("km/h", Assert.IsType<UnitAttachment>(Parse("30 km/h")).Unit.DisplayName);

    [Fact]
    public void Parse_UnitExponentBindsToUnit_NotPower()
    {
        // 2 m^2 → UnitAttachment(2, m^2), NOT BinaryOp(Pow, ...).
        var ua = Assert.IsType<UnitAttachment>(Parse("2 m^2"));
        Assert.Equal(2, Assert.Single(ua.Unit.Factors).Exponent);
    }

    [Fact]
    public void Parse_ParenthesizedValueThenPower_IsArithmeticPower()
    {
        // (5 m)^2 → BinaryOp(Pow, UnitAttachment(5, m), 2) — distinct from 5 m^2.
        var bin = Assert.IsType<BinaryOp>(Parse("(5 m)^2"));
        Assert.Equal(BinaryOperator.Pow, bin.Op);
        Assert.IsType<UnitAttachment>(bin.Left);
    }

    [Fact]
    public void Parse_DimensionlessNumber_NoUnitAttachment() =>
        Assert.IsType<NumberLiteral>(Parse("5"));    // behavior 6

    [Fact]
    public void Parse_FloatWithUnit_ProducesUnitAttachment()
    {
        var ua = Assert.IsType<UnitAttachment>(Parse("9.8 m/s^2"));
        Assert.IsType<NumberLiteral>(ua.Value);
    }

    [Fact]
    public void Parse_UnknownUnit_RaisesUnknownUnitAtColumn()
    {
        var err = Assert.Throws<CalcError>(() => Parse("5 zorp"));
        Assert.Equal(ErrorKind.UnknownUnit, err.Kind);
        Assert.Equal(3, err.Span.Column);   // 'zorp' starts at column 3
    }

    [Fact]
    public void Parse_NumberPlusNumber_IsAdditionNotUnit()
    {
        // 5 + 3 → BinaryOp(Add, ...) not UnitAttachment
        var bin = Assert.IsType<BinaryOp>(Parse("5 + 3"));
        Assert.Equal(BinaryOperator.Add, bin.Op);
    }

    [Fact]
    public void Parse_UnitAttachmentDisplayNameReconstructed()
    {
        // DisplayName is reconstructed from factors as "m/s^2"
        var ua = Assert.IsType<UnitAttachment>(Parse("9.8 m/s^2"));
        Assert.Equal("m/s^2", ua.Unit.DisplayName);
    }

    [Fact]
    public void Parse_UnitThenArithmeticMul_IsArithmeticMul()
    {
        // "5 m * 3" should parse as BinaryOp(Mul, UnitAttachment(5, m), 3)
        // NOT fail with parse error "expected a unit name" at '3'.
        var bin = Assert.IsType<BinaryOp>(Parse("5 m * 3"));
        Assert.Equal(BinaryOperator.Mul, bin.Op);
        Assert.IsType<UnitAttachment>(bin.Left);
        AssertInteger(3, bin.Right);
    }

    [Fact]
    public void Parse_UnitThenArithmeticDiv_IsArithmeticDiv()
    {
        // "5 m / 2" should parse as BinaryOp(Div, UnitAttachment(5, m), 2)
        // NOT fail with parse error.
        var bin = Assert.IsType<BinaryOp>(Parse("5 m / 2"));
        Assert.Equal(BinaryOperator.Div, bin.Op);
        Assert.IsType<UnitAttachment>(bin.Left);
        AssertInteger(2, bin.Right);
    }

    [Fact]
    public void Parse_CompoundUnitMulFollowedByArith_ParsesCorrectly()
    {
        // "9.8 m/s^2 * 2" should give BinaryOp(Mul, UnitAttachment(9.8, m/s^2), 2)
        // The m/s^2 is a compound unit; * 2 is arithmetic multiplication.
        var bin = Assert.IsType<BinaryOp>(Parse("9.8 m/s^2 * 2"));
        Assert.Equal(BinaryOperator.Mul, bin.Op);
        var ua = Assert.IsType<UnitAttachment>(bin.Left);
        Assert.Equal("m/s^2", ua.Unit.DisplayName);
        AssertInteger(2, bin.Right);
    }

    // Finding #1: large unit exponents must raise Error[parse], not wrap or throw Error[runtime].
    [Theory]
    [InlineData("5 m^2147483648")]   // 2^31 — (int)e wraps to int.MinValue; sign*MinValue throws OverflowException
    [InlineData("5 m^4294967296")]   // 2^32 — (int)e wraps to 0; dimension vector is silently wrong
    [InlineData("5 m^0")]            // exponent zero is meaningless for a unit
    [InlineData("5 m^21")]           // > practical ceiling of 20
    public void Parse_UnitExponentOutOfRange_RaisesParseError(string input)
    {
        var err = Assert.Throws<CalcError>(() => Parse(input));
        Assert.Equal(ErrorKind.Parse, err.Kind);
    }

    [Theory]
    [InlineData("5 m^1", 1)]
    [InlineData("5 m^2", 2)]
    [InlineData("5 m^20", 20)]
    public void Parse_UnitExponentInRange_Accepted(string input, int expectedExponent)
    {
        var ua = Assert.IsType<UnitAttachment>(Parse(input));
        Assert.Equal(expectedExponent, Assert.Single(ua.Unit.Factors).Exponent);
    }

    // ─── P2-016: parenthesized unit groups (spec §16 ideal-gas-law example) ──

    [Fact]
    public void ParseUnitAttachment_ParenthesizedDenominator_DistributesDivision()
    {
        var attach = Assert.IsType<UnitAttachment>(Parse("8.314 J/(mol*K)"));
        var factors = attach.Unit.Factors;
        Assert.Equal(3, factors.Length);
        Assert.Equal("J", factors[0].Name);
        Assert.Equal(1, factors[0].Exponent);
        Assert.Equal("mol", factors[1].Name);
        Assert.Equal(-1, factors[1].Exponent);
        Assert.Equal("K", factors[2].Name);
        Assert.Equal(-1, factors[2].Exponent);
        Assert.Equal("J/(mol*K)", attach.Unit.DisplayName);
    }

    [Fact]
    public void ParseUnitAttachment_NestedParenGroup_DistributesDivisionThroughDivision()
    {
        // x/(a/b) = x*b/a: division through an inner division flips the inner sign.
        var attach = Assert.IsType<UnitAttachment>(Parse("1 m/(s/kg)"));
        var factors = attach.Unit.Factors;
        Assert.Equal(3, factors.Length);
        Assert.Equal("s", factors[1].Name);
        Assert.Equal(-1, factors[1].Exponent);
        Assert.Equal("kg", factors[2].Name);
        Assert.Equal(1, factors[2].Exponent);
    }

    [Fact]
    public void ParseUnitAttachment_ParenGroup_SpanIncludesClosingParen()
    {
        // Regression guard for the span-truncation bug caught during planning: the group's
        // ')' must be included in UnitExpr.Span, or downstream error spans undercount by 1.
        var attach = Assert.IsType<UnitAttachment>(Parse("8.314 J/(mol*K)"));
        Assert.Equal("J/(mol*K)".Length, attach.Unit.Span.Length);
    }

    [Fact] // regression: a value-level division by a parenthesized VALUE still wins
    public void ParseExpr_DivByParenthesizedValueGroup_StaysArithmetic()
    {
        var expr = Parse("10 m / (2 s)");
        Assert.IsType<BinaryOp>(expr); // not folded into a single UnitAttachment's UnitExpr
    }

    [Fact]
    public void ParseUnitAttachment_UnclosedParenGroup_RaisesParseError()
    {
        // "1 J/(mol*K" — the group is never closed, so ParseUnitFactor's
        // Expect(RParen) fails at end-of-input (col 11, just past 'K').
        var err = Assert.Throws<CalcError>(() => Parse("1 J/(mol*K"));
        Assert.Equal(ErrorKind.Parse, err.Kind);
        Assert.Equal("expected ')' to close unit group", err.Message);
        Assert.Equal(11, err.Span.Column);
    }

    [Fact]
    public void ParseUnitAttachment_TwoLevelNestedParenGroup_DistributesDivisionAtEachLevel()
    {
        // "1 m/(s*(kg/A))" — division distributes through both levels, flipping
        // sign at each nested division: m^+1, s^-1, kg^-1, A^+1 (source order).
        var attach = Assert.IsType<UnitAttachment>(Parse("1 m/(s*(kg/A))"));
        var factors = attach.Unit.Factors;
        Assert.Equal(4, factors.Length);
        Assert.Equal("m", factors[0].Name);
        Assert.Equal(1, factors[0].Exponent);
        Assert.Equal("s", factors[1].Name);
        Assert.Equal(-1, factors[1].Exponent);
        Assert.Equal("kg", factors[2].Name);
        Assert.Equal(-1, factors[2].Exponent);
        Assert.Equal("A", factors[3].Name);
        Assert.Equal(1, factors[3].Exponent);
        Assert.Equal("m/(s*(kg/A))", attach.Unit.DisplayName);
    }

    // P2-003: Application-vs-unit precedence and variables with units

    [Fact]
    public void Parse_FunctionAppThenUnit_AppliesUnitToResult()
    {
        // f 5 m  →  UnitAttachment(App(f, 5), m) — (f 5) m, NOT f (5 m)
        var program = ParseProgram("let f x = x * 2\nf 5 m");
        var ua = Assert.IsType<UnitAttachment>(program.Statements[1]);
        Assert.Equal("m", ua.Unit.DisplayName);
        var app = Assert.IsType<FunctionApplication>(ua.Value);
        Assert.IsType<Identifier>(app.Callee);
    }

    [Fact]
    public void Parse_FunctionAppParenUnit_PassesUnitAsArgument()
    {
        // f (5 m)  →  App(f, UnitAttachment(5, m))
        var program = ParseProgram("let f x = x * 2\nf (5 m)");
        var app = Assert.IsType<FunctionApplication>(program.Statements[1]);
        Assert.IsType<UnitAttachment>(app.Argument);
    }

    [Fact]
    public void Parse_BuiltinAppThenUnit_AppliesUnitToResult()
    {
        // sqrt 4 m  →  UnitAttachment(App(sqrt, 4), m) — (sqrt 4) m
        var ua = Assert.IsType<UnitAttachment>(Parse("sqrt 4 m"));
        var app = Assert.IsType<FunctionApplication>(ua.Value);
        var callee = Assert.IsType<Identifier>(app.Callee);
        Assert.Equal("sqrt", callee.Name);
    }

    [Fact]
    public void Parse_MultiArgAppThenUnit_AttachesToWholeCall()
    {
        // f 2 3 m  →  UnitAttachment(App(App(f,2),3), m)
        var ua = Assert.IsType<UnitAttachment>(Parse("f 2 3 m"));
        Assert.IsType<FunctionApplication>(ua.Value);
    }

    [Fact]
    public void Parse_VariableWithUnit_BindsUnitBearingValue()
    {
        // let height = 1.8 m  →  LetBinding(height, UnitAttachment(1.8, m))
        var program = ParseProgram("let height = 1.8 m");
        var binding = Assert.IsType<LetBinding>(program.Statements[0]);
        Assert.IsType<UnitAttachment>(binding.Value);
    }

    // Regression guards: existing unit-attachment shapes must still hold after
    // moving unit attachment from ParsePrefix into ParseExpr as a postfix.

    [Fact]
    public void Parse_NumberWithUnit_StillProducesUnitAttachment() =>
        Assert.IsType<UnitAttachment>(Parse("5 m"));

    [Fact]
    public void Parse_UnitExponentStillBindsToUnit() =>
        Assert.Equal(2, Assert.Single(Assert.IsType<UnitAttachment>(Parse("2 m^2")).Unit.Factors).Exponent);

    [Fact]
    public void Parse_UnknownUnit_StillRaisesUnknownUnit()
    {
        var err = Assert.Throws<CalcError>(() => Parse("5 zorp"));
        Assert.Equal(ErrorKind.UnknownUnit, err.Kind);
        Assert.Equal(3, err.Span.Column);
    }

    [Fact]
    public void Parse_UnknownUnit_MessageIncludesDidYouMean()
    {
        var err = Assert.Throws<CalcError>(() => Parse("10 meters"));
        Assert.Equal(ErrorKind.UnknownUnit, err.Kind);
        Assert.Equal("unknown unit 'meters'; did you mean 'm'?", err.Message);
        Assert.Equal("m", err.Suggestion);
    }

    [Fact]
    public void Parse_UnknownUnit_FarMiss_NoSuggestion()
    {
        var err = Assert.Throws<CalcError>(() => Parse("5 zorp"));
        Assert.Equal(ErrorKind.UnknownUnit, err.Kind);
        Assert.Equal("unknown unit 'zorp'", err.Message);
        Assert.Null(err.Suggestion);
    }

    private static void AssertInteger(decimal expected, Expr expr)
    {
        var literal = Assert.IsType<NumberLiteral>(expr);
        Assert.True(literal.IsInteger);
        Assert.Equal(expected, literal.Value);
    }

    // P1-032: bound variables that share a name with a unit symbol are valid arguments

    [Fact] // behavior 1: bound unit-named var is an argument, not a unit attachment
    public void Parse_BoundUnitNamedVar_IsApplicationNotUnitAttachment()
    {
        var program = ParseProgram("let A = [1,2;3,4]; det A");
        var app = Assert.IsType<FunctionApplication>(program.Statements[1]);
        Assert.Equal("det", Assert.IsType<Identifier>(app.Callee).Name);
        Assert.Equal("A", Assert.IsType<Identifier>(app.Argument).Name);
    }

    [Fact] // behavior 2
    public void Parse_BoundUnitNamedVar_Transpose_IsApplication()
    {
        var program = ParseProgram("let A = [1,2;3,4]; transpose A");
        var app = Assert.IsType<FunctionApplication>(program.Statements[1]);
        Assert.Equal("transpose", Assert.IsType<Identifier>(app.Callee).Name);
        Assert.Equal("A", Assert.IsType<Identifier>(app.Argument).Name);
    }

    [Fact] // behavior 3: non-colliding bound name, unchanged
    public void Parse_NonCollidingBoundVar_IsApplication()
    {
        var program = ParseProgram("let Z = [1,2;3,4]; det Z");
        Assert.IsType<FunctionApplication>(program.Statements[1]);
    }

    [Fact] // behavior 4: parenthesized workaround, unchanged
    public void Parse_ParenthesizedBoundVar_IsApplication()
    {
        var program = ParseProgram("let A = [1,2;3,4]; det (A)");
        var app = Assert.IsType<FunctionApplication>(program.Statements[1]);
        Assert.Equal("A", Assert.IsType<Identifier>(app.Argument).Name);
    }

    [Fact] // behavior 5: UNBOUND unit symbol still attaches as a unit
    public void Parse_UnboundUnitSymbol_StillUnitAttachment() =>
        Assert.IsType<UnitAttachment>(Parse("5 A"));

    [Fact] // regression: unbound unit after a call still attaches postfix (P1-028-era shape)
    public void Parse_UnboundUnitAfterCall_StillPostfixAttachment()
    {
        var program = ParseProgram("let f x = x * 2\nf 5 m");
        Assert.IsType<UnitAttachment>(program.Statements[1]);
    }

    [Fact] // discriminator: a BOUND unit-named trailing arg becomes an argument, not a unit
    public void Parse_BoundUnitNamedTrailingArg_BecomesArgument()
    {
        var program = ParseProgram("let f x y = x + y\nlet A = 5\nf 2 A");
        var outer = Assert.IsType<FunctionApplication>(program.Statements[2]);
        Assert.Equal("A", Assert.IsType<Identifier>(outer.Argument).Name);
    }

    [Fact] // edge case: lambda param shadowing a unit symbol, used as an argument in the body
    public void Parse_LambdaParamShadowingUnit_BodyUsesArgument()
    {
        // A is the lambda parameter; `det A` in the body is an application, not a unit attach.
        var program = ParseProgram("map (A -> det A) [[1,2;3,4]]");
        var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
        var inner = Assert.IsType<FunctionApplication>(app.Callee);
        var lambda = Assert.IsType<ArrowLambda>(inner.Argument);
        var bodyApp = Assert.IsType<FunctionApplication>(lambda.Body);
        Assert.Equal("det", Assert.IsType<Identifier>(bodyApp.Callee).Name);
        Assert.Equal("A", Assert.IsType<Identifier>(bodyApp.Argument).Name);
    }

    [Fact] // edge case: function parameter shadowing a unit symbol, used in the body
    public void Parse_FunctionParamShadowingUnit_BodyUsesArgument()
    {
        var program = ParseProgram("let f A = det A");
        var fn = Assert.IsType<FunctionDefinition>(program.Statements[0]);
        var bodyApp = Assert.IsType<FunctionApplication>(fn.Body.Return);
        Assert.Equal("det", Assert.IsType<Identifier>(bodyApp.Callee).Name);
        Assert.Equal("A", Assert.IsType<Identifier>(bodyApp.Argument).Name);
    }

    // P2-004: => (unit conversion) parsing tests.

    [Fact]
    public void Parse_Conversion_BuildsUnitConversionNode()
    {
        // "10 ft => m" => UnitConversion(UnitAttachment(10, ft), UnitExpr[m])
        var expr = Parse("10 ft => m");
        var conv = Assert.IsType<UnitConversion>(expr);
        Assert.IsType<UnitAttachment>(conv.Value);
        Assert.Single(conv.TargetUnit.Factors);
        Assert.Equal("m", conv.TargetUnit.Factors[0].Name);
    }

    [Fact]
    public void Parse_CompoundConversionTarget_ParsesUnitExpr()
    {
        // "(10 m) => m/s" — target is a compound unit expr (m/s), not a value
        var conv = Assert.IsType<UnitConversion>(Parse("(10 m) => m/s"));
        Assert.Equal("m/s", conv.TargetUnit.DisplayName);
    }

    [Fact]
    public void Parse_Conversion_IsLooserThanArithmetic()
    {
        // "10 m + 5 m => m" => UnitConversion(BinaryOp(Add, ...), [m])
        var conv = Assert.IsType<UnitConversion>(Parse("10 m + 5 m => m"));
        Assert.IsType<BinaryOp>(conv.Value);
    }

    [Fact]
    public void Parse_UnknownTargetUnit_RaisesUnknownUnit()
    {
        var error = Assert.Throws<CalcError>(() => Parse("10 m => zorp"));
        Assert.Equal(ErrorKind.UnknownUnit, error.Kind);
    }

    [Fact]
    public void Parse_Conversion_IsLeftAssociative()
    {
        // "10 m => m => km" parses as "(10 m => m) => km" (left-associative)
        var outer = Assert.IsType<UnitConversion>(Parse("10 m => m => km"));
        Assert.IsType<UnitConversion>(outer.Value);
        Assert.Equal("km", outer.TargetUnit.Factors[0].Name);
    }

    // P2-010: `unit` statement parsing

    // Happy path: scalar-times-unit coefficient produces a UnitDefinition node
    // and immediately registers the name in the shared registry.
    [Fact]
    public void ParseUnitDefinition_ScalarTimesUnit_ProducesNode()
    {
        var units = new UnitRegistry();
        var program = ParseWith("unit min2 = 60 s", units);
        var def = Assert.IsType<UnitDefinition>(Assert.Single(program.Statements));
        Assert.Equal("min2", def.Name);
        var coeff = Assert.IsType<NumberLiteral>(def.Coefficient);
        Assert.Equal(60m, coeff.Value);
        Assert.NotNull(units.Resolve("min2"));   // registered during parse
    }

    [Theory]
    [InlineData("unit myforce = kg*m/s^2", "myforce")]   // compound, no coefficient
    [InlineData("unit L2 = 0.001 m^3", "L2")]            // float coefficient + power
    public void ParseUnitDefinition_Variants_RegistersName(string src, string name)
    {
        var units = new UnitRegistry();
        ParseWith(src, units);
        Assert.NotNull(units.Resolve(name));
    }

    // Built-in collision → UnitRedefinition, message "cannot redefine built-in".
    [Fact]
    public void ParseUnitDefinition_BuiltinName_RaisesUnitRedefinition()
    {
        var ex = Assert.Throws<CalcError>(() => ParseWith("unit m = 5 cm", new UnitRegistry()));
        Assert.Equal(ErrorKind.UnitRedefinition, ex.Kind);
        Assert.Contains("cannot redefine built-in unit", ex.Message);
    }

    // User redefinition → UnitRedefinition (second definition in one program).
    [Fact]
    public void ParseUnitDefinition_UserRedefinition_RaisesUnitRedefinition()
    {
        var ex = Assert.Throws<CalcError>(() =>
            ParseWith("unit foo = 2 m; unit foo = 3 m", new UnitRegistry()));
        Assert.Equal(ErrorKind.UnitRedefinition, ex.Kind);
    }

    // Unknown RHS unit → UnknownUnit on the right-hand side.
    [Fact]
    public void ParseUnitDefinition_UnknownRhsUnit_RaisesUnknownUnit()
    {
        var ex = Assert.Throws<CalcError>(() => ParseWith("unit foo = zorp", new UnitRegistry()));
        Assert.Equal(ErrorKind.UnknownUnit, ex.Kind);
    }

    // `unit` inside a function body → UnitInFunctionBody at parse time.
    [Theory]
    [InlineData("let f x = unit y = 2 m; x")]
    public void ParseUnitDefinition_InFunctionBody_RaisesUnitInFunctionBody(string src)
    {
        var ex = Assert.Throws<CalcError>(() => ParseWith(src, new UnitRegistry()));
        Assert.Equal(ErrorKind.UnitInFunctionBody, ex.Kind);
    }

    // Value/unit namespaces are separate: a unit name that matches a value name is accepted.
    [Fact]
    public void ParseUnitDefinition_NameDoesNotCollideWithValueNamespace_IsAccepted()
    {
        var units = new UnitRegistry();
        ParseWith("unit widget = 2 m", units);
        Assert.NotNull(units.Resolve("widget"));
    }

    // P2-014: parenthesized expression coefficient parses and registers
    [Fact]
    public void ParseUnitDefinition_ParenExprCoefficient_ProducesNode()
    {
        var units = new UnitRegistry();
        var program = ParseWith("unit rpm = (2*pi/60) rad/s", units);
        var def = Assert.IsType<UnitDefinition>(Assert.Single(program.Statements));
        Assert.Equal("rpm", def.Name);
        Assert.IsType<BinaryOp>(def.Coefficient);      // (2*pi/60) folds to a Div BinaryOp
        Assert.NotNull(units.Resolve("rpm"));           // registered during parse
    }

    // behavior 3: unparenthesized arithmetic coefficient also registers
    [Theory]
    [InlineData("unit foo = 2*3 m", "foo")]
    public void ParseUnitDefinition_UnparenExprCoefficient_Registers(string src, string name)
    {
        var units = new UnitRegistry();
        ParseWith(src, units);
        Assert.NotNull(units.Resolve(name));
    }

    // ParseWith is a test helper: lex, then parse with the given registry.
    private static Ast.Program ParseWith(string source, UnitRegistry units)
    {
        var tokens = new Lexer(source).Tokenize();
        return new Parser(tokens, units).ParseProgram();
    }

    // P2-011: withUnit special form parsing

    [Fact]
    public void Parse_WithUnit_ScalarArgument_ProducesWithUnitNode()
    {
        var wu = Assert.IsType<WithUnit>(Parse("withUnit K 20.1"));
        Assert.Equal("K", wu.Unit.DisplayName);
        var lit = Assert.IsType<NumberLiteral>(wu.Value);
        Assert.Equal(20.1m, lit.Value);
    }

    [Fact]
    public void Parse_WithUnit_CompoundUnitArgument_ParsesUnitExpr()
    {
        var wu = Assert.IsType<WithUnit>(Parse("withUnit kg*m/s^2 5"));
        Assert.Equal("kg*m/s^2", wu.Unit.DisplayName);
        Assert.IsType<NumberLiteral>(wu.Value);
    }

    [Fact]
    public void Parse_WithUnit_ParenthesisedValue_ParsesInnerExpr()
    {
        // withUnit m (5 kg): value is the parenthesised UnitAttachment.
        var wu = Assert.IsType<WithUnit>(Parse("withUnit m (5 kg)"));
        Assert.Equal("m", wu.Unit.DisplayName);
        Assert.IsType<UnitAttachment>(wu.Value);
    }

    [Fact]
    public void Parse_WithUnit_UnknownUnit_RaisesUnknownUnit()
    {
        var err = Assert.Throws<CalcError>(() => Parse("withUnit zorp 5"));
        Assert.Equal(ErrorKind.UnknownUnit, err.Kind);
    }

    // P3-001: vector literal and postfix indexing

    [Fact]
    public void Parse_VectorLiteral_ThreeElements()
    {
        var vec = Assert.IsType<VectorLiteral>(Parse("[1, 2, 3]"));
        Assert.Equal(3, vec.Elements.Length);
    }

    [Fact]
    public void Parse_EmptyVector_HasNoElements()
    {
        var vec = Assert.IsType<VectorLiteral>(Parse("[]"));
        Assert.True(vec.Elements.IsEmpty);
    }

    [Fact]
    public void Parse_SingleElementVector_HasOneElement()
    {
        var vec = Assert.IsType<VectorLiteral>(Parse("[42]"));
        Assert.Single(vec.Elements);
    }

    [Fact]
    public void Parse_Indexing_IdentifierBase()
    {
        var idx = Assert.IsType<Indexing>(Parse("v[0]"));
        Assert.IsType<Identifier>(idx.Collection);
        AssertInteger(0, idx.Index);
    }

    [Fact]
    public void Parse_IndexOnLiteral()
    {
        var idx = Assert.IsType<Indexing>(Parse("[1, 2, 3][2]"));
        Assert.IsType<VectorLiteral>(idx.Collection);
    }

    [Fact]
    public void Parse_ComputedIndexExpr()
    {
        var idx = Assert.IsType<Indexing>(Parse("v[1+1]"));
        Assert.IsType<BinaryOp>(idx.Index);
    }

    [Fact]
    public void Parse_ChainedIndex_Nests()
    {
        var outer = Assert.IsType<Indexing>(Parse("v[0][1]"));
        Assert.IsType<Indexing>(outer.Collection);
    }

    [Fact]
    public void Parse_ApplicationThenIndex_IndexBindsToApplication()
    {
        // `f v[0]` must parse as `(f v)[0]` — Indexing whose Collection is a
        // FunctionApplication — not as `f (v[0])`. Application (bp 30) binds
        // tighter than postfix indexing (bp 26), so ParseApplication runs first
        // and consumes `f v` before the index loop wraps the result.
        var idx = Assert.IsType<Indexing>(Parse("f v[0]"));
        Assert.IsType<FunctionApplication>(idx.Collection);
    }

    [Fact]
    public void Parse_TrailingComma_IsParseError()
    {
        var err = Assert.Throws<CalcError>(() => Parse("[1, 2,]"));
        Assert.Equal(ErrorKind.Parse, err.Kind);
    }

    [Fact]
    public void Parse_UnclosedBracket_IsParseError()
    {
        var err = Assert.Throws<CalcError>(() => Parse("[1, 2"));
        Assert.Equal(ErrorKind.Parse, err.Kind);
    }

    // P3-005: matrix literal parsing
    [Fact]
    public void Parse_MatrixLiteral_TwoRows()
    {
        var m = Assert.IsType<MatrixLiteral>(Parse("[1, 2; 3, 4]"));
        Assert.Equal(2, m.RowsExprs.Length);
        Assert.Equal(2, m.RowsExprs[0].Length);
    }

    [Fact]
    public void Parse_NoSemicolon_StaysVector() =>
        Assert.IsType<VectorLiteral>(Parse("[1, 2, 3]"));

    [Fact]
    public void Parse_ColumnMatrix_ThreeRowsOfOne()
    {
        var m = Assert.IsType<MatrixLiteral>(Parse("[1; 2; 3]"));
        Assert.Equal(3, m.RowsExprs.Length);
        Assert.Single(m.RowsExprs[0]);
    }

    [Fact]
    public void Parse_RaggedRows_StillParses() // dimension check is runtime, not parse
    {
        var m = Assert.IsType<MatrixLiteral>(Parse("[1, 2; 3, 4, 5]"));
        Assert.Equal(3, m.RowsExprs[1].Length);
    }

    // P3-005: 2-D indexing and transpose/shape parsing

    [Fact]
    public void Parse_TwoDimensionalIndex_HasBothIndices()
    {
        var idx = Assert.IsType<Indexing>(Parse("M[0, 1]"));
        Assert.NotNull(idx.SecondIndex);
    }

    [Fact]
    public void Parse_SingleIndex_HasNoSecondIndex()
    {
        var idx = Assert.IsType<Indexing>(Parse("v[0]"));
        Assert.Null(idx.SecondIndex);
    }

    [Fact]
    public void Parse_ThreeIndices_IsParseError() // M[i, j, k] not supported
    {
        var err = Assert.Throws<CalcError>(() => Parse("m[0, 1, 2]"));
        Assert.Equal(ErrorKind.Parse, err.Kind);
    }

    [Fact]
    public void Parse_TransposeBracketArg_IsApplication() // CanStartArgument LBracket rule
    {
        var app = Assert.IsType<FunctionApplication>(Parse("transpose [1, 2; 3, 4]"));
        Assert.IsType<MatrixLiteral>(app.Argument);
    }

    [Fact]
    public void Parse_UndefinedCalleeBracketLiteral_IsApplication()
    {
        var app = Assert.IsType<FunctionApplication>(Parse("averge [1, 2, 3]"));
        Assert.Equal("averge", Assert.IsType<Identifier>(app.Callee).Name);
        Assert.IsType<VectorLiteral>(app.Argument);
    }

    [Fact]
    public void Parse_UserFunctionBracketLiteral_IsApplication()
    {
        var program = ParseProgram("let foo x = x; foo [1, 2, 3]");
        var app = Assert.IsType<FunctionApplication>(program.Statements[1]);
        Assert.Equal("foo", Assert.IsType<Identifier>(app.Callee).Name);
        Assert.IsType<VectorLiteral>(app.Argument);
    }

    [Fact]
    public void Parse_BoundValueTwoDimensionalBracket_RemainsIndexing()
    {
        var program = ParseProgram("let v = [1,2,3,4]; v[1,2]");
        var indexing = Assert.IsType<Indexing>(program.Statements[1]);
        Assert.NotNull(indexing.SecondIndex);
    }

    // P3-010: higher-order function parsing (map/filter bracket argument)

    [Fact]
    public void Parse_MapLambdaVector_ProducesTwoArgApplication()
    {
        var program = ParseProgram("map (x -> x * 2) [1, 2, 3]");
        var app = Assert.IsType<FunctionApplication>(program.Statements[0]); // App(App(map, λ), [v])
        var inner = Assert.IsType<FunctionApplication>(app.Callee);
        var head = Assert.IsType<Identifier>(inner.Callee);
        Assert.Equal("map", head.Name);
        Assert.IsType<ArrowLambda>(inner.Argument);
        Assert.IsType<VectorLiteral>(app.Argument);
    }

    [Fact]
    public void Parse_FilterUnderscoreVector_DesugarsToArrowLambda()
    {
        var program = ParseProgram("filter (_ > 0) [-2, -1, 0, 1, 2]");
        var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
        var inner = Assert.IsType<FunctionApplication>(app.Callee);
        var lambda = Assert.IsType<ArrowLambda>(inner.Argument);
        Assert.Equal("_", Assert.Single(lambda.Params));
        Assert.IsType<VectorLiteral>(app.Argument);
    }

    [Fact]
    public void Parse_MapNamedFunctionVector_ProducesTwoArgApplication()
    {
        var program = ParseProgram("map double [1, 2, 3]");
        var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
        var inner = Assert.IsType<FunctionApplication>(app.Callee);
        Assert.IsType<Identifier>(inner.Argument); // arg1 = double (Identifier)
        Assert.IsType<VectorLiteral>(app.Argument);
    }

    [Fact]
    public void Parse_MapLambdaMatrix_ProducesTwoArgApplication()
    {
        var program = ParseProgram("map (_ * 2) [1, 2; 3, 4]");
        var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
        Assert.IsType<MatrixLiteral>(app.Argument);
    }

    // P3-011: higher-order reduce/zipWith/sortBy parsing (AST-shape facts)

    [Fact]
    public void Parse_ReduceLambdaInitVector_ProducesThreeArgApplication()
    {
        var program = ParseProgram("reduce (x y -> x + y) 0 [1, 2, 3, 4]");
        var app = Assert.IsType<FunctionApplication>(program.Statements[0]);   // arg3 = [v]
        Assert.IsType<VectorLiteral>(app.Argument);
        var l2 = Assert.IsType<FunctionApplication>(app.Callee);               // arg2 = 0
        var l1 = Assert.IsType<FunctionApplication>(l2.Callee);                // arg1 = λ
        Assert.IsType<ArrowLambda>(l1.Argument);
        Assert.Equal("reduce", Assert.IsType<Identifier>(l1.Callee).Name);
    }

    [Fact]
    public void Parse_ZipWithLambdaTwoVectors_ProducesThreeArgApplication()
    {
        var program = ParseProgram("zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6]");
        var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
        Assert.IsType<VectorLiteral>(app.Argument);                           // arg3 = [4,5,6]
        var l2 = Assert.IsType<FunctionApplication>(app.Callee);
        Assert.IsType<VectorLiteral>(l2.Argument);                            // arg2 = [1,2,3]
    }

    [Fact]
    public void Parse_SortByUnderscoreVector_DesugarsToOneArgLambda()
    {
        var program = ParseProgram("sortBy (_ * -1) [3, 1, 4]");
        var app = Assert.IsType<FunctionApplication>(program.Statements[0]);
        var inner = Assert.IsType<FunctionApplication>(app.Callee);
        var lambda = Assert.IsType<ArrowLambda>(inner.Argument);
        Assert.Single(lambda.Params);
        Assert.IsType<VectorLiteral>(app.Argument);
    }

    // P3-003: range and step-range parsing

    [Fact]
    public void Parse_BracketRange_TwoOperands()
    {
        // "[1..5]" -> RangeLiteral with Start=1, Step=null, End=5
        var range = Assert.IsType<RangeLiteral>(Parse("[1..5]"));

        AssertInteger(1, range.Start);
        Assert.Null(range.Step);
        AssertInteger(5, range.End);
    }

    [Fact]
    public void Parse_BracketStepRange_ThreeOperands()
    {
        // "[0..2..10]" -> RangeLiteral with Start=0, Step=2, End=10
        var range = Assert.IsType<RangeLiteral>(Parse("[0..2..10]"));

        AssertInteger(0, range.Start);
        Assert.NotNull(range.Step);
        AssertInteger(2, range.Step!);
        AssertInteger(10, range.End);
    }

    [Fact]
    public void Parse_BareInfixRange()
    {
        // "1..5" -> RangeLiteral (Step null)
        var range = Assert.IsType<RangeLiteral>(Parse("1..5"));

        AssertInteger(1, range.Start);
        Assert.Null(range.Step);
        AssertInteger(5, range.End);
    }

    [Fact]
    public void Parse_BareStepRange()
    {
        // "0..2..10" -> RangeLiteral with Step=2
        var range = Assert.IsType<RangeLiteral>(Parse("0..2..10"));

        AssertInteger(0, range.Start);
        Assert.NotNull(range.Step);
        AssertInteger(2, range.Step!);
        AssertInteger(10, range.End);
    }

    [Fact]
    public void Parse_RangeOperandPrecedence()
    {
        // "1..n+1" -> End operand should be BinaryOp (n+1), not just n
        // (additive L=16 binds tighter than range L=2, so n+1 is the full end)
        var range = Assert.IsType<RangeLiteral>(Parse("1..1+1"));

        AssertInteger(1, range.Start);
        Assert.Null(range.Step);
        // End should be a BinaryOp (1+1)
        var endBin = Assert.IsType<BinaryOp>(range.End);
        Assert.Equal(BinaryOperator.Add, endBin.Op);
        AssertInteger(1, endBin.Left);
        AssertInteger(1, endBin.Right);
    }

    [Fact]
    public void Parse_NegativeStepRange()
    {
        // "[10..-2..0]" -> Step is UnaryOp(Negate, 2)
        var range = Assert.IsType<RangeLiteral>(Parse("[10..-2..0]"));

        AssertInteger(10, range.Start);
        Assert.NotNull(range.Step);
        var step = Assert.IsType<UnaryOp>(range.Step!);
        Assert.Equal(UnaryOperator.Negate, step.Op);
        AssertInteger(2, step.Operand);
        AssertInteger(0, range.End);
    }

    [Fact]
    public void Parse_RangeUnterminated_ThrowsParse()
    {
        // "[1.." -> CalcError, ErrorKind.Parse
        var error = Assert.Throws<CalcError>(() => Parse("[1.."));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    // P3-007: dotted operator precedence and associativity tests

    [Fact]
    public void Parse_DotPow_IsRightAssociative()
    {
        // "a .^ b .^ c" must parse as "a .^ (b .^ c)" (right-associative like ^)
        var bin = Assert.IsType<BinaryOp>(Parse("a .^ b .^ c"));

        Assert.Equal(BinaryOperator.DotPow, bin.Op);
        Assert.IsType<Identifier>(bin.Left);

        var right = Assert.IsType<BinaryOp>(bin.Right);
        Assert.Equal(BinaryOperator.DotPow, right.Op);
        Assert.IsType<Identifier>(right.Left);
        Assert.IsType<Identifier>(right.Right);
    }

    [Fact]
    public void Parse_DotMulTighterThanDotAdd()
    {
        // "a .* b .+ c" must parse as "(a .* b) .+ c"
        var bin = Assert.IsType<BinaryOp>(Parse("a .* b .+ c"));

        Assert.Equal(BinaryOperator.DotAdd, bin.Op);
        Assert.IsType<Identifier>(bin.Right);

        var left = Assert.IsType<BinaryOp>(bin.Left);
        Assert.Equal(BinaryOperator.DotMul, left.Op);
    }

    [Fact]
    public void Parse_PlainMulTighterThanDotAdd()
    {
        // "a .+ b * c" must parse as "a .+ (b * c)"
        var bin = Assert.IsType<BinaryOp>(Parse("a .+ b * c"));

        Assert.Equal(BinaryOperator.DotAdd, bin.Op);
        Assert.IsType<Identifier>(bin.Left);

        var right = Assert.IsType<BinaryOp>(bin.Right);
        Assert.Equal(BinaryOperator.Mul, right.Op);
    }

    [Theory]
    [InlineData("a .* b", BinaryOperator.DotMul)]
    [InlineData("a ./ b", BinaryOperator.DotDiv)]
    [InlineData("a .^ b", BinaryOperator.DotPow)]
    [InlineData("a .+ b", BinaryOperator.DotAdd)]
    [InlineData("a .- b", BinaryOperator.DotSub)]
    public void Parse_DottedOperator_ProducesBinaryOp(string input, BinaryOperator expectedOp)
    {
        var bin = Assert.IsType<BinaryOp>(Parse(input));
        Assert.Equal(expectedOp, bin.Op);
    }

    // P3-009: List comprehension parsing tests

    [Fact]
    public void Parse_Comprehension_SingleClause_ProducesComprehension()
    {
        var comp = Assert.IsType<Comprehension>(Parse("[x^2 for x in 1..5]"));
        var clause = Assert.Single(comp.Clauses);
        Assert.Equal("x", clause.Variable);
        Assert.IsType<RangeLiteral>(clause.Source);
        Assert.Null(comp.Filter);
    }

    [Fact]
    public void Parse_Comprehension_WithFilter_SetsFilter()
    {
        var comp = Assert.IsType<Comprehension>(Parse("[x^2 for x in 1..10 if x % 2 == 0]"));
        var clause = Assert.Single(comp.Clauses);
        Assert.Equal("x", clause.Variable);
        Assert.NotNull(comp.Filter);
    }

    [Fact]
    public void Parse_Comprehension_MultiClause_TwoClausesInnerRefsOuter()
    {
        var comp = Assert.IsType<Comprehension>(Parse("[a + b for a in 1..3, for b in 1..a]"));
        Assert.Equal(2, comp.Clauses.Length);
        Assert.Equal("a", comp.Clauses[0].Variable);
        Assert.Equal("b", comp.Clauses[1].Variable);
        Assert.Null(comp.Filter);
    }

    [Theory]
    [InlineData("[x for x in 1..5,]")]   // trailing comma not followed by 'for'
    [InlineData("[x for x 1..5]")]        // missing 'in' after variable
    public void Parse_ComprehensionMalformed_ThrowsParse(string src)
    {
        var error = Assert.Throws<CalcError>(() => ParseProgram(src));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Theory]
    // Reserved keyword tokens where a loop variable name is expected raise ReservedWord
    [InlineData("[x for for in 1..5]")]  // 'for' as loop variable
    [InlineData("[x for in 1..5]")]      // 'in' as loop variable (after 'for', 'in' is reserved)
    public void Parse_Comprehension_ReservedLoopVar_ThrowsReservedWord(string src)
    {
        var error = Assert.Throws<CalcError>(() => ParseProgram(src));
        Assert.Equal(ErrorKind.ReservedWord, error.Kind);
    }

    // --- P1-029: comprehension trailing comma immediately before the 'if' filter ---

    [Fact]
    public void Parse_ComprehensionCommaBeforeFilter_ParsesThreeClausesAndFilter()
    {
        var comp = Assert.IsType<Comprehension>(
            Parse("[[a,b,c] for a in 1..20, for b in a..20, for c in b..20, if a^2+b^2==c^2]"));
        Assert.Equal(3, comp.Clauses.Length);
        Assert.NotNull(comp.Filter);
    }

    [Fact]
    public void Parse_ComprehensionCommaBeforeNonForNonIf_ThrowsParse()
    {
        // Regression: ',' still requires 'for' (or the new 'if' exception) — anything else stays an error.
        var error = Assert.Throws<CalcError>(() => ParseProgram("[x for x in 1..5, 3]"));
        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Contains("expected 'for' after ','", error.Message);
    }

    // --- P4-001: load statement ---

    [Fact]
    public void ParseLoad_StringArgument_ProducesLoadStatement()
    {
        var stmt = ParseProgram("load \"sensor.csv\"").Statements.Single();
        var load = Assert.IsType<LoadStatement>(stmt);
        Assert.Equal("sensor.csv", load.Path);
    }

    [Fact]
    public void ParseLoad_NonStringArgument_RaisesParse()
    {
        // load x (identifier, not string) → Parse error
        var error = Assert.Throws<CalcError>(() => ParseProgram("load x"));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void ParseLoad_NumberArgument_RaisesParse()
    {
        // load 5 → Parse error
        var error = Assert.Throws<CalcError>(() => ParseProgram("load 5"));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }

    [Fact]
    public void ParseLoad_MissingArgument_RaisesParse()
    {
        // bare `load` with no argument
        var error = Assert.Throws<CalcError>(() => ParseProgram("load"));
        Assert.Equal(ErrorKind.Parse, error.Kind);
    }
}
