using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

public class SessionTests
{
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
}
