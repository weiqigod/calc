using System.Collections.Immutable;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Types;

namespace Calc.Core.Tests;

public class SessionTests
{
    [Fact]
    public void Evaluate_ShowExpr_LabelsBindingsAndBareExpressions()
    {
        var result = new Session().Evaluate(
            "let x = 2; x + 2",
            showExpr: true);

        Assert.Null(result.Error);
        Assert.Equal("x = 2\nx + 2 = 4", result.Output);
    }

    [Fact]
    public void Evaluate_ShowExpr_KeepsUnitsOnValueSide()
    {
        var result = new Session().Evaluate("let speed = 10 m / 2 s; speed", showExpr: true);

        Assert.Null(result.Error);
        Assert.Equal("speed = 5.0 m/s\nspeed = 5.0 m/s", result.Output);
    }

    [Fact]
    public void Evaluate_ShowExprDisabled_PreservesSilentBindingsAndValueOnlyOutput()
    {
        var result = new Session().Evaluate("let x = 2; x + 2");

        Assert.Equal("4", result.Output);
    }

    [Fact]
    public void Evaluate_ShowExpr_FunctionUnitAndLoadStatementsRemainSilent()
    {
        var session = new Session();
        var result = session.Evaluate("let twice x = x * 2; unit widget = 2 m; twice 3", showExpr: true);

        Assert.Null(result.Error);
        Assert.Equal("twice 3 = 6", result.Output);
    }

    [Fact]
    public void Evaluate_ShowExpr_PreservesClosingParenthesisInCallArgument()
    {
        var result = new Session().Evaluate("sqrt (4 + 5)", showExpr: true);

        Assert.Null(result.Error);
        Assert.Equal("sqrt (4 + 5) = 3", result.Output);
    }

    [Fact]
    public void EvaluateScript_SettingDirectivesAffectFollowingExpressionsAndPersist()
    {
        var session = new Session();

        var result = session.EvaluateScript(
            ":precision 4\n:angle deg\n:base 16\n1 / 3\nsin(90)\n255\n");

        Assert.Empty(result.Errors);
        Assert.Equal(new[] { "0.3333", "0x1", "0xff" }, result.Outputs.ToArray());
        Assert.Equal(4, session.Settings.Precision);
        Assert.Equal(AngleMode.Degrees, session.Settings.AngleMode);
        Assert.Equal(16, session.Settings.IntegerBase);
    }

    [Theory]
    [InlineData(":vars", "unknown batch directive ':vars'")]
    [InlineData(":precision 0", ":precision expects a positive integer")]
    [InlineData(":angle turns", ":angle expects one of rad, deg, grad")]
    [InlineData(":base 7", ":base expects one of 2, 8, 10, 16")]
    public void EvaluateScript_InvalidDirective_ReturnsClearParseError(
        string directive, string expectedMessage)
    {
        var result = new Session().EvaluateScript(directive);

        var error = Assert.Single(result.Errors);
        Assert.Equal(ErrorKind.Parse, error.Kind);
        Assert.Contains(expectedMessage, error.Message);
    }

    [Fact]
    public void LoadSource_SettingDirectiveAffectsLoadedScript()
    {
        var session = new Session();

        var error = session.LoadSource(":angle deg\nlet rightAngle = sin(90)\n");

        Assert.Null(error);
        Assert.Equal("1", session.Evaluate("rightAngle").Output);
    }

    [Fact]
    public void EvaluateJsonScript_SettingDirectiveAffectsFollowingValue()
    {
        var result = new Session().EvaluateJsonScript(":precision 4\n1 / 3\n");

        Assert.Null(result.Error);
        var item = Assert.Single(result.Results);
        Assert.Equal("0.3333", JsonValueFormatter.FormatValue(item.Value, result.Precision));
        Assert.Equal(4, result.Precision);
    }

    // --- P1-024: undo / clear / Bindings API ---

    [Fact]
    public void Undo_RestoresShadowedValue_AfterRebind()
    {
        var s = new Session();
        s.Evaluate("let x = 1");
        s.Evaluate("let x = 2");
        Assert.True(s.TryUndo());
        Assert.Equal("1", s.Evaluate("x").Output);   // shadowed value restored
    }

    [Fact]
    public void Undo_UnbindsName_AfterSingleBinding()
    {
        var s = new Session();
        s.Evaluate("let y = 9");
        Assert.True(s.TryUndo());
        var r = s.Evaluate("y");
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Undefined, r.Error!.Kind);
    }

    [Fact]
    public void Undo_WithNothingToUndo_ReturnsFalse()
    {
        Assert.False(new Session().TryUndo());
    }

    [Fact]
    public void Undo_IgnoresNoOpSubmissions()
    {
        var s = new Session();
        s.Evaluate("let z = 1");
        s.Evaluate("");          // blank → no env change → not pushed
        s.Evaluate("   ");       // whitespace → not pushed
        Assert.True(s.TryUndo()); // undoes the let, not a phantom blank
        var r = s.Evaluate("z");
        Assert.Equal(ErrorKind.Undefined, r.Error!.Kind);
    }

    [Fact]
    public void Clear_RemovesBindingsAndAns()
    {
        var s = new Session();
        s.Evaluate("let x = 1");
        s.Evaluate("2 + 3");      // sets ans = 5
        s.Clear();
        Assert.Equal(ErrorKind.Undefined, s.Evaluate("x").Error!.Kind);
        Assert.Equal(ErrorKind.Undefined, s.Evaluate("ans").Error!.Kind);
    }

    [Fact]
    public void Clear_IsUndoable_RestoresBindings()
    {
        var s = new Session();
        s.Evaluate("let x = 1");
        s.Clear();
        Assert.True(s.TryUndo());
        Assert.Equal("1", s.Evaluate("x").Output);
    }

    [Fact]
    public void Bindings_ListsUserNames_ExcludingAns()
    {
        var s = new Session();
        s.Evaluate("let g = 5");
        s.Evaluate("7");                         // sets ans
        var rows = s.Bindings;
        Assert.Contains(rows, b => b.Name == "g" && b.Summary == "5");
        Assert.DoesNotContain(rows, b => b.Name == "ans");
    }

    [Fact]
    public void Bindings_ListsNamesInDefinitionOrder_AndMovesReboundNameToEnd()
    {
        var s = new Session();
        s.Evaluate("let x = 1");
        s.Evaluate("let y = 2");
        s.Evaluate("let x = 3");
        s.Evaluate("99"); // updates ans, which must remain excluded

        Assert.Collection(s.Bindings,
            y => Assert.Equal(("y", "2"), (y.Name, y.Summary)),
            x => Assert.Equal(("x", "3"), (x.Name, x.Summary)));
    }

    [Fact]
    public void Bindings_RendersFunctionArity()
    {
        var s = new Session();
        s.Evaluate("let h x = x + 1");
        var row = Assert.Single(s.Bindings, b => b.Name == "h");
        Assert.Equal("function (1 param)", row.Summary);
    }

    [Fact]
    public void Bindings_RendersMultiParamFunctionPlural()
    {
        var s = new Session();
        s.Evaluate("let add x y = x + y");
        var row = Assert.Single(s.Bindings, b => b.Name == "add");
        Assert.Equal("function (2 params)", row.Summary);
    }

    [Theory]
    [InlineData("5 m + 3", "8")]
    [InlineData("100 cm => m", "100")]
    [InlineData("(withUnit m 7) + 1", "8")]
    public void Evaluate_UnitsDisabled_TreatsUnitSyntaxAsDimensionless(string source, string expected)
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { UnitsEnabled = false });

        var result = session.Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Fact]
    public void Evaluate_UnitsEnabledByDefault_PreservesDimensionalChecking()
    {
        var result = new Session().Evaluate("5 m + 3");

        Assert.Equal(ErrorKind.UnitMismatch, result.Error!.Kind);
    }

    [Fact]
    public void Evaluate_UserFunctionBracketArgument_WorksAcrossSubmissions()
    {
        var session = new Session();
        Assert.Null(session.Evaluate("let identity x = x").Error);

        var result = session.Evaluate("identity [1, 2, 3]");

        Assert.Null(result.Error);
        Assert.Equal("[1, 2, 3]", result.Output);
    }


    [Fact]
    public void Evaluate_AnsPersistsAcrossLines_ReturnsUpdatedResult()
    {
        var session = new Session();
        Assert.Equal("5", session.Evaluate("2 + 3").Output);
        Assert.Equal("50", session.Evaluate("ans * 10").Output);
    }

    [Fact]
    public void Evaluate_LetBindingPersistsAcrossLines_ResolvesLater()
    {
        var session = new Session();
        var bind = session.Evaluate("let x = 5");
        Assert.Equal(string.Empty, bind.Output);   // bindings are silent
        Assert.Null(bind.Error);
        Assert.Equal("25", session.Evaluate("x ^ 2").Output);
    }

    [Fact]
    public void Evaluate_BindingOnlyLine_ProducesNoOutput()
    {
        var session = new Session();
        var result = session.Evaluate("let y = 7");
        Assert.Equal(string.Empty, result.Output);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("# just a comment")]
    public void Evaluate_BlankOrCommentLine_ProducesNoOutputNoError(string line)
    {
        var result = new Session().Evaluate(line);
        Assert.Equal(string.Empty, result.Output);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Evaluate_DivisionByZero_ReturnsErrorAndLeavesSessionUsable()
    {
        var session = new Session();
        var failed = session.Evaluate("1 / 0");
        Assert.NotNull(failed.Error);
        Assert.Equal(ErrorKind.DivisionByZero, failed.Error!.Kind);
        // session still works after an error
        Assert.Equal("3", session.Evaluate("1 + 2").Output);
    }

    [Fact]
    public void Evaluate_ErrorDoesNotCorruptAns_PriorAnsStillResolves()
    {
        var session = new Session();
        session.Evaluate("10");                 // ans = 10
        session.Evaluate("1 / 0");              // error: env must not advance
        Assert.Equal("10", session.Evaluate("ans").Output);
    }

    [Fact]
    public void Evaluate_UndefinedAnsBeforeAnyExpression_ReturnsUndefinedError()
    {
        var result = new Session().Evaluate("ans");
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Undefined, result.Error!.Kind);
    }

    // P1-026: LoadSource and BindingNames for script loading

    [Fact]
    public void BindingNames_ReturnsUserNames_ExcludingAns()
    {
        var s = new Session();
        s.Evaluate("let g = 5");
        s.Evaluate("7");   // sets ans
        var names = s.BindingNames;
        Assert.Contains("g", names);
        Assert.DoesNotContain("ans", names);
    }

    [Fact]
    public void LoadSource_AllValid_BindsEveryNameAndReturnsNoError()
    {
        var s = new Session();
        var error = s.LoadSource("let a = 1\nlet b = 2\n");
        Assert.Null(error);
        Assert.Contains("a", s.BindingNames);
        Assert.Contains("b", s.BindingNames);
    }

    [Fact]
    public void LoadSource_StopsAtFirstError_LeavesPriorBindings()
    {
        var s = new Session();
        var error = s.LoadSource("let a = 1\nlet b = (2\nlet c = 3\n");
        Assert.NotNull(error);
        Assert.Equal(ErrorKind.Parse, error!.Kind);
        Assert.Contains("a", s.BindingNames);
        Assert.DoesNotContain("b", s.BindingNames);
        Assert.DoesNotContain("c", s.BindingNames);
    }

    [Fact]
    public void LoadSource_EmptySource_ReturnsNullError()
    {
        var s = new Session();
        var error = s.LoadSource("");
        Assert.Null(error);
        Assert.Empty(s.BindingNames);
    }

    [Fact]
    public void LoadSource_RuntimeError_StopsExecution()
    {
        var s = new Session();
        var error = s.LoadSource("let a = 1\nlet b = 1 / 0\nlet c = 3\n");
        Assert.NotNull(error);
        Assert.Equal(ErrorKind.DivisionByZero, error!.Kind);
        Assert.Contains("a", s.BindingNames);
        Assert.DoesNotContain("b", s.BindingNames);
        Assert.DoesNotContain("c", s.BindingNames);
    }

    // --- P1-025: Session.TypeOf ---

    [Theory]
    [InlineData("5", "integer")]
    [InlineData("2.5", "scalar")]
    [InlineData("3 < 5", "boolean")]
    [InlineData("\"hi\"", "string")]
    [InlineData("3+4i", "complex")]
    [InlineData("NaN", "NaN")]
    public void TypeOf_Expression_ReturnsTypeName(string expr, string expected)
    {
        var result = new Session().TypeOf(expr);
        Assert.Null(result.Error);
        Assert.Equal(expected, result.Name);
    }

    [Fact]
    public void TypeOf_BoundVariable_ReturnsType()
    {
        var s = new Session();
        s.Evaluate("let x = 5");
        var result = s.TypeOf("x");
        Assert.Equal("integer", result.Name);   // 5 is an IntegerValue → "integer"
    }

    [Fact]
    public void TypeOf_Function_ReportsArity()
    {
        var s = new Session();
        s.Evaluate("let f x y = x + y");
        Assert.Equal("function (2 params)", s.TypeOf("f").Name);
    }

    [Fact]
    public void TypeOf_UndefinedName_ReturnsUndefinedError()
    {
        var result = new Session().TypeOf("undefinedName");
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Undefined, result.Error!.Kind);
    }

    [Fact]
    public void TypeOf_DoesNotMutateSession_BindingShapedArgLeavesNameUnbound()
    {
        // Exercises the binding-only path: :type let y = 99 must not bind y.
        var s = new Session();
        s.TypeOf("let y = 99");
        var r = s.Evaluate("y");
        Assert.NotNull(r.Error);
        Assert.Equal(ErrorKind.Undefined, r.Error!.Kind);
    }

    [Fact]
    public void TypeOf_DoesNotMutateSession_AnsUnchanged()
    {
        // :type on a value expression must not set ans.
        var s = new Session();
        s.Evaluate("10");           // sets ans = 10
        s.TypeOf("5 + 3");         // must not overwrite ans
        Assert.Equal("10", s.Evaluate("ans").Output);
    }

    [Fact]
    public void TypeOf_DoesNotMutateSession_UndoStackUnchanged()
    {
        var s = new Session();
        // Start clean; TypeOf must not push any entry to undo stack
        s.TypeOf("5 + 3");
        // Nothing to undo — TypeOf must not create an undo entry
        Assert.False(s.TryUndo());
    }

    // P2-010: unit registry persists across Session.Evaluate calls
    [Fact]
    public void Evaluate_UnitDefinedThenUsedAcrossCalls_Resolves()
    {
        var session = new Session();
        Assert.Null(session.Evaluate("unit min2 = 60 s").Error);
        var result = session.Evaluate("90 min2 => h");
        Assert.Null(result.Error);
        Assert.Equal("1.5 h", result.Output);
    }

    // --- P4-001: MergeImport ---

    private static ImmutableArray<(string Name, CalcValue Value)> MakeBindings(
        params (string Name, CalcValue Value)[] pairs)
    {
        return pairs.ToImmutableArray();
    }

    [Fact]
    public void MergeImport_BindsColumnsIntoScope()
    {
        var session = new Session();
        var elements = ImmutableArray.Create<CalcValue>(
            new ScalarValue(20.1m, IsFloat: true),
            new ScalarValue(20.5m, IsFloat: true),
            new ScalarValue(21.0m, IsFloat: true),
            new ScalarValue(21.3m, IsFloat: true));
        var vector = new VectorValue(elements);

        session.MergeImport("/tmp/sensor.csv", MakeBindings(("temp_celsius", vector)));

        var result = session.Evaluate("temp_celsius");
        Assert.Null(result.Error);
        Assert.Equal("[20.1, 20.5, 21.0, 21.3]", result.Output);
    }

    [Fact]
    public void MergeImport_SameFileTwice_ClearsPriorFileBindings()
    {
        var session = new Session();
        var v1 = new VectorValue(ImmutableArray.Create<CalcValue>(new IntegerValue(1), new IntegerValue(2)));
        var v2 = new VectorValue(ImmutableArray.Create<CalcValue>(new IntegerValue(10)));

        // First load: bindings a and b
        session.MergeImport("/data.csv",
            MakeBindings(("a", v1), ("b", v1)));

        Assert.Equal("[1, 2]", session.Evaluate("a").Output);
        Assert.Equal("[1, 2]", session.Evaluate("b").Output);

        // Second load of SAME file: only a, so b should be removed
        session.MergeImport("/data.csv",
            MakeBindings(("a", v2)));

        Assert.Equal("[10]", session.Evaluate("a").Output);
        var bResult = session.Evaluate("b");
        Assert.NotNull(bResult.Error);
        Assert.Equal(ErrorKind.Undefined, bResult.Error!.Kind);
    }

    [Fact]
    public void MergeImport_DifferentFile_DoesNotClearOtherFilesBindings()
    {
        var session = new Session();
        var va = new VectorValue(ImmutableArray.Create<CalcValue>(new IntegerValue(1)));
        var vb = new VectorValue(ImmutableArray.Create<CalcValue>(new IntegerValue(2)));

        session.MergeImport("/file_a.csv", MakeBindings(("colA", va)));
        session.MergeImport("/file_b.csv", MakeBindings(("colB", vb)));

        // Re-loading file_b should not remove colA (from file_a.csv)
        var vc = new VectorValue(ImmutableArray.Create<CalcValue>(new IntegerValue(3)));
        session.MergeImport("/file_b.csv", MakeBindings(("colC", vc)));

        Assert.Equal("[1]", session.Evaluate("colA").Output);
        Assert.Equal("[3]", session.Evaluate("colC").Output);
        var colBResult = session.Evaluate("colB");
        Assert.NotNull(colBResult.Error);
        Assert.Equal(ErrorKind.Undefined, colBResult.Error!.Kind);
    }

    [Fact]
    public void Session_SetImportResolver_EnablesLoadStatement()
    {
        // A session with an import resolver should evaluate a load statement without error.
        var session = new Session();
        var elements = ImmutableArray.Create<CalcValue>(
            new ScalarValue(20.1m, IsFloat: true),
            new ScalarValue(20.5m, IsFloat: true));
        var vector = new VectorValue(elements);

        session.SetImportResolver(path =>
        {
            return new ImportResult(path,
                ImmutableArray.Create<(string, CalcValue)>(("temp_celsius", vector)));
        });

        // In-script load: evaluate load statement then access the column
        var loadResult = session.Evaluate("load \"sensor.csv\"");
        Assert.Null(loadResult.Error);

        var colResult = session.Evaluate("temp_celsius");
        Assert.Null(colResult.Error);
        Assert.Equal("[20.1, 20.5]", colResult.Output);
    }

    [Fact]
    public void Session_LoadSameFileTwiceViaEvaluate_DropsRemovedColumns()
    {
        // Regression for behavior 7 via session.Evaluate path: when the same file is
        // loaded a second time with fewer columns, the columns dropped from the second
        // load must not survive. Exercises the EvaluateLoad → _mergeAction → Session.Evaluate
        // commit chain (the out-of-band Unbind must survive the _environment = next commit).
        var session = new Session();
        var v1 = new VectorValue(ImmutableArray.Create<CalcValue>(new IntegerValue(1), new IntegerValue(2)));
        var v2 = new VectorValue(ImmutableArray.Create<CalcValue>(new IntegerValue(99)));

        var callCount = 0;
        session.SetImportResolver(path =>
        {
            callCount++;
            // First load: columns a and b. Second load: only column a (b removed).
            var bindings = callCount == 1
                ? ImmutableArray.Create<(string, CalcValue)>(("a", v1), ("b", v1))
                : ImmutableArray.Create<(string, CalcValue)>(("a", v2));
            return new ImportResult("/data.csv", bindings);
        });

        // First load — both a and b should be present.
        var r1 = session.Evaluate("load \"data.csv\"");
        Assert.Null(r1.Error);
        Assert.Equal("[1, 2]", session.Evaluate("a").Output);
        Assert.Equal("[1, 2]", session.Evaluate("b").Output);

        // Second load of the SAME canonical path — b should disappear, a gets new value.
        var r2 = session.Evaluate("load \"data.csv\"");
        Assert.Null(r2.Error);
        Assert.Equal("[99]", session.Evaluate("a").Output);
        var bResult = session.Evaluate("b");
        Assert.NotNull(bResult.Error);
        Assert.Equal(ErrorKind.Undefined, bResult.Error!.Kind);
    }

    // --- P4-005: EvaluateJson ---

    [Fact]
    public void EvaluateJson_BareExpression_ProducesResultItem()
    {
        var s = new Session();
        var jr = s.EvaluateJson("[1,2,3]");
        Assert.Null(jr.Error);
        Assert.Single(jr.Results);          // one bare-expression item
    }

    [Fact]
    public void EvaluateJson_SeesPriorBindings_AndCommits()
    {
        var s = new Session();
        s.Evaluate("let x = 5");
        var jr = s.EvaluateJson("x * 2");   // x must be in scope
        Assert.Null(jr.Error);
        Assert.Single(jr.Results);
        // item value should format to 10
        Assert.Equal(10L, ((IntegerValue)jr.Results[0].Value).Value);
    }

    [Fact]
    public void EvaluateJson_ParseError_CapturedNotThrown()
    {
        var jr = new Session().EvaluateJson("1 +");
        Assert.NotNull(jr.Error);
        Assert.Equal(ErrorKind.Parse, jr.Error!.Kind);
    }

    [Fact]
    public void EvaluateJson_EmptyInput_ReturnsEmptyResults()
    {
        var jr = new Session().EvaluateJson("");
        Assert.Null(jr.Error);
        Assert.Empty(jr.Results);
    }

    [Fact]
    public void EvaluateJson_LetBinding_NotIncludedByDefault()
    {
        var s = new Session();
        var jr = s.EvaluateJson("let y = 99");
        Assert.Null(jr.Error);
        Assert.Empty(jr.Results);  // showExpr=false: bindings are silent
        // but binding should be committed into the session
        var r = s.Evaluate("y");
        Assert.Equal("99", r.Output);
    }

    [Fact]
    public void EvaluateJson_LetBinding_IncludedWhenShowExpr()
    {
        var s = new Session();
        var jr = s.EvaluateJson("let z = 7", showExpr: true);
        Assert.Null(jr.Error);
        Assert.Single(jr.Results);
        Assert.Equal("z", jr.Results[0].Name);
    }

    [Fact]
    public void EvaluateJson_FunctionDefinition_SkippedEvenWithShowExpr()
    {
        var s = new Session();
        var jr = s.EvaluateJson("let f x = x + 1", showExpr: true);
        Assert.Null(jr.Error);
        // FunctionValue is skipped even under showExpr
        Assert.Empty(jr.Results);
    }

    // P4-009: notation and precision threading in text mode

    [Fact]
    public void Evaluate_EngineeringNotation_FormatsCorrectly()
        => Assert.Equal("12.3456e3",
            new Session().Evaluate("12345.6", precision: 12, notation: NotationMode.Engineering).Output);

    [Fact]
    public void Evaluate_TextPrecision_HonoredInOutput()
        // text mode now honours --precision (latent bug fix: used to ignore precision entirely)
        => Assert.Equal("1.414",
            new Session().Evaluate("sqrt 2", precision: 4).Output);

    // --- P4-011: CancellationToken threading ---

    [Fact]
    public void Evaluate_WithCanceledToken_ReturnsTimeoutError()
    {
        using var cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();
        var session = new Session();
        var result = session.Evaluate("[1..1000000]", cancellation: cts.Token);
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Timeout, result.Error!.Kind);
    }

    [Fact]
    public void Evaluate_WithToken_FastExpression_Succeeds()
    {
        using var cts = new System.Threading.CancellationTokenSource();
        var session = new Session();
        var result = session.Evaluate("2 + 2", cancellation: cts.Token);
        Assert.Null(result.Error);
        Assert.Equal("4", result.Output);
    }

    // --- P5-005: CalcSettings via Session ---

    [Fact]
    public void Settings_Default_IsRadiansP12Base10()
    {
        var s = new Session();
        Assert.Equal(CalcSettings.Default, s.Settings);
    }

    [Fact]
    public void Evaluate_AfterSetAngleDegrees_SinNinety_ReturnsOne()
    {
        var s = new Session();
        s.SetAngleMode(AngleMode.Degrees);
        Assert.Equal("1", s.Evaluate("sin(90)").Output);
    }

    [Fact]
    public void Evaluate_AfterSetBase16_PrintsHex()
    {
        var s = new Session();
        s.SetIntegerBase(16);
        Assert.Equal("0xff", s.Evaluate("255").Output);
    }

    [Fact]
    public void Evaluate_AfterSetPrecision4_OneThird_PrintsFourSigDigits()
    {
        var s = new Session();
        s.SetPrecision(4);
        Assert.Equal("0.3333", s.Evaluate("1/3").Output);
    }

    [Fact]
    public void SetAngleMode_UpdatesSettings()
    {
        var s = new Session();
        s.SetAngleMode(AngleMode.Gradians);
        Assert.Equal(AngleMode.Gradians, s.Settings.AngleMode);
    }

    [Fact]
    public void SetIntegerBase_UpdatesSettings()
    {
        var s = new Session();
        s.SetIntegerBase(2);
        Assert.Equal(2, s.Settings.IntegerBase);
    }

    [Fact]
    public void SetPrecision_UpdatesSettings()
    {
        var s = new Session();
        s.SetPrecision(4);
        Assert.Equal(4, s.Settings.Precision);
    }

    // --- P5-005 review fix: EvaluateJson must honour AngleMode ---

    [Fact]
    public void EvaluateJson_AfterSetAngleDegrees_SinNinety_ReturnsOne()
    {
        var s = new Session();
        s.SetAngleMode(AngleMode.Degrees);
        var jr = s.EvaluateJson("sin(90)");
        Assert.Null(jr.Error);
        Assert.Single(jr.Results);
        // sin(90°) = 1 exactly (integer collapsing via FromRoot)
        Assert.Equal(1L, ((IntegerValue)jr.Results[0].Value).Value);
    }

    [Fact]
    public void EvaluateJson_AfterSetAngleDegrees_ReflectsAngleInResult()
    {
        var s = new Session();
        s.SetAngleMode(AngleMode.Degrees);
        var jr = s.EvaluateJson("sin(90)");
        // The Angle metadata field in JsonRunResult should reflect the session's mode.
        Assert.Equal("deg", jr.Angle);
    }

    // --- P5-006: ApplySettings and SetComplex ---

    [Fact]
    public void ApplySettings_SeedsAngleMode_AffectsOutput()
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { AngleMode = AngleMode.Degrees });

        Assert.Equal("1", session.Evaluate("sin(90)").Output);
    }

    [Fact]
    public void ApplySettings_SeedsIntegerBase_AffectsOutput()
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { IntegerBase = 16 });

        Assert.Equal("0xff", session.Evaluate("255").Output);
    }

    [Fact]
    public void SetComplex_TogglesFlag()
    {
        var session = new Session();
        session.SetComplex(false);
        Assert.False(session.Settings.Complex);

        session.SetComplex(true);
        Assert.True(session.Settings.Complex);
    }

    // --- P5-009: no-arg Evaluate uses Settings.Notation ---

    [Fact]
    public void Evaluate_NoArg_UsesSettingsNotation_Scientific()
    {
        var s = new Session();
        s.ApplySettings(CalcSettings.Default with { Notation = NotationMode.Scientific, Precision = 6 });
        Assert.Equal("1.23456e4", s.Evaluate("12345.6").Output);
    }

    // --- P1-032: unit-symbol-shadowing bound variable across REPL lines ---

    [Fact] // a binding on a prior line lets `det A` resolve on a later line
    public void Evaluate_UnitNamedBindingFromPriorLine_UsedAsArgument()
    {
        var session = new Session();
        session.Evaluate("let A = [1,2;3,4]");
        var result = session.Evaluate("det A");
        Assert.Equal("-2.0", result.Output);
    }

    // --- P5-013: alternate IEEE-754 binary64 evaluation engine ---

    [Fact]
    public void Evaluate_Float64Setting_UsesBinary64Arithmetic()
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { UseFloat64 = true });

        Assert.Equal("0.30000000000000004", session.Evaluate("0.1 + 0.2").Output);
    }

    [Fact]
    public void Evaluate_DefaultSetting_RemainsExactDecimal()
    {
        var session = new Session();

        Assert.Equal("0.3", session.Evaluate("0.1 + 0.2").Output);
    }

    [Fact]
    public void Evaluate_Float64Setting_PreservesUnitArithmetic()
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { UseFloat64 = true });

        Assert.Equal("0.30000000000000004 m", session.Evaluate("0.1 m + 0.2 m").Output);
    }

    [Fact]
    public void Evaluate_Float64Setting_MatrixMultiplyAccumulatesInBinary64()
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { UseFloat64 = true });

        Assert.Equal(
            "[0.30000000000000004, 0.30000000000000004; 0.7, 0.7]",
            session.Evaluate("[0.1, 0.2; 0.3, 0.4] * [1, 1; 1, 1]").Output);
    }

    [Fact]
    public void Evaluate_Float64Setting_NonFiniteResultIsOverflowError()
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { UseFloat64 = true });

        var result = session.Evaluate("1e308 * 10");

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Overflow, result.Error.Kind);
    }

    [Fact]
    public void Evaluate_Float64Setting_PreservesSubDecimalRangeLiteral()
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { UseFloat64 = true });

        Assert.Equal("1e-300", session.Evaluate("1e-300").Output);
    }

    // --- P5-017 RED: built-ins must consume the authoritative binary64 payload ---

    [Theory]
    [InlineData("sqrt(1e308)", "1e154")]
    [InlineData("exp(100)", "2.6881171418161356e43")]
    [InlineData("sum [0.1, 0.2]", "0.30000000000000004")]
    [InlineData("dot [1e200,1e200] [1,1]", "2e200")]
    [InlineData("norm [1e200,1e200]", "1.414213562373095e200")]
    public void Evaluate_Float64Setting_BuiltinsUseAuthoritativeBinary64(
        string source, string expected)
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with
        {
            UseFloat64 = true,
            Precision = 17,
        });

        var result = session.Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Fact]
    public void Evaluate_Float64Setting_BuiltinNonFiniteResultIsOverflowError()
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { UseFloat64 = true });

        var result = session.Evaluate("exp(1000)");

        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Overflow, result.Error.Kind);
    }

    [Theory]
    [InlineData("sqrt(-1e300)", "0+1e150i")]
    [InlineData("(-1e300)^0.5", "0+1e150i")]
    [InlineData(
        "(0.1+0.2i)+(0.2+0.1i)",
        "0.30000000000000004+0.30000000000000004i")]
    [InlineData("1e300+1e300i", "1e300+1e300i")]
    public void Evaluate_Float64Setting_ComplexValuesUseBinary64Components(
        string source, string expected)
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with
        {
            UseFloat64 = true,
            Precision = 17,
        });

        var result = session.Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }

    [Theory]
    [InlineData("[2, 3, 4] .^ 2", "[4.0, 9.0, 16.0]")]
    [InlineData("[1, 2; 3, 4] .^ 2", "[1.0, 4.0; 9.0, 16.0]")]
    [InlineData("[10, 20, 30] ./ [2, 4, 5]", "[5.0, 5.0, 6.0]")]
    [InlineData("[10, 20; 30, 40] ./ [2, 5; 6, 8]", "[5.0, 4.0; 5.0, 5.0]")]
    [InlineData("[-4, 9] .^ 0.5", "[0+2i, 3.0]")]
    public void Evaluate_Float64Setting_ElementwiseDivAndPow_Succeed(
        string source, string expected)
    {
        var session = new Session();
        session.ApplySettings(CalcSettings.Default with { UseFloat64 = true });

        var result = session.Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Output);
    }
}
